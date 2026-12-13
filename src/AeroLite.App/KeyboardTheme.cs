using System.IO;
using System.Text.Json;
using AeroLite.Core;

namespace AeroLite.App;

/// <summary>
/// A keyboard colour theme: a small palette of colours as the user sees them, and for every key the
/// palette entry it uses. Stored as one JSON file per theme in %AppData%\AeroLite\themes.
/// </summary>
public sealed class KeyboardTheme : ObservableObject
{
    private string _name = "New theme";

    public const int MaxPaletteSize = 10;
    public const int Off = -1;
    private const int EntryCount = KeyboardRgb.ImageSize / 4;

    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get => _name; set => SetProperty(ref _name, value); }

    /// <summary>Colours as seen, in #RRGGBB form.</summary>
    public List<string> Palette { get; set; } = [];

    /// <summary>Palette index for each of the 128 image entries, or <see cref="Off"/>.</summary>
    public int[] KeySwatches { get; set; } = Enumerable.Repeat(Off, EntryCount).ToArray();

    public static KeyboardTheme FromImage(string name, ReadOnlySpan<byte> image)
    {
        var theme = new KeyboardTheme { Name = name };
        var paletteIndexByColor = new Dictionary<Rgb, int>();

        foreach (KeyboardKey key in KeyboardLayout.Keys)
        {
            int offset = key.ImageIndex * 4;
            var onKeyboard = new Rgb(image[offset + 1], image[offset + 2], image[offset + 3]);
            if (onKeyboard is { R: 0, G: 0, B: 0 })
                continue;

            if (!paletteIndexByColor.TryGetValue(onKeyboard, out int index))
            {
                if (theme.Palette.Count == MaxPaletteSize)
                    continue;

                index = theme.Palette.Count;
                theme.Palette.Add(KeyboardColor.ToShown(onKeyboard).ToString());
                paletteIndexByColor.Add(onKeyboard, index);
            }

            theme.KeySwatches[key.ImageIndex] = index;
        }

        return theme;
    }

    public byte[] ToImage()
    {
        Rgb[] onKeyboard = Palette.Select(color => KeyboardColor.ToKeyboard(Rgb.Parse(color))).ToArray();
        byte[] image = new byte[KeyboardRgb.ImageSize];

        foreach (KeyboardKey key in KeyboardLayout.Keys)
        {
            int swatch = KeySwatches[key.ImageIndex];
            if (swatch < 0 || swatch >= onKeyboard.Length)
                continue;

            int offset = key.ImageIndex * 4;
            image[offset + 1] = onKeyboard[swatch].R;
            image[offset + 2] = onKeyboard[swatch].G;
            image[offset + 3] = onKeyboard[swatch].B;
        }

        return image;
    }

    public KeyboardTheme Copy(string name) => new()
    {
        Name = name,
        Palette = [.. Palette],
        KeySwatches = [.. KeySwatches],
    };
}

internal static class ThemeStore
{
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AeroLite", "themes");

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static List<KeyboardTheme> LoadAll()
    {
        var themes = new List<KeyboardTheme>();
        if (!Directory.Exists(Folder))
            return themes;

        foreach (string file in Directory.EnumerateFiles(Folder, "*.json"))
        {
            try
            {
                if (JsonSerializer.Deserialize<KeyboardTheme>(File.ReadAllText(file), JsonOptions) is { } theme)
                    themes.Add(theme);
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                // A damaged theme file is skipped; the others still load.
            }
        }

        return themes.OrderBy(theme => theme.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static void Save(KeyboardTheme theme)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(PathOf(theme), JsonSerializer.Serialize(theme, JsonOptions));
    }

    public static void Delete(KeyboardTheme theme) => File.Delete(PathOf(theme));

    private static string PathOf(KeyboardTheme theme) => Path.Combine(Folder, $"{theme.Id:N}.json");
}
