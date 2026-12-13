using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using AeroLite.Core;

namespace AeroLite.App;

public sealed class SwatchViewModel : ObservableObject
{
    private Color _color;
    private bool _isSelected;

    public SwatchViewModel(Color color) => _color = color;

    public Color Color
    {
        get => _color;
        set
        {
            if (SetProperty(ref _color, value))
                OnPropertyChanged(nameof(Brush));
        }
    }

    public Brush Brush => new SolidColorBrush(_color);

    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
}

public sealed class KeyViewModel : ObservableObject
{
    private const double Unit = 46;
    private const double Gap = 4;

    private readonly KeyIcon? _icon;
    private SwatchViewModel? _swatch;

    public KeyViewModel(KeyboardKey key)
    {
        Key = key;
        _icon = KeyIcon.For(key);
    }

    public KeyboardKey Key { get; }

    /// <summary>The printed text; empty for a key that carries a drawing instead.</summary>
    public string Legend => _icon is null ? Key.Label : string.Empty;

    /// <summary>Single characters are printed larger than words.</summary>
    public double LegendSize => Key.Label.Length == 1 ? 21 : 13.5;

    public FontStyle LegendStyle => Key.Label == "Fn" ? FontStyles.Italic : FontStyles.Normal;

    public Geometry? Icon => _icon?.Shape;

    public double IconWidth => _icon?.Width ?? 0;

    public double IconHeight => _icon?.Height ?? 0;

    public bool IconFilled => _icon?.Filled ?? false;

    public double Left => Key.X * Unit;

    public double Top => Key.Row * Unit;

    public double Width => Key.Width * Unit - Gap;

    public double Height => Key.Height * Unit - Gap;

    public static double CanvasWidth => KeyboardLayout.TotalWidth * Unit;

    public static double CanvasHeight => KeyboardLayout.RowCount * Unit;

    /// <summary>Null means the key is unlit.</summary>
    public SwatchViewModel? Swatch { get => _swatch; set => SetProperty(ref _swatch, value); }
}

/// <summary>The drawing on a key that has no text, sized for the editor's key picture.</summary>
public sealed record KeyIcon(Geometry Shape, double Width, double Height, bool Filled)
{
    private static readonly Dictionary<string, KeyIcon> ByLabel = new()
    {
        ["Backspace"] = Line("M 22,6 L 4,6 M 9,1 L 4,6 L 9,11", 22, 12),
        ["Enter"] = Line("M 22,1 L 22,7 L 4,7 M 9,2 L 4,7 L 9,12", 22, 13),
        ["Tab"] = Line("M 2,1 L 2,7 M 20,4 L 5,4 M 9,1 L 5,4 L 9,7 M 20,11 L 20,17 M 2,14 L 17,14 M 13,11 L 17,14 L 13,17", 21, 18),
        ["Shift"] = Line("M 10,1 L 19,10 L 14,10 L 14,17 L 6,17 L 6,10 L 1,10 Z", 16, 15),
        ["Menu"] = Line("M 1,1 H 17 V 17 H 1 Z M 5,5.5 H 13 M 5,9 H 13 M 5,12.5 H 13", 15, 15),
        ["Space"] = Line("M 4,10 H 20 V 17 H 4 Z M 8,13.5 H 16 M 12,2 V 6 M 6,3.5 L 8,6.5 M 18,3.5 L 16,6.5 M 1.5,7 L 4,8.5 M 22.5,7 L 20,8.5", 24, 17),
        ["Up"] = Solid("M 0,10 L 6,0 L 12,10 Z", 12, 10),
        ["Down"] = Solid("M 0,0 L 12,0 L 6,10 Z", 12, 10),
        ["Left"] = Solid("M 10,0 L 0,6 L 10,12 Z", 10, 12),
        ["Right"] = Solid("M 0,0 L 10,6 L 0,12 Z", 10, 12),
        ["Win"] = Solid("M 0,0 H 9 V 9 H 0 Z M 11,0 H 20 V 9 H 11 Z M 0,11 H 9 V 20 H 0 Z M 11,11 H 20 V 20 H 11 Z", 15, 15),
    };

