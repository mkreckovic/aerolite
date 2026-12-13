using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;

namespace AeroLite.App;

/// <summary>
/// Gives memory back to Windows when the window goes to the tray, where the app spends most of its time.
/// </summary>
internal static partial class MemoryTrim
{
    public static void Run()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();

        // Pages that are still needed come back from the standby list the next time they are touched.
        using Process process = Process.GetCurrentProcess();
        EmptyWorkingSet(process.Handle);
    }

    [LibraryImport("psapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EmptyWorkingSet(IntPtr process);
}
