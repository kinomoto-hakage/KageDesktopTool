namespace Kage.Workspace;

// 一个输入会话只处理不可变快照的几何信息。每次鼠标输入不访问目录、图标或状态文件。
public sealed class LayoutInteraction
{
    internal DesktopWorkspace Owner { get; }
    internal FolderRecord[] Original { get; }
    internal IReadOnlyList<DisplayArea> Displays => displays;
    private readonly Guid target;
    private readonly DisplayArea[] displays;
    private FolderSnapshot[] folders;
    private (int X, int Y)? anchor;
    private ResizeEdges verticalResizeEdge;
    internal bool Dragged { get; private set; }
    internal DisplayArea? DropDisplay { get; private set; }
    public bool PlacementValid { get; private set; } = true;
    public bool Closed { get; private set; }
    internal Guid Target => target;
    public IReadOnlyList<FolderSnapshot> Folders => Array.AsReadOnly(folders);

    internal LayoutInteraction(DesktopWorkspace owner, Guid id, WorkspaceSnapshot snapshot, DisplayArea[] areas)
    {
        Owner = owner;
        target = id;
        folders = snapshot.Folders.ToArray();
        Original = folders.Select(folder => folder.Folder).ToArray();
        displays = areas.ToArray();
    }

    public void BeginDrag(int screenX, int screenY) { if (!Closed) anchor = (screenX, screenY); }
    public void EndDrag() => anchor = null;
    public void Cancel() { Closed = true; anchor = null; }

    public bool DragTo(int screenX, int screenY)
    {
        if (Closed || anchor is not { } previous) return false;
        anchor = (screenX, screenY);
        Dragged = true;
        var current = folders.Single(folder => folder.Folder.Id == target).Folder;
        DropDisplay = displays.FirstOrDefault(d => d.ContainsPointer(screenX, screenY));
        var changed = current with { X = (int)Math.Clamp((long)current.X + screenX - previous.X, int.MinValue, int.MaxValue),
            Y = (int)Math.Clamp((long)current.Y + screenY - previous.Y, int.MinValue, int.MaxValue) };
        PlacementValid = DropDisplay != null && HeaderLayout.Fits(changed, DropDisplay, [DropDisplay], HeaderLayout.Occupied(folders, target, displays));
        var index = Array.FindIndex(folders, f => f.Folder.Id == target);
        folders[index] = folders[index] with { Folder = changed, DisplayScale = DropDisplay?.Scale ?? folders[index].DisplayScale };
        return changed != current;
    }

    // 兼容业务调用的展示部分远端角；真实外框输入显式传入命中的边。
    public bool ResizeBy(double widthDelta, double heightDelta)
    {
        var current = folders.Single(f => f.Folder.Id == target).Folder;
        var left = current.Expanded && current.HeaderPosition == HeaderPosition.Right;
        var top = current.Expanded && current.HeaderPosition == HeaderPosition.Bottom;
        return ResizeEdgesBy((left ? ResizeEdges.Left : ResizeEdges.Right) | (top ? ResizeEdges.Top : ResizeEdges.Bottom),
            left ? -widthDelta : widthDelta, top ? -heightDelta : heightDelta);
    }

