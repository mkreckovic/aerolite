using System.Diagnostics;
using System.Management;

namespace AeroLite.App;

public enum GigabyteComponent
{
    ControlCenter,
    KeyboardLighting,
    Hotkeys,
}

/// <summary>
/// The Gigabyte programs that compete with AeroLite for the same hardware. Nothing is uninstalled and no
/// autostart entry is changed: a component is only stopped, and it starts again at the next sign-in.
/// </summary>
internal static class GigabyteSoftware
{
    private const string LauncherService = "SMV4_Service";

    // The service's own control code for "run Control Center", as sent by Gigabyte's ShowAP.exe.
    private const int RunControlCenterCommand = 225;

    public static string[] ProcessNames(GigabyteComponent component) => component switch
    {
        GigabyteComponent.ControlCenter => ["ControlCenter"],
        GigabyteComponent.KeyboardLighting => ["FusionStation"],
        GigabyteComponent.Hotkeys => ["FusionShortcut", "OSDwindow"],
        _ => throw new ArgumentOutOfRangeException(nameof(component), component, null),
    };

    /// <summary>Control Center also counts as running while only its launcher service is.</summary>
    public static bool IsRunning(GigabyteComponent component) =>
        IsProgramRunning(component)
        || (component == GigabyteComponent.ControlCenter && IsLauncherServiceRunning());

    public static bool IsProgramRunning(GigabyteComponent component) =>
        ProcessNames(component).Any(name =>
        {
            Process[] processes = Process.GetProcessesByName(name);
            foreach (Process process in processes)
                process.Dispose();
            return processes.Length > 0;
        });

    public static bool IsLauncherServiceRunning()
    {
        try
        {
            using var service = new ManagementObject($"Win32_Service.Name='{LauncherService}'");
            return (string)service["State"] == "Running";
        }
        catch (ManagementException)
        {
            return false;
        }
    }

    public static void Stop(GigabyteComponent component)
    {
        // The service starts Control Center, so it is stopped first.
        if (component == GigabyteComponent.ControlCenter)
            StopLauncherService();

        foreach (string name in ProcessNames(component))
        {
            foreach (Process process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    process.Kill();
                    process.WaitForExit(TimeSpan.FromSeconds(5));
                }
            }
        }
    }

    /// <summary>
    /// Starts Control Center the way its own shortcut does: the launcher service is started and told to
    /// run it. The shortcut cannot start the service without administrator rights, which is why it does
    /// nothing while the service is stopped.
    /// </summary>
    public static void StartControlCenter()
    {
        RunServiceControl($"start {LauncherService}");
        for (int attempt = 0; attempt < 25 && !IsLauncherServiceRunning(); attempt++)
            Thread.Sleep(200);

        RunServiceControl($"control {LauncherService} {RunControlCenterCommand}");
    }

    private static void StopLauncherService() => RunServiceControl($"stop {LauncherService}");

    private static void RunServiceControl(string arguments)
    {
        using Process process = Process.Start(new ProcessStartInfo("sc.exe", arguments)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
        })!;
        process.WaitForExit();
    }
}
