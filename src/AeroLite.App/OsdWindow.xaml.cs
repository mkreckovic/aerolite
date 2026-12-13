using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using Wpf.Ui.Controls;

namespace AeroLite.App;

/// <summary>
/// A short on-screen note for something a hotkey just changed. It never takes focus and lets clicks through.
/// Size, colours and movement were measured on Windows 11's own volume flyout, 2026-12-13.
/// </summary>
public partial class OsdWindow : Window
{
    private const int ExtendedStyle = -20;
    private const int Transparent = 0x20;
    private const int ToolWindow = 0x80;
    private const int NoActivate = 0x08000000;

    private const string ThemeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AccentKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";

    // Positions in Windows' accent palette.
    private const int AccentLight2 = 1;
    private const int AccentDark1 = 4;
    private const int AccentDark2 = 5;

    private static readonly Color DarkSurface = Color.FromRgb(0x2C, 0x2C, 0x2C);
    private static readonly Color LightSurface = Color.FromRgb(0xF9, 0xF9, 0xF9);
    private static readonly Color TintBase = Color.FromRgb(0x1C, 0x1C, 0x1C);

    private static readonly Duration Appear = TimeSpan.FromMilliseconds(330);
    private static readonly Duration Disappear = TimeSpan.FromMilliseconds(170);

    private readonly DispatcherTimer _hideTimer = new() { Interval = TimeSpan.FromSeconds(2) };

    public OsdWindow()
    {
        InitializeComponent();
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            var leave = new DoubleAnimation(HiddenOffset, Disappear)
            {
                EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseIn, Exponent = 4.5 },
            };
            leave.Completed += (_, _) =>
            {
                // A new note may have arrived while this one was leaving.
                if (!_hideTimer.IsEnabled)
                    Hide();
            };
            Slide.BeginAnimation(TranslateTransform.YProperty, leave);
        };

        // Creating the window here keeps that cost out of the first key press.
        new WindowInteropHelper(this).EnsureHandle();
    }

    // The window ends at the taskbar's top edge, so a note moved this far down is fully cut off.
    private double HiddenOffset => Math.Max(Panel.ActualHeight, Panel.MinHeight) + Panel.Margin.Bottom;

    /// <summary>Shows the note for a moment. <paramref name="percent"/> turns it into a bar with a number.</summary>
    public void Show(SymbolRegular symbol, string message, int? percent = null)
    {
        ApplyWindowsColours();
        Glyph.Symbol = symbol;
        Message.Text = message;
        Message.Visibility = percent is null ? Visibility.Visible : Visibility.Collapsed;
        Level.Visibility = LevelText.Visibility = percent is null ? Visibility.Collapsed : Visibility.Visible;
        LevelFill.Width = Level.Width * Math.Clamp(percent ?? 0, 0, 100) / 100.0;
        LevelText.Text = percent?.ToString(CultureInfo.InvariantCulture);

        if (!IsVisible)
        {
            Slide.BeginAnimation(TranslateTransform.YProperty, null);
            Slide.Y = HiddenOffset;
        }

        Show();
        UpdateLayout();
        Rect area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - ActualWidth) / 2;
        Top = area.Bottom - ActualHeight;

        // With no starting frame the note rises from wherever it is: hidden, at rest or on its way out.
        var rise = new DoubleAnimationUsingKeyFrames { Duration = Appear };
        rise.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromPercent(1), new KeySpline(0, 0, 0, 1)));
        Slide.BeginAnimation(TranslateTransform.YProperty, rise);

        _hideTimer.Stop();
        _hideTimer.Start();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        IntPtr handle = new WindowInteropHelper(this).Handle;
        SetWindowLong(handle, ExtendedStyle, GetWindowLong(handle, ExtendedStyle) | Transparent | ToolWindow | NoActivate);
    }

    // The volume flyout follows the taskbar's settings, which can differ from the ones for apps: light or
    // dark, and tinted with the accent colour when that is switched on for Start and the taskbar.
    private void ApplyWindowsColours()
    {
        bool dark = ReadValue(ThemeKey, "SystemUsesLightTheme") is 0;
        bool tinted = dark && ReadValue(ThemeKey, "ColorPrevalence") is 1;
        Color surface = tinted ? Mix(Accent(AccentDark2), TintBase, 0.4) : dark ? DarkSurface : LightSurface;
        Color text = dark ? Colors.White : Color.FromRgb(0x1B, 0x1B, 0x1B);

        Panel.Background = new SolidColorBrush(surface);
        Panel.BorderBrush = new SolidColorBrush(Mix(surface, text, dark ? 0.16 : 0.1));
        Glyph.Foreground = Message.Foreground = LevelText.Foreground = new SolidColorBrush(text);
        LevelTrack.Background = new SolidColorBrush(Color.FromArgb(0x8A, text.R, text.G, text.B));
        LevelFill.Background = new SolidColorBrush(Accent(dark ? AccentLight2 : AccentDark1));
    }

    private static Color Mix(Color from, Color to, double share) => Color.FromRgb(
        (byte)Math.Round(from.R + (to.R - from.R) * share),
        (byte)Math.Round(from.G + (to.G - from.G) * share),
        (byte)Math.Round(from.B + (to.B - from.B) * share));

    private static Color Accent(int shade)
    {
        // The palette is eight colours of four bytes each: red, green, blue and an unused byte.
        return ReadValue(AccentKey, "AccentPalette") is byte[] palette && palette.Length >= (shade + 1) * 4
            ? Color.FromRgb(palette[shade * 4], palette[shade * 4 + 1], palette[shade * 4 + 2])
            : SystemParameters.WindowGlassColor;
    }

    private static object? ReadValue(string keyPath, string name)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(keyPath);
        return key?.GetValue(name);
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr window, int index, int value);
}
