using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Security.Principal;
using System.Text.Json;
using AeroLite.Core;

namespace AeroLite.Cli;

internal static class Program
{
    private const double MinIntervalSeconds = 0.5;
    private const double MaxIntervalSeconds = 60;
    private const int MinDurationSeconds = 5;
    private const int MaxDurationSeconds = 600;
    private static readonly TimeSpan SlowTickLimit = TimeSpan.FromMilliseconds(500);

    private static readonly GigabyteGetter[] MonitorSensors =
    [
        GigabyteGetter.CpuTemperature,
        GigabyteGetter.GpuTemperature,
        GigabyteGetter.Fan1Rpm,
        GigabyteGetter.Fan2Rpm,
    ];

    private static readonly string[] OemProcessNames =
    [
        "ControlCenter", "GCC", "FusionStation", "FusionShortcut", "GMSG", "OSDwindow", "SMV4_Service", "XtuService",
    ];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static int Main(string[] args)
    {
        string command = args.Length > 0 ? args[0] : "help";
        try
        {
            return command switch
            {
                "info" => Info(args),
                "read" => Read(args),
                "monitor" => Monitor(args),
                "charge-limit" => ChargeLimitCommand(args),
                "fan-profile" => FanProfileCommand(args),
                "dynamic-boost" => DynamicBoostCommand(args),
                "keyboard" => KeyboardCommand(args),
                "color" => ColorCommand(args),
                _ => Help(),
            };
        }
        catch (Exception ex) when (ex is UnsupportedDeviceException or ArgumentException)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or IOException or OperationCanceledException)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
        catch (AggregateException ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static int Help()
    {
        Console.WriteLine(
            """
            AeroLite diagnostic CLI. Only charge-limit, fan-profile, dynamic-boost and keyboard with an argument write
            to the hardware. All refuse to write while ControlCenter.exe is running.

              aerolite charge-limit [off | <60-100>]
                  Without an argument, show the current charge limit. With one, set it and
                  read it back. Requires administrator.

              aerolite fan-profile [normal | quiet | gaming | max]
                  Without an argument, show the current fan mode flags. With one, switch to
                  that firmware profile and read it back; max runs both fans at full speed
                  until a profile is set again. Requires administrator.

              aerolite dynamic-boost [on | off]
                  Without an argument, show whether NVIDIA Dynamic Boost is on. With one, switch it and
                  read it back. Requires administrator.

              aerolite keyboard [--backup <folder>] [--read-slot <0-4>] [--write-slot <0-4> --from <file>]
                               [--effect <name>] [--brightness <0-50>] [--color <0-8>] [--speed <1-10>]
                  Read the keyboard lighting firmware version and current effect. With --backup,
                  also read the five custom colour images and save them. With --effect or
                  --brightness, write that effect and read it back; values left out keep their
                  current setting. Effect names: Static, Breathing, Custom0 ... Custom4 and others.
                  FusionStation.exe and ControlCenter.exe must be closed.

              aerolite color <RRGGBB>...
                  Show how a colour converts between what is picked and what the keyboard is sent.

              aerolite info [--json <file>]
                  Model, firmware, elevation and running OEM processes. No firmware calls.

              aerolite read [--json <file>]
                  Read every allowlisted value once and time each call. Requires administrator.

              aerolite monitor [--interval <seconds>] [--duration <seconds>] [--json <file>]
                  Read CPU/GPU temperature and fan RPM repeatedly while you type, to check
                  whether polling causes input stalls. Defaults: interval 2, duration 60.
                  Ctrl+C stops the test. Requires administrator.
            """);
        return 0;
    }

    private static int Info(string[] args)
    {
        DeviceIdentity identity = DeviceIdentity.Read();
        bool elevated = IsElevated();
        string[] oem = RunningOemProcesses();

        Console.WriteLine($"Model:              {identity.Manufacturer} {identity.Model} (SKU {identity.Sku})");
        Console.WriteLine($"BIOS / EC:          {identity.BiosVersion} / {identity.EcVersion}");
        Console.WriteLine($"Target model:       {YesNo(identity.IsTargetModel)}");
        Console.WriteLine($"Firmware verified:  {YesNo(identity.IsVerifiedFirmware)}");
        Console.WriteLine($"Elevated:           {YesNo(elevated)}");
        Console.WriteLine($"OEM processes:      {(oem.Length == 0 ? "none" : string.Join(", ", oem))}");

        WriteReport(args, "info", identity, elevated, oem, null);
        return 0;
    }

    private static int Read(string[] args)
    {
        DeviceIdentity identity = DeviceIdentity.Read();
        if (!RequireElevation())
            return 3;

        using GigabyteWmi wmi = GigabyteWmi.Open(identity);
        var readings = new List<Reading>();
        foreach (GigabyteGetter getter in Enum.GetValues<GigabyteGetter>())
        {
            try
            {
                Reading reading = wmi.Read(getter);
                readings.Add(reading);
                Console.WriteLine(
                    $"{reading.Getter,-18} {Format(reading),-12} raw {reading.Raw,-6} {reading.Duration.TotalMilliseconds,6:F1} ms");
            }
            catch (ManagementException ex)
            {
                // The WMI class lists methods that this firmware does not implement.
                Console.WriteLine($"{getter,-18} not available: {ex.Message.Trim()}");
            }
        }

        BatteryCapacity capacity = WindowsPower.ReadBatteryCapacity();
        BatteryRate rate = WindowsPower.ReadBatteryRate();
        Console.WriteLine($"Battery (Windows): design {Show(capacity.DesignMilliwattHours)} mWh, " +
            $"full charge {Show(capacity.FullChargeMilliwattHours)} mWh, health {Show(capacity.HealthPercent)} %, " +
            $"rate {Show(rate.Milliwatts)} mW");

        WriteReport(args, "read", identity, true, RunningOemProcesses(), new { readings = readings.Select(ToJson) });
        return 0;
    }

    private static int Monitor(string[] args)
    {
        double intervalSeconds = ParseNumber(args, "--interval", 2, MinIntervalSeconds, MaxIntervalSeconds);
        int durationSeconds = (int)ParseNumber(args, "--duration", 60, MinDurationSeconds, MaxDurationSeconds);

        DeviceIdentity identity = DeviceIdentity.Read();
        if (!RequireElevation())
            return 3;

        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancel.Cancel();
        };

        using GigabyteWmi wmi = GigabyteWmi.Open(identity);
        using var detector = new StallDetector();

        var ticks = new List<MonitorTick>();
        string? stopReason = null;
        TimeSpan interval = TimeSpan.FromSeconds(intervalSeconds);
        TimeSpan duration = TimeSpan.FromSeconds(durationSeconds);
        var clock = Stopwatch.StartNew();

        Console.WriteLine($"Reading {MonitorSensors.Length} sensors every {intervalSeconds} s for {durationSeconds} s. Type now. Ctrl+C stops.");
        detector.TakeMaxGap();

        for (int index = 0; clock.Elapsed < duration && !cancel.IsCancellationRequested; index++)
        {
            TimeSpan idleGap = detector.TakeMaxGap();

            Reading[] readings;
            try
            {
                readings = MonitorSensors.Select(wmi.Read).ToArray();
            }
            catch (Exception ex)
            {
                stopReason = $"Read failed: {ex.Message}";
                break;
            }

            TimeSpan readGap = detector.TakeMaxGap();
            TimeSpan readTotal = TimeSpan.FromTicks(readings.Sum(r => r.Duration.Ticks));
            ticks.Add(new MonitorTick(clock.Elapsed, readings, readTotal, readGap, index == 0 ? null : idleGap));

            Console.WriteLine(
                $"{clock.Elapsed.TotalSeconds,6:F1}s  cpu {readings[0].Value} C  gpu {readings[1].Value} C  " +
                $"fans {readings[2].Value}/{readings[3].Value} rpm  read {readTotal.TotalMilliseconds:F1} ms  " +
                $"gap {readGap.TotalMilliseconds:F1} ms");

            if (readTotal > SlowTickLimit)
            {
                stopReason = $"A read pass took {readTotal.TotalMilliseconds:F0} ms (limit {SlowTickLimit.TotalMilliseconds:F0} ms).";
                break;
            }

            TimeSpan untilNext = interval * (index + 1) - clock.Elapsed;
            if (untilNext > TimeSpan.Zero)
                cancel.Token.WaitHandle.WaitOne(untilNext);
        }

        if (stopReason is null && cancel.IsCancellationRequested)
            stopReason = "Stopped by user.";
        if (stopReason is not null)
            Console.WriteLine(stopReason);

        object summary = Summarize(ticks);
        Console.WriteLine(JsonSerializer.Serialize(summary, JsonOptions));

        WriteReport(args, "monitor", identity, true, RunningOemProcesses(), new
        {
            intervalSeconds,
            durationSeconds,
            stopReason,
            summary,
            ticks = ticks.Select(t => new
            {
                atSeconds = Math.Round(t.At.TotalSeconds, 2),
                readMs = Ms(t.ReadTotal),
                stallGapDuringReadMs = Ms(t.ReadGap),
                stallGapWhileIdleMs = t.IdleGap is { } idle ? Ms(idle) : (double?)null,
                readings = t.Readings.Select(ToJson),
            }),
        });
        return stopReason is null || cancel.IsCancellationRequested ? 0 : 1;
    }

