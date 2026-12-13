using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AeroLite.Core;

namespace AeroLite.App;

/// <summary>
/// Draws the three fan curves with axes, highlights the selected profile and marks where the current
/// temperature sits on its curve.
/// </summary>
public sealed class FanChartView : FrameworkElement
{
    public static readonly DependencyProperty SelectedProfileProperty = Register<FanProfile?>(nameof(SelectedProfile));
    public static readonly DependencyProperty LineBrushProperty = Register<Brush>(nameof(LineBrush));
    public static readonly DependencyProperty AccentBrushProperty = Register<Brush>(nameof(AccentBrush));
    public static readonly DependencyProperty TextBrushProperty = Register<Brush>(nameof(TextBrush));
    public static readonly DependencyProperty GridBrushProperty = Register<Brush>(nameof(GridBrush));

    public static readonly DependencyProperty TemperatureProperty = DependencyProperty.Register(
        nameof(Temperature),
        typeof(double),
        typeof(FanChartView),
        new PropertyMetadata(0.0, (chart, e) => ((FanChartView)chart).GlideTo((double)e.NewValue)));

    private static readonly DependencyProperty ShownTemperatureProperty = Register<double>("ShownTemperature");

    private const double MinTemperature = 40;
    private const double MaxTemperature = 100;

    // The curves run from 25 % to 85 %, so only that part of the scale is drawn.
    private const double MinPercent = 20;
    private const double MaxPercent = 90;

    private const double LabelSize = 11;
    private static readonly int[] PercentLines = [25, 50, 75];
    private static readonly int[] TemperatureLabels = [40, 60, 80, 100];
    private static readonly Duration Glide = TimeSpan.FromSeconds(1.8);
    private static readonly Typeface LabelFace = new("Segoe UI");
    private static readonly Typeface StrongFace = new(
        new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    public FanProfile? SelectedProfile
    {
        get => (FanProfile?)GetValue(SelectedProfileProperty);
        set => SetValue(SelectedProfileProperty, value);
    }

    /// <summary>The temperature to mark. A new value is approached gradually.</summary>
    public double Temperature
    {
        get => (double)GetValue(TemperatureProperty);
        set => SetValue(TemperatureProperty, value);
    }

    public Brush? LineBrush { get => (Brush?)GetValue(LineBrushProperty); set => SetValue(LineBrushProperty, value); }

    public Brush? AccentBrush { get => (Brush?)GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }

    public Brush? TextBrush { get => (Brush?)GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }

    public Brush? GridBrush { get => (Brush?)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }

    protected override void OnRender(DrawingContext drawing)
    {
        if (LineBrush is null || AccentBrush is null || TextBrush is null || GridBrush is null)
            return;

        var plot = new Rect(34, 8, Math.Max(1, ActualWidth - 34 - 6), Math.Max(1, ActualHeight - 8 - 20));
        double X(double temperature) =>
            plot.Left + (Math.Clamp(temperature, MinTemperature, MaxTemperature) - MinTemperature)
            / (MaxTemperature - MinTemperature) * plot.Width;
        double Y(double percent) =>
            plot.Bottom - (percent - MinPercent) / (MaxPercent - MinPercent) * plot.Height;

        var gridPen = new Pen(GridBrush, 1);
        foreach (int percent in PercentLines)
        {
            drawing.DrawLine(gridPen, new Point(plot.Left, Y(percent)), new Point(plot.Right, Y(percent)));
            FormattedText label = Text($"{percent} %", TextBrush, LabelFace);
            drawing.DrawText(label, new Point(plot.Left - 6 - label.Width, Y(percent) - label.Height / 2));
        }

        foreach (int temperature in TemperatureLabels)
        {
            FormattedText label = Text($"{temperature} °C", TextBrush, LabelFace);
            double left = Math.Clamp(X(temperature) - label.Width / 2, plot.Left, plot.Right - label.Width);
            drawing.DrawText(label, new Point(left, plot.Bottom + 4));
        }

        FanCurve? selected = FanCurve.For(SelectedProfile);
        foreach (FanCurve curve in FanCurve.All.OrderBy(curve => curve == selected))
        {
            bool isSelected = curve == selected;
            var pen = new Pen(isSelected ? AccentBrush : LineBrush, isSelected ? 2.4 : 1.2)
            {
                LineJoin = PenLineJoin.Round,
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
            };

            var line = new StreamGeometry();
            using (StreamGeometryContext context = line.Open())
            {
                context.BeginFigure(At(curve.Points[0]), isFilled: false, isClosed: false);
                context.PolyLineTo(curve.Points.Skip(1).Select(At).ToList(), isStroked: true, isSmoothJoin: true);
            }

            drawing.DrawGeometry(null, pen, line);

            // The name sits above the end of its curve.
            Point end = At(curve.Points[^1]);
            FormattedText name = Text(curve.Name, isSelected ? AccentBrush : TextBrush, isSelected ? StrongFace : LabelFace);
            drawing.DrawText(name, new Point(Math.Min(end.X - name.Width / 2, plot.Right - name.Width), end.Y - name.Height - 3));
        }

        double shown = (double)GetValue(ShownTemperatureProperty);
        if (shown < MinTemperature)
            return;

        var markerPen = new Pen(TextBrush, 1) { DashStyle = new DashStyle([3, 3], 0) };
        drawing.DrawLine(markerPen, new Point(X(shown), plot.Top), new Point(X(shown), plot.Bottom));
        if (selected is null)
            return;

        double speed = selected.PercentAt(shown);
        var dot = new Point(X(shown), Y(speed));
        drawing.DrawEllipse(AccentBrush, new Pen(Brushes.White, 1.5), dot, 4.5, 4.5);

        Point At((int Temperature, int Percent) point) => new(X(point.Temperature), Y(point.Percent));
    }

    private static DependencyProperty Register<T>(string name) =>
        DependencyProperty.Register(
            name,
            typeof(T),
            typeof(FanChartView),
            new FrameworkPropertyMetadata(default(T), FrameworkPropertyMetadataOptions.AffectsRender));

    private void GlideTo(double temperature) =>
        BeginAnimation(
            ShownTemperatureProperty,
            new DoubleAnimation(temperature, Glide) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });

    private FormattedText Text(string text, Brush brush, Typeface face) =>
        new(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            face,
            LabelSize,
            brush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
}
