using System.ComponentModel;
using System.IO;
using System.Management;
using System.Windows.Threading;
using AeroLite.Core;
using Microsoft.Win32;

namespace AeroLite.App;

public sealed record DisplayProfileOption(string Name, string FileName);

/// <summary>
/// Colour profile and brightness of the laptop's own screen. The chosen profile is saved, and put back
/// whenever Windows is found to have another one on the panel: Windows keeps the assignment under a
/// monitor number, and those numbers were seen to move to other monitors.
/// </summary>
public sealed class DisplayViewModel : ObservableObject, IDisposable
{
    private const string SrgbProfile = "sRGB Color Space Profile.icm";
    private const string KeptText = "AeroLite puts this profile back if Windows moves it to another monitor.";
    private static readonly int[] WhitePoints = [5800, 6000, 6500, 6800];
    private static readonly TimeSpan BrightnessDelay = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan DisplayChangeDelay = TimeSpan.FromSeconds(3);

    private static readonly string BackupFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AeroLite", "display");

    private readonly AppSettings _settings;
    private readonly DispatcherTimer _brightnessTimer;
    private readonly DispatcherTimer _displayChangeTimer;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private InternalPanel? _panel;
    private IReadOnlyList<DisplayProfileOption> _profiles = [];
    private DisplayProfileOption? _selectedProfile;
    private bool _loading;
    private bool _isAvailable;
    private bool _hasBrightness;
    private int _brightness;
    private string _status = string.Empty;