    private static int ChargeLimitCommand(string[] args)
    {
        int? requestedStop = null;
        bool write = args.Length > 1;
        if (write && args[1] != "off")
        {
            if (!int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out int stop))
                throw new ArgumentException("charge-limit takes 'off' or a whole number.");
            requestedStop = stop;
        }

        DeviceIdentity identity = DeviceIdentity.Read();
        if (!RequireElevation())
            return 3;

        using GigabyteWmi wmi = GigabyteWmi.Open(identity);
        Console.WriteLine($"Current: {Describe(wmi.ReadChargeLimit())}");
        if (!write)
            return 0;

        Console.WriteLine($"After:   {Describe(wmi.SetChargeLimit(requestedStop))} (read back from firmware)");
        return 0;
    }

    private static int DynamicBoostCommand(string[] args)
    {
        bool? requested = args.Length > 1
            ? args[1] switch
            {
                "on" => true,
                "off" => false,
                _ => throw new ArgumentException("dynamic-boost takes on or off."),
            }
            : null;

        DeviceIdentity identity = DeviceIdentity.Read();
        if (!RequireElevation())
            return 3;

        using GigabyteWmi wmi = GigabyteWmi.Open(identity);
        Console.WriteLine($"Current: {(wmi.ReadDynamicBoost() ? "on" : "off")}");
        if (requested is not { } enabled)
            return 0;

        Console.WriteLine($"After:   {(wmi.SetDynamicBoost(enabled) ? "on" : "off")} (read back from firmware)");
        return 0;
    }

    private static int FanProfileCommand(string[] args)
    {
        FanProfile? requested = null;
        bool max = args.Length > 1 && args[1] == "max";
        if (args.Length > 1 && !max)
        {
            if (!Enum.TryParse(args[1], ignoreCase: true, out FanProfile profile) || !Enum.IsDefined(profile))
                throw new ArgumentException("fan-profile takes normal, quiet, gaming or max.");
            requested = profile;
        }

        DeviceIdentity identity = DeviceIdentity.Read();
        if (!RequireElevation())
            return 3;

        using GigabyteWmi wmi = GigabyteWmi.Open(identity);
        Console.WriteLine($"Current: {Describe(wmi.ReadFanModeFlags())}");
        if (max)
        {
            Console.WriteLine($"After:   {Describe(wmi.SetMaxFans())} (read back from firmware)");
            return 0;
        }

        if (requested is null)
            return 0;

        Console.WriteLine($"After:   {Describe(wmi.SetFanProfile(requested.Value))} (read back from firmware)");
        return 0;
    }

    private static int KeyboardCommand(string[] args)
    {
        DeviceIdentity identity = DeviceIdentity.Read();
        using KeyboardRgb keyboard = KeyboardRgb.Open(identity);

        Console.WriteLine($"Firmware: {keyboard.ReadFirmwareVersion()}");
        KeyboardEffect effect = keyboard.ReadEffect();
        Console.WriteLine($"Effect:   {Describe(effect)}");

        if (Option(args, "--read-slot") is not null)
        {
            int slot = (int)ParseNumber(args, "--read-slot", 0, 0, KeyboardRgb.ImageSlotCount - 1);
            int litKeys = keyboard.ReadImage(slot).Chunk(4).Count(key => key[1] != 0 || key[2] != 0 || key[3] != 0);
            Console.WriteLine($"Slot {slot}:   {litKeys} keys with a colour");
        }

        if (Option(args, "--write-slot") is not null)
        {
            int slot = (int)ParseNumber(args, "--write-slot", 0, 0, KeyboardRgb.ImageSlotCount - 1);
            string file = Option(args, "--from") ?? throw new ArgumentException("--write-slot needs --from <file>.");
            int brightness = (int)ParseNumber(args, "--brightness", effect.Brightness, 0, KeyboardRgb.MaxBrightness);
            Console.WriteLine($"After:    {Describe(keyboard.WriteImage(slot, File.ReadAllBytes(file), brightness))}");
            return 0;
        }

        string? effectName = Option(args, "--effect");
        if (effectName is not null || Option(args, "--brightness") is not null)
        {
            KeyboardEffectType type = (KeyboardEffectType)effect.Type;
            if (effectName is not null && (!Enum.TryParse(effectName, ignoreCase: true, out type) || !Enum.IsDefined(type)))
                throw new ArgumentException($"Unknown effect '{effectName}'.");

            KeyboardEffect written = keyboard.SetEffect(
                type,
                (int)ParseNumber(args, "--brightness", effect.Brightness, 0, KeyboardRgb.MaxBrightness),
                (int)ParseNumber(args, "--color", effect.Color, 0, KeyboardRgb.MaxColor),
                (int)ParseNumber(args, "--speed", effect.Speed, KeyboardRgb.MinSpeed, KeyboardRgb.MaxSpeed));
            Console.WriteLine($"After:    {Describe(written)} (read back from keyboard)");
        }

        string? folder = Option(args, "--backup");
        if (folder is null)
            return 0;

        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "keyboard-effect.json"), JsonSerializer.Serialize(effect, JsonOptions));
        for (int slot = 0; slot < KeyboardRgb.ImageSlotCount; slot++)
        {
            byte[] image = keyboard.ReadImage(slot);
            File.WriteAllBytes(Path.Combine(folder, $"keyboard-image-{slot}.bin"), image);

            int litKeys = image.Chunk(4).Count(key => key[1] != 0 || key[2] != 0 || key[3] != 0);
            Console.WriteLine($"Slot {slot}:   {litKeys} keys with a colour, saved");
        }

        File.WriteAllBytes(Path.Combine(folder, "keyboard-matrix.bin"), keyboard.ReadKeyMatrix());
        Console.WriteLine("Key matrix saved");

        // Reading a slot makes the keyboard display it, so the slot that was showing is read last.
        if (effect.CustomSlot is { } activeSlot)
            keyboard.ReadImage(activeSlot);
        Console.WriteLine($"Backup written to {Path.GetFullPath(folder)}");
        return 0;
    }

    private static int ColorCommand(string[] args)
    {
        foreach (string hex in args.Skip(1))
        {
            Rgb color = Rgb.Parse(hex);
            Console.WriteLine(
                $"{color}: picked as a colour, the keyboard is sent {KeyboardColor.ToKeyboard(color)}; " +
                $"sent to the keyboard, it shows about {KeyboardColor.ToShown(color)}");
        }

        return 0;
    }

    private static string Describe(KeyboardEffect effect)
    {
        string name = Enum.IsDefined((KeyboardEffectType)effect.Type)
            ? ((KeyboardEffectType)effect.Type).ToString()
            : "unknown";
        return $"{name} (type {effect.Type}), speed {effect.Speed}, brightness {effect.Brightness}, " +
            $"color {effect.Color}, direction {effect.Direction}";
    }

    private static string Describe(FanModeFlags flags) =>
        $"{flags.Profile?.ToString() ?? "unknown profile"} " +
        $"(auto {flags.Auto}, step {flags.Step}, fixed {flags.Fixed}, nvThermalTarget {flags.NvThermalTarget})";

    private static string Describe(ChargeLimit limit) => limit.Enabled
        ? $"limit on, stop at {limit.StopPercent} %"
        : $"limit off (stored stop value {limit.StopPercent} %)";

    private static object Summarize(List<MonitorTick> ticks)
    {
        double[] callMs = ticks.SelectMany(t => t.Readings).Select(r => r.Duration.TotalMilliseconds).ToArray();
        double[] readGaps = ticks.Select(t => t.ReadGap.TotalMilliseconds).ToArray();
        double[] idleGaps = ticks.Where(t => t.IdleGap.HasValue).Select(t => t.IdleGap!.Value.TotalMilliseconds).ToArray();

        return new
        {
            ticks = ticks.Count,
            callMs = Stats(callMs),
            stallGapDuringReadMs = Stats(readGaps),
            stallGapWhileIdleMs = Stats(idleGaps),
        };
    }

    private static object? Stats(double[] values)
    {
        if (values.Length == 0)
            return null;

        double[] sorted = values.Order().ToArray();
        return new
        {
            min = Math.Round(sorted[0], 2),
            median = Math.Round(sorted[sorted.Length / 2], 2),
            max = Math.Round(sorted[^1], 2),
        };
    }

    private static void WriteReport(
        string[] args, string command, DeviceIdentity identity, bool elevated, string[] oemProcesses, object? result)
    {
        string? path = Option(args, "--json");
        if (path is null)
            return;

        var report = new
        {
            tool = "aerolite-cli",
            command,
            timestampUtc = DateTime.UtcNow,
            device = new
            {
                identity.Manufacturer,
                identity.Model,
                identity.Sku,
                identity.BiosVersion,
                identity.EcVersion,
                identity.IsTargetModel,
                identity.IsVerifiedFirmware,
            },
            elevated,
            oemProcesses,
            result,
        };
        File.WriteAllText(path, JsonSerializer.Serialize(report, JsonOptions));
        Console.WriteLine($"Report written to {path}");
    }

    private static object ToJson(Reading reading) => new
    {
        getter = reading.Getter.ToString(),
        method = reading.Getter.MethodName(),
        raw = reading.Raw,
        value = reading.Value,
        ms = Ms(reading.Duration),
    };

    private static string Format(Reading reading) => reading.Getter switch
    {
        GigabyteGetter.CpuTemperature or GigabyteGetter.GpuTemperature => $"{reading.Value} C",
        GigabyteGetter.Fan1Rpm or GigabyteGetter.Fan2Rpm => $"{reading.Value} rpm",
        GigabyteGetter.FanPwm => $"{reading.Value * 100 / GigabyteWmi.FanPwmMax} %",
        GigabyteGetter.ChargeStop => $"{reading.Value} %",
        _ => reading.Value.ToString(CultureInfo.InvariantCulture),
    };

    private static bool RequireElevation()
    {
        if (IsElevated())
            return true;

        Console.Error.WriteLine("This command calls the firmware and must run as administrator.");
        return false;
    }

    private static bool IsElevated()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static string[] RunningOemProcesses() =>
        OemProcessNames.Where(name =>
        {
            Process[] processes = Process.GetProcessesByName(name);
            foreach (Process process in processes)
                process.Dispose();
            return processes.Length > 0;
        }).ToArray();

    private static string? Option(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static double ParseNumber(string[] args, string name, double fallback, double min, double max)
    {
        string? text = Option(args, name);
        if (text is null)
            return fallback;

        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            || value < min || value > max)
        {
            throw new ArgumentException(
                FormattableString.Invariant($"{name} must be a number between {min} and {max}."));
        }

        return value;
    }

    private static double Ms(TimeSpan value) => Math.Round(value.TotalMilliseconds, 2);

    private static string YesNo(bool value) => value ? "yes" : "no";

    private static string Show(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "unavailable";

    private sealed record MonitorTick(
        TimeSpan At, Reading[] Readings, TimeSpan ReadTotal, TimeSpan ReadGap, TimeSpan? IdleGap);
}
