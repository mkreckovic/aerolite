using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Threading;
using AeroLite.Core;

namespace AeroLite.App;

public sealed record KeyboardEffectOption(string Name, KeyboardEffectType Type);

public sealed record KeyboardColorOption(string Name, int Value);

public sealed class KeyboardViewModel : ObservableObject, IDisposable
{
    private const int DefaultSpeed = KeyboardLighting.DefaultSpeed;

    // Slot 0 keeps the colours that were on the keyboard before AeroLite; themes go to slot 1.
    private const int OriginalSlot = 0;
    private const int ThemeSlot = 1;
    private const KeyboardEffectType ThemeEffect = KeyboardEffectType.Custom1;
    private static readonly TimeSpan BrightnessDelay = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan ThemeDelay = TimeSpan.FromMilliseconds(500);

    private static readonly KeyboardEffectOption[] EffectOptions =
    [
        new("Theme", ThemeEffect),
        new("Static", KeyboardEffectType.Static),
        new("Breathing", KeyboardEffectType.Breathing),
        new("Neon", KeyboardEffectType.Neon),
        new("Ripple", KeyboardEffectType.Ripple),
        new("Raindrop", KeyboardEffectType.Raindrop),
        new("Marquee", KeyboardEffectType.Marquee),
        new("Rainbow marquee", KeyboardEffectType.RainbowMarquee),
        new("Circle marquee", KeyboardEffectType.CircleMarquee),
        new("Hedge", KeyboardEffectType.Hedge),
        new("Rotate", KeyboardEffectType.Rotate),
        new("Fade on key press", KeyboardEffectType.FadeOnKeyPress),
        new("Flash on key press", KeyboardEffectType.FlashOnKeyPress),
    ];

    private static readonly KeyboardColorOption[] ColorOptions =
    [
        new("Red", 1),
        new("Green", 2),
        new("Yellow", 3),
        new("Blue", 4),
        new("Orange", 5),
        new("Purple", 6),
        new("White", 7),
        new("Random", 8),
    ];

    private readonly DeviceIdentity _identity;
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _brightnessTimer;
    private readonly DispatcherTimer _themeTimer;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private KeyboardRgb? _keyboard;
    private bool _savedLightingApplied;
    private bool _loading;
    private bool _isAvailable;
    private string _status = "Connecting…";
    private KeyboardEffectOption? _selectedEffect;
    private KeyboardColorOption? _selectedColor;
    private KeyboardTheme? _selectedTheme;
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

        // Every theme selection is a write to the keyboard's permanent memory, so stepping through
        // the list with the arrow keys sends only the theme it stops on.
        _themeTimer = new DispatcherTimer { Interval = ThemeDelay };
        _themeTimer.Tick += (_, _) =>
        {
            _themeTimer.Stop();
            if (_selectedTheme is { } theme)
                _ = ApplyThemeAsync(theme);
        };

        Themes = new ObservableCollection<KeyboardTheme>(ThemeStore.LoadAll());
        _selectedTheme = Themes.FirstOrDefault(theme => theme.Id == settings.KeyboardThemeId);
        PreviewKeys = KeyboardLayout.Keys.Select(key => new KeyViewModel(key)).ToArray();
        RefreshPreview();
    }

    public IReadOnlyList<KeyboardEffectOption> Effects => EffectOptions;

    /// <summary>The saved themes, shared with the theme editor.</summary>
    public ObservableCollection<KeyboardTheme> Themes { get; }

    /// <summary>The keys coloured as in <see cref="SelectedTheme"/>, for the picture on the Keyboard tab.</summary>
    public IReadOnlyList<KeyViewModel> PreviewKeys { get; }

    public bool ShowsPreview => UsesTheme && _selectedTheme is not null;

    public IReadOnlyList<KeyboardColorOption> Colors => ColorOptions;

    public bool IsAvailable { get => _isAvailable; private set => SetProperty(ref _isAvailable, value); }

    public string Status { get => _status; private set => SetProperty(ref _status, value); }

    public KeyboardEffectOption? SelectedEffect
    {
        get => _selectedEffect;
        set
        {
            if (!SetProperty(ref _selectedEffect, value))
                return;

            OnPropertyChanged(nameof(UsesTheme));
            OnPropertyChanged(nameof(UsesSpeed));
            OnPropertyChanged(nameof(ShowsPreview));
            if (!_loading && value is not null)
                _ = ApplyAsync();
        }
    }

    /// <summary>The theme in the keyboard's theme slot. Choosing another one sends it to the keyboard.</summary>
    public KeyboardTheme? SelectedTheme
    {
        get => _selectedTheme;
        set
        {
            if (!SetProperty(ref _selectedTheme, value))
                return;

            RefreshPreview();
            OnPropertyChanged(nameof(ShowsPreview));
            if (_loading || value is null)
                return;

            _themeTimer.Stop();
            _themeTimer.Start();
        }
    }

    public KeyboardColorOption? SelectedColor
    {
        get => _selectedColor;
        set
        {
            if (!SetProperty(ref _selectedColor, value) || _loading || value is null)
                return;

            _color = value.Value;
            _ = ApplyAsync();
        }
    }

    public bool UsesTheme => _selectedEffect is { Type: ThemeEffect };

    public int Brightness
    {
        get => _brightness;
        set
        {
            if (!SetProperty(ref _brightness, value))
                return;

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

    public bool UsesSpeed => _selectedEffect is { Type: not (ThemeEffect or KeyboardEffectType.Static) };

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
            Status = $"Firmware {firmware}";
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

            _loading = true;
            SelectedTheme = theme;
            _loading = false;

            // The same theme may have been edited since it was last shown.
            RefreshPreview();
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
        _themeTimer.Stop();
        _keyboard?.Dispose();
        _gate.Dispose();
    }

    private async Task ApplyAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_keyboard is not { } keyboard || _selectedEffect is not { } option)
                return;

            int brightness = _brightness;
            int color = _color;
            int speed = _speed;
            KeyboardEffect effect = await Task.Run(() => keyboard.SetEffect(option.Type, brightness, color, speed));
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

    private void RefreshPreview()
    {
        SwatchViewModel[] palette = (_selectedTheme?.Palette ?? [])
            .Select(color =>
            {
                Rgb rgb = Rgb.Parse(color);
                return new SwatchViewModel(System.Windows.Media.Color.FromRgb(rgb.R, rgb.G, rgb.B));
            })
            .ToArray();

        foreach (KeyViewModel key in PreviewKeys)
        {
            int swatch = _selectedTheme?.KeySwatches[key.Key.ImageIndex] ?? KeyboardTheme.Off;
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
            SelectedEffect = EffectOptions.FirstOrDefault(option => (int)option.Type == effect.Type);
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
        if (lighting == _settings.Keyboard)
            return;

        _settings.Keyboard = lighting;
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

    private static int ClampSpeed(int speed) => Math.Clamp(speed, KeyboardRgb.MinSpeed, KeyboardRgb.MaxSpeed);
}
