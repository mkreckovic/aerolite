using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AeroLite.Core;

namespace AeroLite.App;

/// <param name="UsesColor">False for the effects that bring their own colours.</param>
public sealed record KeyboardEffectOption(string Name, KeyboardEffectType Type, bool UsesColor = true);

/// <param name="Value">Index in the keyboard's own palette.</param>
public sealed record KeyboardColorOption(string Name, int Value, Brush Brush);

/// <summary>A brightness offered in the tray menu.</summary>
public sealed class BrightnessLevel(int value) : ObservableObject
{
    private bool _isCurrent;

    public int Value => value;

    public string Name => value == 0 ? "Off" : $"{value * 100 / KeyboardRgb.MaxBrightness} %";

    public bool IsCurrent { get => _isCurrent; set => SetProperty(ref _isCurrent, value); }
}

public sealed class KeyboardViewModel : ObservableObject, IDisposable
{
    private const int DefaultSpeed = KeyboardLighting.DefaultSpeed;

    // Slot 0 keeps the colours that were on the keyboard before AeroLite; themes go to slot 1.
    private const int OriginalSlot = 0;
    private const int ThemeSlot = 1;
    private const KeyboardEffectType ThemeEffect = KeyboardEffectType.Custom1;
    private const int RandomColor = 8;
    private static readonly TimeSpan BrightnessDelay = TimeSpan.FromMilliseconds(400);

    private static readonly KeyboardEffectOption[] EffectOptions =
    [
        new("Static", KeyboardEffectType.Static),
        new("Breathing", KeyboardEffectType.Breathing),
        new("Neon", KeyboardEffectType.Neon, UsesColor: false),
        new("Ripple", KeyboardEffectType.Ripple),
        new("Raindrop", KeyboardEffectType.Raindrop, UsesColor: false),
        new("Marquee", KeyboardEffectType.Marquee),
        new("Rainbow marquee", KeyboardEffectType.RainbowMarquee, UsesColor: false),
        new("Circle marquee", KeyboardEffectType.CircleMarquee),
        new("Hedge", KeyboardEffectType.Hedge),
        new("Rotate", KeyboardEffectType.Rotate),
        new("Fade on key press", KeyboardEffectType.FadeOnKeyPress),
        new("Flash on key press", KeyboardEffectType.FlashOnKeyPress),
    ];

    private static readonly KeyboardColorOption[] ColorOptions =
    [
        new("Red", 1, Solid(255, 0, 0)),
        new("Orange", 5, Solid(255, 128, 0)),
        new("Yellow", 3, Solid(255, 255, 0)),
        new("Green", 2, Solid(0, 255, 0)),
        new("Blue", 4, Solid(0, 0, 255)),
        new("Purple", 6, Solid(128, 0, 255)),
        new("White", 7, Solid(255, 255, 255)),
        new("Random", RandomColor, Rainbow()),
    ];

    private readonly DeviceIdentity _identity;
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _brightnessTimer;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private KeyboardRgb? _keyboard;
    private bool _savedLightingApplied;
    private bool _loading;
    private bool _isAvailable;
    private string _status = "Connecting…";
    private string _firmware = string.Empty;
    private KeyboardEffectType _effectType;
    private bool _showsThemes;
    private KeyboardEffectOption _selectedEffect;
    private KeyboardColorOption? _selectedColor;
    private KeyboardTheme? _themeOnKeyboard;
    private ThemeTile _selectedTile;
    private int _brightness;
    private int _color;
    private int _speed = DefaultSpeed;

