using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Arcano.App.Views;

public sealed record PieSlice(double Value, Color Color, string Label);

/// <summary>Pie (or donut, with <see cref="InnerRatio"/> &gt; 0) with the percentage written on slices big enough to hold it.</summary>
public sealed class PieChart : FrameworkElement
{
    public static readonly DependencyProperty SlicesProperty = DependencyProperty.Register(nameof(Slices), typeof(IReadOnlyList<PieSlice>),
        typeof(PieChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty InnerRatioProperty = DependencyProperty.Register(nameof(InnerRatio), typeof(double),
        typeof(PieChart), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<PieSlice>? Slices { get => (IReadOnlyList<PieSlice>?)GetValue(SlicesProperty); set => SetValue(SlicesProperty, value); }
    public double InnerRatio { get => (double)GetValue(InnerRatioProperty); set => SetValue(InnerRatioProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        var slices = Slices?.Where(s => s.Value > 0).ToList();
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        double r = size / 2 - 1, ri = r * InnerRatio;
        if (slices == null || slices.Count == 0)
        {
            dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), Math.Max(2, r - ri)), c, (r + ri) / 2, (r + ri) / 2);
            return;
        }
        double total = slices.Sum(s => s.Value), a0 = -90;
        var gap = new Pen(new SolidColorBrush(Color.FromRgb(0x16, 0x19, 0x22)), slices.Count > 1 ? 2 : 0);
        foreach (var s in slices)
        {
            double sweep = 360 * s.Value / total;
            var brush = new SolidColorBrush(s.Color);
            if (sweep >= 359.99)
            {
                var g = new CombinedGeometry(GeometryCombineMode.Exclude, new EllipseGeometry(c, r, r), new EllipseGeometry(c, ri, ri));
                dc.DrawGeometry(brush, null, g);
            }
            else dc.DrawGeometry(brush, gap, Slice(c, r, ri, a0, sweep));
            if (sweep >= 22 && InnerRatio < 0.5)
            {
                double mid = (a0 + sweep / 2) * Math.PI / 180, lr = ri + (r - ri) * 0.62;
                var p = new Point(c.X + lr * Math.Cos(mid), c.Y + lr * Math.Sin(mid));
                var ft = new FormattedText($"{s.Value / total * 100:0}%", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI Semibold"), Math.Max(9, size / 16), Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                dc.DrawText(ft, new Point(p.X - ft.Width / 2, p.Y - ft.Height / 2));
            }
            a0 += sweep;
        }
    }

    static Geometry Slice(Point c, double r, double ri, double startDeg, double sweepDeg)
    {
        Point P(double rad, double deg) => new(c.X + rad * Math.Cos(deg * Math.PI / 180), c.Y + rad * Math.Sin(deg * Math.PI / 180));
        bool large = sweepDeg > 180;
        var fig = new PathFigure { StartPoint = P(r, startDeg), IsClosed = true };
        fig.Segments.Add(new ArcSegment(P(r, startDeg + sweepDeg), new Size(r, r), 0, large, SweepDirection.Clockwise, true));
        if (ri > 0)
        {
            fig.Segments.Add(new LineSegment(P(ri, startDeg + sweepDeg), true));
            fig.Segments.Add(new ArcSegment(P(ri, startDeg), new Size(ri, ri), 0, large, SweepDirection.Counterclockwise, true));
        }
        else fig.Segments.Add(new LineSegment(c, true));
        var g = new PathGeometry();
        g.Figures.Add(fig);
        return g;
    }
}
