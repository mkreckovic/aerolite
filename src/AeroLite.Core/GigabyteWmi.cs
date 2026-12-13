using System.Diagnostics;
using System.Globalization;
using System.Management;

namespace AeroLite.Core;

public readonly record struct Reading(GigabyteGetter Getter, int Raw, int Value, TimeSpan Duration);

public readonly record struct ChargeLimit(bool Enabled, int StopPercent);

public enum FanProfile
{
    Normal,
    Quiet,
    Gaming,
}

public readonly record struct FanModeFlags(int Auto, int Step, int Fixed, int NvThermalTarget)
{
    /// <summary>Null when the flags match none of the firmware profiles AeroLite manages.</summary>
    public FanProfile? Profile => this switch
    {
        (0, 0, 0, 0) => FanProfile.Normal,
        (0, 0, 0, 1) => FanProfile.Quiet,
        (1, 0, 0, 0) => FanProfile.Gaming,
        _ => null,
    };

    /// <summary>The fixed mode Control Center uses for full fan speed (its Fn+Esc function).</summary>
    public bool IsMaxFans => this is { Auto: 0, Step: 1, Fixed: 1 };

    public static FanModeFlags For(FanProfile profile) => profile switch
    {
        FanProfile.Normal => new FanModeFlags(0, 0, 0, 0),
        FanProfile.Quiet => new FanModeFlags(0, 0, 0, 1),
        FanProfile.Gaming => new FanModeFlags(1, 0, 0, 0),
        _ => throw new ArgumentOutOfRangeException(nameof(profile), profile, null),
    };
}

public sealed class UnsupportedDeviceException(DeviceIdentity identity, string reason)
    : Exception($"{reason}: {identity.Manufacturer} {identity.Model} (SKU {identity.Sku}, BIOS {identity.BiosVersion}).");

/// <summary>A firmware setting was not written because Gigabyte Control Center is running.</summary>
public sealed class ControlCenterRunningException()
    : InvalidOperationException("Gigabyte Control Center is running. Close it before changing settings.");

/// <summary>
/// Access to the firmware's GB_WMIACPI_Get and GB_WMIACPI_Set interfaces. Requires administrator rights.
/// </summary>
public sealed class GigabyteWmi : IDisposable
{
    public const int FanPwmMax = 229;
    public const int MinChargeStop = 60;
    public const int MaxChargeStop = 100;

    private const int ChargePolicyFull = 0;
    private const int ChargePolicyCustomStop = 4;

    private readonly DeviceIdentity _identity;
    private readonly ManagementScope _scope;
    private readonly ManagementObject _getInstance;
    private readonly Lock _gate = new();
    private ManagementObject? _setInstance;

    private GigabyteWmi(DeviceIdentity identity, ManagementScope scope, ManagementObject getInstance)
    {
        _identity = identity;
        _scope = scope;
        _getInstance = getInstance;
    }

    public static GigabyteWmi Open(DeviceIdentity identity)
    {
        if (!identity.IsTargetModel)
            throw new UnsupportedDeviceException(identity, "Unsupported device");

        var scope = new ManagementScope(@"root\WMI");
        scope.Connect();

        return new GigabyteWmi(identity, scope, SingleInstance(scope, "GB_WMIACPI_Get"));
    }

    public Reading Read(GigabyteGetter getter)
    {
        string method = getter.MethodName();

        // Firmware calls must never overlap, so every caller goes through this lock.
        lock (_gate)
        {
            long started = Stopwatch.GetTimestamp();
            using ManagementBaseObject result = _getInstance.InvokeMethod(method, null, null);
            TimeSpan duration = Stopwatch.GetElapsedTime(started);

            int raw = Convert.ToInt32(result["Data"], CultureInfo.InvariantCulture);
            return new Reading(getter, raw, Decode(getter, raw), duration);
        }
    }

    public ChargeLimit ReadChargeLimit()
    {
        lock (_gate)
        {
            int policy = Read(GigabyteGetter.ChargePolicy).Value;
            int stop = Read(GigabyteGetter.ChargeStop).Value;

            return policy switch
            {
                ChargePolicyFull => new ChargeLimit(false, stop),
                ChargePolicyCustomStop => new ChargeLimit(true, stop),
                _ => throw new InvalidOperationException($"Unexpected charge policy value {policy}."),
            };
        }
    }

