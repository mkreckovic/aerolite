using System.Globalization;

namespace AeroLite.Core;

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static Rgb Parse(string hex)
    {
        string digits = hex.TrimStart('#');
        if (digits.Length != 6)
            throw new FormatException($"'{hex}' is not a colour in #RRGGBB form.");

        return new Rgb(
            byte.Parse(digits.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            byte.Parse(digits.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            byte.Parse(digits.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    }

    public static bool TryParse(string hex, out Rgb color)
    {
        string digits = hex.Trim().TrimStart('#');
        bool isColor = digits.Length == 6 && digits.All(char.IsAsciiHexDigit);
        color = isColor ? Parse(digits) : default;
        return isColor;
    }

    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";
}

/// <summary>
/// Converts between a colour as the user sees it and the values the keyboard has to be sent to show it.
/// The keyboard's green LEDs are much weaker than its red and blue ones, so the two differ a lot.
/// Red, green and blue are single LEDs. The other anchors and white are values matched by
/// eye against the same colours on the laptop screen, at keyboard brightness 10 of 50. Hues between
/// the anchors and paler colours are mixed in light, so the result is an approximation. How far a dark
/// colour is dimmed was matched by eye too.
/// </summary>
public static class KeyboardColor
{
    private static readonly Rgb WhiteOnKeyboard = new(70, 238, 90);

    private const double DimmingExponent = 2.8;

    private static readonly (double Hue, Rgb OnKeyboard)[] HueAnchors =
    [
        (0, new Rgb(255, 0, 0)),
        (15, new Rgb(255, 72, 0)),
        (30, new Rgb(220, 255, 0)),
        (60, new Rgb(66, 255, 0)),
        (120, new Rgb(0, 255, 0)),
        (150, new Rgb(0, 255, 32)),
        (180, new Rgb(0, 255, 78)),
        (210, new Rgb(0, 220, 255)),
        (240, new Rgb(0, 0, 255)),
        (270, new Rgb(35, 0, 255)),
        (300, new Rgb(210, 0, 255)),
        (330, new Rgb(255, 0, 100)),
        (345, new Rgb(255, 0, 11)),
        (360, new Rgb(255, 0, 0)),
    ];

    private static readonly (double R, double G, double B)[] AnchorLevels =
        HueAnchors.Select(LevelWithinWhite).ToArray();

    public static Rgb FromHsv(double hue, double saturation, double value)
    {
        hue = (hue % 360 + 360) % 360;
        double chroma = value * saturation;
        double x = chroma * (1 - Math.Abs(hue / 60 % 2 - 1));
        (double r, double g, double b) = ((int)(hue / 60)) switch
        {
            0 => (chroma, x, 0.0),
            1 => (x, chroma, 0.0),
            2 => (0.0, chroma, x),
            3 => (0.0, x, chroma),
            4 => (x, 0.0, chroma),
            _ => (chroma, 0.0, x),
        };
        double m = value - chroma;
        return new Rgb(ToByte((r + m) * 255), ToByte((g + m) * 255), ToByte((b + m) * 255));
    }

    public static (double Hue, double Saturation, double Value) ToHsv(Rgb color)
    {
        double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b));
        double delta = max - Math.Min(r, Math.Min(g, b));

        double hue = 0;
        if (delta > 0)
        {
            if (max == r)
                hue = 60 * ((g - b) / delta % 6);
            else if (max == g)
                hue = 60 * ((b - r) / delta + 2);
            else
                hue = 60 * ((r - g) / delta + 4);
        }

        return ((hue + 360) % 360, max == 0 ? 0 : delta / max, max);
    }

    /// <summary>The values to send so that the keyboard shows roughly <paramref name="shown"/>.</summary>
    public static Rgb ToKeyboard(Rgb shown)
    {
        (double hue, double saturation, double value) = ToHsv(shown);
        (double r, double g, double b) = ToKeyboard(hue, saturation, value);
        return new Rgb(ToByte(r), ToByte(g), ToByte(b));
    }

    /// <summary>The colour the keyboard roughly shows for the values <paramref name="onKeyboard"/>.</summary>
    public static Rgb ToShown(Rgb onKeyboard)
    {
        if (onKeyboard is { R: 0, G: 0, B: 0 })
            return onKeyboard;

        // No closed form for the inverse; the space is small enough to search.
        (double Hue, double Saturation, double Value) best = (0, 0, 1);
        double bestDistance = double.MaxValue;
        for (int hue = 0; hue < 360; hue++)
        {
            for (int step = 0; step <= 20; step++)
            {
                double saturation = step / 20.0;
                (double R, double G, double B) full = ToKeyboard(hue, saturation, 1);

                // Share of full light that brings this hue and saturation closest to the given values.
                double light = Math.Clamp(
                    (double)(full.R * onKeyboard.R + full.G * onKeyboard.G + full.B * onKeyboard.B)
                    / Math.Max(1, full.R * full.R + full.G * full.G + full.B * full.B),
                    0,
                    1);
                double distance =
                    Square(full.R * light - onKeyboard.R)
                    + Square(full.G * light - onKeyboard.G)
                    + Square(full.B * light - onKeyboard.B);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = (hue, saturation, Math.Pow(light, 1 / DimmingExponent));
                }
            }
        }

        return FromHsv(best.Hue, best.Saturation, best.Value);
    }

    // Unrounded, so that the search in ToShown can tell neighbouring hues apart.
    private static (double R, double G, double B) ToKeyboard(double hue, double saturation, double value)
    {
        int upper = Array.FindIndex(HueAnchors, anchor => anchor.Hue >= hue);
        if (upper <= 0)
            upper = 1;
        double t = LightFraction(HueAnchors[upper - 1].Hue, HueAnchors[upper].Hue, hue);
        (double R, double G, double B) low = AnchorLevels[upper - 1], high = AnchorLevels[upper];

        double white = ScreenToLight((1 - saturation) * 255);
        double r = Mix(Mix(low.R, high.R, t), WhiteOnKeyboard.R, white);
        double g = Mix(Mix(low.G, high.G, t), WhiteOnKeyboard.G, white);
        double b = Mix(Mix(low.B, high.B, t), WhiteOnKeyboard.B, white);
        double scale = 255.0 / Math.Max(1, Math.Max(r, Math.Max(g, b))) * Math.Pow(value, DimmingExponent);

        return (r * scale, g * scale, b * scale);
    }

    // The anchors are at full brightness, but a full-brightness hue is much brighter than its share of
    // white. Mixing needs the hue at the level it has within the white.
    private static (double R, double G, double B) LevelWithinWhite((double Hue, Rgb OnKeyboard) anchor)
    {
        Rgb pure = FromHsv(anchor.Hue, 1, 1);
        Rgb sent = anchor.OnKeyboard;
        double level =
            (ScreenToLight(pure.R) * WhiteOnKeyboard.R * sent.R
            + ScreenToLight(pure.G) * WhiteOnKeyboard.G * sent.G
            + ScreenToLight(pure.B) * WhiteOnKeyboard.B * sent.B)
            / (Square(sent.R) + Square(sent.G) + Square(sent.B));
        return (sent.R * level, sent.G * level, sent.B * level);
    }

    // Between two neighbouring anchors only one screen channel changes. The fraction is how far that
    // channel has moved in light, which is not how far the hue has moved.
    private static double LightFraction(double lowHue, double highHue, double hue)
    {
        Rgb low = FromHsv(lowHue, 1, 1), high = FromHsv(highHue, 1, 1), at = FromHsv(hue, 1, 1);
        (double from, double to, double current) = (low.R, high.R, at.R);
        if (Math.Abs(high.G - low.G) > Math.Abs(to - from))
            (from, to, current) = (low.G, high.G, at.G);
        if (Math.Abs(high.B - low.B) > Math.Abs(to - from))
            (from, to, current) = (low.B, high.B, at.B);

        return (ScreenToLight(current) - ScreenToLight(from)) / (ScreenToLight(to) - ScreenToLight(from));
    }

    // Screen values are gamma-encoded; the keyboard's values are proportional to light. The matched
    // picks fit an exponent of about 2 better than the usual 2.2.
    private static double ScreenToLight(double screenValue) => Math.Pow(screenValue / 255.0, 2.0);

    private static double Mix(double from, double to, double t) => from + (to - from) * t;

    private static double Square(double value) => value * value;

    private static byte ToByte(double value) => (byte)Math.Clamp(Math.Round(value), 0, 255);
}
