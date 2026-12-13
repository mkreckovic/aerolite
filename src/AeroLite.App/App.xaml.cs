using System.Diagnostics;
using System.IO;
using System.Windows;
using AeroLite.Core;
using H.NotifyIcon;
using Microsoft.Win32;
using Wpf.Ui.Appearance;

namespace AeroLite.App;

public partial class App : Application
{
    private const string InstanceMutexName = "AeroLite.SingleInstance";
    private const string ShowWindowEventName = "AeroLite.ShowWindow";
    private const string ExitEventName = "AeroLite.Exit";

    // Used by the setup program: one closes the running copy, the other creates the startup task.
    private const string ExitArgument = "--exit";
    private const string EnableStartupArgument = "--enable-startup";

    private static readonly TimeSpan ExitWait = TimeSpan.FromSeconds(10);

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showWindowEvent;
    private EventWaitHandle? _exitEvent;
    private MainViewModel? _viewModel;
    private MainWindow? _window;
    private TaskbarIcon? _trayIcon;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            string logFile = WriteCrashLog(args.Exception);
            MessageBox.Show(
                $"AeroLite hit an unexpected error and will close.\n\n{args.Exception.Message}\n\nDetails: {logFile}",
                "AeroLite",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            ExitNow();
        };

        if (e.Args.Contains(ExitArgument))
        {
            StopRunningCopy();
            Shutdown();
            return;
        }

        if (e.Args.Contains(EnableStartupArgument))
        {
            Shutdown(EnableStartupTask() ? 0 : 1);
            return;
        }

        _instanceMutex = new Mutex(initiallyOwned: true, InstanceMutexName, out bool isFirstInstance);
        if (!isFirstInstance)
        {
            if (EventWaitHandle.TryOpenExisting(ShowWindowEventName, out EventWaitHandle? running))
            {
                running.Set();
                running.Dispose();
            }

            Shutdown();
            return;
        }

        DeviceIdentity identity = DeviceIdentity.Read();
        if (!identity.IsTargetModel)
        {
            MessageBox.Show(
                $"AeroLite only supports the GIGABYTE {DeviceIdentity.TargetModel} ({DeviceIdentity.TargetSku}).\n\n" +
                $"This device is {identity.Manufacturer} {identity.Model} ({identity.Sku}).",
                "AeroLite",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            Shutdown();
            return;
        }

        ApplicationThemeManager.ApplySystemTheme();
        DropDownShadowFix.Register();

        _viewModel = new MainViewModel(identity, ShowWindow, ExitApplication);
        _window = new MainWindow { DataContext = _viewModel };

        var hotkeys = new KeyboardHotkeyListener();
        hotkeys.BacklightChanged += () => _ = _viewModel.Keyboard.ConnectAsync();

        hotkeys.ReportReceived += new FnKeyHandler(_viewModel, new OsdWindow()).OnReport;
        hotkeys.Attach(_window);

        _trayIcon = (TaskbarIcon)FindResource("TrayIcon");
        _trayIcon.Icon = TrayIconImage.Load();
        SystemEvents.DisplaySettingsChanged += (_, _) =>
            Dispatcher.BeginInvoke(() => _trayIcon.Icon = TrayIconImage.Load());
        _trayIcon.DataContext = _viewModel;
        _trayIcon.ForceCreate();
        _trayIcon.TrayMouseMove += (_, _) => _ = _viewModel.RefreshTrayAsync();

        _showWindowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);
        ThreadPool.RegisterWaitForSingleObject(
            _showWindowEvent,
            (_, _) => Dispatcher.BeginInvoke(ShowWindow),
            state: null,
            Timeout.Infinite,
            executeOnlyOnce: false);

        _exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
        ThreadPool.RegisterWaitForSingleObject(
            _exitEvent,
            (_, _) => Dispatcher.BeginInvoke(ExitNow),
            state: null,
            Timeout.Infinite,
            executeOnlyOnce: true);

        _ = _viewModel.InitializeAsync();

        if (!e.Args.Contains(StartupTask.TrayArgument))
            ShowWindow();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _trayIcon?.Dispose();
        _viewModel?.Dispose();
        _showWindowEvent?.Dispose();
        _exitEvent?.Dispose();
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }

    private static string WriteCrashLog(Exception exception)
    {
        string folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AeroLite");
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "crash.log");
        File.WriteAllText(file, $"{DateTime.Now:O}\n{exception}\n");
        return file;
    }

    /// <summary>Asks the running copy to exit and waits until it has, so its files can be replaced.</summary>
    private static void StopRunningCopy()
    {
        if (!EventWaitHandle.TryOpenExisting(ExitEventName, out EventWaitHandle? running))
            return;

        using (running)
            running.Set();

        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < ExitWait && Mutex.TryOpenExisting(InstanceMutexName, out Mutex? mutex))
        {
            mutex.Dispose();
            Thread.Sleep(100);
        }
    }

    private static bool EnableStartupTask()
    {
        if (!AppInfo.IsInProgramFiles)
            return false;

        try
        {
            StartupTask.Enable();
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private async void ExitApplication()
    {
        if (_window is null || await _window.CloseEditorAsync())
            ExitNow();
    }

    private void ExitNow()
    {
        _window?.ExitRequested = true;
        Shutdown();
    }

    private void ShowWindow()
    {
        if (_window is null)
            return;

        _window.Show();
        if (_window.WindowState == WindowState.Minimized)
            _window.WindowState = WindowState.Normal;
        _window.Activate();
    }
}
