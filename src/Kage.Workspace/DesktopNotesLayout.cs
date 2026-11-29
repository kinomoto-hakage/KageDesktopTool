namespace Kage.Workspace;

public sealed partial class DesktopWorkspace
{
    private volatile bool notesLayoutEnabled;
    private NotesPlacement? summonedNotes;
    private volatile NotesLayoutInteraction? activeNotesLayout;
    private NotesLayoutState? CurrentNotesLayout => !notesLayoutEnabled || state.NotesArea == null ? null
        : state.NotesLayout ?? (notesDocument == null ? null : InitialNotesLayout());

    public Task<OperationResult> EnableNotesLayoutAsync() => Run(() =>
    {
        if (state.NotesArea == null || notesDocument == null) return Locked();
        if (notesLayoutEnabled && snapshot.NotesLayout != null) return new(Outcome.Success, "便签布局已启用。");
        var layout = state.NotesLayout ?? InitialNotesLayout();
        notesLayoutEnabled = true;
        if (!blocked)
        {
            try { StoreNotesLayout(layout); }
            catch { notesLayoutEnabled = false; throw; }
        }
        PublishNotesLayout(layout);
        return new(Outcome.Success, "便签布局已加载。");
    }, preserveLayout: true);

    public Task<OperationResult> ShowNotesAsync() => Run(() =>
    {
        if (snapshot.NotesLayout is not { } shown) return Locked();
        if (shown.Panel != null) return new(Outcome.Success, "便签区已展示。");
        if (shown.Pinned) return NoNotesSpace();
        if (CurrentNotesLayout is not { } layout) return Locked();
        var area = shown.Bookmark?.Display ?? PreferredNotesDisplay(layout);
        if (area == null) return NoNotesSpace();
        var bounds = NotesLayoutMetrics.Bounds(layout.X, shown.Bookmark?.Bounds.Y ?? layout.BookmarkY, layout.Width, layout.Height, area);
        var x = shown.Side == NotesSide.Left
            ? shown.Bookmark?.Bounds is { } left ? left.X + left.Width : area.X
            : (shown.Bookmark?.Bounds.X ?? area.X + area.Width) - bounds.Width;
        var placed = NearestPlacement.OnScreen(bounds with { X = x }, area, [.. FolderOccupancy(), .. shown.Occupied]);
        if (placed == null) return NoNotesSpace();
        summonedNotes = new(placed, area, layout.Width, layout.Height, layout.ListWidth);
        PublishNotesLayout(layout);
        return new(Outcome.Success, "便签区已展开。");
    }, preserveLayout: true);

    public Task<OperationResult> HideNotesAsync() => Run(() =>
    {
        if (snapshot.NotesLayout is not { Pinned: false }) return new(Outcome.Cancelled, "固定便签区保持显示。");
        CancelNotesLayout();
        summonedNotes = null;
        if (CurrentNotesLayout is { } layout) PublishNotesLayout(layout);
        return new(Outcome.Success, "便签区已收纳。");
    }, preserveLayout: true);

    public Task<OperationResult> SetNotesPinnedAsync(bool pinned) => Run(() =>
    {
        if (blocked || state.NotesLayout is not { } layout || snapshot.NotesLayout?.Panel is not { } panel) return Locked();
        if (pinned == layout.Pinned) return new(Outcome.Success, "固定状态未改变。");
        var bounds = panel.Bounds;
        var area = panel.Display;
        var side = layout.Side ?? (2L * (bounds.X - area.X) + bounds.Width <= area.Width ? NotesSide.Left : NotesSide.Right);
        var changed = AtPanel(layout, panel) with
        {
            Pinned = pinned, Side = side,
            BookmarkY = layout.Side == null || layout.Display?.Find(displays) != area ? bounds.Y : layout.BookmarkY
        };
        if (!pinned)
        {
            var bookmark = PlaceBookmark(changed, area, FolderOccupancy().ToArray());
            if (bookmark == null) return new(Outcome.Failed, "这侧没有书签空位，可切换收纳侧或腾出空间后重试。");
            changed = changed with { BookmarkY = bookmark.Bounds.Y };
        }
        StoreNotesLayout(changed);
        CancelNotesLayout();
        summonedNotes = null;
        PublishNotesLayout(changed);
        return new(Outcome.Success, pinned ? "便签区已固定。" : "便签区已收纳。");
    });

    public Task<OperationResult> SwitchNotesSideAsync() => Run(() =>
    {
        if (blocked || state.NotesLayout is not { } layout || snapshot.NotesLayout is not { } shown) return Locked();
        var area = shown.Bookmark?.Display ?? shown.Panel?.Display ?? PreferredNotesDisplay(layout);
        if (area == null) return NoNotesSpace();
        var currentSide = layout.Side ?? (shown.Panel is { } current
            && 2L * (current.Bounds.X - area.X) + current.Bounds.Width > area.Width ? NotesSide.Right : NotesSide.Left);
        var changed = layout with { Side = currentSide == NotesSide.Left ? NotesSide.Right : NotesSide.Left };
        if (!layout.Pinned)
        {
            var occupied = FolderOccupancy().ToList();
            if (shown.Panel != null) occupied.Add(shown.Panel.Bounds);
            var bookmark = PlaceBookmark(changed, area, occupied);
            if (bookmark == null) return new(Outcome.Failed, "另一侧没有书签空位，已保留当前位置。");
            changed = AtBookmark(changed, bookmark);
        }
        StoreNotesLayout(changed);
        CancelNotesLayout();
        PublishNotesLayout(changed);
        return new(Outcome.Success, changed.Side == NotesSide.Left ? "收纳侧为左侧。" : "收纳侧为右侧。");
    });

