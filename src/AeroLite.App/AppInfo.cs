using System.IO;
using System.Reflection;

namespace AeroLite.App;

internal static class AppInfo
{
    public static string Version => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? string.Empty;

    /// <summary>
    /// Whether this copy runs from Program Files, where only administrators can change its files. The startup
    /// task runs the app elevated at sign-in, so it must not point at a folder any program can write to.
    /// </summary>
    public static bool IsInProgramFiles { get; } = FindIsInProgramFiles();

    private static bool FindIsInProgramFiles()
    {
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return Path.IsPathFullyQualified(programFiles)
            && Path.GetFullPath(AppContext.BaseDirectory).StartsWith(
                Path.TrimEndingDirectorySeparator(programFiles) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase);
    }
}
