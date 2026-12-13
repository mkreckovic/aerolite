using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AeroLite.App;

/// <summary>
/// The keyboard as it looks on the laptop: black keys with each legend in its key's colour.
/// Used for painting in the theme editor and, with hit testing off, as a preview.
/// </summary>
public partial class KeyboardPictureView : UserControl
{
    public static readonly DependencyProperty KeysProperty = DependencyProperty.Register(
        nameof(Keys), typeof(IEnumerable<KeyViewModel>), typeof(KeyboardPictureView));

    private const string KeycapFontName = "Agency FB";

    private static readonly FontFamily BundledFont = new(
        new Uri("pack://application:,,,/AeroLite;component/Assets/Fonts/"), "./#Khand, Segoe UI");

    // The keycaps are printed in Agency FB. It comes with Microsoft Office and may not be shipped with the
    // app, so it is used where Windows has it, and the bundled Khand stands in elsewhere.
    private static readonly bool HasKeycapFont = IsInstalled(KeycapFontName);

    public KeyboardPictureView() => InitializeComponent();

    public static FontFamily LegendFont { get; } = HasKeycapFont ? new FontFamily(KeycapFontName) : BundledFont;

    public static FontWeight LegendWeight { get; } = HasKeycapFont ? FontWeights.Bold : FontWeights.SemiBold;

    /// <summary>Raised when the left button goes down on a key.</summary>
    public event Action<KeyViewModel>? KeyPressed;

    /// <summary>Raised when the pointer moves onto a key while the left button is held.</summary>
    public event Action<KeyViewModel>? KeyDraggedOver;

    public IEnumerable<KeyViewModel>? Keys
    {
        get => (IEnumerable<KeyViewModel>?)GetValue(KeysProperty);
        set => SetValue(KeysProperty, value);
    }

    // A family Windows does not have resolves to a fallback font, so the name of what came back is compared.
    private static bool IsInstalled(string family)
    {
        var typeface = new Typeface(new FontFamily(family), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        return typeface.TryGetGlyphTypeface(out GlyphTypeface? glyphs)
            && glyphs.Win32FamilyNames.Values.Contains(family, StringComparer.OrdinalIgnoreCase);
    }

    private void Key_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: KeyViewModel key })
            KeyPressed?.Invoke(key);
    }

    private void Key_MouseEnter(object sender, MouseEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed && sender is FrameworkElement { DataContext: KeyViewModel key })
            KeyDraggedOver?.Invoke(key);
    }
}
