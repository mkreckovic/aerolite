using System.Globalization;
using System.Windows.Input;
using System.Windows.Threading;
using AeroLite.Core;
using Microsoft.Win32;

namespace AeroLite.App;

public enum HeatLevel
{
    Normal,
    Warm,
    Hot,
}

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private const string NoValue = "–";
    private static readonly TimeSpan SensorInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ChargeStopDelay = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan ResumeSettleDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan PowerSourceSettleDelay = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ControlCenterSettleDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan TrayRefreshInterval = TimeSpan.FromSeconds(5);

    // Display thresholds only. The i7-11800H throttles at 100 °C and the RTX 3070 at 87 °C.
    private const int CpuWarm = 85;
    private const int CpuHot = 95;
    private const int GpuWarm = 78;
    private const int GpuHot = 85;

    private readonly DeviceIdentity _identity;
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly DispatcherTimer _sensorTimer;
    private readonly DispatcherTimer _chargeStopTimer;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    private GigabyteWmi? _wmi;
    private bool _sensorReadInFlight;
    private bool _loading;

    private string _cpuTemperature = NoValue;
    private string _gpuTemperature = NoValue;
    private string _fan1Rpm = NoValue;
    private string _fan2Rpm = NoValue;
    private string _batterySummary = NoValue;
    private string _batteryHealth = string.Empty;
    private FanProfile? _fanProfile;
    private bool _blockedByControlCenter;
    private bool _dynamicBoostEnabled;
    private bool _maxFans;

    // Full fan speed is kept only while the user asked for it in this session: it is not saved, and
    // after a restart or sleep the saved profile is written again.
    private bool _maxFansRequested;
    private bool _gpuAsleep;
    private HeatLevel _cpuHeat;
    private HeatLevel _gpuHeat;
    private double _hottestTemperature;
    private string _trayText = "AeroLite";
    private DateTime _lastSensorRead;
    private bool _chargeLimitEnabled;
    private int _chargeStop = GigabyteWmi.MaxChargeStop;
    private IReadOnlyList<PowerPlan> _powerPlans = [];
    private PowerPlan? _selectedPowerPlan;
    private bool _startWithWindows;
    private string? _statusMessage;
    private bool? _onAcPower;
    private int? _chargePercent;
    private int? _batteryCycles;
    private BatteryCapacity _batteryCapacity;
    private BatteryRate _batteryRate;

    public MainViewModel(DeviceIdentity identity, Action showWindow, Action exit)
    {
        _identity = identity;
        Keyboard = new KeyboardViewModel(identity, _settings);
        Display = new DisplayViewModel(_settings);
        Gigabyte = new GigabyteViewModel(_settings, component =>
        {
            if (component == GigabyteComponent.KeyboardLighting)
                _ = Keyboard.ConnectAsync();
            else if (component == GigabyteComponent.ControlCenter)
                TakeOverFromControlCenter();
        });
        ShowWindowCommand = new RelayCommand(_ => showWindow());
        ExitCommand = new RelayCommand(_ => exit());
        SetChargeStopCommand = new RelayCommand(parameter =>
        {
            if (parameter is string text && int.TryParse(text, CultureInfo.InvariantCulture, out int percent))
                ChargeStop = percent;
        });
        SetMaxFansCommand = new RelayCommand(_ => IsMaxFans = true);
        SwitchOffControlCenterCommand = new RelayCommand(_ => Gigabyte.SwitchOff(GigabyteComponent.ControlCenter));
        SetFanProfileCommand = new RelayCommand(parameter =>
        {
            if (parameter is not FanProfile profile)
                return;

            _maxFansRequested = false;
            _ = WriteAsync(wmi => wmi.SetFanProfile(profile), RememberFanProfileAndPowerPlan);
        });

        _sensorTimer = new DispatcherTimer { Interval = SensorInterval };
        _sensorTimer.Tick += async (_, _) =>
        {
            // Control Center can also be closed by hand, which raises no event here.
            ResumeAfterControlCenter();
            await RefreshSensorsAsync();
        };

        // The slider fires for every step while dragging; only the value it settles on is written.
        _chargeStopTimer = new DispatcherTimer { Interval = ChargeStopDelay };
        _chargeStopTimer.Tick += (_, _) =>
        {
            _chargeStopTimer.Stop();
            ApplyChargeLimit();
        };

        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    public ICommand ShowWindowCommand { get; }

    public ICommand ExitCommand { get; }

    /// <summary>Only an installed copy may be started at sign-in; see <see cref="AppInfo.IsInProgramFiles"/>.</summary>
    public bool CanStartWithWindows => AppInfo.IsInProgramFiles;

    public string StartWithWindowsHint =>
        CanStartWithWindows ? "Starts in the tray at sign-in" : "Available once AeroLite is installed with its setup program";

    public ICommand SetFanProfileCommand { get; }

    public ICommand SetChargeStopCommand { get; }

    public ICommand SetMaxFansCommand { get; }

    public ICommand SwitchOffControlCenterCommand { get; }

    public DisplayViewModel Display { get; }

    public FanProfile? SelectedFanProfile => _fanProfile;

    /// <summary>The hotter of CPU and GPU, marked on the fan curve chart.</summary>
    public double HottestTemperature
    {
        get => _hottestTemperature;
        private set
        {
            if (SetProperty(ref _hottestTemperature, value))
                OnPropertyChanged(nameof(FanChartSummary));
        }
    }

    public string FanChartSummary =>
        _maxFans ? "The fans ignore the curves and run at full speed"
        : FanCurve.For(_fanProfile) is { } curve && _hottestTemperature > 0
            ? $"{_hottestTemperature:0} °C now: the {curve.Name} curve gives about {curve.PercentAt(_hottestTemperature):0} % fan speed"
            : string.Empty;

    /// <summary>Both fans at full speed. Choosing a profile ends it.</summary>
    public bool IsMaxFans
    {
        get => _maxFans;
        set
        {
            if (value && !_loading && !_maxFans)
                SetMaxFans();
        }
    }

    public HeatLevel CpuHeat { get => _cpuHeat; private set => SetProperty(ref _cpuHeat, value); }

    public HeatLevel GpuHeat { get => _gpuHeat; private set => SetProperty(ref _gpuHeat, value); }

    /// <summary>Shown when the pointer rests on the tray icon.</summary>
    public string TrayText { get => _trayText; private set => SetProperty(ref _trayText, value); }

    public KeyboardViewModel Keyboard { get; }

    public GigabyteViewModel Gigabyte { get; }

    public string DeviceSummary => $"AeroLite {AppInfo.Version} · {_identity.Model} · BIOS {_identity.BiosVersion}";

    public string CpuTemperature { get => _cpuTemperature; private set => SetProperty(ref _cpuTemperature, value); }

    public string GpuTemperature { get => _gpuTemperature; private set => SetProperty(ref _gpuTemperature, value); }

    /// <summary>What stands under the temperature. A sleeping graphics card has none.</summary>
    public string GpuUnit => _gpuAsleep ? "Asleep" : "°C";

    public string Fan1Rpm { get => _fan1Rpm; private set => SetProperty(ref _fan1Rpm, value); }

    public string Fan2Rpm { get => _fan2Rpm; private set => SetProperty(ref _fan2Rpm, value); }

    public string BatterySummary { get => _batterySummary; private set => SetProperty(ref _batterySummary, value); }

    public string BatteryHealth { get => _batteryHealth; private set => SetProperty(ref _batteryHealth, value); }

    public bool IsNormal { get => _fanProfile == FanProfile.Normal; set => SelectFanProfile(FanProfile.Normal, value); }

    public bool IsQuiet { get => _fanProfile == FanProfile.Quiet; set => SelectFanProfile(FanProfile.Quiet, value); }

    public bool IsGaming { get => _fanProfile == FanProfile.Gaming; set => SelectFanProfile(FanProfile.Gaming, value); }

    /// <summary>NVIDIA Dynamic Boost: the graphics card's power limit follows what the processor leaves free.</summary>
    public bool DynamicBoostEnabled
    {
        get => _dynamicBoostEnabled;
        set
        {
            if (SetProperty(ref _dynamicBoostEnabled, value) && !_loading)
                _ = WriteAsync(wmi => wmi.SetDynamicBoost(value), RememberDynamicBoost);
        }
    }

    public bool ChargeLimitEnabled
    {
        get => _chargeLimitEnabled;
        set
        {
            if (!SetProperty(ref _chargeLimitEnabled, value))
                return;

            OnPropertyChanged(nameof(ChargeLimitSummary));
            if (!_loading)
                ApplyChargeLimit();
        }
    }

    public string ChargeLimitSummary
    {
        get
        {
            if (!_chargeLimitEnabled)
                return "No charge limit";
            if (_onAcPower is true && _chargePercent >= _chargeStop && _batteryRate.Milliwatts <= 0)
                return $"{(_chargePercent > _chargeStop ? "Above" : "At")} the {_chargeStop} % limit, not charging";

            return $"Charging stops at {_chargeStop} %";
        }
    }

    public int ChargeStop
    {
        get => _chargeStop;
        set
        {
            if (!SetProperty(ref _chargeStop, value))
                return;

            OnPropertyChanged(nameof(ChargeLimitSummary));
            if (_loading)
                return;

            _chargeStopTimer.Stop();
            _chargeStopTimer.Start();
        }
    }

    public IReadOnlyList<PowerPlan> PowerPlans { get => _powerPlans; private set => SetProperty(ref _powerPlans, value); }

    public PowerPlan? SelectedPowerPlan
    {
        get => _selectedPowerPlan;
        set
        {
            if (!SetProperty(ref _selectedPowerPlan, value) || _loading || value is null)
                return;

            Report(() => WindowsPower.SetActivePlan(value.Id));
            RefreshPowerPlans();
            RememberFanProfileAndPowerPlan();
        }
    }

    public bool RememberPerPowerSource
    {
        get => _settings.RememberPerPowerSource;
        set
        {
            if (_settings.RememberPerPowerSource == value)
                return;

            _settings.RememberPerPowerSource = value;
            OnPropertyChanged();
            Report(_settings.Save);
            RememberFanProfileAndPowerPlan();
        }
    }

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set
        {
            if (!SetProperty(ref _startWithWindows, value) || _loading)
                return;

            Report(value ? StartupTask.Enable : StartupTask.Disable);
            RefreshStartWithWindows();
        }
    }

    public string? StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (SetProperty(ref _statusMessage, value))
                OnPropertyChanged(nameof(IsStatusOpen));
        }
    }

    public string StatusTitle => _blockedByControlCenter ? "Control Center is running" : "Attention";

    public bool IsBlockedByControlCenter => _blockedByControlCenter;

    public string FanProfileHint => _maxFans ? "Max: both fans at full speed until you choose a profile" : _fanProfile switch
    {
        FanProfile.Quiet => "Quiet: fans stay slow, up to about 41 % at 75 °C",
        FanProfile.Normal => "Normal: up to about 56 % at 88 °C",
        FanProfile.Gaming => "Gaming: fans speed up sooner, up to about 85 % at 89 °C",
        _ => "Firmware-managed cooling curves",
    };

    public bool IsStatusOpen
    {
        get => _statusMessage is not null;
        set
        {
            if (!value)
                SetStatus(null);
        }
    }

    public async Task InitializeAsync()
    {
        RefreshBattery();
        RefreshPowerPlans();
        RefreshStartWithWindows();
        Gigabyte.Start();
        _ = Keyboard.ConnectAsync();
        _ = Display.RefreshAsync();
        _batteryCapacity = await Task.Run(WindowsPower.ReadBatteryCapacity);

        try
        {
            _wmi = await Task.Run(() => GigabyteWmi.Open(_identity));
        }
        catch (Exception ex)
        {
            SetStatus($"The firmware interface is not available: {ex.Message}");
            return;
        }

        await ReconcileAsync(TimeSpan.Zero);
        await RefreshSensorsAsync();
    }

    /// <summary>Sensors are polled only while the window is visible.</summary>
    public void SetWindowVisible(bool visible)
    {
        if (!visible)
        {
            _sensorTimer.Stop();
            return;
        }

        _sensorTimer.Start();
        ResumeAfterControlCenter();
        RefreshBattery();
        RefreshPowerPlans();
        Gigabyte.RefreshStatus();
        _ = RefreshSensorsAsync();
        _ = ReconcileAsync(TimeSpan.Zero);
        _ = Keyboard.ConnectAsync();
        _ = Display.RefreshAsync();
    }

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _sensorTimer.Stop();
        _chargeStopTimer.Stop();
        Keyboard.Dispose();
        Display.Dispose();
        Gigabyte.Dispose();
        _wmi?.Dispose();
        _writeGate.Dispose();
    }

    /// <summary>
    /// Switches full fan speed on, or back to the saved profile. Returns a short description of the
    /// new state, or null when the firmware is not available.
    /// </summary>
    public string? ToggleMaxFans()
    {
        if (_wmi is null)
            return null;

        if (!_maxFans)
        {
            SetMaxFans();
            return "Fans: maximum";
        }

        FanProfile profile = _settings.FanProfile ?? FanProfile.Normal;
        _maxFansRequested = false;
        _ = WriteAsync(wmi => wmi.SetFanProfile(profile), onSuccess: null);
        return $"Fan profile: {profile}";
    }

    private void SetMaxFans() => _ = WriteAsync(wmi => wmi.SetMaxFans(), () => _maxFansRequested = true);

    private void SelectFanProfile(FanProfile profile, bool selected)
    {
        if (!selected || _loading || _fanProfile == profile)
            return;

        _maxFansRequested = false;
        _ = WriteAsync(wmi => wmi.SetFanProfile(profile), RememberFanProfileAndPowerPlan);
    }

    private void ApplyChargeLimit()
    {
        int? stop = _chargeLimitEnabled ? _chargeStop : null;
        _ = WriteAsync(wmi => wmi.SetChargeLimit(stop), RememberChargeLimit);
    }

    /// <summary>
    /// Runs one firmware write, then reloads every setting so the UI always shows what the firmware reports.
    /// <paramref name="onSuccess"/> runs after the reload, for saving a choice the user made.
    /// </summary>
    private async Task WriteAsync(Action<GigabyteWmi> write, Action? onSuccess)
    {
        if (_wmi is not { } wmi)
            return;

        await _writeGate.WaitAsync();
        try
        {
            bool succeeded = false;
            try
            {
                await Task.Run(() => write(wmi));
                SetStatus(null);
                succeeded = true;
            }
            catch (ControlCenterRunningException)
            {
                SetStatus(
                    "AeroLite does not change the charge limit or the fan profile while it runs.",
                    controlCenter: true);
            }
            catch (Exception ex)
            {
                SetStatus(ex.Message);
            }

            await RefreshSettingsAsync();
            if (succeeded)
                onSuccess?.Invoke();
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task RefreshSettingsAsync()
    {
        if (_wmi is not { } wmi)
            return;

        try
        {
            (ChargeLimit limit, FanModeFlags flags, int cycles, bool dynamicBoost) = await Task.Run(() => (
                wmi.ReadChargeLimit(),
                wmi.ReadFanModeFlags(),
                wmi.Read(GigabyteGetter.BatteryCycles).Value,
                wmi.ReadDynamicBoost()));

            _loading = true;
            try
            {
                DynamicBoostEnabled = dynamicBoost;
                ChargeLimitEnabled = limit.Enabled;
                ChargeStop = Math.Clamp(limit.StopPercent, GigabyteWmi.MinChargeStop, GigabyteWmi.MaxChargeStop);
                _fanProfile = flags.Profile;
                _maxFans = flags.IsMaxFans;
                OnPropertyChanged(nameof(IsMaxFans));
                OnPropertyChanged(nameof(IsNormal));
                OnPropertyChanged(nameof(IsQuiet));
                OnPropertyChanged(nameof(IsGaming));
                OnPropertyChanged(nameof(FanProfileHint));
                OnPropertyChanged(nameof(SelectedFanProfile));
                OnPropertyChanged(nameof(FanChartSummary));
                _batteryCycles = cycles;
            }
            finally
            {
                _loading = false;
            }

            // Whether the firmware keeps this across a restart is not known, so the state found the
            // first time becomes the saved one and is written again whenever it is found changed.
            if (_settings.DynamicBoost is null)
                RememberDynamicBoost();

            RefreshBattery();
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message);
        }
    }

    private async Task RefreshSensorsAsync()
    {
        if (_wmi is not { } wmi || _sensorReadInFlight)
            return;

        _sensorReadInFlight = true;
        try
        {
            (int cpu, int gpu, int fan1, int fan2, BatteryRate rate) = await Task.Run(() => (
                wmi.Read(GigabyteGetter.CpuTemperature).Value,
                wmi.Read(GigabyteGetter.GpuTemperature).Value,
                wmi.Read(GigabyteGetter.Fan1Rpm).Value,
                wmi.Read(GigabyteGetter.Fan2Rpm).Value,
                WindowsPower.ReadBatteryRate()));

            CpuTemperature = cpu.ToString(CultureInfo.InvariantCulture);
            // The firmware reports 0 while the graphics card is powered down.
            _gpuAsleep = gpu == 0;
            GpuTemperature = _gpuAsleep ? NoValue : gpu.ToString(CultureInfo.InvariantCulture);
            OnPropertyChanged(nameof(GpuUnit));
            Fan1Rpm = fan1.ToString(CultureInfo.InvariantCulture);
            Fan2Rpm = fan2.ToString(CultureInfo.InvariantCulture);
            CpuHeat = HeatOf(cpu, CpuWarm, CpuHot);
            GpuHeat = HeatOf(gpu, GpuWarm, GpuHot);
            HottestTemperature = Math.Max(cpu, gpu);
            _lastSensorRead = DateTime.UtcNow;
            _batteryRate = rate;
            RefreshBattery();
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message);
        }
        finally
        {
            _sensorReadInFlight = false;
        }
    }

    private void RefreshBattery()
    {
        BatteryStatus battery = WindowsPower.ReadBattery();
        bool powerSourceChanged = _onAcPower is { } previous && previous != battery.OnAcPower;
        _onAcPower = battery.OnAcPower;
        _chargePercent = battery.ChargePercent;
        OnPropertyChanged(nameof(ChargeLimitSummary));

        string charge = battery.ChargePercent is { } percent ? $"{percent} %" : NoValue;
        string source = battery.OnAcPower ? "Plugged in" : "On battery";
        string rate = _batteryRate.Milliwatts is { } milliwatts && milliwatts != 0
            ? string.Create(CultureInfo.InvariantCulture, $" · {milliwatts / 1000.0:+0.0;−0.0} W")
            : string.Empty;
        string remaining = battery.TimeRemaining is { } left
            ? $" · about {(int)left.TotalHours} h {left.Minutes:00} min left"
            : string.Empty;
        BatterySummary = $"{charge} · {source}{rate}{remaining}";

        string[] details =
        [
            _batteryCapacity.HealthPercent is { } health ? $"Health {health} %" : string.Empty,
            _batteryCycles is { } cycles ? $"{cycles} cycles" : string.Empty,
        ];
        BatteryHealth = string.Join(" · ", details.Where(detail => detail.Length > 0));
        TrayText =
            $"AeroLite\nCPU {CpuTemperature} °C · GPU {(_gpuAsleep ? "asleep" : $"{GpuTemperature} °C")}\n" +
            $"Fans {Fan1Rpm} / {Fan2Rpm} RPM\nBattery {BatterySummary}";

        if (powerSourceChanged)
            _ = ReconcileAsync(PowerSourceSettleDelay);
    }

    private PowerSourceSettings? CurrentPowerSourceSettings() => _onAcPower switch
    {
        true => _settings.PluggedIn,
        false => _settings.OnBattery,
        null => null,
    };

    private void RememberFanProfileAndPowerPlan()
    {
        _settings.FanProfile = _fanProfile ?? _settings.FanProfile;
        if (_settings.RememberPerPowerSource && CurrentPowerSourceSettings() is { } remembered)
        {
            remembered.FanProfile = _fanProfile ?? remembered.FanProfile;
            remembered.PowerPlan = _selectedPowerPlan?.Id ?? remembered.PowerPlan;
        }

        Report(_settings.Save);
    }

    private void RememberDynamicBoost()
    {
        _settings.DynamicBoost = _dynamicBoostEnabled;
        Report(_settings.Save);
    }

    private void RememberChargeLimit()
    {
        _settings.ChargeLimit = new ChargeLimitSetting(_chargeLimitEnabled, _chargeStop);
        Report(_settings.Save);
    }

    /// <summary>
    /// Reads the firmware settings again after <paramref name="delay"/> and writes back any saved setting
    /// the firmware no longer has. The firmware was observed to drop the charge limit during sleep, and
    /// to return zeros when read immediately after waking.
    /// </summary>
    private async Task ReconcileAsync(TimeSpan delay)
    {
        await Task.Delay(delay);

        await _writeGate.WaitAsync();
        try
        {
            await RefreshSettingsAsync();
        }
        finally
        {
            _writeGate.Release();
        }

        PowerSourceSettings? perSource = _settings.RememberPerPowerSource ? CurrentPowerSourceSettings() : null;

        if (perSource?.PowerPlan is { } planId
            && _selectedPowerPlan?.Id != planId
            && PowerPlans.Any(plan => plan.Id == planId))
        {
            Report(() => WindowsPower.SetActivePlan(planId));
            RefreshPowerPlans();
        }

        FanProfile? wanted = perSource?.FanProfile ?? _settings.FanProfile ?? (_maxFans ? FanProfile.Normal : null);
        if (!_maxFansRequested && wanted is { } profile && profile != _fanProfile)
            _ = WriteAsync(wmi => wmi.SetFanProfile(profile), onSuccess: null);

        if (_settings.ChargeLimit is { } limit
            && (limit.Enabled != _chargeLimitEnabled || (limit.Enabled && limit.StopPercent != _chargeStop)))
        {
            _ = WriteAsync(wmi => wmi.SetChargeLimit(limit.Enabled ? limit.StopPercent : null), onSuccess: null);
        }

        if (_settings.DynamicBoost is { } dynamicBoost && dynamicBoost != _dynamicBoostEnabled)
            _ = WriteAsync(wmi => wmi.SetDynamicBoost(dynamicBoost), onSuccess: null);
    }

    private void RefreshPowerPlans()
    {
        Report(() =>
        {
            IReadOnlyList<PowerPlan> plans = WindowsPower.ReadPlans();
            Guid active = WindowsPower.ReadActivePlan();

            _loading = true;
            try
            {
                if (!plans.SequenceEqual(PowerPlans))
                    PowerPlans = plans;
                SelectedPowerPlan = PowerPlans.FirstOrDefault(plan => plan.Id == active);
            }
            finally
            {
                _loading = false;
            }
        });
    }

    private void RefreshStartWithWindows()
    {
        _loading = true;
        try
        {
            StartWithWindows = StartupTask.IsEnabled();
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>
    /// Reads the sensors once for the tray tooltip. Nothing is read in the background while the
    /// window is hidden, so the values would otherwise be those from when it was last open.
    /// </summary>
    public async Task RefreshTrayAsync()
    {
        if (DateTime.UtcNow - _lastSensorRead < TrayRefreshInterval)
            return;

        _lastSensorRead = DateTime.UtcNow;
        await RefreshSensorsAsync();
    }

    private static HeatLevel HeatOf(int temperature, int warm, int hot) =>
        temperature >= hot ? HeatLevel.Hot : temperature >= warm ? HeatLevel.Warm : HeatLevel.Normal;

    private void SetStatus(string? message, bool controlCenter = false)
    {
        _blockedByControlCenter = controlCenter && message is not null;
        StatusMessage = message;
        OnPropertyChanged(nameof(StatusTitle));
        OnPropertyChanged(nameof(IsBlockedByControlCenter));
    }

    /// <summary>
    /// Clears the Control Center warning once Control Center is gone, and writes the saved settings
    /// that were refused while it ran.
    /// </summary>
    private void ResumeAfterControlCenter()
    {
        if (!_blockedByControlCenter || GigabyteSoftware.IsProgramRunning(GigabyteComponent.ControlCenter))
            return;

        SetStatus(null);
        _ = ReconcileAsync(ControlCenterSettleDelay);
    }

    // Control Center writes its own charge limit and fan mode while it runs, so the saved ones are
    // written again as soon as AeroLite has stopped it.
    private void TakeOverFromControlCenter()
    {
        if (_blockedByControlCenter)
            SetStatus(null);

        _ = ReconcileAsync(ControlCenterSettleDelay);
    }

    private void Report(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message);
        }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        // Raised on a system thread.
        System.Windows.Application.Current.Dispatcher.InvokeAsync(async () =>
        {
            RefreshBattery();
            if (e.Mode != PowerModes.Resume)
                return;

            _maxFansRequested = false;
            _ = Keyboard.ReconnectAfterResumeAsync();
            _batteryCapacity = await Task.Run(WindowsPower.ReadBatteryCapacity);
            await ReconcileAsync(ResumeSettleDelay);
        });
    }
}