    public NotesLayoutInteraction? BeginNotesLayout(NotesLayoutGesture gesture, ResizeEdges edges = ResizeEdges.None)
    {
        var current = snapshot;
        if (current.RecoveryRequired || current.RootMigration != null || current.NotesLayout is not { } shown
            || activeLayout is { Closed: false }) return null;
        var surface = gesture == NotesLayoutGesture.Bookmark ? shown.Bookmark : shown.Panel;
        if (surface == null) return null;
        if (gesture == NotesLayoutGesture.Resize && (edges == ResizeEdges.None
            || (edges & (ResizeEdges.Left | ResizeEdges.Right)) == (ResizeEdges.Left | ResizeEdges.Right)
            || (edges & (ResizeEdges.Top | ResizeEdges.Bottom)) == (ResizeEdges.Top | ResizeEdges.Bottom))) return null;
        CancelNotesLayout();
        return activeNotesLayout = new(gesture, edges, surface, displays, NotesObstacles(current, gesture));
    }

    public Task<OperationResult> CommitNotesLayoutAsync(NotesLayoutInteraction interaction) => Run(() =>
    {
        if (!ReferenceEquals(activeNotesLayout, interaction) || interaction.Closed) return new(Outcome.Cancelled, "便签布局输入已取消。");
        CancelNotesLayout();
        if (blocked || state.NotesLayout is not { } layout || snapshot.NotesLayout is not { } shown) return Locked();
        var bookmark = interaction.Gesture == NotesLayoutGesture.Bookmark;
        var occupied = NotesObstacles(snapshot, interaction.Gesture);
        if (!displays.SequenceEqual(interaction.Displays) || !occupied.SequenceEqual(interaction.Obstacles)
            || interaction.Original != (bookmark ? shown.Bookmark : shown.Panel))
            return new(Outcome.Cancelled, "显示环境或占位已变更，已恢复上次布局。");
        var preview = interaction.Preview;
        if (interaction.Gesture == NotesLayoutGesture.Move)
        {
            if (interaction.DropDisplay is not { } drop || NearestPlacement.OnScreen(preview.Bounds, drop, occupied) is not { } placed)
                return new(Outcome.Failed, "目标屏幕没有便签空位，已恢复上次位置。");
            preview = preview with { Display = drop, Bounds = placed };
        }
        if (preview == interaction.Original) return new(Outcome.Success, "便签布局未改变。");
        var changed = bookmark ? AtBookmark(layout, preview)
            : layout.Pinned ? AtPanel(layout, preview)
            : layout with { X = preview.Bounds.X, Y = preview.Bounds.Y, Width = preview.Width, Height = preview.Height, ListWidth = preview.ListWidth };
        StoreNotesLayout(changed);
        if (!bookmark && !layout.Pinned) summonedNotes = preview;
        PublishNotesLayout(changed);
        return new(Outcome.Success, "便签布局已保存。");
    }, preserveLayout: true);

    private void CancelNotesLayout()
    {
        activeNotesLayout?.Cancel();
        activeNotesLayout = null;
    }

    private void StoreNotesLayout(NotesLayoutState layout)
    {
        if (layout == state.NotesLayout) return;
        var next = state with { NotesLayout = layout };
        store.Save(next);
        state = next;
    }

    private NotesLayoutState InitialNotesLayout()
    {
        var area = displays.FirstOrDefault(d => (d.MonitorBounds?.X ?? d.X) == 0 && (d.MonitorBounds?.Y ?? d.Y) == 0)
            ?? displays.FirstOrDefault();
        if (area == null) return new(true, null, 0, 0, 720, 500, 226, null, 0);
        var bounds = NotesLayoutMetrics.Bounds(area.X, area.Y, 720, 500, area);
        var x = area.X + (area.Width - bounds.Width) / 2;
        var y = area.Y + (area.Height - bounds.Height) / 2;
        return new(true, NotesDisplay.For(area), x, y, 720, 500, 226, null, y);
    }

    private DisplayArea? PreferredNotesDisplay(NotesLayoutState layout) => layout.Display?.Find(displays)
        ?? displays.FirstOrDefault(area => area.ContainsPointer(layout.X, layout.Y))
        ?? OrderedNotesDisplays(layout).FirstOrDefault();

    private IEnumerable<DisplayArea> OrderedNotesDisplays(NotesLayoutState layout)
        => displays.OrderBy(area => area == layout.Display?.Find(displays) ? 0 : 1)
            .ThenBy(area => Math.Pow((double)Math.Clamp(layout.X, area.X, area.X + area.Width - 1) - layout.X, 2)
                + Math.Pow((double)Math.Clamp(layout.Y, area.Y, area.Y + area.Height - 1) - layout.Y, 2))
            .ThenBy(area => area.Y).ThenBy(area => area.X);

