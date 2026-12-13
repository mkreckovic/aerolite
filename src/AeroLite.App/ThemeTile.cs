using System.Globalization;
using System.Windows;
using System.Windows.Media;
using AeroLite.Core;

namespace AeroLite.App;

/// <summary>One theme in the gallery on the Keyboard tab.</summary>
public sealed class ThemeTile : ObservableObject
{
    private const double Edge = 10;
    private const double GlowRadius = 22;
    private const double LegendScale = 1.45;

    // Words such as "NumLk" already fill most of their key.
    private const double WordScale = 1.25;

    private static readonly Color DeckColor = Color.FromRgb(0x0D, 0x0D, 0x0F);
    private static readonly Color KeycapColor = Color.FromRgb(0x1D, 0x1D, 0x20);
    private static readonly Color UnlitColor = Color.FromRgb(0x55, 0x55, 0x5B);
    private static readonly Typeface LegendFace = new(
        KeyboardPictureView.LegendFont, FontStyles.Normal, KeyboardPictureView.LegendWeight, FontStretches.Normal);

    private ImageSource? _picture;
    private bool _isOnKeyboard;

    public ThemeTile(KeyboardTheme theme)
        : this(theme, ThemeCategory.Mine, "Your own theme")
    {
    }

    public ThemeTile(BuiltInTheme builtIn)
        : this(builtIn.Theme, builtIn.Category, builtIn.Description)
    {
    }

    private ThemeTile(KeyboardTheme theme, ThemeCategory category, string description)
    {
        Theme = theme;
        Category = category;
        Description = description;
    }

    public KeyboardTheme Theme { get; }

    public ThemeCategory Category { get; }

    public string CategoryName => Category switch
    {
        ThemeCategory.Mine => "My themes",
        ThemeCategory.CodeEditors => "Code editors",
        ThemeCategory.Games => "Games",
        _ => "Moods",
    };

    public string Description { get; }

    public bool IsBuiltIn => Category != ThemeCategory.Mine;

    /// <summary>Drawn when the gallery is first shown, so that a start in the tray does not wait for it.</summary>
    public ImageSource Picture => _picture ??= Draw(Theme);

    public bool IsOnKeyboard { get => _isOnKeyboard; set => SetProperty(ref _isOnKeyboard, value); }

    /// <summary>Draws the picture again after the theme's colours changed.</summary>
    public void Refresh()
    {
        _picture = null;
        OnPropertyChanged(nameof(Picture));
    }

    // Like KeyboardPictureView, with larger legends and a glow, because the real ones vanish at this size.
    private static DrawingImage Draw(KeyboardTheme theme)
    {
        Color[] palette = theme.Palette
            .Select(Rgb.Parse)
            .Select(rgb => Color.FromRgb(rgb.R, rgb.G, rgb.B))
            .ToArray();

        var drawing = new DrawingGroup();
        using (DrawingContext context = drawing.Open())
        {
            var deck = new Rect(0, 0, KeyViewModel.CanvasWidth + 2 * Edge, KeyViewModel.CanvasHeight + 2 * Edge);
            context.DrawRoundedRectangle(new SolidColorBrush(DeckColor), null, deck, 16, 16);
            foreach (KeyViewModel key in KeyboardLayout.Keys.Select(key => new KeyViewModel(key)))
            {
                int swatch = theme.KeySwatches[key.Key.ImageIndex];
                DrawKey(context, key, swatch >= 0 && swatch < palette.Length ? palette[swatch] : null);
            }
        }

        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }

    private static void DrawKey(DrawingContext context, KeyViewModel key, Color? color)
    {
        var cap = new Rect(Edge + key.Left, Edge + key.Top, key.Width, key.Height);
        var center = new Point(cap.X + cap.Width / 2, cap.Y + cap.Height / 2);
        context.DrawRoundedRectangle(new SolidColorBrush(KeycapColor), null, cap, 6, 6);
        if (color is { } lit)
        {
            var glow = new RadialGradientBrush(WithAlpha(lit, 0x60), WithAlpha(lit, 0));
            context.DrawEllipse(glow, null, center, GlowRadius, GlowRadius);
        }

        var brush = new SolidColorBrush(color ?? UnlitColor);
        if (key.Icon is { } icon)
        {
            Rect bounds = icon.Bounds;
            double scale = LegendScale * Math.Min(key.IconWidth / bounds.Width, key.IconHeight / bounds.Height);
            context.PushTransform(new MatrixTransform(
                scale,
                0,
                0,
                scale,
                center.X - scale * (bounds.X + bounds.Width / 2),
                center.Y - scale * (bounds.Y + bounds.Height / 2)));
            context.DrawGeometry(key.IconFilled ? brush : null, key.IconFilled ? null : new Pen(brush, 3), icon);
            context.Pop();
            return;
        }

        var legend = new FormattedText(
            key.Legend,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            LegendFace,
            key.LegendSize * (key.Legend.Length == 1 ? LegendScale : WordScale),
            brush,
            pixelsPerDip: 1);
        context.DrawText(legend, new Point(center.X - legend.Width / 2, center.Y - legend.Height / 2));
    }

    private static Color WithAlpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);
}