    public static KeyIcon? For(KeyboardKey key) => ByLabel.GetValueOrDefault(key.Label);

    private static KeyIcon Line(string path, double width, double height) => Create(path, width, height, false);

    private static KeyIcon Solid(string path, double width, double height) => Create(path, width, height, true);

    private static KeyIcon Create(string path, double width, double height, bool filled)
    {
        Geometry shape = Geometry.Parse(path);
        shape.Freeze();
        return new KeyIcon(shape, width, height, filled);
    }
}

public sealed record KeyGroupOption(string Name, KeyGroup? Group);

public sealed record QuickColor(string Name, Color Color)
{
    public Brush Brush => new SolidColorBrush(Color);
}

public enum UnsavedChoice
{
    Save,
    Discard,
    Cancel,
}

/// <summary>
/// Edits one theme at a time. What is on screen is a draft: the theme and its file change only on Save,
/// and Discard goes back to what was saved.
/// </summary>
public sealed class ThemeEditorViewModel : ObservableObject, IDisposable
{
    // A slider reports every step of a drag. Steps that follow each other this closely are undone together.
    private static readonly TimeSpan SameChange = TimeSpan.FromMilliseconds(700);

    /// <summary>In percent. The keys show next to nothing of darker colours.</summary>
    public const double MinBrightness = 25;

    private readonly KeyboardViewModel _keyboard;
    private KeyboardTheme? _theme;
    private bool _hasChanges;
    private SwatchViewModel? _selectedSwatch;
    private bool _eraserSelected;
    private bool _loading;
    private double _hue;
    private double _vividness = 100;
    private double _brightness = 100;
    private string _status = string.Empty;
    private string _themeName = string.Empty;
    private string _hex = string.Empty;

    private readonly Stack<Draft> _undo = new();
    private readonly Stack<Draft> _redo = new();
    private Draft _current = new([], []);
    private bool _stepIsOpen;
    private DateTime _lastColorChange;

    public ThemeEditorViewModel(KeyboardViewModel keyboard)
    {
        _keyboard = keyboard;
        Keys = KeyboardLayout.Keys.Select(key => new KeyViewModel(key)).ToArray();

        _keyboard.PropertyChanged += OnKeyboardChanged;

        NewThemeCommand = new RelayCommand(_ => _ = NewThemeAsync());
        DuplicateThemeCommand = new RelayCommand(_ => Duplicate());
        SaveCommand = new RelayCommand(_ => _ = SaveAsync());
        DiscardCommand = new RelayCommand(_ => Discard());
        UseOnKeyboardCommand = new RelayCommand(_ => _ = UseOnKeyboardAsync());
        DeleteThemeCommand = new RelayCommand(_ => _ = DeleteThemeAsync());
        AddSwatchCommand = new RelayCommand(_ => AddSwatch());
        RemoveSwatchCommand = new RelayCommand(_ => RemoveSelectedSwatch());
        PaintGroupCommand = new RelayCommand(parameter => PaintGroup((parameter as KeyGroupOption)?.Group));
        UndoCommand = new RelayCommand(_ => Step(_undo, _redo));
        RedoCommand = new RelayCommand(_ => Step(_redo, _undo));
        SetColorCommand = new RelayCommand(parameter =>
        {
            if (parameter is QuickColor quick && _selectedSwatch is not null)
                SetSelectedColor(quick.Color);
        });
    }

    public IReadOnlyList<KeyViewModel> Keys { get; }

    /// <summary>The user's own themes. The built-in ones can only be copied.</summary>
    public ObservableCollection<KeyboardTheme> Themes => _keyboard.Themes;

    public ObservableCollection<SwatchViewModel> Palette { get; } = [];