    internal KeyboardViewModel(DeviceIdentity identity, AppSettings settings)
    {
        _identity = identity;
        _settings = settings;

        // The slider fires for every step while dragging; only the value it settles on is written.
        _brightnessTimer = new DispatcherTimer { Interval = BrightnessDelay };
        _brightnessTimer.Tick += (_, _) =>
        {
            _brightnessTimer.Stop();
            _ = ApplyAsync();
        };

        _effectType = settings.Keyboard?.Effect ?? ThemeEffect;
        _selectedEffect = OptionFor(_effectType) ?? OptionFor(settings.LastKeyboardEffect) ?? EffectOptions[0];
        _showsThemes = OptionFor(_effectType) is null;

        Themes = new ObservableCollection<KeyboardTheme>(ThemeStore.LoadAll());
        Tiles = new ObservableCollection<ThemeTile>(
            Themes.Select(theme => new ThemeTile(theme)).Concat(BuiltInThemes.All.Select(theme => new ThemeTile(theme))));
        Themes.CollectionChanged += OnThemesChanged;
        GroupedTiles = CollectionViewSource.GetDefaultView(Tiles);
        GroupedTiles.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ThemeTile.CategoryName)));

        ThemeTile? applied = Tiles.FirstOrDefault(tile => tile.Theme.Id == settings.KeyboardThemeId);
        _themeOnKeyboard = applied?.Theme;
        _selectedTile = applied ?? Tiles[0];
        PreviewKeys = KeyboardLayout.Keys.Select(key => new KeyViewModel(key)).ToArray();
        RefreshPreview();
        NotifyThemeState();
        MarkBrightnessLevel();

        ApplyThemeCommand = new RelayCommand(
            parameter => _ = ApplyThemeAsync((parameter as ThemeTile ?? _selectedTile).Theme));
        SetBrightnessCommand = new RelayCommand(parameter =>
        {
            if (parameter is BrightnessLevel level)
                Brightness = level.Value;
        });
    }

    /// <summary>The gallery is open. The other choice is <see cref="ShowsEffects"/>.</summary>
    public bool ShowsThemes
    {
        get => _showsThemes;
        set
        {
            if (!value || _showsThemes)
                return;

            SetShowsThemes(true);

            // With no theme in the slot there is nothing to show yet. The running effect stays until
            // the user applies a theme.
            if (_themeOnKeyboard is not { } theme)
                return;

            SelectTheme(theme);
            SetEffectType(ThemeEffect);
            _ = ApplyAsync();
        }
    }

    /// <summary>The settings of the built-in effects are open. Opening them starts the last used effect.</summary>
    public bool ShowsEffects
    {
        get => !_showsThemes;
        set
        {
            if (!value || !_showsThemes)
                return;

            SetShowsThemes(false);
            SetEffectType(_selectedEffect.Type);
            _ = ApplyAsync();
        }
    }

    public IReadOnlyList<KeyboardEffectOption> Effects => EffectOptions;

    /// <summary>The user's own themes, shared with the theme editor.</summary>
    public ObservableCollection<KeyboardTheme> Themes { get; }

    /// <summary>The gallery: the user's themes in the order of <see cref="Themes"/>, then the built-in ones.</summary>
    public ObservableCollection<ThemeTile> Tiles { get; }

    public ICollectionView GroupedTiles { get; }

    /// <summary>The keys coloured as in <see cref="SelectedTile"/>.</summary>
    public IReadOnlyList<KeyViewModel> PreviewKeys { get; }

    /// <summary>Sends the theme given as the parameter, or the selected one, to the keyboard.</summary>
    public ICommand ApplyThemeCommand { get; }

    public ICommand SetBrightnessCommand { get; }

    public IReadOnlyList<BrightnessLevel> BrightnessLevels { get; } =
        [new(0), new(10), new(20), new(30), new(40), new(50)];

    public IReadOnlyList<KeyboardColorOption> Colors => ColorOptions;

    public bool IsAvailable
    {
        get => _isAvailable;
        private set
        {
            if (SetProperty(ref _isAvailable, value))
                OnPropertyChanged(nameof(CanApplyTheme));
        }
    }

    /// <summary>Why the keyboard is not available. Empty while it is available.</summary>
    public string Status { get => _status; private set => SetProperty(ref _status, value); }

    public string Firmware { get => _firmware; private set => SetProperty(ref _firmware, value); }

    public KeyboardEffectOption SelectedEffect
    {
        get => _selectedEffect;
        set
        {
            if (value is null || !SetProperty(ref _selectedEffect, value))
                return;

            OnPropertyChanged(nameof(UsesColor));
            OnPropertyChanged(nameof(UsesSpeed));
            if (_loading)
                return;

            SetEffectType(value.Type);
            _ = ApplyAsync();
        }
    }

    /// <summary>
    /// The theme shown in the picture. Selecting one sends nothing, because every theme sent is a write to
    /// the keyboard's permanent memory. <see cref="ApplyThemeCommand"/> sends it.
    /// </summary>
    public ThemeTile SelectedTile
    {
        get => _selectedTile;
        set
        {
            // The list reports null while the selected tile is being removed.
            if (value is null || !SetProperty(ref _selectedTile, value))
                return;

            RefreshPreview();
            NotifyThemeState();
        }
    }

    /// <summary>The theme in the keyboard's theme slot.</summary>
    public KeyboardTheme? ThemeOnKeyboard
    {
        get => _themeOnKeyboard;
        private set
        {
            if (SetProperty(ref _themeOnKeyboard, value))
                NotifyThemeState();
        }
    }

    public bool IsSelectedThemeShown => UsesTheme && ReferenceEquals(_themeOnKeyboard, _selectedTile.Theme);

    public bool CanApplyTheme => _isAvailable && !IsSelectedThemeShown;

    public string EditThemeLabel => _selectedTile.IsBuiltIn ? "Edit a copy" : "Edit";

    public KeyboardColorOption? SelectedColor
    {
        get => _selectedColor;
        set
        {
            if (!SetProperty(ref _selectedColor, value) || value is null)
                return;

            _color = value.Value;
            OnPropertyChanged(nameof(UsesSpeed));
            if (!_loading)
                _ = ApplyAsync();
        }
    }

    /// <summary>The keyboard is showing its theme slot.</summary>
    public bool UsesTheme => _effectType == ThemeEffect;

    public bool UsesColor => _selectedEffect.UsesColor;

    public int Brightness
    {
        get => _brightness;
        set
        {
            if (!SetProperty(ref _brightness, value))
                return;

            MarkBrightnessLevel();
            OnPropertyChanged(nameof(BrightnessText));
            if (_loading)
                return;

            _brightnessTimer.Stop();
            _brightnessTimer.Start();
        }
    }

    public string BrightnessText => $"{_brightness * 100 / KeyboardRgb.MaxBrightness} %";

    /// <summary>
    /// Speed of the moving effects, 1 (slowest) to 10. The keyboard counts the other way:
    /// a higher number there is slower.
    /// </summary>
    public int Speed
    {
        get => KeyboardRgb.MinSpeed + KeyboardRgb.MaxSpeed - _speed;
        set
        {
            int keyboardSpeed = ClampSpeed(KeyboardRgb.MinSpeed + KeyboardRgb.MaxSpeed - value);
            if (!SetProperty(ref _speed, keyboardSpeed) || _loading)
                return;

            _brightnessTimer.Stop();
            _brightnessTimer.Start();
        }
    }

    /// <summary>The static effect moves only when it changes between random colours.</summary>
    public bool UsesSpeed => _selectedEffect.Type != KeyboardEffectType.Static || _color == RandomColor;

    /// <summary>
    /// Opens the controller if needed and shows its state. The first successful connection after startup
    /// or resume applies the saved lighting; later calls record what the keyboard reports instead,
    /// because the brightness can also be changed with Fn+Space.
    /// </summary>
    public async Task ConnectAsync()
    {
        await _gate.WaitAsync();
        try
        {
            KeyboardLighting? saved = _savedLightingApplied ? null : _settings.Keyboard;
            (KeyboardRgb keyboard, string firmware, KeyboardEffect effect) = await Task.Run(() =>
            {
                KeyboardRgb keyboard = _keyboard ?? KeyboardRgb.Open(_identity);
                try
                {
                    KeyboardEffect current = keyboard.ReadEffect();
                    if (saved is not null && !Matches(saved, current))
                        current = keyboard.SetEffect(saved.Effect, saved.Brightness, saved.Color, ClampSpeed(saved.Speed));
                    return (keyboard, keyboard.ReadFirmwareVersion(), current);
                }
                catch
                {
                    keyboard.Dispose();
                    throw;
                }
            });

            _keyboard = keyboard;
            _savedLightingApplied = true;
            Show(effect);
            Remember(effect);
            Firmware = firmware;
            Status = string.Empty;
            IsAvailable = true;
        }
        catch (Exception ex)
        {
            Disconnect(ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The USB handle may be stale and the keyboard may have lost its effect during sleep.</summary>
    public async Task ReconnectAfterResumeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            Disconnect("Connecting…");
            _savedLightingApplied = false;
        }
        finally
        {
            _gate.Release();
        }

        await ConnectAsync();
    }

    /// <summary>Sends a theme to the keyboard and shows it. Returns an error message, or null.</summary>
    public async Task<string?> ApplyThemeAsync(KeyboardTheme theme)
    {
        await _gate.WaitAsync();
        try
        {
            if (_keyboard is not { } keyboard)
                return Status;

            byte[] image = theme.ToImage();
            int brightness = _brightness > 0 ? _brightness : KeyboardRgb.MaxBrightness / 2;
            KeyboardEffect effect = await Task.Run(() => keyboard.WriteImage(ThemeSlot, image, brightness));

            ThemeOnKeyboard = theme;
            SelectTheme(theme);
            Show(effect);
            Remember(effect);
            if (_settings.KeyboardThemeId != theme.Id)
            {
                _settings.KeyboardThemeId = theme.Id;
                SaveSettings();
            }

            return null;
        }
        catch (Exception ex)
        {
            Disconnect(ex.Message);
            return ex.Message;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void SelectTheme(KeyboardTheme theme)
    {
        if (TileOf(theme) is { } tile)
            SelectedTile = tile;
    }

    /// <summary>Draws a theme again after its colours were changed in the editor.</summary>
    public void RefreshTheme(KeyboardTheme theme)
    {
        TileOf(theme)?.Refresh();
        if (ReferenceEquals(_selectedTile.Theme, theme))
            RefreshPreview();
    }

    /// <summary>Reads the colours that were on the keyboard before AeroLite, or null when unavailable.</summary>
    public async Task<byte[]?> ReadOriginalImageAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_keyboard is not { } keyboard)
                return null;

            // Reading a slot makes the keyboard display it, so the slot that was showing is read again.
            return await Task.Run(() =>
            {
                KeyboardEffect effect = keyboard.ReadEffect();
                byte[] image = keyboard.ReadImage(OriginalSlot);
                if (effect.CustomSlot is { } shown && shown != OriginalSlot)
                    keyboard.ReadImage(shown);
                return image;
            });
        }
        catch (Exception ex)
        {
            Disconnect(ex.Message);
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        _brightnessTimer.Stop();
        _keyboard?.Dispose();
        _gate.Dispose();
    }

    private async Task ApplyAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_keyboard is not { } keyboard)
                return;

            KeyboardEffectType type = _effectType;
            int brightness = _brightness;
            int color = _color;
            int speed = _speed;
            KeyboardEffect effect = await Task.Run(() => keyboard.SetEffect(type, brightness, color, speed));
            Show(effect);
            Remember(effect);
        }
        catch (Exception ex)
        {
            Disconnect(ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    private void MarkBrightnessLevel()
    {
        foreach (BrightnessLevel level in BrightnessLevels)
            level.IsCurrent = level.Value == _brightness;
    }

    private void SetShowsThemes(bool value)
    {
        if (!SetProperty(ref _showsThemes, value, nameof(ShowsThemes)))
            return;

        OnPropertyChanged(nameof(ShowsEffects));
    }

    private void SetEffectType(KeyboardEffectType type)
    {
        _effectType = type;
        OnPropertyChanged(nameof(UsesTheme));
        NotifyThemeState();
    }

    private ThemeTile? TileOf(KeyboardTheme theme) => Tiles.FirstOrDefault(tile => ReferenceEquals(tile.Theme, theme));

    // The user's tiles come first in the gallery, so both collections use the same index for them.
    private void OnThemesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e is { Action: NotifyCollectionChangedAction.Add, NewItems: [KeyboardTheme added] })
        {
            Tiles.Insert(e.NewStartingIndex, new ThemeTile(added));
        }
        else if (e is { Action: NotifyCollectionChangedAction.Remove, OldItems: [KeyboardTheme removed] })
        {
            if (ReferenceEquals(_themeOnKeyboard, removed))
                ThemeOnKeyboard = null;
            if (ReferenceEquals(_selectedTile.Theme, removed))
                SelectedTile = Tiles.First(tile => !ReferenceEquals(tile.Theme, removed));
            Tiles.RemoveAt(e.OldStartingIndex);
        }
    }

    private void NotifyThemeState()
    {
        foreach (ThemeTile tile in Tiles)
            tile.IsOnKeyboard = UsesTheme && ReferenceEquals(tile.Theme, _themeOnKeyboard);

        OnPropertyChanged(nameof(IsSelectedThemeShown));
        OnPropertyChanged(nameof(CanApplyTheme));
        OnPropertyChanged(nameof(EditThemeLabel));
    }

    private void RefreshPreview()
    {
        SwatchViewModel[] palette = _selectedTile.Theme.Palette
            .Select(color =>
            {
                Rgb rgb = Rgb.Parse(color);
                return new SwatchViewModel(System.Windows.Media.Color.FromRgb(rgb.R, rgb.G, rgb.B));
            })
            .ToArray();

        foreach (KeyViewModel key in PreviewKeys)
        {
            int swatch = _selectedTile.Theme.KeySwatches[key.Key.ImageIndex];
            key.Swatch = swatch >= 0 && swatch < palette.Length ? palette[swatch] : null;
        }
    }

    private void Show(KeyboardEffect effect)
    {
        _loading = true;
        try
        {
            _color = effect.Color;
            _speed = ClampSpeed(effect.Speed);
            OnPropertyChanged(nameof(Speed));
            var type = (KeyboardEffectType)effect.Type;
            if (OptionFor(type) is { } option)
                SelectedEffect = option;

            // An unchanged effect leaves the view alone, because the gallery may be open over a running effect.
            if (type != _effectType)
            {
                SetEffectType(type);
                SetShowsThemes(OptionFor(type) is null);
            }

            SelectedColor = ColorOptions.FirstOrDefault(option => option.Value == effect.Color);
            Brightness = Math.Clamp(effect.Brightness, 0, KeyboardRgb.MaxBrightness);
        }
        finally
        {
            _loading = false;
        }
    }

    private void Remember(KeyboardEffect effect)
    {
        if (!Enum.IsDefined((KeyboardEffectType)effect.Type))
            return;

        var lighting = new KeyboardLighting(
            (KeyboardEffectType)effect.Type, effect.Brightness, effect.Color, ClampSpeed(effect.Speed));
        KeyboardEffectType? lastEffect = OptionFor(lighting.Effect)?.Type ?? _settings.LastKeyboardEffect;
        if (lighting == _settings.Keyboard && lastEffect == _settings.LastKeyboardEffect)
            return;

        _settings.Keyboard = lighting;
        _settings.LastKeyboardEffect = lastEffect;
        SaveSettings();
    }

    private void SaveSettings()
    {
        try
        {
            _settings.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = ex.Message;
        }
    }

    private void Disconnect(string status)
    {
        _keyboard?.Dispose();
        _keyboard = null;
        IsAvailable = false;
        Status = status;
    }

    private static bool Matches(KeyboardLighting saved, KeyboardEffect current) =>
        (int)saved.Effect == current.Type
        && saved.Brightness == current.Brightness
        && saved.Color == current.Color
        && ClampSpeed(saved.Speed) == ClampSpeed(current.Speed);

    private static KeyboardEffectOption? OptionFor(KeyboardEffectType? type) =>
        EffectOptions.FirstOrDefault(option => option.Type == type);

    private static Brush Solid(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static Brush Rainbow()
    {
        IEnumerable<GradientStop> stops = Enumerable.Range(0, 7).Select(step =>
        {
            Rgb rgb = KeyboardColor.FromHsv(step * 60, 1, 1);
            return new GradientStop(Color.FromRgb(rgb.R, rgb.G, rgb.B), step / 6.0);
        });
        var brush = new LinearGradientBrush(
            new GradientStopCollection(stops),
            new Point(0, 0),
            new Point(1, 1));
        brush.Freeze();
        return brush;
    }

    private static int ClampSpeed(int speed) => Math.Clamp(speed, KeyboardRgb.MinSpeed, KeyboardRgb.MaxSpeed);
}
