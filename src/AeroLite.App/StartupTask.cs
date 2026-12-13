using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace AeroLite.App;

/// <summary>
/// Starts AeroLite at logon through Task Scheduler, because a Run-key entry cannot start an elevated program.
/// </summary>
internal static class StartupTask
{
    public const string TrayArgument = "--tray";

    private const string TaskName = "AeroLite";

    public static bool IsEnabled() => RunSchtasks($"/query /tn \"{TaskName}\"") == 0;

    public static void Enable()
    {
        string executable = Environment.ProcessPath
            ?? throw new InvalidOperationException("The path of the running executable is unknown.");
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        string userId = identity.User?.Value
            ?? throw new InvalidOperationException("The current user has no SID.");

        // schtasks defaults would refuse to start on battery and stop the app when the charger is unplugged.
        string xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{userId}</UserId>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{userId}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>5</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{SecurityElement.Escape(executable)}</Command>
                  <Arguments>{TrayArgument}</Arguments>
                </Exec>
              </Actions>
            </Task>
            """;

        string file = Path.Combine(Path.GetTempPath(), $"aerolite-task-{Guid.NewGuid():N}.xml");
        File.WriteAllText(file, xml, Encoding.Unicode);
        try
        {
            int exitCode = RunSchtasks($"/create /tn \"{TaskName}\" /xml \"{file}\" /f");
            if (exitCode != 0)
                throw new InvalidOperationException($"Task Scheduler refused the startup task (schtasks exit code {exitCode}).");
        }
        finally
        {
            File.Delete(file);
        }
    }

    public static void Disable()
    {
        if (!IsEnabled())
            return;

        int exitCode = RunSchtasks($"/delete /tn \"{TaskName}\" /f");
        if (exitCode != 0)
            throw new InvalidOperationException($"The startup task could not be removed (schtasks exit code {exitCode}).");
    }

    private static int RunSchtasks(string arguments)
    {
        using Process process = Process.Start(new ProcessStartInfo("schtasks.exe", arguments)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
        })!;
        process.WaitForExit();
        return process.ExitCode;
    }
}