    public IReadOnlyList<KeyGroupOption> Groups { get; } =
    [
        new("Letters", KeyGroup.Letter),
        new("Digits", KeyGroup.Digit),
        new("F keys", KeyGroup.Function),
        new("Arrows", KeyGroup.Arrow),
        new("Modifiers", KeyGroup.Modifier),
        new("Navigation", KeyGroup.Navigation),
        new("Punctuation", KeyGroup.Punctuation),
        new("Numpad digits", KeyGroup.NumpadDigit),
        new("Numpad operators", KeyGroup.NumpadOperator),
        new("All keys", null),
    ];

    public IReadOnlyList<QuickColor> QuickColors { get; } =
    [
        new("White", Colors.White),
        new("Red", Color.FromRgb(255, 0, 0)),
        new("Orange", Color.FromRgb(255, 128, 0)),
        new("Yellow", Color.FromRgb(255, 255, 0)),
        new("Green", Color.FromRgb(0, 255, 0)),
        new("Aqua", Color.FromRgb(0, 255, 255)),
        new("Blue", Color.FromRgb(0, 0, 255)),
        new("Purple", Color.FromRgb(128, 0, 255)),
        new("Pink", Color.FromRgb(255, 0, 200)),
    ];

    public ICommand NewThemeCommand { get; }

    public ICommand DuplicateThemeCommand { get; }

    public ICommand DeleteThemeCommand { get; }

    public ICommand AddSwatchCommand { get; }

    public ICommand RemoveSwatchCommand { get; }

    public ICommand PaintGroupCommand { get; }

    public ICommand SetColorCommand { get; }

    public ICommand UndoCommand { get; }

    public ICommand RedoCommand { get; }

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    public ICommand SaveCommand { get; }

    public ICommand DiscardCommand { get; }

    public ICommand UseOnKeyboardCommand { get; }

    /// <summary>Asks the user whether the theme may be deleted. Set by the window.</summary>
    public Func<KeyboardTheme, Task<bool>>? ConfirmDelete { get; set; }

    /// <summary>Asks the user what to do with unsaved changes to the theme. Set by the window.</summary>
    public Func<KeyboardTheme, Task<UnsavedChoice>>? ConfirmUnsaved { get; set; }

    public bool HasChanges
    {
        get => _hasChanges;
        private set
        {
            if (SetProperty(ref _hasChanges, value))
                NotifyState();
        }
    }

    /// <summary>The theme is the one in the keyboard's theme slot, and the keyboard is showing that slot.</summary>
    public bool IsShownOnKeyboard => IsInThemeSlot && _keyboard.UsesTheme;

    public bool ShowsOnKeyboardNote => !_hasChanges && IsShownOnKeyboard;

    public bool CanUseOnKeyboard => !_hasChanges && !IsShownOnKeyboard;

    /// <summary>Saving the theme that is in the keyboard's theme slot also sends it there.</summary>
    public string SaveLabel => IsInThemeSlot ? "Save and apply" : "Save";

    public string StateText => _hasChanges ? "Unsaved changes" : _status;

    public KeyboardTheme? SelectedTheme
    {
        get => _theme;
        set
        {
            if (ReferenceEquals(_theme, value) || value is null)
                return;

            if (_hasChanges)
                _ = SwitchAsync(value);
            else
                Load(value);
        }
    }

    public string ThemeName
    {
        get => _themeName;
        set
        {
            if (SetProperty(ref _themeName, value) && !_loading && _theme is not null && !string.IsNullOrWhiteSpace(value))
                _theme.Name = value.Trim();
        }
    }

    public bool EraserSelected
    {
        get => _eraserSelected;
        set
        {
            if (!SetProperty(ref _eraserSelected, value) || !value)
                return;

            Select(null);
        }
    }

    public bool HasSelectedSwatch => _selectedSwatch is not null;

    /// <summary>The colour to paint with; null while the unlit swatch is chosen.</summary>
    public SwatchViewModel? SelectedSwatch => _selectedSwatch;

