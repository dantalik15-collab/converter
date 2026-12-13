using System.Windows;
using System.Windows.Media;

namespace MediaDownloader;

public sealed class ProgressRing : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(ProgressRing),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        const double thickness = 20;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        double radius = Math.Min(center.X, center.Y) - thickness / 2;
        if (radius <= 0) return;
        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromRgb(54, 59, 94)), thickness), center, radius, radius);
        if (Value <= 0) return;
        var brush = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(0, 0), EndPoint = new Point(ActualWidth * .6, ActualHeight),
            GradientStops =
            {
                new(Color.FromRgb(99, 225, 255), .13), new(Color.FromRgb(113, 141, 255), .48),
                new(Color.FromRgb(142, 98, 255), .8), new(Color.FromRgb(219, 126, 255), 1)
            }
        };
        var pen = new Pen(brush, thickness);
        if (Value >= 100) { dc.DrawEllipse(null, pen, center, radius, radius); return; }
        double angle = Value * Math.PI / 50;
        var arc = new StreamGeometry();
        using (var ctx = arc.Open())
        {
            ctx.BeginFigure(new Point(center.X, center.Y - radius), false, false);
            ctx.ArcTo(new Point(center.X - radius * Math.Sin(angle), center.Y - radius * Math.Cos(angle)),
                new Size(radius, radius), 0, Value > 50, SweepDirection.Counterclockwise, true, false);
        }
        dc.DrawGeometry(null, pen, arc);
    }
}