    internal DisplayViewModel(AppSettings settings)
    {
        _settings = settings;

        _brightnessTimer = new DispatcherTimer { Interval = BrightnessDelay };
        _brightnessTimer.Tick += (_, _) =>
        {
            _brightnessTimer.Stop();
            _ = ApplyBrightnessAsync();
        };

        // Windows raises several of these in a row while monitors are being connected.
        _displayChangeTimer = new DispatcherTimer { Interval = DisplayChangeDelay };
        _displayChangeTimer.Tick += (_, _) =>
        {
            _displayChangeTimer.Stop();
            _ = RefreshAsync();
        };
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    public IReadOnlyList<DisplayProfileOption> Profiles { get => _profiles; private set => SetProperty(ref _profiles, value); }

    public DisplayProfileOption? SelectedProfile
    {
        get => _selectedProfile;
        set
        {
            if (SetProperty(ref _selectedProfile, value) && !_loading && value is not null)
                _ = ApplyProfileAsync(value);
        }
    }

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

    public string BrightnessText => $"{_brightness} %";

    public bool IsAvailable { get => _isAvailable; private set => SetProperty(ref _isAvailable, value); }

    public bool HasBrightness { get => _hasBrightness; private set => SetProperty(ref _hasBrightness, value); }

    public string Status { get => _status; private set => SetProperty(ref _status, value); }

    /// <summary>Reads the panel's state and puts the saved profile back if Windows has another one.</summary>
    public async Task RefreshAsync()
    {
        await _gate.WaitAsync();
        try
        {
            string? saved = _settings.DisplayProfile;
            State state = await Task.Run(() => Read(saved));

            _panel = state.Panel;
            IsAvailable = state.Panel is not null;
            if (state.Panel is null)
            {
                Status = "The laptop screen is off or was not found.";
                return;
            }

            _loading = true;
            try
            {
                Profiles = state.Profiles;
                SelectedProfile = Profiles.FirstOrDefault(option => SameFile(option.FileName, state.Current));
                HasBrightness = state.Brightness is not null;
                Brightness = state.Brightness ?? 0;
            }
            finally
            {
                _loading = false;
            }

            if (saved is null && state.Current is not null)
            {
                _settings.DisplayProfile = state.Current;
                _settings.Save();
            }

            Status = state.Problem
                ?? (state.PutBack ? $"Windows had moved the profile; it was put back at {DateTime.Now:t}." : KeptText);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = ex.Message;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Changes the screen brightness by a step and returns the new percentage, or null when unavailable.</summary>
    public async Task<int?> StepBrightnessAsync(int change)
    {
        if (_panel is null)
            await RefreshAsync();
        if (_panel is not { } panel)
            return null;

        try
        {
            int? percent = await Task.Run<int?>(() =>
            {
                // Windows' own slider may have moved it since it was last read here.
                if (WindowsDisplay.ReadBrightness(panel) is not { } current)
                    return null;

                int target = Math.Clamp(current + change, 0, 100);
                WindowsDisplay.SetBrightness(panel, target);
                return target;
            });

            if (percent is { } value)
            {
                _loading = true;
                Brightness = value;
                _loading = false;
            }

            return percent;
        }
        catch (Exception ex) when (ex is ManagementException or InvalidOperationException)
        {
            Status = ex.Message;
            return null;
        }
    }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _brightnessTimer.Stop();
        _displayChangeTimer.Stop();
        _gate.Dispose();
    }


    private static State Read(string? saved)
    {
        if (WindowsDisplay.FindInternalPanel() is not { } panel)
            return new State(null, [], null, null, false, null);

        string factory = FactoryProfile(panel);
        BackUp(factory);

        string? current = WindowsDisplay.GetDefaultProfile(panel);
        string? problem = null;
        bool putBack = false;
        if (saved is not null && !SameFile(saved, current))
        {
            try
            {
                RestoreIfMissing(saved);
                WindowsDisplay.SetDefaultProfile(panel, saved);
                current = saved;
                putBack = true;
            }
            catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
            {
                problem = ex.Message;
            }
        }

        var options = new List<DisplayProfileOption>();
        if (IsInstalled(factory))
            options.Add(new("Pantone (factory calibration)", factory));
        if (IsInstalled(SrgbProfile))
            options.Add(new("sRGB", SrgbProfile));
        options.AddRange(WhitePoints
            .Where(kelvin => IsInstalled($"D{kelvin}.icm"))
            .Select(kelvin => new DisplayProfileOption($"{kelvin} K", $"D{kelvin}.icm")));
        if (current is not null && !options.Any(option => SameFile(option.FileName, current)))
            options.Add(new(current, current));

        return new State(panel, options, current, WindowsDisplay.ReadBrightness(panel), putBack, problem);
    }

    // The profile measured for this very panel at the factory. It cannot be downloaded again.
    private static string FactoryProfile(InternalPanel panel) => $"GGG_{panel.HardwareId}.icc";

    private static bool IsInstalled(string fileName) => File.Exists(Path.Combine(WindowsDisplay.ColorFolder, fileName));

    private static void BackUp(string fileName)
    {
        string source = Path.Combine(WindowsDisplay.ColorFolder, fileName);
        string copy = Path.Combine(BackupFolder, fileName);
        if (!File.Exists(source) || (File.Exists(copy) && new FileInfo(copy).Length == new FileInfo(source).Length))
            return;

        Directory.CreateDirectory(BackupFolder);
        File.Copy(source, copy, overwrite: true);
    }

    private static void RestoreIfMissing(string fileName)
    {
        string copy = Path.Combine(BackupFolder, fileName);
        if (!IsInstalled(fileName) && File.Exists(copy))
            WindowsDisplay.InstallProfile(copy);
    }

    private static bool SameFile(string? first, string? second) =>
        string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private async Task ApplyProfileAsync(DisplayProfileOption option)
    {
        await _gate.WaitAsync();
        try
        {
            if (_panel is not { } panel)
                return;

            await Task.Run(() => WindowsDisplay.SetDefaultProfile(panel, option.FileName));
            _settings.DisplayProfile = option.FileName;
            _settings.Save();
            Status = KeptText;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
        {
            Status = ex.Message;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task ApplyBrightnessAsync()
    {
        if (_panel is not { } panel)
            return;

        int percent = _brightness;
        try
        {
            await Task.Run(() => WindowsDisplay.SetBrightness(panel, percent));
        }
        catch (Exception ex) when (ex is ManagementException or InvalidOperationException)
        {
            Status = ex.Message;
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            _displayChangeTimer.Stop();
            _displayChangeTimer.Start();
        });

    private sealed record State(
        InternalPanel? Panel,
        IReadOnlyList<DisplayProfileOption> Profiles,
        string? Current,
        int? Brightness,
        bool PutBack,
        string? Problem);
}
