using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using Xuthenticator.App.Controls;
using Xuthenticator.App.ViewModels;

namespace Xuthenticator.App.Views;

public partial class BackupCodesPage : UserControl
{
    private const string DragFormat = "Xuthenticator.BackupCodeEntryId";
    private const double AutoScrollEdge = 40;
    private const double AutoScrollStep = 20;

    private readonly AppController _app;
    private bool _dragArmed;
    private FrameworkElement? _dragHandle;
    private BackupCodeItemViewModel? _dragItem;
    private Point _dragStart;
    private InsertionMarkerAdorner? _marker;
    private AdornerLayer? _markerLayer;

    public BackupCodesPage(AppController app)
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
            if (IsVisible)
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
            }
        }));
    }

    private static BackupCodeItemViewModel? ItemFrom(object sender) => (sender as FrameworkElement)?.Tag as BackupCodeItemViewModel;

    private static BackupCodeRowViewModel? RowFrom(object sender) => (sender as FrameworkElement)?.Tag as BackupCodeRowViewModel;

    private void AddBackupCodes_Click(object sender, RoutedEventArgs e) => _app.OpenBackupCodeEditor(null);

    private void GoImport_Click(object sender, RoutedEventArgs e) => _app.Shell.Navigate(ShellViewModel.PageTransfer);

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        _app.Shell.BackupCodeSearch = string.Empty;
        FocusSearch();
    }

    private void ToggleExpand_Click(object sender, RoutedEventArgs e) => ItemFrom(sender)?.ToggleExpanded();

    private void CopyRemaining_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemFrom(sender);
        if (item is null || item.Rows.Count == 0)
        {
            return;
        }

        var text = string.Join(Environment.NewLine, item.Rows.Select(row => row.Code));
        _app.CopySecret(text, "Backup codes copied");
        item.MarkCopied();
    }

    private void CopyCode_Click(object sender, RoutedEventArgs e)
    {
        var row = RowFrom(sender);
        if (row is null)
        {
            return;
        }

        _app.CopySecret(row.Code, "Backup code copied");
        row.MarkCopied();
    }

    private async void RemoveCode_Click(object sender, RoutedEventArgs e)
    {
        var row = RowFrom(sender);
        if (row is null)
        {
            return;
        }

        await _app.RemoveBackupCodeAsync(row.EntryId, row.Code);
    }

    private void EditBackupCodes_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemFrom(sender);
        if (item is not null)
        {
            _app.OpenBackupCodeEditor(item.Entry);
        }
    }

    private async void DeleteBackupCodes_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemFrom(sender);
        if (item is not null)
        {
            await _app.ConfirmDeleteBackupCodesAsync(item.Entry);
        }
    }

    // ------------------------------- Drag to reorder -------------------------------

    private void BackupHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed
            || sender is not FrameworkElement handle
            || handle.Tag is not BackupCodeItemViewModel item)
        {
            return;
        }

        if (DataContext is not ShellViewModel shell || !shell.CanReorderBackupCodes)
        {
            return;
        }

        _dragArmed = true;
        _dragHandle = handle;
        _dragItem = item;
        _dragStart = e.GetPosition(BackupScroll);
        handle.CaptureMouse();
        e.Handled = true;
    }

    private void BackupHandle_MouseMove(object sender, MouseEventArgs e)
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

        var current = e.GetPosition(BackupScroll);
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

    private void BackupHandle_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragArmed)
        {
            return;
        }

        CancelDrag();
        e.Handled = true;
    }

    private void BackupHandle_LostMouseCapture(object sender, MouseEventArgs e)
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
        if (DataContext is not ShellViewModel shell || !shell.CanReorderBackupCodes)
        {
            return false;
        }

        if (e.Data.GetDataPresent(DragFormat)
            && e.Data.GetData(DragFormat) is string text
            && Guid.TryParse(text, out var parsed))
        {
            id = parsed;
            return shell.BackupCodeItems.Any(b => b.Id == parsed);
        }

        return false;
    }

    private void BackupScroll_DragOver(object sender, DragEventArgs e)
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
        AutoScroll(BackupScroll, e.GetPosition(BackupScroll));
        ShowMarker(ComputeGap(e.GetPosition(BackupCodeList)));
    }

    private void BackupScroll_DragLeave(object sender, DragEventArgs e)
    {
        var p = e.GetPosition(BackupScroll);
        if (p.X < 0 || p.Y < 0 || p.X >= BackupScroll.ActualWidth || p.Y >= BackupScroll.ActualHeight)
        {
            HideMarker();
        }
    }

    private async void BackupScroll_Drop(object sender, DragEventArgs e)
    {
        RemoveMarker();
        if (!TryGetDragId(e, out var id))
        {
            e.Handled = true;
            return;
        }

        e.Handled = true;
        var gap = ComputeGap(e.GetPosition(BackupCodeList));
        var offset = BackupScroll.VerticalOffset;
        if (await _app.ReorderBackupCodeAsync(id, gap))
        {
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                BackupScroll.ScrollToVerticalOffset(offset);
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
    /// Maps a pointer position (relative to the card list) to a gap index (0..count):
    /// the number of card containers whose vertical midpoint sits above the pointer.
    /// </summary>
    private int ComputeGap(Point position)
    {
        var gap = 0;
        var count = BackupCodeList.Items.Count;
        for (var i = 0; i < count; i++)
        {
            if (BackupCodeList.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement container)
            {
                continue;
            }

            var top = container.TranslatePoint(new Point(0, 0), BackupCodeList).Y;
            if (top + container.ActualHeight / 2 < position.Y)
            {
                gap = i + 1;
            }
        }

        return gap;
    }

    private void ShowMarker(int gap)
    {
        var count = BackupCodeList.Items.Count;
        if (count == 0)
        {
            HideMarker();
            return;
        }

        double y;
        if (gap <= 0)
        {
            y = 2.5;
        }
        else if (gap >= count)
        {
            if (BackupCodeList.ItemContainerGenerator.ContainerFromIndex(count - 1) is not FrameworkElement last)
            {
                HideMarker();
                return;
            }

            y = last.TranslatePoint(new Point(0, last.ActualHeight), BackupCodeList).Y - 5;
        }
        else
        {
            if (BackupCodeList.ItemContainerGenerator.ContainerFromIndex(gap) is not FrameworkElement next)
            {
                HideMarker();
                return;
            }

            y = next.TranslatePoint(new Point(0, 0), BackupCodeList).Y - 5;
        }

        var bar = new Rect(2, y - 1.75, Math.Max(12, BackupCodeList.ActualWidth - 4), 3.5);
        EnsureMarker();
        _marker?.SetBar(bar);
    }

    private void EnsureMarker()
    {
        if (_marker is not null)
        {
            return;
        }

        _markerLayer = AdornerLayer.GetAdornerLayer(BackupCodeList);
        if (_markerLayer is null)
        {
            return;
        }

        _marker = new InsertionMarkerAdorner(BackupCodeList);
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
