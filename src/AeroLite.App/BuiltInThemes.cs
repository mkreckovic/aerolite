using AeroLite.Core;

namespace AeroLite.App;

/// <summary>A group of themes in the gallery. The order here is the order on screen.</summary>
public enum ThemeCategory
{
    Mine,
    CodeEditors,
    Games,
    Moods,
}

public sealed record BuiltInTheme(KeyboardTheme Theme, ThemeCategory Category, string Description);

/// <summary>
/// The themes that come with the app. They are not stored as files and cannot be changed, only copied.
/// The ids are saved in the settings, so they must stay the same.
/// </summary>
public static class BuiltInThemes
{
    /// <summary>
    /// The colours come from the editor themes of the same name. Most of the white was taken out, because
    /// pale colours are hard to tell apart on the keys.
    /// </summary>
    private static readonly BuiltInTheme[] CodeEditors =
    [
        CodeEditor(
            "0d9b1f52-6c0e-4b7e-9a51-3f0f5c1a7e01", "Monokai", "White letters, pink modifiers, green F keys",
            letters: "#FFFFFF", digits: "#7C34FF", modifiers: "#FF1066", functionKeys: "#B1FF15",
            punctuation: "#FF900C", navigation: "#FFE93D", accents: "#2CDDFF"),
        CodeEditor(
            "0d9b1f52-6c0e-4b7e-9a51-3f0f5c1a7e02", "Dracula", "Purple letters, pink edges, green accents",
            letters: "#A05DFF", digits: "#38DCFF", modifiers: "#FF30A7", functionKeys: "#FF30A7",
            punctuation: "#FFFFFF", navigation: "#FF992B", accents: "#21FF59"),
        CodeEditor(
            "0d9b1f52-6c0e-4b7e-9a51-3f0f5c1a7e03", "Gruvbox", "Warm and retro: cream, red, orange and olive",
            letters: "#FFDE9E", digits: "#FF5180", modifiers: "#FF2E15", functionKeys: "#FAFF15",
            punctuation: "#FF780A", navigation: "#80FF52", accents: "#FFB813"),
        CodeEditor(
            "0d9b1f52-6c0e-4b7e-9a51-3f0f5c1a7e04", "Tokyo Night", "Blue and purple with orange digits",
            letters: "#A9BBFF", digits: "#FF7828", modifiers: "#8440FF", functionKeys: "#3274FF",
            punctuation: "#37C5FF", navigation: "#9EFF34", accents: "#FF3157"),
        CodeEditor(
            "0d9b1f52-6c0e-4b7e-9a51-3f0f5c1a7e05", "Synthwave '84", "Pink letters, cyan F keys, yellow modifiers",
            letters: "#FF32C6", digits: "#FF412F", modifiers: "#FFD425", functionKeys: "#16FFFB",
            punctuation: "#FF7717", navigation: "#30FFA2", accents: "#16FFFB"),
    ];

    private static readonly BuiltInTheme[] Games =
    [
        Create(
            "0d9b1f52-6c0e-4b7e-9a51-3f0f5c1a7e11", "Shooter", ThemeCategory.Games,
            "WASD red, nearby keys orange, weapons white",
            ("#7A1F1F", KeyboardLayout.Keys),
            ("#FF0000", Keys("W A S D")),
            ("#FF7A00", Keys("Q E R F G V C X Z Tab Shift Ctrl Space")),
            ("#FFFFFF", Keys("1 2 3 4 5")),
            ("#FFD400", Keys("ESC M"))),
        Create(
            "0d9b1f52-6c0e-4b7e-9a51-3f0f5c1a7e12", "MOBA", ThemeCategory.Games,
            "QWER cyan, D and F yellow, items green",
            ("#2A4680", KeyboardLayout.Keys),
            ("#00D5FF", Keys("Q W E R")),
            ("#FFD400", Keys("D F")),
            ("#2BFF3A", Keys("1 2 3 4 5 6 7")),
            ("#FFFFFF", Keys("A S B Space")),
            ("#B23BFF", Keys("Ctrl Shift Alt Tab"))),
        Create(
            "0d9b1f52-6c0e-4b7e-9a51-3f0f5c1a7e13", "Racing", ThemeCategory.Games,
            "Throttle green, brake red, steering yellow",
            ("#737378", KeyboardLayout.Keys),
            ("#00FF2A", Keys("Up W")),
            ("#FF0000", Keys("Down S")),
            ("#FFD400", Keys("Left Right A D")),
            ("#FF7A00", Keys("Space")),
            ("#00D5FF", Keys("Shift Ctrl C R")),
            ("#FFFFFF", Keys("ESC"))),
    ];

