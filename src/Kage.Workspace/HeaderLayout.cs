namespace Kage.Workspace;

internal static class HeaderLayout
{
    internal static int Width(FolderRecord folder, DisplayArea area) => FolderGeometry.For(folder, area.Scale).Width;
    internal static int Height(FolderRecord folder, DisplayArea area) => FolderGeometry.For(folder, area.Scale).Height;

    internal static DisplayBounds[] Occupied(IEnumerable<FolderSnapshot> folders, Guid target)
        => folders.Where(folder => folder.Visible && folder.Folder.Id != target)
            .Select(folder => NearestPlacement.FolderBounds(folder.Folder, folder.DisplayScale)).ToArray();

    internal static DisplayArea? Available(FolderRecord folder, IReadOnlyList<DisplayArea> displays, IReadOnlyList<DisplayBounds> occupied)
    {
        var area = DisplayFor(folder, displays);
        return area != null && Fits(folder, area, occupied) ? area : null;
    }

    internal static bool Fits(FolderRecord folder, DisplayArea area, IReadOnlyList<DisplayBounds> occupied)
        => NearestPlacement.Fits(NearestPlacement.FolderBounds(folder, area.Scale), area, occupied);

    // 优先使用物理窗口最大交叠面积对应的显示器，并核对尺寸选择。
    // 高到低 DPI 的接缝可能没有自洽解，此时稳定使用头部原点所在屏。
    internal static DisplayArea? DisplayFor(FolderRecord folder, IReadOnlyList<DisplayArea> displays)
    {
        foreach (var area in displays.OrderBy(a => a.Scale).ThenBy(a => a.X).ThenBy(a => a.Y))
        {
            var bounds = FolderGeometry.For(folder, area.Scale);
            long Intersection(DisplayArea display) => Math.Max(0, Math.Min((long)bounds.X + bounds.Width, (long)display.X + display.Width) - Math.Max(bounds.X, display.X))
                * Math.Max(0, Math.Min((long)bounds.Y + bounds.Height, (long)display.Y + display.Height) - Math.Max(bounds.Y, display.Y));
            var selected = displays.OrderByDescending(Intersection).ThenBy(a => a.X).ThenBy(a => a.Y).FirstOrDefault();
            if (selected == area && Intersection(area) > 0) return area;
        }
        return displays.Where(a => folder.X >= a.X && folder.Y >= a.Y
            && folder.X < (long)a.X + a.Width && folder.Y < (long)a.Y + a.Height)
            .OrderBy(a => a.Scale).ThenBy(a => a.X).ThenBy(a => a.Y).FirstOrDefault();
    }

    internal static FolderRecord PlaceNew(FolderRecord folder, IReadOnlyList<DisplayArea> displays, WorkspaceSnapshot current)
    {
        var occupied = Occupied(current.Folders, folder.Id);
        // 第一轮查完所有显示器，再允许头部落到便签区或书签下方。
        if (current.NotesLayout is { } notes
            && NearestPlacement.Find(folder, displays, [.. occupied, .. notes.Occupied]) is { } exposed)
            return exposed;
        return NearestPlacement.Find(folder, displays, occupied) ?? folder with { LayoutHidden = true };
    }

    internal static FolderRecord[] Place(FolderRecord[] folders, IReadOnlyList<DisplayArea> displays)
    {
        var occupied = new List<DisplayBounds>();
        var placement = new Dictionary<Guid, FolderRecord>();
        // 先占住当前仍可见的位置；屏幕外和暂未展示的记录只能使用剩余空位。
        foreach (var folder in folders.Where(f => !f.LayoutHidden))
        {
            var area = Available(folder, displays, occupied);
            if (area == null) continue;
            occupied.Add(NearestPlacement.FolderBounds(folder, area.Scale));
            placement[folder.Id] = folder;
        }
        foreach (var folder in folders.Where(f => !placement.ContainsKey(f.Id)).OrderBy(folder => folder.LayoutHidden))
        {
            // 找不到空位仍保留原记录及内容关联。
            var candidate = NearestPlacement.Find(folder, displays, occupied) ?? folder;
            var area = Available(candidate, displays, occupied);
            candidate = candidate with { LayoutHidden = area == null };
            if (area != null) occupied.Add(NearestPlacement.FolderBounds(candidate, area.Scale));
            placement[folder.Id] = candidate;
        }
        return folders.Select(folder => placement[folder.Id]).ToArray();
    }
}
