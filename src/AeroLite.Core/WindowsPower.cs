using System.ComponentModel;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;

namespace AeroLite.Core;

public sealed record PowerPlan(Guid Id, string Name);

/// <param name="TimeRemaining">Windows' estimate while on battery; null on the charger or when unknown.</param>
public readonly record struct BatteryStatus(bool OnAcPower, int? ChargePercent, TimeSpan? TimeRemaining);

public readonly record struct BatteryCapacity(int? DesignMilliwattHours, int? FullChargeMilliwattHours)
{
    public int? HealthPercent => DesignMilliwattHours is > 0 && FullChargeMilliwattHours is > 0
        ? Math.Min(100, (int)Math.Round(100.0 * FullChargeMilliwattHours.Value / DesignMilliwattHours.Value))
        : null;
}

/// <summary>Positive while charging, negative while discharging, zero when idle.</summary>
public readonly record struct BatteryRate(int? Milliwatts);

/// <summary>
/// Battery state and power plans through documented Windows APIs. No Gigabyte firmware calls.
/// </summary>
public static class WindowsPower
{
    private const uint AccessScheme = 16;
    private const uint ErrorSuccess = 0;
    private const byte BatteryPercentUnknown = 255;
    private const uint LifeTimeUnknown = uint.MaxValue;

    public static BatteryStatus ReadBattery()
    {
        if (!GetSystemPowerStatus(out SystemPowerStatus status))
            throw new Win32Exception(Marshal.GetLastWin32Error());

        return new BatteryStatus(
            status.AcLineStatus == 1,
            status.BatteryLifePercent == BatteryPercentUnknown ? null : status.BatteryLifePercent,
            status.BatteryLifeTime == LifeTimeUnknown ? null : TimeSpan.FromSeconds(status.BatteryLifeTime));
    }

    public static BatteryCapacity ReadBatteryCapacity() => new(
        QueryBattery("BatteryStaticData", "DesignedCapacity"),
        QueryBattery("BatteryFullChargedCapacity", "FullChargedCapacity"));

    public static BatteryRate ReadBatteryRate()
    {
        int? charge = QueryBattery("BatteryStatus", "ChargeRate");
        int? discharge = QueryBattery("BatteryStatus", "DischargeRate");
        if (charge is null && discharge is null)
            return new BatteryRate(null);

        return new BatteryRate(charge is > 0 ? charge : -(discharge ?? 0));
    }

    public static IReadOnlyList<PowerPlan> ReadPlans()
    {
        var plans = new List<PowerPlan>();
        for (uint index = 0; ; index++)
        {
            uint size = 16;
            if (PowerEnumerate(0, 0, 0, AccessScheme, index, out Guid id, ref size) != ErrorSuccess)
                break;
            plans.Add(new PowerPlan(id, ReadPlanName(id)));
        }

        return plans;
    }

    public static Guid ReadActivePlan()
    {
        Check(PowerGetActiveScheme(0, out nint pointer));
        try
        {
            return Marshal.PtrToStructure<Guid>(pointer);
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }
    }

    public static void SetActivePlan(Guid id) => Check(PowerSetActiveScheme(0, in id));

    // The Windows battery WMI classes are missing or access-restricted on some systems; null means unavailable.
    private static int? QueryBattery(string className, string property)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI", $"SELECT {property} FROM {className}");
            using ManagementObjectCollection results = searcher.Get();
            foreach (ManagementBaseObject result in results)
            {
                using (result)
                    return Convert.ToInt32(result[property], CultureInfo.InvariantCulture);
            }

            return null;
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string ReadPlanName(Guid id)
    {
        uint size = 0;
        PowerReadFriendlyName(0, in id, 0, 0, null, ref size);
        if (size == 0)
            return id.ToString();

        byte[] buffer = new byte[size];
        Check(PowerReadFriendlyName(0, in id, 0, 0, buffer, ref size));
        return Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0');
    }

    private static void Check(uint result)
    {
        if (result != ErrorSuccess)
            throw new Win32Exception((int)result);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte AcLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    [DllImport("powrprof.dll")]
    private static extern uint PowerEnumerate(
        nint rootPowerKey, nint schemeGuid, nint subGroupGuid, uint accessFlags, uint index, out Guid buffer, ref uint bufferSize);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadFriendlyName(
        nint rootPowerKey, in Guid schemeGuid, nint subGroupGuid, nint powerSettingGuid, byte[]? buffer, ref uint bufferSize);

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(nint userRootPowerKey, out nint activePolicyGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveScheme(nint userRootPowerKey, in Guid schemeGuid);
}
