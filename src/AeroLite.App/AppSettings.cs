using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using AeroLite.Core;

namespace AeroLite.App;

internal sealed class PowerSourceSettings
{
    public FanProfile? FanProfile { get; set; }

    public Guid? PowerPlan { get; set; }
}

internal sealed record KeyboardLighting(KeyboardEffectType Effect, int Brightness, int Color, int Speed = KeyboardLighting.DefaultSpeed)
{
    public const int DefaultSpeed = 5;
}

internal sealed record ChargeLimitSetting(bool Enabled, int StopPercent);

/// <summary>
/// Only what the firmware and Windows do not store themselves. Saved to %AppData%\AeroLite\settings.json.
/// </summary>
internal sealed class AppSettings
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AeroLite", "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public bool RememberPerPowerSource { get; set; }

    public PowerSourceSettings PluggedIn { get; set; } = new();

    public PowerSourceSettings OnBattery { get; set; } = new();

    public KeyboardLighting? Keyboard { get; set; }

    /// <summary>The built-in effect used last, kept while a theme is shown.</summary>
    public KeyboardEffectType? LastKeyboardEffect { get; set; }

    /// <summary>The theme last sent to the keyboard.</summary>
    public Guid? KeyboardThemeId { get; set; }

    /// <summary>File name of the colour profile the laptop screen should keep.</summary>
    public string? DisplayProfile { get; set; }

    public ChargeLimitSetting? ChargeLimit { get; set; }

    public bool? DynamicBoost { get; set; }

    public FanProfile? FanProfile { get; set; }

    public List<GigabyteComponent> StoppedGigabyteComponents { get; set; } = [];

    public static AppSettings Load()
    {
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
    }
}
