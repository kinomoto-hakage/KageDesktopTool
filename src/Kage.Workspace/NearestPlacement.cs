namespace Kage.Workspace;

internal static class NearestPlacement
{
    // 自由空间由工作区与障碍的轴向边界切分，最近点位于这些边界或原坐标的投影上。
    internal static FolderRecord? Find(FolderRecord target, IReadOnlyList<DisplayArea> displays,
        IReadOnlyList<(FolderRecord Folder, DisplayArea Area)> occupied)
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
        IReadOnlyList<(FolderRecord Folder, DisplayArea Area)> occupied)
    {
        var bounds = FolderGeometry.For(target, screen.Scale);
        if (bounds.Width > screen.Width || bounds.Height > screen.Height) return null;
        var offsetX = target.X - bounds.X;
        var offsetY = target.Y - bounds.Y;
        var left = screen.X + offsetX;
        var top = screen.Y + offsetY;
        var right = screen.X + screen.Width - bounds.Width + offsetX;
        var bottom = screen.Y + screen.Height - bounds.Height + offsetY;
        var xs = new List<int> { Math.Clamp(target.X, left, right), left, right };
        var ys = new List<int> { Math.Clamp(target.Y, top, bottom), top, bottom };
        foreach (var (folder, area) in occupied)
        {
            var obstacle = FolderGeometry.For(folder, area.Scale);
            xs.AddRange([obstacle.X - bounds.Width + offsetX, obstacle.X + obstacle.Width + offsetX]);
            ys.AddRange([obstacle.Y - bounds.Height + offsetY, obstacle.Y + obstacle.Height + offsetY]);
        }
        return (from y in ys.Distinct().Where(y => y >= top && y <= bottom)
                from x in xs.Distinct().Where(x => x >= left && x <= right)
                let candidate = target with { X = x, Y = y }
                where HeaderLayout.Fits(candidate, screen, [screen], occupied)
                orderby Distance(x, y, target), y, x
                select candidate).FirstOrDefault();
    }

    private static double Distance(int x, int y, FolderRecord target)
        => Math.Pow((double)x - target.X, 2) + Math.Pow((double)y - target.Y, 2);
}