    public bool ResizeEdgesBy(ResizeEdges edges, double horizontal, double vertical)
    {
        if (Closed || !double.IsFinite(horizontal) || !double.IsFinite(vertical) || edges == ResizeEdges.None
            || (edges & (ResizeEdges.Left | ResizeEdges.Right)) == (ResizeEdges.Left | ResizeEdges.Right)
            || (edges & (ResizeEdges.Top | ResizeEdges.Bottom)) == (ResizeEdges.Top | ResizeEdges.Bottom)) return false;
        var current = folders.Single(f => f.Folder.Id == target).Folder;
        var area = HeaderLayout.DisplayFor(current, displays);
        if (area == null) return false;
        var occupied = HeaderLayout.Occupied(folders, target, displays);
        var dx = (edges & (ResizeEdges.Left | ResizeEdges.Right)) == 0 ? 0
            : (int)Math.Round(Math.Clamp(horizontal * area.Scale, -area.Width * 2.0, area.Width * 2.0));
        var dy = (edges & (ResizeEdges.Top | ResizeEdges.Bottom)) == 0 ? 0
            : (int)Math.Round(Math.Clamp(vertical * area.Scale, -area.Height * 2.0, area.Height * 2.0));
        var steps = Math.Max(Math.Abs(dx), Math.Abs(dy));
        bool stopX = false, stopY = false;
        var original = current;
        for (var step = 1; step <= steps; step++)
        {
            var x = stopX ? 0 : (int)Math.Round((double)dx * step / steps) - (int)Math.Round((double)dx * (step - 1) / steps);
            var y = stopY ? 0 : (int)Math.Round((double)dy * step / steps) - (int)Math.Round((double)dy * (step - 1) / steps);
            // 逐物理像素扫过路径，不允许大步输入越过障碍。每轴只保留本次输入的首次阻挡。
            if (x != 0)
            {
                var next = ResizeAxis(current, edges, x, 0, area.Scale);
                if (FolderSizeLimits.Valid(next) && HeaderLayout.Fits(next, area, [area], occupied)) current = next;
                else stopX = true;
            }
            if (y != 0)
            {
                var next = ResizeAxis(current, edges, 0, y, area.Scale);
                if (FolderSizeLimits.Valid(next) && HeaderLayout.Fits(next, area, [area], occupied)) current = next;
                else stopY = true;
            }
            if (stopX && stopY) break;
        }
        var changed = current != original && Replace(current, occupied);
        if (changed && FolderGeometry.For(current, area.Scale).Height != FolderGeometry.For(original, area.Scale).Height)
            verticalResizeEdge = edges & (ResizeEdges.Top | ResizeEdges.Bottom);
        return changed;
    }

    public bool SnapRows(ContentRowMetrics metrics)
    {
        if (Closed || Dragged || verticalResizeEdge == ResizeEdges.None || metrics.Height <= 0 || metrics.Gap < 0 || metrics.FixedHeight < 0)
            return false;
        var current = folders.Single(f => f.Folder.Id == target).Folder;
        var area = HeaderLayout.DisplayFor(current, displays);
        if (!current.Expanded || area == null) return false;
        var bounds = FolderGeometry.For(current, area.Scale);
        if (bounds.Height == FolderGeometry.For(Original.Single(f => f.Id == target), area.Scale).Height) return false;
        var occupied = HeaderLayout.Occupied(folders, target, displays);
        FolderRecord? best = null;
        var distance = int.MaxValue;
        // 固定宽度与对边，候选矩形互相包含；合法终点也不会穿过中途障碍。
        for (long height = (long)metrics.FixedHeight + metrics.Height; height <= area.Height; height += (long)metrics.Height + metrics.Gap)
        {
            var delta = (int)height - bounds.Height;
            var candidate = ResizeAxis(current, verticalResizeEdge, 0,
                verticalResizeEdge == ResizeEdges.Top ? -delta : delta, area.Scale);
            var nextDistance = Math.Abs(delta);
            if (nextDistance >= distance || !FolderSizeLimits.Valid(candidate) || !HeaderLayout.Fits(candidate, area, [area], occupied)) continue;
            best = candidate;
            distance = nextDistance;
        }
        return best != null && Replace(best, occupied);
    }

