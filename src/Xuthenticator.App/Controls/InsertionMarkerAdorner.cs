using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Xuthenticator.App.Controls;

/// <summary>
/// Draws a rounded insertion bar over a list or grid while an entry card is being dragged.
/// Coordinates are relative to the adorned element.
/// </summary>
public sealed class InsertionMarkerAdorner : Adorner
{
    private readonly Brush _brush;
    private Rect _bar = Rect.Empty;

    public InsertionMarkerAdorner(UIElement adornedElement) : base(adornedElement)
    {
        IsHitTestVisible = false;
        var resource = Application.Current?.TryFindResource("AccentBrush") as Brush;
        _brush = resource?.Clone() ?? Brushes.DodgerBlue;
        if (_brush.CanFreeze)
        {
            _brush.Freeze();
        }
    }

    public void SetBar(Rect bar)
    {
        if (_bar == bar)
        {
            return;
        }

        _bar = bar;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (_bar.IsEmpty || _bar.Width <= 0 || _bar.Height <= 0)
        {
            return;
        }

        var radius = Math.Min(_bar.Width, _bar.Height) / 2.0;
        drawingContext.DrawRoundedRectangle(_brush, null, _bar, radius, radius);
    }
}
