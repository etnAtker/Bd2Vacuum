namespace Bd2Vacuum;

internal static class ListReorder
{
    // Target 是移除原行后的下标，Gap 是移除前的插入线位置（前面有多少行）。
    public static (int Target, int Gap) Locate(int from, int count, float offset, float step)
    {
        if (from < 0 || from >= count || offset < 0 || offset >= count * step) return (-1, -1);
        int target = (int)(offset / step);
        if (target == from) return (-1, -1);
        return (target, target > from ? target + 1 : target);
    }

    // 拖动时在视口上下边缘滚动，插入线和松手落点共用滚动后的坐标。
    public static float DragScroll(float offset, float pointerY, float height, float contentHeight)
    {
        float delta = pointerY < 30 ? -6 : pointerY > height - 30 ? 6 : 0;
        return Math.Clamp(offset + delta, 0, Math.Max(0, contentHeight - height));
    }

    public static void Move<T>(List<T> rows, int from, int target)
    {
        var item = rows[from];
        rows.RemoveAt(from);
        rows.Insert(target, item);
    }
}