    private static readonly BuiltInTheme[] Moods =
    [
        Create(
            "0d9b1f52-6c0e-4b7e-9a51-3f0f5c1a7e21", "Neon city", ThemeCategory.Moods,
            "Magenta to cyan, with yellow accents",
            [
                .. Gradient(
                    ["#FF0070", "#FF00A8", "#FF00E0", "#C800FF", "#7A2BFF", "#2B6BFF", "#00A8FF", "#00E5FF"],
                    FromLeft),
                ("#FFE600", [.. Group(KeyGroup.Enter, KeyGroup.Arrow), .. Keys("ESC")]),
            ]),
        Create(
            "0d9b1f52-6c0e-4b7e-9a51-3f0f5c1a7e22", "Sunset", ThemeCategory.Moods,
            "Yellow at the top down to purple",
            Gradient(["#FFD000", "#FF9500", "#FF5A00", "#FF1F3D", "#FF0090", "#A800FF"], FromTop)),
        Create(
            "0d9b1f52-6c0e-4b7e-9a51-3f0f5c1a7e23", "Aurora", ThemeCategory.Moods,
            "Green through cyan and blue to purple",
            Gradient(
                ["#3DFF00", "#00FF50", "#00FFA0", "#00FFE5", "#00C0FF", "#0070FF", "#4A2BFF", "#8C00FF"],
                key => FromLeft(key) * 0.75 + FromTop(key) * 0.25)),
        Create(
            "0d9b1f52-6c0e-4b7e-9a51-3f0f5c1a7e24", "Terminal", ThemeCategory.Moods,
            "An old green monitor",
            ("#0E8025", KeyboardLayout.Keys),
            ("#00FF2A", Group(KeyGroup.Letter, KeyGroup.Digit, KeyGroup.NumpadDigit, KeyGroup.Space)),
            ("#C4FFB0", Group(KeyGroup.Enter, KeyGroup.Editing, KeyGroup.Arrow))),
        Create(
            "0d9b1f52-6c0e-4b7e-9a51-3f0f5c1a7e25", "Warm white", ThemeCategory.Moods,
            "One warm white on every key",
            ("#FFD9A0", KeyboardLayout.Keys)),
        Create(
            "0d9b1f52-6c0e-4b7e-9a51-3f0f5c1a7e26", "Night", ThemeCategory.Moods,
            "Dim red for the dark, with orange landmarks",
            ("#9E1400", KeyboardLayout.Keys),
            ("#FF7A00", [.. Group(KeyGroup.Enter, KeyGroup.Arrow), .. Keys("ESC F J")])),
    ];

    public static IReadOnlyList<BuiltInTheme> All { get; } = [.. CodeEditors, .. Games, .. Moods];

    private static BuiltInTheme CodeEditor(
        string id,
        string name,
        string description,
        string letters,
        string digits,
        string modifiers,
        string functionKeys,
        string punctuation,
        string navigation,
        string accents) =>
        Create(
            id, name, ThemeCategory.CodeEditors, description,
            (letters, Group(KeyGroup.Letter, KeyGroup.Space)),
            (digits, Group(KeyGroup.Digit, KeyGroup.NumpadDigit)),
            (modifiers, Group(KeyGroup.Modifier)),
            (functionKeys, Group(KeyGroup.Function)),
            (punctuation, Group(KeyGroup.Punctuation, KeyGroup.NumpadOperator)),
            (navigation, Group(KeyGroup.Navigation)),
            (accents, Group(KeyGroup.Enter, KeyGroup.Editing, KeyGroup.Arrow)));

    /// <summary>Paints the layers in order, so a later one covers the keys it shares with an earlier one.</summary>
    private static BuiltInTheme Create(
        string id,
        string name,
        ThemeCategory category,
        string description,
        params IEnumerable<(string Color, IReadOnlyList<KeyboardKey> Keys)> layers)
    {
        var theme = new KeyboardTheme { Id = Guid.Parse(id), Name = name };
        foreach ((string color, IReadOnlyList<KeyboardKey> keys) in layers)
        {
            int swatch = theme.Palette.IndexOf(color);
            if (swatch < 0)
            {
                swatch = theme.Palette.Count;
                theme.Palette.Add(color);
            }

            foreach (KeyboardKey key in keys)
                theme.KeySwatches[key.ImageIndex] = swatch;
        }

        return new BuiltInTheme(theme, category, description);
    }

    private static IEnumerable<(string Color, IReadOnlyList<KeyboardKey> Keys)> Gradient(
        string[] colors, Func<KeyboardKey, double> position) =>
        colors.Select((color, step) => (
            color,
            (IReadOnlyList<KeyboardKey>)KeyboardLayout.Keys
                .Where(key => (int)(position(key) * colors.Length) == step)
                .ToArray()));

    private static double FromLeft(KeyboardKey key) => (key.X + key.Width / 2) / KeyboardLayout.TotalWidth;

    private static double FromTop(KeyboardKey key) => (key.Row + key.Height / 2.0) / KeyboardLayout.RowCount;

    private static IReadOnlyList<KeyboardKey> Group(params KeyGroup[] groups) =>
        KeyboardLayout.Keys.Where(key => groups.Contains(key.Group)).ToArray();

    // Some labels exist twice. The first one is the left Shift or Ctrl, or the digit row.
    private static IReadOnlyList<KeyboardKey> Keys(string labels) =>
        labels.Split(' ').Select(label => KeyboardLayout.Keys.First(key => key.Label == label)).ToArray();
}
