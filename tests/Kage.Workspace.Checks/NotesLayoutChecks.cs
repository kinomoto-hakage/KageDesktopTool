using Kage.Workspace;

internal static class NotesLayoutChecks
{
    internal static async Task DividerAndRollback()
    {
        using var fixture = new Fixture();
        Directory.CreateDirectory(fixture.Content);
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content });
        var store = new FailingStore(fixture.Store);
        IDesktopWorkspace workspace = new DesktopWorkspace(store, new TestStartup());
        await workspace.InitializeAsync([new(0, 0, 1500, 1050, 1.5)]);
        await workspace.OpenNotesAsync();
        Check((await workspace.EnableNotesLayoutAsync()).Succeeded, "便签布局可以初始化");
        var original = workspace.Snapshot.NotesLayout!.Panel!;
        Check(original.Bounds is { Width: 1080, Height: 750 } && original.ListWidth == 226, "150% 初始外框和列表宽度");
        var resize = workspace.BeginNotesLayout(NotesLayoutGesture.Resize, ResizeEdges.Left)!;
        resize.Update(800, 0);
        Check(resize.Preview.Bounds.Width == 780 && resize.Preview.Bounds.X + 780 == original.Bounds.X + 1080
            && resize.Preview.ListWidth == 226, "向右收窄固定右边和列表，止于 520 DIP");
        Check((await workspace.CommitNotesLayoutAsync(resize)).Succeeded, "外框保存");
        var resized = workspace.Snapshot.NotesLayout.Panel!;
        var divider = workspace.BeginNotesLayout(NotesLayoutGesture.Divider)!;
        divider.SetListWidth(160);
        Check(divider.Preview.Bounds == resized.Bounds, "分隔线不改变外框");
        store.FailOnSave = store.Saves + 1;
        Check(!(await workspace.CommitNotesLayoutAsync(divider)).Succeeded
            && workspace.Snapshot.NotesLayout.Panel == resized, "保存失败整体回退");
        store.FailOnSave = -1;
        divider = workspace.BeginNotesLayout(NotesLayoutGesture.Divider)!;
        divider.SetListWidth(160);
        Check((await workspace.CommitNotesLayoutAsync(divider)).Succeeded, "列表宽可重试");
        resize = workspace.BeginNotesLayout(NotesLayoutGesture.Resize, ResizeEdges.Right)!;
        resize.Update(-500, 0);
        Check(resize.Preview.Bounds.Width == 705, "列表收窄后外框可到 470 DIP");
    }

    internal static async Task OverlayAndRestart()
    {
        using var fixture = new Fixture();
        var folder = new FolderRecord(Guid.NewGuid(), "铺满主屏", 0, 0, HeaderWidth: 1100, BodyHeight: 752, Expanded: true);
        Directory.CreateDirectory(Path.Combine(fixture.Content, folder.Name));
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [folder] });
        DisplayArea[] areas = [new(0, 0, 1100, 800), new(1100, 0, 1400, 900)];
        var store = new FailingStore(fixture.Store);
        IDesktopWorkspace workspace = new DesktopWorkspace(store, new TestStartup());
        await workspace.InitializeAsync(areas, enableNotesLayout: true);
        await workspace.OpenNotesAsync();
        await workspace.EnableNotesLayoutAsync();
        await workspace.CreateNoteAsync();
        var selected = workspace.Notes!.SelectedId;
        Check(workspace.Snapshot.Folders.Single() is { Visible: true, Folder: { X: 0, Y: 0, Expanded: true } }
            && workspace.Snapshot.NotesLayout is { Pinned: true, Panel: { ListWidth: 226, Bounds: { X: 190, Y: 150, Width: 720, Height: 500 } } },
            "主屏被 Folder 占满时仍在主屏居中固定，不移到空闲副屏");

        var move = workspace.BeginNotesLayout(NotesLayoutGesture.Move)!;
        move.Update(-80, 0, 150, 160);
        Check((await workspace.CommitNotesLayoutAsync(move)).Succeeded && workspace.Snapshot.NotesLayout!.Panel!.Bounds.X == 110,
            "固定便签可在 Folder 上移动");
        var resize = workspace.BeginNotesLayout(NotesLayoutGesture.Resize, ResizeEdges.Right)!;
        resize.Update(30, 0);
        Check((await workspace.CommitNotesLayoutAsync(resize)).Succeeded && workspace.Snapshot.NotesLayout!.Panel!.Bounds.Width == 750,
            "固定便签可在 Folder 上缩放");
        Check((await workspace.SetNotesPinnedAsync(false)).Succeeded, "从靠左位置收纳");
        Check(workspace.Snapshot.NotesLayout is { Panel: null, Bookmark.Bounds: { X: 0, Width: 36, Height: 108 } }, "书签尺寸及位置");
        Check((await workspace.ShowNotesAsync()).Succeeded, "可以从同屏书签召唤");
        var summoned = workspace.Snapshot.NotesLayout!.Panel;
        Check(summoned is { Bounds.X: 36 }, "召唤从书签内边开始");
        move = workspace.BeginNotesLayout(NotesLayoutGesture.Move)!;
        move.Update(-36, 0, 50, 160);
        Check((await workspace.CommitNotesLayoutAsync(move)).Succeeded && workspace.Snapshot.NotesLayout!.Panel == summoned,
            "临时便签向书签移动时仍避让书签");
        resize = workspace.BeginNotesLayout(NotesLayoutGesture.Resize, ResizeEdges.Bottom)!;
        resize.Update(0, 50);
        Check((await workspace.CommitNotesLayoutAsync(resize)).Succeeded && workspace.Snapshot.NotesLayout!.Panel!.Bounds.Height == 550,
            "临时便签可在 Folder 上缩放");
        var resized = workspace.Snapshot.NotesLayout!.Panel!;
        Check((await workspace.SetNotesPinnedAsync(true)).Succeeded && workspace.Snapshot.NotesLayout!.Panel == resized, "固定保留召唤位置");
        Check((await workspace.SetNotesPinnedAsync(false)).Succeeded, "再次收纳");
        await workspace.ReportDesktopAvailabilityAsync(true);
        Check(workspace.SetFoldersVisible(false, () => new(Outcome.Success, "")).Succeeded, "隐藏全部 Folder");
        Check((await workspace.ShowNotesAsync()).Succeeded, "隐藏 Folder 后仍可从原侧召唤");
        Check(!workspace.Snapshot.FoldersVisible && workspace.Notes.SelectedId == selected, "便签展开不改变 Folder 可见性和选择");
        var bookmark = workspace.BeginNotesLayout(NotesLayoutGesture.Bookmark)!;
        bookmark.Update(0, 80);
        Check((await workspace.CommitNotesLayoutAsync(bookmark)).Succeeded && workspace.Snapshot.NotesLayout!.Bookmark!.Bounds.Y == 230,
            "沿被 Folder 占满的边缘移动并保存书签位置");
        var beforeFailure = workspace.Snapshot.NotesLayout;
        store.FailOnSave = store.Saves + 1;
        Check(!(await workspace.SwitchNotesSideAsync()).Succeeded && workspace.Snapshot.NotesLayout == beforeFailure,
            "换侧保存失败后书签和临时便签一起保留");
        store.FailOnSave = -1;
        var beforeSwitch = workspace.Snapshot.NotesLayout!.Panel;
        Check((await workspace.SwitchNotesSideAsync()).Succeeded
            && workspace.Snapshot.NotesLayout is { Side: NotesSide.Right, Bookmark.Bounds: { X: 1064, Y: 230 } }
            && workspace.Snapshot.NotesLayout.Panel == beforeSwitch, "临时展开时可换到另一处有 Folder 的侧边");
        move = workspace.BeginNotesLayout(NotesLayoutGesture.Move)!;
        move.Update(600, 0, 820, 200);
        Check((await workspace.CommitNotesLayoutAsync(move)).Succeeded && workspace.Snapshot.NotesLayout!.Panel!.Bounds.X == 314,
            "临时面板移动到右侧 Folder 上方时与右书签紧贴");
        var beforeShow = workspace.Snapshot.NotesLayout;
        Check(workspace.SetFoldersVisible(true, () => new(Outcome.Success, "")).Succeeded
            && workspace.Snapshot.NotesLayout == beforeShow && workspace.Snapshot.Folders.Single().Folder == folder,
            "重新显示后 Folder 原位不动，便签及书签不变");
        var bookmarkBounds = workspace.Snapshot.NotesLayout!.Bookmark!.Bounds;
        workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        await workspace.InitializeAsync(areas, enableNotesLayout: true);
        await workspace.OpenNotesAsync();
        await workspace.EnableNotesLayoutAsync();
        Check(workspace.Snapshot.NotesLayout is { Panel: null, Bookmark: { } reopened }
            && reopened.Bounds == bookmarkBounds && workspace.Notes!.SelectedId == selected, "重启恢复书签和选择，临时面板不恢复");
    }

    internal static async Task OverlayDrops()
    {
        using var fixture = new Fixture();
        var folder = new FolderRecord(Guid.NewGuid(), "接收", HeaderWidth: 1100, BodyHeight: 752, Expanded: true);
        var directory = Directory.CreateDirectory(Path.Combine(fixture.Content, folder.Name)).FullName;
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [folder] });
        IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        await workspace.InitializeAsync([new(0, 0, 1100, 800)]);
        await workspace.OpenNotesAsync();
        await workspace.EnableNotesLayoutAsync();
        var source = Path.Combine(fixture.Home, "测试.txt");
        var moved = Path.Combine(directory, "测试.txt");
        File.WriteAllText(source, "隔离投递");

        await Drop(550, 400);
        Check((await workspace.SetNotesPinnedAsync(false)).Succeeded, "收纳便签以检查书签落点");
        await Drop(35, 160);
        Check((await workspace.ShowNotesAsync()).Succeeded, "展开临时便签以检查正文落点");
        await Drop(36, 160);
        Check(File.ReadAllText(source) == "隔离投递" && !File.Exists(moved) && workspace.Snapshot.Folders.Single().FileCount == 0,
            "固定面板、书签和临时面板的重叠区均不向下投递");
        await Drop(756, 160);
        Check(!File.Exists(source) && File.ReadAllText(moved) == "隔离投递" && workspace.Snapshot.Folders.Single().FileCount == 1,
            "紧贴面板右缘的露出像素可移入");
        await workspace.MoveAsync([moved], MoveTarget.Directory(fixture.Home));
        Check(File.ReadAllText(source) == "隔离投递" && !File.Exists(moved) && workspace.Snapshot.Folders.Single().FileCount == 0,
            "移出后原路径和计数同步恢复");

        async Task Drop(int x, int y)
        {
            if (workspace.Snapshot.FolderDropTarget(folder.Id, x, y) is { } target)
                await workspace.MoveAsync([source], target);
        }
    }

    internal static async Task ResizeDirectionsAndDisplayChange()
    {
        using var fixture = new Fixture();
        Directory.CreateDirectory(fixture.Content);
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content });
        IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        DisplayArea[] areas = [new(-800, 0, 1800, 1200, 1.5) { DeviceName = "隔离屏" }];
        await workspace.InitializeAsync(areas);
        await workspace.OpenNotesAsync();
        await workspace.EnableNotesLayoutAsync();
        var original = workspace.Snapshot.NotesLayout!.Panel!;
        var directions = new[]
        {
            ResizeEdges.Left, ResizeEdges.Right, ResizeEdges.Top, ResizeEdges.Bottom,
            ResizeEdges.Top | ResizeEdges.Left, ResizeEdges.Top | ResizeEdges.Right,
            ResizeEdges.Bottom | ResizeEdges.Left, ResizeEdges.Bottom | ResizeEdges.Right
        };
        foreach (var edges in directions)
        {
            var edit = workspace.BeginNotesLayout(NotesLayoutGesture.Resize, edges)!;
            edit.Update(edges.HasFlag(ResizeEdges.Left) ? -30 : 30, edges.HasFlag(ResizeEdges.Top) ? -45 : 45);
            var preview = edit.Preview.Bounds;
            var before = original.Bounds;
            Check(preview.X + preview.Width == before.X + before.Width + (edges.HasFlag(ResizeEdges.Right) ? 30 : 0)
                && preview.X == before.X - (edges.HasFlag(ResizeEdges.Left) ? 30 : 0)
                && preview.Y + preview.Height == before.Y + before.Height + (edges.HasFlag(ResizeEdges.Bottom) ? 45 : 0)
                && preview.Y == before.Y - (edges.HasFlag(ResizeEdges.Top) ? 45 : 0), "每方向固定其余物理边界");
            edit.Cancel();
            Check(!(await workspace.CommitNotesLayoutAsync(edit)).Succeeded && workspace.Snapshot.NotesLayout.Panel == original, "取消保留完整面板");
        }
        var interrupted = workspace.BeginNotesLayout(NotesLayoutGesture.Resize, ResizeEdges.Left)!;
        interrupted.Update(-30, 0);
        await workspace.RefreshAsync([areas[0] with { Scale = 2 }]);
        Check(interrupted.Closed && !(await workspace.CommitNotesLayoutAsync(interrupted)).Succeeded, "DPI 变化拒绝旧输入");
        Check(workspace.Snapshot.NotesLayout.Panel is { Bounds.Width: 1440, ListWidth: 226 }, "DPI 变化保留逻辑尺寸");
        await workspace.RefreshAsync([areas[0] with { Width = 700 }]);
        Check(workspace.Snapshot.NotesLayout is { Pinned: true, Panel: null }, "环境无位仍保留固定选择");
        await workspace.RefreshAsync(areas);
        Check(workspace.Snapshot.NotesLayout.Panel is { Bounds.Width: 1080, Bounds.Height: 750, ListWidth: 226 }, "空间恢复后会原尺寸重试");
        Check((await workspace.SetNotesPinnedAsync(false)).Succeeded && (await workspace.ShowNotesAsync()).Succeeded, "同屏召唤后保持临时展开");
        var replacement = new DisplayArea(0, -200, 1850, 1200, 1.5) { DeviceName = "更换的隔离屏" };
        await workspace.RefreshAsync([replacement]);
        Check(workspace.Snapshot.NotesLayout is { Pinned: false, Panel: { } panel, Bookmark: { } tab }
            && panel.Display == replacement && tab.Display == replacement && panel.Bounds.Width == 1080,
            "拔屏恢复在可用屏安置仍展开的编辑器和书签，保持尺寸");
        await workspace.RefreshAsync([replacement with { Width = 700 }]);
        Check(workspace.Snapshot.NotesLayout is { Pinned: false, Panel: null, Bookmark: not null, Notice: not null },
            "展开状态遇到无位环境时保留书签和空间不足提示");
        await workspace.RefreshAsync([replacement]);
        Check(workspace.Snapshot.NotesLayout is { Pinned: false, Panel.Bounds.Width: 1080, Notice: null },
            "空间恢复时自动重试之前已展开的编辑器");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal static async Task CreateFolderBesideNotes()
    {
        using var fixture = new Fixture();
        Directory.CreateDirectory(fixture.Content);
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content });
        IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        await workspace.InitializeAsync([new(0, 0, 1200, 800)], enableNotesLayout: true);
        await workspace.OpenNotesAsync();
        await workspace.EnableNotesLayoutAsync();
        var original = workspace.Snapshot.NotesLayout!.Panel!;
        var drag = workspace.BeginNotesLayout(NotesLayoutGesture.Move)!;
        drag.Update(-original.Bounds.X, -original.Bounds.Y, 0, 0);
        Check((await workspace.CommitNotesLayoutAsync(drag)).Succeeded, "便签移动至左上角");
        Check((await workspace.CreateFolderAsync("新建占位")).Succeeded, "在剩余空间创建 Folder");
        Check(workspace.Snapshot.NotesLayout.Panel is { Bounds.X: 0, Bounds.Y: 0 }
            && workspace.Snapshot.Folders.Single().Folder is { Y: 500, X: 0 }, "新建 Folder 在剩余空间紧贴，不挪动便签");
    }
}