    public double Hue
    {
        get => _hue;
        set
        {
            if (!SetProperty(ref _hue, value))
                return;

            OnPropertyChanged(nameof(VividnessBrush));
            OnPropertyChanged(nameof(BrightnessBrush));
            if (!_loading)
                ApplySliders();
        }
    }

    /// <summary>From white to the pure colour of the current hue.</summary>
    public Brush VividnessBrush
    {
        get
        {
            Rgb pure = KeyboardColor.FromHsv(_hue, 1, 1);
            return new LinearGradientBrush(Colors.White, Color.FromRgb(pure.R, pure.G, pure.B), 0);
        }
    }

    public double Vividness
    {
        get => _vividness;
        set
        {
            if (!SetProperty(ref _vividness, value))
                return;

            OnPropertyChanged(nameof(BrightnessBrush));
            if (!_loading)
                ApplySliders();
        }
    }

    /// <summary>From the darkest to the full brightness of the current hue and vividness.</summary>
    public Brush BrightnessBrush
    {
        get
        {
            Rgb dark = KeyboardColor.FromHsv(_hue, _vividness / 100, MinBrightness / 100);
            Rgb full = KeyboardColor.FromHsv(_hue, _vividness / 100, 1);
            return new LinearGradientBrush(
                Color.FromRgb(dark.R, dark.G, dark.B), Color.FromRgb(full.R, full.G, full.B), 0);
        }
    }

    public double Brightness
    {
        get => _brightness;
        set
        {
            if (SetProperty(ref _brightness, value) && !_loading)
                ApplySliders();
        }
    }

    /// <summary>The selected colour as #RRGGBB. Text that is not a whole colour yet changes nothing.</summary>
    public string Hex
    {
        get => _hex;
        set
        {
            if (!SetProperty(ref _hex, value) || _loading || _selectedSwatch is null || !Rgb.TryParse(value, out Rgb rgb))
                return;

            _selectedSwatch.Color = Color.FromRgb(rgb.R, rgb.G, rgb.B);
            ShowInSliders(_selectedSwatch);
            RecordChange();
        }
    }

    public string Status
    {
        get => _status;
        private set
        {
            if (SetProperty(ref _status, value))
                OnPropertyChanged(nameof(StateText));
        }
    }

    private bool IsInThemeSlot => _theme is not null && ReferenceEquals(_keyboard.ThemeOnKeyboard, _theme);

    public void Dispose() => _keyboard.PropertyChanged -= OnKeyboardChanged;

    /// <summary>
    /// Opens one of the user's themes, or a new copy of a built-in one. The first time, the colours that
    /// were on the keyboard before AeroLite become a theme too.
    /// </summary>
    public async Task OpenAsync(ThemeTile tile)
    {
        if (ReferenceEquals(_theme, tile.Theme) || !await ResolveChangesAsync())
            return;

        bool hadNoThemes = Themes.Count == 0;
        if (tile.IsBuiltIn)
            AddTheme(tile.Theme.Copy($"{tile.Theme.Name} copy"));
        else
            Load(tile.Theme);

        if (hadNoThemes)
            await ImportOriginalAsync();
    }

    public void SelectSwatch(SwatchViewModel swatch) => Select(swatch);

    /// <param name="key">The key to colour.</param>
    /// <param name="continues">True while the pointer is dragged on from another key. Undo takes back the whole drag.</param>
    public void Paint(KeyViewModel key, bool continues = false)
    {
        SetSwatch(key);
        RecordChange(continues);
    }

    /// <summary>Called when the hex box loses focus: an unfinished text goes back to the colour.</summary>
    public void FinishHex() => ShowHex();

    /// <summary>Makes the colour of <paramref name="key"/> the one to paint with.</summary>
    public void PickFrom(KeyViewModel key)
    {
        if (key.Swatch is null)
            EraserSelected = true;
        else
            Select(key.Swatch);
    }

