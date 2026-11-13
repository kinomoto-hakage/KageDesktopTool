using Kage.Workspace;

internal static class GeometryUpgradeChecks
{
    internal static async Task TouchingAndSingleScreen()
    {
        using var fixture = new Fixture();
        var first = new FolderRecord(Guid.NewGuid(), "紧贴左侧", -600, 40);
        var second = new FolderRecord(Guid.NewGuid(), "紧贴右侧", -300, 40);
        foreach (var folder in new[] { first, second }) Directory.CreateDirectory(Path.Combine(fixture.Content, folder.Name));
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [first, second] });
        IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        await workspace.InitializeAsync([new(-900, 0, 900, 800), new(0, 0, 900, 800)]);
        Require(workspace.Snapshot.Folders.Select(f => f.Folder).SequenceEqual(new[] { first, second }), "合法零间距旧布局不重排");
        var move = workspace.BeginLayout(second.Id)!;
        move.BeginDrag(-200, 60); move.DragTo(0, 60);
        Require(move.Folders.Last().Folder.X == -100, "移动预览允许跨接缝");
        Require((await workspace.CommitLayoutAsync(move)).Succeeded, "按松手目标屏寻找落点");
        Require(workspace.Snapshot.Folders.Last().Folder.X == 0, "最终外框只占一屏，不保留跨接缝位置");
        Require(workspace.Snapshot.Folders.First().Folder == first, "不挪邻居");
    }

    internal static async Task FirstContactAndDivider()
    {
        using var fixture = new Fixture();
        var target = new FolderRecord(Guid.NewGuid(), "首次接触", 100, 100, Expanded: true);
        var obstacle = new FolderRecord(Guid.NewGuid(), "不可穿越", 500, 100);
        foreach (var folder in new[] { target, obstacle }) Directory.CreateDirectory(Path.Combine(fixture.Content, folder.Name));
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [target, obstacle] });
        IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        await workspace.InitializeAsync([new(0, 0, 2200, 1600)]);
        var edit = workspace.BeginLayout(target.Id)!;
        Require(edit.ResizeBy(1300, 60), "大步输入仍抵达首次接触，另一轴继续");
        var changed = edit.Folders.First().Folder;
        Require(changed.X == 100 && changed.Y == 100 && changed.HeaderWidth == 400 && changed.BodyHeight == 320,
            "不能穿越邻居，固定左上角，头部厚度保持");
        Require(edit.ResizeBy(-1, 0) && edit.Folders.First().Folder.HeaderWidth == 399, "受阻后立即反向");
        Require((await workspace.CommitLayoutAsync(edit)).Succeeded, "几何一次提交");
        edit = workspace.BeginLayout(target.Id)!;
        var before = FolderGeometry.For(workspace.Snapshot.Folders.First().Folder, 1);
        Require(edit.ResizeHeaderBy(12), "分隔线可在外框内调整厚度");
        var after = FolderGeometry.For(edit.Folders.First().Folder, 1);
        Require(before == after && edit.Folders.First().Folder.BodyHeight == 308, "分隔线此消彼长且整体外框不变");
    }

    internal static async Task CancelRefreshAndNoChange()
    {
        using var fixture = new Fixture();
        var store = new FailingStore(fixture.Store);
        IDesktopWorkspace workspace = new DesktopWorkspace(store, new TestStartup());
        DisplayArea[] displays = [new(0, 0, 1800, 1200)];
        await workspace.InitializeAsync(displays); await workspace.SelectRootAsync(fixture.Content); await workspace.CreateFolderAsync("事务恢复");
        var original = workspace.Snapshot.Folders.Single().Folder;
        var saves = store.Saves;
        var edit = workspace.BeginLayout(original.Id)!;
        edit.BeginDrag(original.X, original.Y); edit.DragTo(original.X, original.Y);
        Require((await workspace.CommitLayoutAsync(edit)).Succeeded && store.Saves == saves, "仅按下松开不写配置");
        edit = workspace.BeginLayout(original.Id)!;
        edit.ResizeBy(10, 0); edit.Cancel();
        Require(!(await workspace.CommitLayoutAsync(edit)).Succeeded && store.Saves == saves, "取消的会话不可再次提交");
        edit = workspace.BeginLayout(original.Id)!;
        edit.ResizeBy(20, 0);
        File.WriteAllText(Path.Combine(fixture.Content, original.Name, "刷新.txt"), "真实内容");
        await workspace.RefreshAsync(displays);
        Require(!edit.Closed && (await workspace.CommitLayoutAsync(edit)).Succeeded, "普通目录刷新不取消预览");
        Require(workspace.Snapshot.Folders.Single().Folder.HeaderWidth == original.HeaderWidth + 20, "刷新后提交几何");
        edit = workspace.BeginLayout(original.Id)!;
        edit.ResizeBy(20, 0);
        await workspace.SetViewAsync(original.Id, false);
        Require(edit.Closed && !(await workspace.CommitLayoutAsync(edit)).Succeeded, "改变视图的命令先取消几何预览");
        edit = workspace.BeginLayout(original.Id)!;
        edit.ResizeBy(20, 0);
        await workspace.RefreshAsync([new(0, 0, 1800, 1200, 1.5)]);
        Require(edit.Closed, "显示变化立即取消预览");
    }

    internal static async Task FractionalReturnDoesNotSave()
    {
        using var fixture = new Fixture();
        var original = new FolderRecord(Guid.NewGuid(), "小数尺寸回原点", 500, 400, HeaderWidth: 300.4,
            BodyHeight: 260.4, HeaderHeight: 48.4, Expanded: true);
        Directory.CreateDirectory(Path.Combine(fixture.Content, original.Name));
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [original] });
        var store = new FailingStore(fixture.Store);
        IDesktopWorkspace workspace = new DesktopWorkspace(store, new TestStartup());
        await workspace.InitializeAsync([new(0, 0, 2000, 1400, 1.5)]);
        var saves = store.Saves;
        var edit = workspace.BeginLayout(original.Id)!;
        edit.ResizeEdgesBy(ResizeEdges.Left | ResizeEdges.Top, -10, -10);
        edit.ResizeEdgesBy(ResizeEdges.Left | ResizeEdges.Top, 10, 10);
        Require((await workspace.CommitLayoutAsync(edit)).Succeeded && store.Saves == saves
            && workspace.Snapshot.Folders.Single().Folder == original, "小数 DIP 尺寸拖回原外框不写配置");
    }

    internal static async Task EightEdgesAndLargeSize()
    {
        using var fixture = new Fixture();
        var target = new FolderRecord(Guid.NewGuid(), "八向像素", 1200, 1000, HeaderWidth: 300.4, HeaderHeight: 48.4,
            BodyHeight: 260.4, SideHeaderWidth: 96.4);
        Directory.CreateDirectory(Path.Combine(fixture.Content, target.Name));
        foreach (var scale in new[] { 1.0, 1.25, 1.5, 2.0 })
        foreach (var direction in Enum.GetValues<HeaderPosition>())
        foreach (var expanded in new[] { false, true })
        foreach (var edges in new[] { ResizeEdges.Left, ResizeEdges.Top, ResizeEdges.Right, ResizeEdges.Bottom,
            ResizeEdges.Left | ResizeEdges.Top, ResizeEdges.Right | ResizeEdges.Top,
            ResizeEdges.Left | ResizeEdges.Bottom, ResizeEdges.Right | ResizeEdges.Bottom })
        {
            var initial = target with { HeaderPosition = direction, Expanded = expanded };
            fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [initial] });
            IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
            await workspace.InitializeAsync([new(-1000, -1000, 5000, 4000, scale)]);
            var before = FolderGeometry.For(initial, scale);
            var edit = workspace.BeginLayout(initial.Id)!;
            Require(edit.ResizeEdgesBy(edges, edges.HasFlag(ResizeEdges.Left) ? -7 / scale : 7 / scale,
                edges.HasFlag(ResizeEdges.Top) ? -7 / scale : 7 / scale), "八向外框均可启动");
            var changed = edit.Folders.Single().Folder;
            var after = FolderGeometry.For(changed, scale);
            Require(after.X == before.X - (edges.HasFlag(ResizeEdges.Left) ? 7 : 0)
                && after.Y == before.Y - (edges.HasFlag(ResizeEdges.Top) ? 7 : 0)
                && after.X + after.Width == before.X + before.Width + (edges.HasFlag(ResizeEdges.Right) ? 7 : 0)
                && after.Y + after.Height == before.Y + before.Height + (edges.HasFlag(ResizeEdges.Bottom) ? 7 : 0),
                $"固定对边／对角且物理像素不漂移：{direction} {expanded} {edges} {scale}");
            Require(expanded ? changed.HeaderHeight == initial.HeaderHeight && changed.SideHeaderWidth == initial.SideHeaderWidth
                : FolderGeometry.Side(initial) ? changed.HeaderWidth == initial.HeaderWidth : changed.BodyHeight == initial.BodyHeight,
                "展开保持头部厚度，折叠保持隐藏延伸深度");
        }
        var large = target with { X = 100, Y = 100, HeaderWidth = 1200, BodyHeight = 1000, Expanded = true };
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [large] });
        IDesktopWorkspace restored = new DesktopWorkspace(fixture.Store, new TestStartup());
        Require((await restored.InitializeAsync([new(0, 0, 3000, 2400)])).Succeeded
            && restored.Snapshot.Folders.Single().Folder == large, "配置与重启均去掉旧 760／720 固定封顶");
    }

    internal static async Task MonitorTargetAndOversizedConfiguration()
    {
        using var fixture = new Fixture();
        var original = new FolderRecord(Guid.NewGuid(), "目标屏与大尺寸", 100, 100);
        Directory.CreateDirectory(Path.Combine(fixture.Content, original.Name));
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [original] });
        IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        DisplayArea[] displays = [new(0, 0, 1000, 700) { MonitorBounds = new(0, 0, 1000, 800) }];
        await workspace.InitializeAsync(displays);
        var edit = workspace.BeginLayout(original.Id)!;
        edit.BeginDrag(150, 120); edit.DragTo(150, 750);
        Require((await workspace.CommitLayoutAsync(edit)).Succeeded && workspace.Snapshot.Folders.Single().Folder.Y == 652,
            "任务栏上松手仍属原屏，外框完整留在工作区");
        var large = original with { HeaderWidth = 3000000000, Expanded = true };
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [large] });
        workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        Require((await workspace.InitializeAsync(displays)).Succeeded && !workspace.Snapshot.Folders.Single().Visible
            && workspace.Snapshot.Folders.Single().Folder.HeaderWidth == 3000000000,
            "有限超大配置保留数据且不因整数溢出成为可见窗口");
    }

    internal static async Task FractionalHeaderMaximum()
    {
        using var fixture = new Fixture();
        var original = new FolderRecord(Guid.NewGuid(), "厚度最大像素", 300, 200);
        Directory.CreateDirectory(Path.Combine(fixture.Content, original.Name));
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [original] });
        IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        await workspace.InitializeAsync([new(0, 0, 1600, 1000, 1.25)]);
        var edit = workspace.BeginLayout(original.Id)!;
        Require(edit.ResizeEdgesBy(ResizeEdges.Bottom, 0, 100) && edit.Folders.Single().Folder.HeaderHeight == 82
            && FolderGeometry.For(edit.Folders.Single().Folder, 1.25).Height == 103, "125% 可到达 82 DIP 对应的最后合法物理像素");
        edit.ResizeEdgesBy(ResizeEdges.Bottom, 0, -.8);
        edit.ResizeEdgesBy(ResizeEdges.Bottom, 0, .8);
        Require(edit.Folders.Single().Folder.HeaderHeight == 82, "厚度边界反向一个物理像素再返回保持可达");
    }

    internal static async Task FractionalDividerKeepsLogicalSize()
    {
        using var fixture = new Fixture();
        var original = new FolderRecord(Guid.NewGuid(), "小数分隔线", 500, 400, HeaderHeight: 53.77, BodyHeight: 200, Expanded: true);
        Directory.CreateDirectory(Path.Combine(fixture.Content, original.Name));
        foreach (var direction in Enum.GetValues<HeaderPosition>())
        {
            var initial = original with { HeaderPosition = direction, SideHeaderWidth = 96.37 };
            fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [initial] });
            IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
            await workspace.InitializeAsync([new(0, 0, 2000, 1400, 1.5)]);
            var edit = workspace.BeginLayout(initial.Id)!;
            Require(edit.ResizeHeaderBy(6), "小数厚度分隔线可调整");
            var changed = edit.Folders.Single().Folder;
            Require(FolderGeometry.Side(initial) ? Math.Abs(changed.HeaderWidth + changed.SideHeaderWidth - 396.37) < 1e-9
                : Math.Abs(changed.HeaderHeight + changed.BodyHeight - 253.77) < 1e-9, "头部与正文等量增减，逻辑总尺寸不漂移");
            var before = FolderGeometry.For(initial, 1.5); var after = FolderGeometry.For(changed, 1.5);
            Require((before.X, before.Y, before.Width, before.Height) == (after.X, after.Y, after.Width, after.Height),
                "分隔线同时保持物理外框与位置");
        }
    }

    private static void Require(bool condition, string message)
    { if (!condition) throw new Exception(message); }
}
