namespace Kage.Workspace;

internal static class NearestPlacement
{
    // 对角路径逐像素检查。每轴首次受阻后，本次输入仍允许未受阻的轴继续移动。
    internal static T ResizeAlongPath<T>(T current, int dx, int dy, Func<T, int, int, T?> advance) where T : class
    {
        var steps = Math.Max(Math.Abs(dx), Math.Abs(dy));
        var stopX = dx == 0;
        var stopY = dy == 0;
        for (var step = 1; step <= steps && (!stopX || !stopY); step++)
        {
            var x = stopX ? 0 : (int)Math.Round((double)dx * step / steps) - (int)Math.Round((double)dx * (step - 1) / steps);
            var y = stopY ? 0 : (int)Math.Round((double)dy * step / steps) - (int)Math.Round((double)dy * (step - 1) / steps);
            if (x != 0)
            {
                var next = advance(current, x, 0);
                if (next == null) stopX = true;
                else current = next;
            }
            if (y != 0)
            {
                var next = advance(current, 0, y);
                if (next == null) stopY = true;
                else current = next;
            }
        }
        return current;
    }

    // 自由空间由工作区与障碍的轴向边界切分，最近点位于这些边界或原坐标的投影上。
    internal static FolderRecord? Find(FolderRecord target, IReadOnlyList<DisplayArea> displays,
        IReadOnlyList<DisplayBounds> occupied)
    {
        var preferred = displays.FirstOrDefault(d => target.X >= d.X && target.Y >= d.Y
            && target.X < (long)d.X + d.Width && target.Y < (long)d.Y + d.Height) ?? HeaderLayout.DisplayFor(target, displays);
        foreach (var screen in displays.OrderBy(d => d == preferred ? 0 : 1)
            .ThenBy(d => Distance(Math.Clamp(target.X, d.X, d.X + d.Width - 1),
                Math.Clamp(target.Y, d.Y, d.Y + d.Height - 1), target)).ThenBy(d => d.Y).ThenBy(d => d.X))
        {
            var candidate = OnScreen(target, screen, occupied);
            if (candidate != null) return candidate;
        }
        return null;
    }

    internal static FolderRecord? OnScreen(FolderRecord target, DisplayArea screen,
        IReadOnlyList<DisplayBounds> occupied)
    {
        var bounds = FolderGeometry.For(target, screen.Scale);
        var placed = OnScreen(new DisplayBounds(bounds.X, bounds.Y, bounds.Width, bounds.Height), screen, occupied);
        return placed == null ? null : target with { X = placed.X + target.X - bounds.X, Y = placed.Y + target.Y - bounds.Y };
    }

    internal static DisplayBounds FolderBounds(FolderRecord folder, double scale)
    {
        var bounds = FolderGeometry.For(folder, scale);
        return new(bounds.X, bounds.Y, bounds.Width, bounds.Height);
    }

    internal static bool Fits(DisplayBounds bounds, DisplayArea area, IReadOnlyList<DisplayBounds> occupied)
        => bounds.Width > 0 && bounds.Height > 0 && bounds.X >= area.X && bounds.Y >= area.Y
            && (long)bounds.X + bounds.Width <= (long)area.X + area.Width
            && (long)bounds.Y + bounds.Height <= (long)area.Y + area.Height
            && occupied.All(other => (long)bounds.X + bounds.Width <= other.X || bounds.X >= (long)other.X + other.Width
                || (long)bounds.Y + bounds.Height <= other.Y || bounds.Y >= (long)other.Y + other.Height);

    internal static DisplayBounds? OnScreen(DisplayBounds bounds, DisplayArea screen, IReadOnlyList<DisplayBounds> occupied,
        bool lockHorizontal = false)
    {
        if (bounds.Width > screen.Width || bounds.Height > screen.Height) return null;
        var left = screen.X;
        var top = screen.Y;
        var right = screen.X + screen.Width - bounds.Width;
        var bottom = screen.Y + screen.Height - bounds.Height;
        var xs = new List<int> { Math.Clamp(bounds.X, left, right), left, right };
        var ys = new List<int> { Math.Clamp(bounds.Y, top, bottom), top, bottom };
        foreach (var obstacle in occupied)
        {
            xs.AddRange([obstacle.X - bounds.Width, obstacle.X + obstacle.Width]);
            ys.AddRange([obstacle.Y - bounds.Height, obstacle.Y + obstacle.Height]);
        }
        return (from y in ys.Distinct().Where(y => y >= top && y <= bottom)
                from x in lockHorizontal ? [bounds.X] : xs.Distinct().Where(x => x >= left && x <= right)
                let candidate = bounds with { X = x, Y = y }
                where Fits(candidate, screen, occupied)
                orderby Distance(x, y, bounds.X, bounds.Y), y, x
                select candidate).FirstOrDefault();
    }

    private static double Distance(int x, int y, FolderRecord target)
        => Distance(x, y, target.X, target.Y);

    private static double Distance(int x, int y, int targetX, int targetY)
        => Math.Pow((double)x - targetX, 2) + Math.Pow((double)y - targetY, 2);
}