    /// <summary>Called when the name box loses focus: an empty box goes back to the theme's name.</summary>
    public void FinishRename()
    {
        if (_theme is null)
            return;

        // The theme object still holds the saved colours, so this stores the new name and nothing else.
        ThemeName = _theme.Name;
        TrySave(_theme);
    }

    /// <summary>
    /// Settles unsaved changes before the theme is left: asks, then saves or discards.
    /// Returns false when the user cancels.
    /// </summary>
    public async Task<bool> ResolveChangesAsync()
    {
        if (!_hasChanges || _theme is not { } theme)
            return true;

        switch (ConfirmUnsaved is null ? UnsavedChoice.Discard : await ConfirmUnsaved(theme))
        {
            case UnsavedChoice.Save:
                await SaveAsync();
                return true;
            case UnsavedChoice.Discard:
                Discard();
                return true;
            default:
                return false;
        }
    }

    private async Task ImportOriginalAsync()
    {
        if (await _keyboard.ReadOriginalImageAsync() is not { } image)
            return;

        KeyboardTheme original = KeyboardTheme.FromImage("My colours", image);
        if (original.Palette.Count == 0)
            return;

        Themes.Add(original);
        TrySave(original);
    }

    private async Task SaveAsync()
    {
        if (_theme is not { } theme)
            return;

        WriteDraftInto(theme);
        _keyboard.RefreshTheme(theme);
        bool saved = TrySave(theme);
        UpdateHasChanges();
        if (IsInThemeSlot)
            await SendAsync(theme);
        else if (saved)
            Status = "Saved.";
    }

    private void Discard()
    {
        if (_theme is { } theme)
            Load(theme);
    }

    private async Task UseOnKeyboardAsync()
    {
        if (_theme is { } theme && !_hasChanges)
            await SendAsync(theme);
    }

    private async Task SendAsync(KeyboardTheme theme)
    {
        Status = "Sending to the keyboard…";
        string? error = await _keyboard.ApplyThemeAsync(theme);
        Status = error ?? "Sent. The keyboard takes a few seconds to store it.";
        NotifyState();
    }

    private async Task SwitchAsync(KeyboardTheme target)
    {
        if (await ResolveChangesAsync())
            Load(target);
        else
            OnPropertyChanged(nameof(SelectedTheme));
    }

    private async Task NewThemeAsync()
    {
        if (await ResolveChangesAsync())
            AddTheme(new KeyboardTheme { Palette = ["#FFFFFF"] });
    }

    /// <summary>The copy takes what is on screen, unsaved changes included; the original keeps what was saved.</summary>
    private void Duplicate()
    {
        if (_theme is null)
            return;

        var copy = new KeyboardTheme { Name = $"{_theme.Name} copy" };
        WriteDraftInto(copy);
        AddTheme(copy);
    }

    private void WriteDraftInto(KeyboardTheme theme)
    {
        theme.Palette = Palette.Select(swatch => ToRgb(swatch.Color).ToString()).ToList();
        foreach (KeyViewModel key in Keys)
        {
            theme.KeySwatches[key.Key.ImageIndex] =
                key.Swatch is null ? KeyboardTheme.Off : Palette.IndexOf(key.Swatch);
        }
    }

    /// <summary>
    /// Makes the change just made a step that can be undone. A change that continues the one before it
    /// joins its step.
    /// </summary>
    private void RecordChange(bool continues = false)
    {
        _stepIsOpen &= continues;
        _lastColorChange = DateTime.MinValue;
        Draft changed = Capture();
        if (changed.Matches(_current))
            return;

        if (!_stepIsOpen)
            _undo.Push(_current);
        _stepIsOpen = true;
        _redo.Clear();
        _current = changed;
        NotifyHistory();
        UpdateHasChanges();
    }

