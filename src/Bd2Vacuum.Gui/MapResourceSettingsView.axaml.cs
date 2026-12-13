using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Bd2Vacuum.Gui;

public sealed partial class MapResourceSettingsView : UserControl
{
    private readonly DispatcherTimer scroll = new() { Interval = TimeSpan.FromMilliseconds(24) };
    private readonly TranslateTransform linePosition = new();
    private Border? grip;
    private ScrollViewer? viewer;
    private IPointer? pointer;
    private Point position;
    private int gap;

    public MapResourceSettingsView()
    {
        InitializeComponent();
        InsertionLine.RenderTransform = linePosition;
        scroll.Tick += (_, _) => UpdateDrop(true);
        DetachedFromVisualTree += (_, _) => ClearDrag();
    }

    private void SelectAll(object? sender, RoutedEventArgs args) => (DataContext as MapResourceDraft)?.SetAll(true);
    private void ClearAll(object? sender, RoutedEventArgs args) => (DataContext as MapResourceDraft)?.SetAll(false);

    private void StartDrag(object? sender, PointerPressedEventArgs args)
    {
        if (pointer != null || sender is not Border handle || !args.GetCurrentPoint(handle).Properties.IsLeftButtonPressed ||
            this.FindAncestorOfType<ScrollViewer>() is not { } parent) return;
        viewer = parent;
        grip = handle;
        pointer = args.Pointer;
        position = args.GetPosition(parent);
        handle.Classes.Add("dragging");
        pointer.Capture(handle);
        args.Handled = true;
        UpdateDrop(false);
    }

    private void MoveDrag(object? sender, PointerEventArgs args)
    {
        if (args.Pointer != pointer || viewer == null) return;
        position = args.GetPosition(viewer);
        UpdateDrop(false);
        args.Handled = true;
    }

    private void UpdateDrop(bool tick)
    {
        if (viewer == null) return;
        // 用视口坐标跟踪指针，滚动后按实际行高重新计算插入位置。
        double step = position.Y < 36 ? -14 : position.Y > viewer.Viewport.Height - 36 ? 14 : 0;
        if (step == 0) scroll.Stop();
        else if (!scroll.IsEnabled) scroll.Start();
        if (tick) viewer.Offset = viewer.Offset.WithY(viewer.Offset.Y + step);
        var point = viewer.TranslatePoint(position, ChapterList);
        if (point == null) return;
        gap = 0;
        double y = 0;
        while (gap < ChapterList.ItemCount && ChapterList.ContainerFromIndex(gap) is { } row)
        {
            if (point.Value.Y < row.Bounds.Center.Y) break;
            y = row.Bounds.Bottom;
            gap++;
        }
        linePosition.Y = Math.Clamp(y - 1, 0, Math.Max(0, ChapterList.Bounds.Height - 2));
        InsertionLine.IsVisible = true;
    }

    private void EndDrag(object? sender, PointerReleasedEventArgs args)
    {
        if (args.Pointer != pointer || viewer == null) return;
        position = args.GetPosition(viewer);
        UpdateDrop(false);
        var choice = grip?.DataContext as MapPackChoice;
        var inside = new Rect(viewer.Bounds.Size).Contains(position);
        ClearDrag();
        args.Handled = true;
        if (inside && choice != null && DataContext is MapResourceDraft draft) draft.InsertAt(choice, gap);
    }

    private void CancelDrag(object? sender, PointerCaptureLostEventArgs args)
    {
        if (sender == grip) ClearDrag();
    }

    private void ClearDrag()
    {
        var captured = pointer?.Captured == grip ? pointer : null;
        grip?.Classes.Remove("dragging");
        grip = null;
        pointer = null;
        viewer = null;
        scroll.Stop();
        InsertionLine.IsVisible = false;
        if (captured != null) captured.Capture(null);
    }
}
