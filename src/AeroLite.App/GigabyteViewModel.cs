using System.ComponentModel;
using System.IO;
using System.Management;
using System.Windows;

namespace AeroLite.App;

public sealed class GigabyteComponentViewModel : ObservableObject
{
    private readonly Action<GigabyteComponentViewModel> _allowedChanged;
    private bool _isAllowed;
    private string _status = string.Empty;
    private bool _isRunning;

    internal GigabyteComponentViewModel(
        GigabyteComponent component,
        string title,
        string description,
        bool isAllowed,
        Action<GigabyteComponentViewModel> allowedChanged)
    {
        Component = component;
        Title = title;
        Description = description;
        _isAllowed = isAllowed;
        _allowedChanged = allowedChanged;
    }

    public GigabyteComponent Component { get; }

    public string Title { get; }

    public string Description { get; }

    /// <summary>Off means AeroLite stops this component whenever it finds it running.</summary>
    public bool IsAllowed
    {
        get => _isAllowed;
        set
        {
            if (SetProperty(ref _isAllowed, value))
                _allowedChanged(this);
        }
    }

    public string Status { get => _status; internal set => SetProperty(ref _status, value); }

    public bool IsRunning { get => _isRunning; internal set => SetProperty(ref _isRunning, value); }

    internal Queue<DateTime> RecentStops { get; } = new();

    internal void RevertToAllowed()
    {
        _isAllowed = true;
        OnPropertyChanged(nameof(IsAllowed));
    }
}

public sealed class GigabyteViewModel : ObservableObject, IDisposable
{
    private const int MaxStopsPerMinute = 3;
    private static readonly TimeSpan StartSettleDelay = TimeSpan.FromSeconds(4);
    private static readonly string[] WatchedNamePrefixes = ["ControlCen", "FusionSta", "FusionSho", "OSDwindow"];

    private readonly AppSettings _settings;
    private readonly Action<GigabyteComponent> _stopped;
    private ManagementEventWatcher? _watcher;
    private string? _problem;

    internal GigabyteViewModel(AppSettings settings, Action<GigabyteComponent> stopped)
    {
        _settings = settings;
        _stopped = stopped;
        Components =
        [
            Create(GigabyteComponent.ControlCenter, "Control Center",
                "Off: AeroLite owns the charge limit and fan profile"),
            Create(GigabyteComponent.KeyboardLighting, "Fusion keyboard lighting",
                "Off: AeroLite owns the keyboard lighting"),
            Create(GigabyteComponent.Hotkeys, "Fusion hotkeys and on-screen display",
                "Keep on until the Fn keys are known to work without it"),
        ];
    }

    public IReadOnlyList<GigabyteComponentViewModel> Components { get; }

    public string? Problem { get => _problem; private set => SetProperty(ref _problem, value); }

    /// <summary>Stops the components that are switched off and watches for them starting again.</summary>
    public void Start()
    {
        foreach (GigabyteComponentViewModel row in Components)
            _ = EnforceAsync(row);

        try
        {
            _watcher = new ManagementEventWatcher(@"root\CIMV2", "SELECT ProcessName FROM Win32_ProcessStartTrace");
            _watcher.EventArrived += OnProcessStarted;
            _watcher.Start();
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException)
        {
            Problem = $"Cannot watch for Gigabyte programs starting: {ex.Message}";
        }
    }

    public void SwitchOff(GigabyteComponent component) =>
        Components.First(row => row.Component == component).IsAllowed = false;

    public void RefreshStatus()
    {
        foreach (GigabyteComponentViewModel row in Components)
        {
            bool programRunning = GigabyteSoftware.IsProgramRunning(row.Component);
            bool running = GigabyteSoftware.IsRunning(row.Component);
            row.IsRunning = running;
            row.Status = (programRunning, running, row.IsAllowed) switch
            {
                (true, _, _) => "Running",
                (false, true, _) => "Its service is running, the program itself is not",
                (false, false, true) => "Not running",
                (false, false, false) => "Stopped by AeroLite",
            };
        }
    }

    public void Dispose()
    {
        _watcher?.Stop();
        _watcher?.Dispose();
    }

    private GigabyteComponentViewModel Create(GigabyteComponent component, string title, string description) =>
        new(component, title, description, !_settings.StoppedGigabyteComponents.Contains(component), OnAllowedChanged);

    private void OnAllowedChanged(GigabyteComponentViewModel row)
    {
        _settings.StoppedGigabyteComponents.Remove(row.Component);
        if (!row.IsAllowed)
            _settings.StoppedGigabyteComponents.Add(row.Component);

        try
        {
            _settings.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Problem = ex.Message;
        }

        row.RecentStops.Clear();
        if (row.IsAllowed && row.Component == GigabyteComponent.ControlCenter && !GigabyteSoftware.IsRunning(row.Component))
            _ = StartControlCenterAsync();
        else
            _ = EnforceAsync(row);
    }

    private async Task StartControlCenterAsync()
    {
        try
        {
            await Task.Run(GigabyteSoftware.StartControlCenter);
            await Task.Delay(StartSettleDelay);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Problem = $"Control Center could not be started: {ex.Message}";
        }

        RefreshStatus();
    }

    private async Task EnforceAsync(GigabyteComponentViewModel row)
    {
        if (!row.IsAllowed && GigabyteSoftware.IsRunning(row.Component))
        {
            // A Gigabyte watchdog that keeps restarting the component would otherwise turn this into a fight.
            DateTime now = DateTime.UtcNow;
            while (row.RecentStops.Count > 0 && now - row.RecentStops.Peek() > TimeSpan.FromMinutes(1))
                row.RecentStops.Dequeue();
            if (row.RecentStops.Count >= MaxStopsPerMinute)
            {
                row.RevertToAllowed();
                OnAllowedChanged(row);
                Problem = $"{row.Title} keeps restarting, so AeroLite has stopped trying to close it.";
                return;
            }

            row.RecentStops.Enqueue(now);
            try
            {
                await Task.Run(() => GigabyteSoftware.Stop(row.Component));
                _stopped(row.Component);
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                Problem = $"{row.Title} could not be stopped: {ex.Message}";
            }
        }

        RefreshStatus();
    }

    private void OnProcessStarted(object sender, EventArrivedEventArgs e)
    {
        // Raised on a WMI thread. The name can be cut to 15 characters, so only a prefix is compared.
        string name = e.NewEvent["ProcessName"] as string ?? string.Empty;
        if (!WatchedNamePrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            return;

        Application.Current.Dispatcher.InvokeAsync(() =>
        {
            foreach (GigabyteComponentViewModel row in Components)
                _ = EnforceAsync(row);
        });
    }
}