    private void Step(Stack<Draft> from, Stack<Draft> to)
    {
        if (!from.TryPop(out Draft? draft))
            return;

        to.Push(_current);
        _current = draft;
        _stepIsOpen = false;
        Show(draft);
        NotifyHistory();
        UpdateHasChanges();
    }

    private void StartHistory()
    {
        _undo.Clear();
        _redo.Clear();
        _current = Capture();
        _stepIsOpen = false;
        NotifyHistory();
    }

    private void NotifyHistory()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }

    private Draft Capture() => new(
        Palette.Select(swatch => swatch.Color).ToArray(),
        Keys.Select(key => key.Swatch is null ? KeyboardTheme.Off : Palette.IndexOf(key.Swatch)).ToArray());

    private void Show(Draft draft)
    {
        // The swatches are kept, because the colour editor is anchored to the one it is open for.
        while (Palette.Count > draft.Palette.Length)
            Palette.RemoveAt(Palette.Count - 1);
        while (Palette.Count < draft.Palette.Length)
            Palette.Add(new SwatchViewModel(Colors.White));
        foreach ((SwatchViewModel swatch, Color color) in Palette.Zip(draft.Palette))
            swatch.Color = color;
        foreach ((KeyViewModel key, int swatch) in Keys.Zip(draft.KeySwatches))
            key.Swatch = swatch < 0 ? null : Palette[swatch];

        if (!_eraserSelected)
            Select(_selectedSwatch is not null && Palette.Contains(_selectedSwatch) ? _selectedSwatch : Palette.LastOrDefault());
    }

    private void UpdateHasChanges() => HasChanges = !_loading && _theme is { } theme && !DraftMatches(theme);

    private bool DraftMatches(KeyboardTheme theme)
    {
        IEnumerable<string> draftPalette = Palette.Select(swatch => ToRgb(swatch.Color).ToString());
        if (!draftPalette.SequenceEqual(theme.Palette, StringComparer.OrdinalIgnoreCase))
            return false;

        return Keys.All(key =>
        {
            int saved = theme.KeySwatches[key.Key.ImageIndex];
            if (saved < 0 || saved >= theme.Palette.Count)
                saved = KeyboardTheme.Off;

            return saved == (key.Swatch is null ? KeyboardTheme.Off : Palette.IndexOf(key.Swatch));
        });
    }

    private void OnKeyboardChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(KeyboardViewModel.ThemeOnKeyboard) or nameof(KeyboardViewModel.UsesTheme))
            NotifyState();
    }

    private void NotifyState()
    {
        OnPropertyChanged(nameof(IsShownOnKeyboard));
        OnPropertyChanged(nameof(ShowsOnKeyboardNote));
        OnPropertyChanged(nameof(CanUseOnKeyboard));
        OnPropertyChanged(nameof(SaveLabel));
        OnPropertyChanged(nameof(StateText));
    }

    private void Load(KeyboardTheme theme)
    {
        _loading = true;
        try
        {
            _theme = theme;
            Status = string.Empty;
            Palette.Clear();
            foreach (string color in theme.Palette)
            {
                Rgb rgb = Rgb.Parse(color);
                Palette.Add(new SwatchViewModel(Color.FromRgb(rgb.R, rgb.G, rgb.B)));
            }

            foreach (KeyViewModel key in Keys)
            {
                int swatch = theme.KeySwatches[key.Key.ImageIndex];
                key.Swatch = swatch >= 0 && swatch < Palette.Count ? Palette[swatch] : null;
            }

            ThemeName = theme.Name;
            OnPropertyChanged(nameof(SelectedTheme));
        }
        finally
        {
            _loading = false;
        }

        Select(Palette.FirstOrDefault());
        StartHistory();
        UpdateHasChanges();
        NotifyState();
    }

    private void AddTheme(KeyboardTheme theme)
    {
        Themes.Add(theme);
        TrySave(theme);
        Load(theme);
        _keyboard.SelectTheme(theme);
    }

    private async Task DeleteThemeAsync()
    {
        if (_theme is null || Themes.Count <= 1)
        {
            Status = "The last theme cannot be deleted.";
            return;
        }

        KeyboardTheme removed = _theme;
        if (ConfirmDelete is not null && !await ConfirmDelete(removed))
            return;

        try
        {
            ThemeStore.Delete(removed);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = ex.Message;
            return;
        }

        _theme = null;
        Themes.Remove(removed);
        Load(Themes[0]);
    }

    private void AddSwatch()
    {
        if (Palette.Count >= KeyboardTheme.MaxPaletteSize)
        {
            Status = $"A theme has at most {KeyboardTheme.MaxPaletteSize} colours.";
            return;
        }

        var swatch = new SwatchViewModel(Colors.White);
        Palette.Add(swatch);
        Select(swatch);
        RecordChange();
    }

    private void RemoveSelectedSwatch()
    {
        if (_selectedSwatch is not { } swatch)
            return;

        foreach (KeyViewModel key in Keys.Where(key => key.Swatch == swatch))
            key.Swatch = null;
        Palette.Remove(swatch);
        Select(Palette.FirstOrDefault());
        RecordChange();
    }

    private void PaintGroup(KeyGroup? group)
    {
        foreach (KeyViewModel key in Keys.Where(key => group is null || key.Key.Group == group))
            SetSwatch(key);
        RecordChange();
    }

    private void SetSwatch(KeyViewModel key)
    {
        if (_eraserSelected)
            key.Swatch = null;
        else if (_selectedSwatch is not null)
            key.Swatch = _selectedSwatch;
    }

    private void Select(SwatchViewModel? swatch)
    {
        foreach (SwatchViewModel other in Palette)
            other.IsSelected = other == swatch;

        _selectedSwatch = swatch;
        if (swatch is not null && _eraserSelected)
        {
            _eraserSelected = false;
            OnPropertyChanged(nameof(EraserSelected));
        }

        OnPropertyChanged(nameof(HasSelectedSwatch));
        OnPropertyChanged(nameof(SelectedSwatch));
        if (swatch is null)
            return;

        ShowInSliders(swatch);
        ShowHex();
    }

    private void ShowInSliders(SwatchViewModel swatch)
    {
        (double hue, double saturation, double value) = KeyboardColor.ToHsv(ToRgb(swatch.Color));
        _loading = true;
        Hue = hue;
        Vividness = saturation * 100;
        Brightness = value * 100;
        _loading = false;
    }

    private void ShowHex()
    {
        _loading = true;
        Hex = _selectedSwatch is null ? string.Empty : ToRgb(_selectedSwatch.Color).ToString();
        _loading = false;
    }

    private void ApplySliders()
    {
        if (_selectedSwatch is null)
            return;

        Rgb rgb = KeyboardColor.FromHsv(_hue, _vividness / 100, _brightness / 100);
        _selectedSwatch.Color = Color.FromRgb(rgb.R, rgb.G, rgb.B);
        ShowHex();

        DateTime now = DateTime.UtcNow;
        RecordChange(continues: now - _lastColorChange < SameChange);
        _lastColorChange = now;
    }

    private void SetSelectedColor(Color color)
    {
        _selectedSwatch!.Color = color;
        Select(_selectedSwatch);
        RecordChange();
    }

    private bool TrySave(KeyboardTheme theme)
    {
        try
        {
            ThemeStore.Save(theme);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = ex.Message;
            return false;
        }
    }

    private static Rgb ToRgb(Color color) => new(color.R, color.G, color.B);

    /// <param name="Palette">The colours of the theme.</param>
    /// <param name="KeySwatches">For every key its index in the palette, or <see cref="KeyboardTheme.Off"/>.</param>
    private sealed record Draft(Color[] Palette, int[] KeySwatches)
    {
        public bool Matches(Draft other) =>
            Palette.SequenceEqual(other.Palette) && KeySwatches.SequenceEqual(other.KeySwatches);
    }
}
