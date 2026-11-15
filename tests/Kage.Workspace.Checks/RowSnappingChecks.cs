using Kage.Workspace;

internal static class RowSnappingChecks
{
    internal static async Task NearestCapacity()
    {
        using var fixture = new Fixture();
        var initial = new FolderRecord(Guid.NewGuid(), "完整行容量", 400, 300,
            HeaderWidth: 400, BodyHeight: 300, Expanded: true);
        Directory.CreateDirectory(Path.Combine(fixture.Content, initial.Name));
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [initial] });
        IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        await workspace.InitializeAsync([new(0, 0, 1600, 1200)]);
        var edit = workspace.BeginLayout(initial.Id)!;
        Require(edit.ResizeEdgesBy(ResizeEdges.Bottom, 0, 17), "缩放中连续预览到317，不提前吸附");
        Require(edit.Folders.Single().Folder.BodyHeight == 317, "预览保持鼠标高度");
        // 头部48与正文固定界面58，行高50、间距8，五行净容量282。
        Require(edit.SnapRows(new(50, 8, 106)), "正常释放选择最近合法完整行");
        var snapped = edit.Folders.Single().Folder;
        Require(snapped.BodyHeight == 340 && snapped.X == initial.X && snapped.Y == initial.Y
            && snapped.HeaderWidth == initial.HeaderWidth, "吸附到五行容量340，宽度与固定上边保持");
        Require(workspace.Snapshot.Folders.Single().Folder == initial, "吸附仍是未保存草稿");
        Require((await workspace.CommitLayoutAsync(edit)).Succeeded && workspace.Snapshot.Folders.Single().Folder == snapped,
            "位置尺寸和吸附一次提交");
    }

    private static void Require(bool condition, string message)
    { if (!condition) throw new Exception(message); }

    internal static async Task FixedEdgesAndLimits()
    {
        foreach (var scale in new[] { 1.0, 1.25, 1.5, 2.0 })
        foreach (var direction in Enum.GetValues<HeaderPosition>())
        foreach (var edge in new[] { ResizeEdges.Top, ResizeEdges.Bottom,
            ResizeEdges.Top | ResizeEdges.Left, ResizeEdges.Top | ResizeEdges.Right,
            ResizeEdges.Bottom | ResizeEdges.Left, ResizeEdges.Bottom | ResizeEdges.Right })
        {
            using var fixture = new Fixture();
            var initial = new FolderRecord(Guid.NewGuid(), "固定边与同距", 1000, 1000,
                HeaderWidth: 400, BodyHeight: 300, HeaderPosition: direction, Expanded: true);
            Directory.CreateDirectory(Path.Combine(fixture.Content, initial.Name));
            fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [initial] });
            IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
            await workspace.InitializeAsync([new(0, 0, 3000, 2600, scale)]);
            var edit = workspace.BeginLayout(initial.Id)!;
            edit.ResizeEdgesBy(edge, edge.HasFlag(ResizeEdges.Left) ? -11 / scale : 11 / scale,
                edge.HasFlag(ResizeEdges.Top) ? -11 / scale : 11 / scale);
            var preview = FolderGeometry.For(edit.Folders.Single().Folder, scale);
            // 预览净容量261，候选250与272同距，必须选择250；度量按真实屏幕像素传入。
            Require(edit.SnapRows(new(8, 14, preview.Height - 261)), "存在同距合法候选");
            var after = FolderGeometry.For(edit.Folders.Single().Folder, scale);
            Require(after.Height == preview.Height - 11 && after.X == preview.X && after.Width == preview.Width,
                $"同距取小且最终宽度不变：{direction}/{edge}/{scale}");
            Require(edge.HasFlag(ResizeEdges.Top) ? after.Y + after.Height == preview.Y + preview.Height : after.Y == preview.Y,
                "固定对边／对角保持，四向都沿屏幕垂直吸附");
        }
        using var blockedFixture = new Fixture();
        var target = new FolderRecord(Guid.NewGuid(), "碰撞容量", 100, 100, BodyHeight: 300, Expanded: true);
        var obstacle = new FolderRecord(Guid.NewGuid(), "固定障碍", 100, 478);
        foreach (var f in new[] { target, obstacle }) Directory.CreateDirectory(Path.Combine(blockedFixture.Content, f.Name));
        blockedFixture.Store.Save(new WorkspaceState { Root = blockedFixture.Content, Folders = [target, obstacle] });
        IDesktopWorkspace blocked = new DesktopWorkspace(blockedFixture.Store, new TestStartup());
        await blocked.InitializeAsync([new(0, 0, 1400, 1000)]);
        var resizing = blocked.BeginLayout(target.Id)!;
        resizing.ResizeEdgesBy(ResizeEdges.Bottom, 0, 20);
        Require(resizing.SnapRows(new(50, 8, 106)) && resizing.Folders.First().Folder.BodyHeight == 282,
            "最近外扩候选340被邻居阻挡，选合法内缩282，不穿越或搬移");
        Require(resizing.Folders.Last().Folder == obstacle, "邻居不变");
        resizing = blocked.BeginLayout(target.Id)!;
        resizing.ResizeEdgesBy(ResizeEdges.Bottom, 0, 20);
        var last = resizing.Folders.First().Folder;
        Require(!resizing.SnapRows(new(2000, 0, 106)) && resizing.Folders.First().Folder == last, "无完整行候选保留最后合法预览");
    }

    internal static async Task TriggersAndTransactions()
    {
        using var fixture = new Fixture();
        var initial = new FolderRecord(Guid.NewGuid(), "吸附事务", 500, 400, BodyHeight: 282, Expanded: true);
        var path = Path.Combine(fixture.Content, initial.Name);
        Directory.CreateDirectory(path);
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [initial] });
        var store = new FailingStore(fixture.Store);
        IDesktopWorkspace workspace = new DesktopWorkspace(store, new TestStartup());
        DisplayArea[] displays = [new(0, 0, 1600, 1200)];
        await workspace.InitializeAsync(displays);
        var saves = store.Saves;
        var edit = workspace.BeginLayout(initial.Id)!;
        Require(!edit.SnapRows(new(50, 8, 106)), "仅按下不吸附");
        edit.ResizeEdgesBy(ResizeEdges.Right, 13, 0);
        Require(!edit.SnapRows(new(50, 8, 106)) && edit.Folders.Single().Folder.BodyHeight == 282, "只改宽不吸附");
        edit = workspace.BeginLayout(initial.Id)!;
        edit.ResizeHeaderBy(10);
        Require(!edit.SnapRows(new(50, 8, 106)), "内部分隔线不吸附");
        edit = workspace.BeginLayout(initial.Id)!;
        edit.ResizeEdgesBy(ResizeEdges.Bottom, 0, 10);
        edit.ResizeEdgesBy(ResizeEdges.Bottom, 0, -10);
        Require(!edit.SnapRows(new(50, 8, 106)), "回到原高度不吸附");
        Require((await workspace.CommitLayoutAsync(edit)).Succeeded && store.Saves == saves, "回到原布局不写");
        edit = workspace.BeginLayout(initial.Id)!;
        edit.ResizeEdgesBy(ResizeEdges.Bottom, 0, 10);
        edit.SnapRows(new(50, 8, 106));
        Require((await workspace.CommitLayoutAsync(edit)).Succeeded && store.Saves == saves, "吸附回到原布局不写");
        edit = workspace.BeginLayout(initial.Id)!;
        edit.ResizeEdgesBy(ResizeEdges.Left | ResizeEdges.Top, -21, -35);
        File.WriteAllText(Path.Combine(path, "普通刷新.txt"), "保留");
        await workspace.RefreshAsync(displays);
        Require(!edit.Closed && edit.SnapRows(new(50, 8, 106)), "普通刷新不断预览并按最终度量吸附");
        store.FailOnSave = store.Saves + 1;
        Require(!(await workspace.CommitLayoutAsync(edit)).Succeeded && workspace.Snapshot.Folders.Single().Folder == initial,
            "保存失败回退整个拖动前布局，包含角部宽度与坐标");
        edit = workspace.BeginLayout(initial.Id)!;
        edit.ResizeEdgesBy(ResizeEdges.Bottom, 0, 20); edit.Cancel();
        Require(!edit.SnapRows(new(50, 8, 106)) && !(await workspace.CommitLayoutAsync(edit)).Succeeded, "取消不吸附不提交");
        edit = workspace.BeginLayout(initial.Id)!;
        edit.ResizeEdgesBy(ResizeEdges.Bottom, 0, 20);
        await workspace.RefreshAsync([new(0, 0, 1600, 1200, 1.5)]);
        Require(edit.Closed && !edit.SnapRows(new(50, 8, 106)), "显示环境变化取消预览");
        await workspace.ToggleFolderAsync(initial.Id);
        edit = workspace.BeginLayout(initial.Id)!;
        edit.ResizeEdgesBy(ResizeEdges.Bottom, 0, 10);
        Require(!edit.SnapRows(new(50, 8, 106)), "折叠头部不吸附");
    }
}