    /// <summary>
    /// Sets the stop percentage (60–100), or turns the limit off when <paramref name="stopPercent"/> is null.
    /// The result is read back; on any failure the previous values are written again.
    /// </summary>
    public ChargeLimit SetChargeLimit(int? stopPercent)
    {
        EnsureWritable();
        if (stopPercent is < MinChargeStop or > MaxChargeStop)
            throw new ArgumentOutOfRangeException(
                nameof(stopPercent), stopPercent, $"Charge stop must be {MinChargeStop}-{MaxChargeStop}.");

        lock (_gate)
        {
            ChargeLimit previous = ReadChargeLimit();
            ChargeLimit target = stopPercent is { } stop
                ? new ChargeLimit(true, stop)
                : new ChargeLimit(false, previous.StopPercent);

            try
            {
                WriteChargeLimit(target);
                ChargeLimit actual = ReadChargeLimit();
                if (actual != target)
                    throw new InvalidOperationException($"Readback mismatch: wrote {target}, firmware reports {actual}.");
                return actual;
            }
            catch (Exception writeError)
            {
                try
                {
                    WriteChargeLimit(previous);
                }
                catch (Exception restoreError)
                {
                    throw new AggregateException(
                        "The charge limit write failed and the previous values could not be restored.",
                        writeError,
                        restoreError);
                }

                throw;
            }
        }
    }

    /// <summary>
    /// Whether NVIDIA Dynamic Boost is on. The getter reports the opposite of what the setter was given:
    /// after writing 1 it returned 0 and the graphics card's power limit moved; after writing 0 it
    /// returned 1 and the limit stayed at 80 W (measured on the target laptop, 2026-12-13).
    /// </summary>
    public bool ReadDynamicBoost()
    {
        lock (_gate)
        {
            return Read(GigabyteGetter.DynamicBoostStatus).Value == 0;
        }
    }

    /// <summary>
    /// Turns NVIDIA Dynamic Boost on or off with the call Control Center's "AI GPU Boost" list makes.
    /// On: the graphics card's power limit moves with what the processor leaves free. Off: it stays
    /// at a fixed value. The result is read back; on a mismatch the previous state is written again.
    /// </summary>
    public bool SetDynamicBoost(bool enabled)
    {
        EnsureWritable();
        lock (_gate)
        {
            bool previous = ReadDynamicBoost();
            WriteDynamicBoost(enabled);
            bool actual = ReadDynamicBoost();
            if (actual == enabled)
                return actual;

            WriteDynamicBoost(previous);
            throw new InvalidOperationException(
                $"Readback mismatch: asked for Dynamic Boost {(enabled ? "on" : "off")}, firmware reports {(actual ? "on" : "off")}.");
        }
    }

    public FanModeFlags ReadFanModeFlags()
    {
        lock (_gate)
        {
            return new FanModeFlags(
                Read(GigabyteGetter.AutoFanStatus).Value,
                Read(GigabyteGetter.StepFanStatus).Value,
                Read(GigabyteGetter.FixedFanStatus).Value,
                Read(GigabyteGetter.NvThermalTarget).Value);
        }
    }

    /// <summary>
    /// Switches between firmware-managed fan profiles. The result is read back;
    /// on any failure the Normal profile is written.
    /// </summary>
    public FanModeFlags SetFanProfile(FanProfile profile)
    {
        EnsureWritable();
        FanModeFlags target = FanModeFlags.For(profile);

        lock (_gate)
        {
            try
            {
                WriteFanModeFlags(target);
                FanModeFlags actual = ReadFanModeFlags();
                if (actual != target)
                    throw new InvalidOperationException($"Readback mismatch: wrote {target}, firmware reports {actual}.");
                return actual;
            }
            catch (Exception writeError)
            {
                try
                {
                    WriteFanModeFlags(FanModeFlags.For(FanProfile.Normal));
                }
                catch (Exception restoreError)
                {
                    throw new AggregateException(
                        "The fan profile write failed and the Normal profile could not be restored.",
                        writeError,
                        restoreError);
                }

                throw;
            }
        }
    }

