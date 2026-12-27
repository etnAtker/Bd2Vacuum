namespace Bd2Vacuum.Battle;

internal static class Targeting
{
    // 优先同列。距离相同时，先检查格号增加的方向。跳过最前排时，单人列仍命中该人。
    public static int Main(Fighter?[] grid, int width, int origin, bool skip)
    {
        int column = origin % width;
        for (int d = 0; d < width; d++)
        {
            int cell = Find(column + d);
            if (cell < 0 && d != 0) cell = Find(column - d);
            if (cell >= 0) return cell;
        }
        throw new InvalidOperationException("没有存活的敌人");

        int Find(int x)
        {
            if (x < 0 || x >= width) return -1;
            int first = -1;
            for (int i = x; i < grid.Length; i += width)
            {
                if (grid[i] is not { Hp: > 0 }) continue;
                if (!skip || first >= 0) return i;
                first = i;
            }
            return first;
        }
    }

    public static int[] Area(Rules rules, int cell, int range, int radius)
    {
        var cells = new List<int> { cell };
        void Add(int dx, int dy)
        {
            int x = cell % rules.Width + dx;
            int y = cell / rules.Width + dy;
            if (x >= 0 && x < rules.Width && y >= 0 && y < rules.Cells / rules.Width)
                cells.Add(y * rules.Width + x);
        }
        switch (range)
        {
            case 0: break;
            case 1:
                for (int i = 1; i <= radius; i++) Add(0, i);
                break;
            case 2:
                for (int i = 1; i <= radius; i++) { Add(i, 0); Add(-i, 0); }
                break;
            case 3:
                for (int i = 1; i <= radius; i++) { Add(0, i); Add(0, -i); }
                break;
            case 6:
                return Enumerable.Range(0, rules.Cells).ToArray();
            case 7:
            case 8:
                for (int i = 1; i <= radius; i++) Add(range == 7 ? -i : i, 0);
                break;
            case 9:
            case 10:
                for (int i = 1; i <= radius; i++) Add(range == 9 ? -i : i, i);
                break;
            case 11:
                for (int i = 1; i <= radius; i++) Add(0, -i);
                break;
            case 4:
                for (int i = 1; i <= radius; i++) { Add(i, 0); Add(-i, 0); Add(0, i); Add(0, -i); }
                break;
            case 12:
                Add(1, 0); Add(-1, 0); Add(0, 1); Add(0, -1);
                Add(-1, 1); Add(1, 1); Add(-1, -1); Add(1, -1);
                break;
            case 14:
            case 15:
                Add(range == 14 ? -1 : 1, 1);
                for (int i = 0; i < radius; i++) Add(0, 2 - i);
                break;
            case 16:
                for (int i = 1; i <= radius; i++) Add(-i, i);
                for (int i = 1; i <= radius; i++) Add(i, i);
                break;
            case 17:
            case 18:
                Add(0, 1);
                Add(range == 17 ? -1 : 1, 0);
                break;
            case 19:
                for (int dy = 1; dy <= radius; dy++)
                    for (int dx = -dy; dx <= dy; dx++) Add(dx, dy);
                break;
            case 21:
                for (int pass = 0; pass < 2; pass++)
                    for (int dy = pass; dy <= radius; dy++)
                        for (int dx = dy - radius; dx <= radius - dy; dx++)
                            if (dx != 0 || dy != 0) Add(dx, pass == 0 ? dy : -dy);
                break;
            case 22:
                for (int pass = 0; pass < 2; pass++)
                    for (int dy = pass; dy <= 2; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                            if (dx != 0 || dy != 0) Add(dx, pass == 0 ? dy : -dy);
                break;
            case 23:
            case 24:
                int sign = range == 23 ? 1 : -1;
                for (int i = 1; i <= radius; i++) Add(sign * i, i);
                for (int i = 1; i <= radius; i++) Add(-sign * i, -i);
                break;
            case 26:
                for (int dy = 0; dy >= -1; dy--)
                    for (int dx = -radius; dx <= radius; dx++)
                        if (dx != 0) Add(dx, dy);
                break;
            case 28:
                return Enumerable.Range(0, rules.Cells).Where(i => i % 2 == 0).ToArray();
            case 27:
                cells.Clear();
                for (int offset = 0; offset < radius; offset++)
                {
                    for (int y = 0; y < rules.Cells / rules.Width; y++) Add(-offset, y);
                    if (offset > 0)
                        for (int y = 0; y < rules.Cells / rules.Width; y++) Add(offset, y);
                }
                break;
            case 25:
            case 29:
                for (int dy = 0; dy <= radius + (range == 29 ? 1 : 0); dy++)
                    for (int dx = -radius; dx <= radius; dx++)
                        if (dx != 0 || dy != 0) Add(dx, dy);
                break;
            case 13:
                for (int i = 1; i <= radius; i++)
                {
                    Add(0, i); Add(i, 0); Add(-i, 0);
                    if (i == 2) { Add(1, 1); Add(-1, 1); }
                }
                break;
            case 5:
            case 32:
                for (int i = 1; i <= radius; i++)
                {
                    Add(-i, i); Add(i, i); Add(-i, -i); Add(i, -i);
                }
                if (range == 32)
                    for (int i = 1; i <= radius; i++) { Add(0, i); Add(0, -i); }
                break;
            case 31:
                for (int dy = 1; dy <= (radius == 1 ? 3 : 4); dy++)
                {
                    if (dy % 2 == 1) { Add(-1, dy); Add(1, dy); }
                    else
                    {
                        Add(0, dy);
                        if (radius == 2) { Add(-2, dy); Add(2, dy); }
                    }
                }
                break;
            case 33:
                for (int dy = 1; dy <= 2 * radius; dy++)
                {
                    int reach = radius - Math.Abs(radius - dy);
                    for (int dx = -reach; dx <= reach; dx++) Add(dx, dy);
                }
                break;
            case 34:
                for (int i = 1; i <= 2; i++) { Add(i, 0); Add(-i, 0); }
                Add(-1, 1); Add(1, 1); Add(-1, -1); Add(1, -1);
                break;
            case 35:
            case 36:
                for (int i = 1; i <= 3; i++)
                {
                    Add(0, i);
                    if (range == 35 && i == 1) continue;
                    int x = range == 35 || i == 1 ? 1 : 2;
                    Add(-x, i); Add(x, i);
                }
                break;
            default: throw new NotSupportedException($"未支持攻击范围 {range}");
        }
        return cells.ToArray();
    }

    public static int Push(Fighter?[] grid, int width, int cell, Move move)
    {
        if (grid[cell]!.ImmuneTo(move.Damage)) return cell;
        int to = Landing(grid, width, cell, move.Direction, move.Distance, out var collision);
        return collision == null ? to : throw new CollisionException();
    }

    public static int Landing(Fighter?[] grid, int width, int cell, int direction, int distance, out Fighter? collision)
    {
        collision = null;
        var (dx, dy) = direction switch
        {
            1 => (1, 0), 2 => (-1, 0), 3 => (0, -1), 4 => (0, 1),
            5 => (-1, 1), 6 => (1, 1), 7 => (-1, -1), 8 => (1, -1),
            _ => throw new NotSupportedException($"未知击退方向 {direction}")
        };
        for (int i = 0; i < distance; i++)
        {
            int x = cell % width + dx;
            int next = cell + dy * width + dx;
            if (x < 0 || x >= width || next < 0 || next >= grid.Length) break;
            if ((collision = grid[next]) != null) break;
            cell = next;
        }
        return cell;
    }
}
