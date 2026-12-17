using System.Windows;
using System.Windows.Media;

namespace Xuthenticator.App.Controls;

/// <summary>
/// Small circular countdown indicator for time-based codes.
/// </summary>
public sealed class CountdownRing : FrameworkElement
{
    public static readonly DependencyProperty FractionProperty = DependencyProperty.Register(
        nameof(Fraction), typeof(double), typeof(CountdownRing),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RingBrushProperty = DependencyProperty.Register(
        nameof(RingBrush), typeof(Brush), typeof(CountdownRing),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(CountdownRing),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RingThicknessProperty = DependencyProperty.Register(
        nameof(RingThickness), typeof(double), typeof(CountdownRing),
        new FrameworkPropertyMetadata(2.4, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Fraction
    {
        get => (double)GetValue(FractionProperty);
        set => SetValue(FractionProperty, value);
    }

    public Brush? RingBrush
    {
        get => (Brush?)GetValue(RingBrushProperty);
        set => SetValue(RingBrushProperty, value);
    }

    public Brush? TrackBrush
    {
        get => (Brush?)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public double RingThickness
    {
        get => (double)GetValue(RingThicknessProperty);
        set => SetValue(RingThicknessProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        var size = Math.Min(w, h);
        if (size <= 0)
        {
            return;
        }

        var thickness = RingThickness;
        var radius = (size - thickness) / 2.0;
        if (radius <= 0)
        {
            return;
        }

        var center = new Point(w / 2.0, h / 2.0);
        var trackBrush = TrackBrush ?? TryFindResource("RingTrackBrush") as Brush ?? Brushes.DimGray;
        var ringBrush = RingBrush ?? TryFindResource("AccentBrush") as Brush ?? Brushes.White;

        var trackPen = new Pen(trackBrush, thickness);
        dc.DrawEllipse(null, trackPen, center, radius, radius);

        var fraction = Math.Clamp(Fraction, 0.0, 1.0);
        if (fraction <= 0.0001)
        {
            return;
        }

        var ringPen = new Pen(ringBrush, thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };

        if (fraction >= 0.9999)
        {
            dc.DrawEllipse(null, ringPen, center, radius, radius);
            return;
        }

        var startAngle = -Math.PI / 2.0;
        var sweep = fraction * Math.PI * 2.0;
        var start = new Point(center.X + radius * Math.Cos(startAngle), center.Y + radius * Math.Sin(startAngle));
        var end = new Point(center.X + radius * Math.Cos(startAngle + sweep), center.Y + radius * Math.Sin(startAngle + sweep));

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(start, false, false);
            ctx.ArcTo(end, new Size(radius, radius), 0, sweep > Math.PI, SweepDirection.Clockwise, true, false);
        }

        geometry.Freeze();
        dc.DrawGeometry(null, ringPen, geometry);
    }
}