    public void Dispose()
    {
        _getInstance.Dispose();
        _setInstance?.Dispose();
    }

    private void EnsureWritable()
    {
        if (!_identity.IsVerifiedFirmware)
            throw new UnsupportedDeviceException(_identity, "Writes are not verified for this firmware");

        // Two programs writing the same firmware settings would overwrite each other.
        Process[] controlCenter = Process.GetProcessesByName("ControlCenter");
        foreach (Process process in controlCenter)
            process.Dispose();
        if (controlCenter.Length > 0)
            throw new ControlCenterRunningException();
    }

    // Fixed and Step are only ever written as 0, which keeps the firmware curve in control.
    private void WriteFanModeFlags(FanModeFlags flags)
    {
        if (flags.Fixed != 0 || flags.Step != 0)
            throw new ArgumentException("Manual fan modes are not supported.", nameof(flags));

        Write("SetFixedFanStatus", 0);
        Write("SetStepFanStatus", 0);
        Write("SetAutoFanStatus", checked((byte)flags.Auto));
        Write("SetNvThermalTarget", checked((byte)flags.NvThermalTarget));
    }

    /// <summary>
    /// Runs both fans at full speed until a profile is set again, with the calls Control Center makes
    /// for its fan hotkey. The firmware keeps its thermal protection either way; this only adds cooling.
    /// The flags are read back; on any failure the Normal profile is written.
    /// </summary>
    public FanModeFlags SetMaxFans()
    {
        EnsureWritable();
        lock (_gate)
        {
            try
            {
                Write("SetNvThermalTarget", 0);
                Write("SetAutoFanStatus", 0);
                Write("SetCurrentFanStep", 0);
                Write("SetStepFanStatus", 1);
                Write("SetFixedFanStatus", 1);
                Write("SetFixedFanSpeed", FanPwmMax);
                Write("SetGPUFanDuty", FanPwmMax);

                FanModeFlags actual = ReadFanModeFlags();
                if (!actual.IsMaxFans)
                    throw new InvalidOperationException($"Readback mismatch: asked for full fan speed, firmware reports {actual}.");
                return actual;
            }
            catch (Exception writeError)
            {
                try
                {
                    WriteFanModeFlags(FanModeFlags.For(FanProfile.Normal));
                }
                catch (Exception restoreError)
                {
                    throw new AggregateException(
                        "Full fan speed could not be set and the Normal profile could not be restored.",
                        writeError,
                        restoreError);
                }

                throw;
            }
        }
    }

    private void WriteDynamicBoost(bool enabled) => Write("SetDynamicBoostStatus", (byte)(enabled ? 1 : 0));

    private void WriteChargeLimit(ChargeLimit limit)
    {
        Write("SetChargeStop", checked((byte)limit.StopPercent));
        Write("SetChargePolicy", (byte)(limit.Enabled ? ChargePolicyCustomStop : ChargePolicyFull));
    }

    // Private on purpose: setters are reachable only through typed operations that validate their values.
    private void Write(string method, byte value)
    {
        _setInstance ??= SingleInstance(_scope, "GB_WMIACPI_Set");

        using ManagementBaseObject parameters = _setInstance.GetMethodParameters(method);
        parameters["Data"] = value;
        using ManagementBaseObject result = _setInstance.InvokeMethod(method, parameters, null);
    }

    private static ManagementObject SingleInstance(ManagementScope scope, string className)
    {
        using var wmiClass = new ManagementClass(scope, new ManagementPath(className), null);
        using ManagementObjectCollection instances = wmiClass.GetInstances();
        return instances.Cast<ManagementObject>().FirstOrDefault()
            ?? throw new InvalidOperationException($"{className} has no instance.");
    }

    private static int Decode(GigabyteGetter getter, int raw) => getter switch
    {
        // The firmware returns fan RPM with the two bytes swapped.
        GigabyteGetter.Fan1Rpm or GigabyteGetter.Fan2Rpm => ((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF),
        _ => raw,
    };
}