    private NotesLayoutSnapshot ResolveNotesLayout(NotesLayoutState layout, IReadOnlyList<DisplayBounds> occupied)
    {
        if (layout.Pinned)
        {
            foreach (var area in OrderedNotesDisplays(layout))
            {
                var bounds = NotesLayoutMetrics.Bounds(layout.X, layout.Y, layout.Width, layout.Height, area);
                var placed = NearestPlacement.OnScreen(bounds, area, occupied);
                if (placed != null)
                    return new(true, layout.Side, new(placed, area, layout.Width, layout.Height, layout.ListWidth), null);
            }
            return new(true, layout.Side, null, null, NoNotesSpace().Message);
        }
        var savedDisplay = layout.Display?.Find(displays);
        var candidates = savedDisplay != null ? [savedDisplay] : OrderedNotesDisplays(layout);
        var panel = summonedNotes;
        if (panel != null && (!displays.Contains(panel.Display) || !NearestPlacement.Fits(panel.Bounds, panel.Display, occupied)))
        {
            // 先恢复书签，再在当前显示器或拔屏后的书签屏恢复仍持有编辑器的面板。
            var returnedBookmark = candidates.Select(area => PlaceBookmark(layout, area, occupied)).FirstOrDefault(place => place != null);
            var target = NotesDisplay.For(panel.Display).Find(displays) ?? returnedBookmark?.Display ?? PreferredNotesDisplay(layout);
            var avoid = returnedBookmark == null ? occupied : [.. occupied, returnedBookmark.Bounds];
            var bounds = target == null ? null : NearestPlacement.OnScreen(
                NotesLayoutMetrics.Bounds(panel.Bounds.X, panel.Bounds.Y, panel.Width, panel.Height, target), target, avoid);
            if (bounds == null) panel = null;
            else summonedNotes = panel = panel with { Bounds = bounds, Display = target! };
        }
        IReadOnlyList<DisplayBounds> bookmarkObstacles = panel == null ? occupied : [.. occupied, panel.Bounds];
        var bookmark = candidates.Select(area => PlaceBookmark(layout, area, bookmarkObstacles)).FirstOrDefault(place => place != null);
        var notice = panel == null && summonedNotes != null ? NoNotesSpace().Message
            : bookmark == null ? "当前没有书签空位，可从托盘重试。" : null;
        return new(false, layout.Side, panel, bookmark, notice);
    }

    private static NotesPlacement? PlaceBookmark(NotesLayoutState layout, DisplayArea area, IReadOnlyList<DisplayBounds> occupied)
    {
        var bounds = NotesLayoutMetrics.Bounds(area.X, layout.BookmarkY, NotesLayoutMetrics.BookmarkWidth, NotesLayoutMetrics.BookmarkHeight, area);
        if (layout.Side == NotesSide.Right) bounds = bounds with { X = area.X + area.Width - bounds.Width };
        var placed = NearestPlacement.OnScreen(bounds, area, occupied, lockHorizontal: true);
        return placed == null ? null : new(placed, area, NotesLayoutMetrics.BookmarkWidth, NotesLayoutMetrics.BookmarkHeight, 0);
    }

    private static NotesLayoutState AtPanel(NotesLayoutState layout, NotesPlacement panel)
        => layout with { Display = NotesDisplay.For(panel.Display), X = panel.Bounds.X, Y = panel.Bounds.Y,
            Width = panel.Width, Height = panel.Height, ListWidth = panel.ListWidth };

    private static NotesLayoutState AtBookmark(NotesLayoutState layout, NotesPlacement bookmark)
        => layout with { Display = NotesDisplay.For(bookmark.Display), BookmarkY = bookmark.Bounds.Y };

    private static OperationResult NoNotesSpace() => new(Outcome.Failed, "当前屏幕没有便签区空位，内容和布局已保留；腾出空间后可从书签或托盘重试。");

    private IEnumerable<DisplayBounds> FolderOccupancy()
        => HeaderLayout.Occupied(snapshot.Folders, Guid.Empty);

    private DisplayBounds[] NotesObstacles(WorkspaceSnapshot current, NotesLayoutGesture gesture)
    {
        var other = gesture == NotesLayoutGesture.Bookmark ? current.NotesLayout?.Panel : current.NotesLayout?.Bookmark;
        return other == null ? [.. HeaderLayout.Occupied(current.Folders, Guid.Empty)]
            : [.. HeaderLayout.Occupied(current.Folders, Guid.Empty), other.Bounds];
    }

    private DisplayBounds[] FolderObstacles(Guid target, IEnumerable<FolderSnapshot>? folders = null)
        => [.. HeaderLayout.Occupied(folders ?? snapshot.Folders, target), .. (snapshot.NotesLayout?.Occupied ?? [])];

    private void PublishNotesLayout(NotesLayoutState layout)
        => snapshot = snapshot with { NotesLayout = ResolveNotesLayout(layout, FolderOccupancy().ToArray()) };
}
