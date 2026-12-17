using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Xuthenticator.App.Controls;

/// <summary>
/// Renders an icon from Lucide (https://lucide.dev) using its original 24x24 stroke geometry.
/// Foreground participates in the inherited TextElement.Foreground property so icons follow button and text colors.
/// </summary>
public sealed class LucideIcon : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(string), typeof(LucideIcon),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsRender, OnKindChanged));

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(LucideIcon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits, (d, _) => ((LucideIcon)d).InvalidateVisual()));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(LucideIcon),
        new FrameworkPropertyMetadata(2.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private Geometry? _geometry;
    private string _loadedKind = string.Empty;

    public string Kind
    {
        get => (string)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public Brush? Foreground
    {
        get => (Brush?)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    private static void OnKindChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var icon = (LucideIcon)d;
        icon._geometry = null;
        icon._loadedKind = string.Empty;
        icon.InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var w = double.IsNaN(Width) ? 16 : Width;
        var h = double.IsNaN(Height) ? 16 : Height;
        return new Size(w, h);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var kind = Kind;
        if (string.IsNullOrEmpty(kind) || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        if (!string.Equals(_loadedKind, kind, StringComparison.Ordinal))
        {
            _geometry = IconData.GetGeometry(kind);
            _loadedKind = kind;
        }

        if (_geometry is null)
        {
            return;
        }

        var size = Math.Min(ActualWidth, ActualHeight);
        var scale = size / 24.0;
        var brush = Foreground ?? TryFindResource("TextPrimaryBrush") as Brush ?? Brushes.White;
        var pen = new Pen(brush, StrokeThickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
            MiterLimit = 4,
        };

        drawingContext.PushTransform(new TranslateTransform((ActualWidth - size) / 2.0, (ActualHeight - size) / 2.0));
        drawingContext.PushTransform(new ScaleTransform(scale, scale));
        drawingContext.DrawGeometry(null, pen, _geometry);
        drawingContext.Pop();
        drawingContext.Pop();
    }
}
