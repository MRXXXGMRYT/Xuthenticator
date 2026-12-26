using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using Xuthenticator.App.Controls;
using Xuthenticator.App.ViewModels;

namespace Xuthenticator.App.Views;

public partial class AuthPage : UserControl
{
    private const string DragFormat = "Xuthenticator.AuthEntryId";
    private const double AutoScrollEdge = 40;
    private const double AutoScrollStep = 20;

    private readonly AppController _app;
    private bool _dragArmed;
    private FrameworkElement? _dragHandle;
    private AuthItemViewModel? _dragItem;
    private Point _dragStart;
    private InsertionMarkerAdorner? _marker;
    private AdornerLayer? _markerLayer;

    public AuthPage(AppController app)
    {
        _app = app;
        InitializeComponent();
    }

    public void FocusSearch()
    {
        if (!IsVisible)
        {
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (IsVisible && IsVisibleInTree())
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
            }
        }));
    }

    private bool IsVisibleInTree()
    {
        DependencyObject? current = this;
        while (current is not null)
        {
            if (current is UIElement element && element.Visibility != Visibility.Visible)
            {
                return false;
            }

            current = System.Windows.Media.VisualTreeHelper.GetParent(current) ?? (current as FrameworkElement)?.Parent;
        }

        return true;
    }

    private void AddAuth_Click(object sender, RoutedEventArgs e) => _app.OpenAuthEditor(null);

    private void GoImport_Click(object sender, RoutedEventArgs e) => _app.Shell.Navigate(ShellViewModel.PageTransfer);

    private void ClearFilters_Click(object sender, RoutedEventArgs e)
    {
        _app.Shell.ClearAuthFilters();
        FocusSearch();
    }

    private static AuthItemViewModel? ItemFrom(object sender) => (sender as FrameworkElement)?.Tag as AuthItemViewModel;

    private void ToggleCodes_Click(object sender, RoutedEventArgs e) => _app.Shell.ToggleCodesVisible();

    private void CodeButton_MouseEnter(object sender, MouseEventArgs e) => ItemFrom(sender)?.SetHoverRevealed(true);

    private void CodeButton_MouseLeave(object sender, MouseEventArgs e) => ItemFrom(sender)?.SetHoverRevealed(false);

    private void CopyCode_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemFrom(sender);
        if (item is null)
        {
            return;
        }

        _app.CopySecret(item.RawCode, "Code copied");
        item.MarkCopied();
    }

    private async void NextHotp_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemFrom(sender);
        if (item is null)
        {
            return;
        }

        if (sender is Button button)
        {
            button.IsEnabled = false;
            try
            {
                await _app.NextHotpAsync(item);
            }
            finally
            {
                button.IsEnabled = true;
            }
        }
        else
        {
            await _app.NextHotpAsync(item);
        }
    }

    private void EditAuth_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemFrom(sender);
        if (item is not null)
        {
            _app.OpenAuthEditor(item.Entry);
        }
    }

    private void ShowQr_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemFrom(sender);
        if (item is not null)
        {
            _app.OpenQrWindow(item.Entry);
        }
    }

    private async void DeleteAuth_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemFrom(sender);
        if (item is not null)
        {
            await _app.ConfirmDeleteAuthAsync(item.Entry);
        }
    }

    // ------------------------------- Drag to reorder -------------------------------

    private void AuthHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed
            || sender is not FrameworkElement handle
            || handle.Tag is not AuthItemViewModel item)
        {
            return;
        }

        if (DataContext is not ShellViewModel shell || !shell.CanReorderAuth)
        {
            return;
        }

        _dragArmed = true;
        _dragHandle = handle;
        _dragItem = item;
        _dragStart = e.GetPosition(AuthScroll);
        handle.CaptureMouse();
        e.Handled = true;
    }

    private void AuthHandle_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragArmed)
        {
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed || _dragHandle is null || _dragItem is null)
        {
            CancelDrag();
            return;
        }

        var current = e.GetPosition(AuthScroll);
        if (Math.Abs(current.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(current.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _dragArmed = false;
        var handle = _dragHandle;
        var item = _dragItem;
        _dragHandle = null;
        _dragItem = null;
        if (handle.IsMouseCaptured)
        {
            handle.ReleaseMouseCapture();
        }

        var data = new DataObject(DragFormat, item.Id.ToString("D"));
        try
        {
            DragDrop.DoDragDrop(handle, data, DragDropEffects.Move);
        }
        finally
        {
            RemoveMarker();
        }

        e.Handled = true;
    }

    private void AuthHandle_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragArmed)
        {
            return;
        }

        CancelDrag();
        e.Handled = true;
    }

    private void AuthHandle_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_dragArmed)
        {
            _dragArmed = false;
            _dragHandle = null;
            _dragItem = null;
        }
    }

    private void CancelDrag()
    {
        _dragArmed = false;
        if (_dragHandle is { IsMouseCaptured: true })
        {
            _dragHandle.ReleaseMouseCapture();
        }

        _dragHandle = null;
        _dragItem = null;
    }

    private bool TryGetDragId(DragEventArgs e, out Guid id)
    {
        id = Guid.Empty;
        if (DataContext is not ShellViewModel shell || !shell.CanReorderAuth)
        {
            return false;
        }

        if (e.Data.GetDataPresent(DragFormat)
            && e.Data.GetData(DragFormat) is string text
            && Guid.TryParse(text, out var parsed))
        {
            id = parsed;
            return shell.AuthItems.Any(i => i.Id == parsed);
        }

        return false;
    }

    private void AuthScroll_DragOver(object sender, DragEventArgs e)
    {
        if (!TryGetDragId(e, out _))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            HideMarker();
            return;
        }

        e.Effects = DragDropEffects.Move;
        e.Handled = true;
        AutoScroll(AuthScroll, e.GetPosition(AuthScroll));
        ShowMarker(ComputeGap(e.GetPosition(AuthList)));
    }

    private void AuthScroll_DragLeave(object sender, DragEventArgs e)
    {
        var p = e.GetPosition(AuthScroll);
        if (p.X < 0 || p.Y < 0 || p.X >= AuthScroll.ActualWidth || p.Y >= AuthScroll.ActualHeight)
        {
            HideMarker();
        }
    }

    private async void AuthScroll_Drop(object sender, DragEventArgs e)
    {
        RemoveMarker();
        if (!TryGetDragId(e, out var id))
        {
            e.Handled = true;
            return;
        }

        e.Handled = true;
        var gap = ComputeGap(e.GetPosition(AuthList));
        var offset = AuthScroll.VerticalOffset;
        if (await _app.ReorderAuthAsync(id, gap))
        {
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                AuthScroll.ScrollToVerticalOffset(offset);
            }));
        }
    }

    private static void AutoScroll(ScrollViewer scroll, Point position)
    {
        if (scroll.ScrollableHeight <= 0)
        {
            return;
        }

        if (position.Y < AutoScrollEdge)
        {
            scroll.ScrollToVerticalOffset(Math.Max(0, scroll.VerticalOffset - AutoScrollStep));
        }
        else if (position.Y > scroll.ActualHeight - AutoScrollEdge)
        {
            scroll.ScrollToVerticalOffset(Math.Min(scroll.ScrollableHeight, scroll.VerticalOffset + AutoScrollStep));
        }
    }

    /// <summary>
    /// Maps a pointer position (relative to the card list) to a gap index (0..count) in the two-column grid.
    /// </summary>
    private int ComputeGap(Point position)
    {
        var count = AuthList.Items.Count;
        if (count == 0 || AuthList.ItemContainerGenerator.ContainerFromIndex(0) is not FrameworkElement first)
        {
            return 0;
        }

        var cellWidth = first.ActualWidth;
        var cellHeight = first.ActualHeight;
        if (cellWidth <= 0 || cellHeight <= 0)
        {
            return 0;
        }

        var row = Math.Max(0, (int)Math.Floor(position.Y / cellHeight));
        var col = position.X < cellWidth ? 0 : 1;
        var rightHalf = position.X - col * cellWidth >= cellWidth / 2;
        var gap = row * 2 + col + (rightHalf ? 1 : 0);
        return Math.Clamp(gap, 0, count);
    }

    private void ShowMarker(int gap)
    {
        var count = AuthList.Items.Count;
        if (count == 0 || AuthList.ItemContainerGenerator.ContainerFromIndex(0) is not FrameworkElement first)
        {
            HideMarker();
            return;
        }

        var cellWidth = first.ActualWidth;
        var cellHeight = first.ActualHeight;
        if (cellWidth <= 0 || cellHeight <= 0)
        {
            HideMarker();
            return;
        }

        double x;
        double y;
        if (gap < count)
        {
            var row = gap / 2;
            var col = gap % 2;
            y = row * cellHeight;
            x = col == 0 ? 2 : cellWidth - 6;
        }
        else
        {
            var lastRow = (count - 1) / 2;
            var lastCol = (count - 1) % 2;
            y = lastRow * cellHeight;
            x = lastCol == 0 ? cellWidth - 6 : cellWidth * 2 - 15;
        }

        var bar = new Rect(x - 1.75, y + 4, 3.5, Math.Max(8, cellHeight - 8));
        EnsureMarker();
        _marker?.SetBar(bar);
    }

    private void EnsureMarker()
    {
        if (_marker is not null)
        {
            return;
        }

        _markerLayer = AdornerLayer.GetAdornerLayer(AuthList);
        if (_markerLayer is null)
        {
            return;
        }

        _marker = new InsertionMarkerAdorner(AuthList);
        _markerLayer.Add(_marker);
    }

    private void HideMarker() => _marker?.SetBar(Rect.Empty);

    private void RemoveMarker()
    {
        if (_marker is not null && _markerLayer is not null)
        {
            _markerLayer.Remove(_marker);
        }

        _marker = null;
        _markerLayer = null;
    }
}