    private static FolderRecord ResizeAxis(FolderRecord current, ResizeEdges edges, int dx, int dy, double scale)
    {
        var bounds = FolderGeometry.For(current, scale);
        var left = (edges & ResizeEdges.Left) != 0;
        var top = (edges & ResizeEdges.Top) != 0;
        var x = bounds.X + (left ? dx : 0);
        var y = bounds.Y + (top ? dy : 0);
        var width = bounds.Width + (left ? -dx : dx);
        var height = bounds.Height + (top ? -dy : dy);
        var changed = current;
        if (FolderGeometry.Side(current))
        {
            if (dx != 0) changed = current.Expanded
                ? changed with { HeaderWidth = (width - FolderGeometry.Pixels(current.SideHeaderWidth, scale)) / scale }
                : changed with { SideHeaderWidth = width <= FolderGeometry.Pixels(FolderSizeLimits.SideMaximum, scale)
                    ? Math.Min(width / scale, FolderSizeLimits.SideMaximum) : width / scale };
            if (dy != 0) changed = changed with { BodyHeight = height / scale };
        }
        else
        {
            if (dx != 0) changed = changed with { HeaderWidth = width / scale };
            if (dy != 0) changed = current.Expanded
                ? changed with { BodyHeight = (height - FolderGeometry.Pixels(current.HeaderHeight, scale)) / scale }
                : changed with { HeaderHeight = height <= FolderGeometry.Pixels(FolderSizeLimits.HeaderMaximum, scale)
                    ? Math.Min(height / scale, FolderSizeLimits.HeaderMaximum) : height / scale };
        }
        return changed with
        {
            X = x + (current.Expanded && current.HeaderPosition == HeaderPosition.Right ? FolderGeometry.Pixels(changed.HeaderWidth, scale) : 0),
            Y = y + (current.Expanded && current.HeaderPosition == HeaderPosition.Bottom ? FolderGeometry.Pixels(changed.BodyHeight, scale) : 0)
        };
    }

    public bool ResizeHeaderBy(double delta)
    {
        if (Closed || !double.IsFinite(delta)) return false;
        var current = folders.Single(folder => folder.Folder.Id == target).Folder;
        if (!current.Expanded) return false;
        var area = HeaderLayout.DisplayFor(current, displays);
        if (area == null) return false;
        var scale = area.Scale;
        var side = FolderGeometry.Side(current);
        var bounds = FolderGeometry.For(current, scale);
        var old = side ? current.SideHeaderWidth : current.HeaderHeight;
        var total = side ? current.SideHeaderWidth + current.HeaderWidth : current.HeaderHeight + current.BodyHeight;
        var maximum = Math.Min(side ? FolderSizeLimits.SideMaximum : FolderSizeLimits.HeaderMaximum,
            total - (side ? FolderSizeLimits.ContentWidth : FolderSizeLimits.ContentHeight));
        var thickness = Math.Clamp(old + delta, side ? FolderSizeLimits.SideMinimum : FolderSizeLimits.HeaderMinimum, maximum);
        // 头部与正文等量增减，保留逻辑总尺寸；下／右头部的物理锚点单独
        // 按共享像素边界换算，避免小数厚度累积尺寸漂移。
        var changed = side ? current with { SideHeaderWidth = thickness, HeaderWidth = total - thickness }
            : current with { HeaderHeight = thickness, BodyHeight = total - thickness };
        changed = changed with
        {
            X = bounds.X + (current.HeaderPosition == HeaderPosition.Right ? FolderGeometry.Pixels(changed.HeaderWidth, scale) : 0),
            Y = bounds.Y + (current.HeaderPosition == HeaderPosition.Bottom ? FolderGeometry.Pixels(changed.BodyHeight, scale) : 0)
        };
        return FolderSizeLimits.Valid(changed) && Replace(changed, HeaderLayout.Occupied(folders, target, displays));
    }

    private bool Replace(FolderRecord changed, IReadOnlyList<(FolderRecord Folder, DisplayArea Area)> occupied)
    {
        var area = HeaderLayout.Available(changed, displays, occupied);
        if (area == null) return false;
        var original = Original.Single(f => f.Id == target);
        var before = FolderGeometry.For(original, area.Scale);
        var after = FolderGeometry.For(changed, area.Scale);
        var thicknessUnchanged = FolderGeometry.Side(original)
            ? FolderGeometry.Pixels(original.SideHeaderWidth, area.Scale) == FolderGeometry.Pixels(changed.SideHeaderWidth, area.Scale)
            : FolderGeometry.Pixels(original.HeaderHeight, area.Scale) == FolderGeometry.Pixels(changed.HeaderHeight, area.Scale);
        if (before.X == after.X && before.Y == after.Y && before.Width == after.Width && before.Height == after.Height
            && thicknessUnchanged) changed = original;
        var index = Array.FindIndex(folders, folder => folder.Folder.Id == target);
        if (folders[index].Folder == changed) return false;
        folders = folders.Select(folder => folder.Folder.Id == target ? folder with { Folder = changed, DisplayScale = area.Scale } : folder).ToArray();
        return true;
    }
}
