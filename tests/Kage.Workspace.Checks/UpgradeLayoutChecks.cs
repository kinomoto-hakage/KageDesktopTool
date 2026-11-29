using Kage.Workspace;

internal static class UpgradeLayoutChecks
{
    internal static async Task FreeDrag()
    {
        using var fixture = new Fixture();
        var moving = new FolderRecord(Guid.NewGuid(), "自由移动", 0, 100);
        var obstacle = new FolderRecord(Guid.NewGuid(), "保持原位", 400, 100);
        foreach (var folder in new[] { moving, obstacle }) Directory.CreateDirectory(Path.Combine(fixture.Content, folder.Name));
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [moving, obstacle] });
        IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        await workspace.InitializeAsync([new(0, 0, 1400, 800)]);
        var edit = workspace.BeginLayout(moving.Id)!;
        edit.BeginDrag(0, 0);
        edit.DragTo(450, 0);
        Ensure(edit.Folders.First().Folder is { X: 450, Y: 100 }, "预览可进入占用落点");
        Ensure(workspace.Snapshot.Folders.First().Folder == moving, "预览不发布持久布局");
        Ensure((await workspace.CommitLayoutAsync(edit)).Succeeded, "释放在落点附近找空位");
        Ensure(workspace.Snapshot.Folders.First().Folder is { X: 450, Y: 52 }, "最近位置平局先选上方，允许零间距接触");
        Ensure(workspace.Snapshot.Folders.Last().Folder == obstacle, "释放不改变其他 Folder");
        edit = workspace.BeginLayout(moving.Id)!;
        edit.BeginDrag(0, 0); edit.DragTo(400, 180);
        Ensure(edit.Folders.First().Folder is { X: 850, Y: 232 }, "对角预览直接穿越 Folder");
        Ensure((await workspace.CommitLayoutAsync(edit)).Succeeded, "可用落点原位提交");
        IDesktopWorkspace restart = new DesktopWorkspace(fixture.Store, new TestStartup());
        await restart.InitializeAsync([new(0, 0, 1400, 800)]);
        Ensure(restart.Snapshot.Folders.Select(f => f.Folder).SequenceEqual(workspace.Snapshot.Folders.Select(f => f.Folder)), "重启保留最终布局");
    }

    internal static async Task ExpansionAndHeader()
    {
        using var fixture = new Fixture();
        var bottom = new FolderRecord(Guid.NewGuid(), "底部展开", 50, 740);
        var other = new FolderRecord(Guid.NewGuid(), "其他已展开", 450, 100, Expanded: true);
        foreach (var folder in new[] { bottom, other }) Directory.CreateDirectory(Path.Combine(fixture.Content, folder.Name));
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [bottom, other] });
        IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        DisplayArea[] displays = [new(0, 0, 1000, 800)];
        await workspace.InitializeAsync(displays);
        Ensure(!(await workspace.ToggleFolderAsync(bottom.Id)).Succeeded && workspace.Snapshot.Folders.First().Folder == bottom,
            "底部展开受阻时保持折叠且不寻找空位");
        var move = workspace.BeginLayout(bottom.Id)!; move.BeginDrag(bottom.X, bottom.Y); move.DragTo(bottom.X, bottom.Y - 248);
        Ensure((await workspace.CommitLayoutAsync(move)).Succeeded, "用户移动至完整展开位置");
        Ensure((await workspace.ToggleFolderAsync(bottom.Id)).Succeeded, "用户移动后原地展开");
        var expanded = workspace.Snapshot.Folders.First().Folder;
        Ensure(expanded is { X: 50, Y: 492, Expanded: true }, "展开保持用户移动后的锚点");
        Ensure(workspace.Snapshot.Folders.Last().Folder == other, "展开不移动其他已展开 Folder");
        var edit = workspace.BeginLayout(bottom.Id)!;
        Ensure(edit.ResizeHeaderBy(20) && FolderGeometry.For(edit.Folders.First().Folder, 1) == FolderGeometry.For(expanded, 1),
            "屏幕底部也可在固定外框内重新分配厚度");
        Ensure(workspace.Snapshot.Folders.First().Folder == expanded && edit.Folders.Last().Folder == other,
            "调厚受阻不提交，其他 Folder 不变");
        edit.Cancel(); edit = workspace.BeginLayout(bottom.Id)!;
        edit.BeginDrag(expanded.X, expanded.Y); edit.DragTo(expanded.X, expanded.Y - 100);
        await workspace.CommitLayoutAsync(edit);
        var before = workspace.Snapshot.Folders.First().Folder;
        edit = workspace.BeginLayout(bottom.Id)!;
        Ensure(edit.ResizeHeaderBy(100), "分隔线可以单独调高");
        Ensure(edit.Folders.First().Folder == before with { HeaderHeight = 82, BodyHeight = before.BodyHeight - (82 - before.HeaderHeight) }, "头部上限 82 DIP，外框、宽度和位置保持不变");
        Ensure(workspace.Snapshot.Folders.First().Folder == before, "尺寸预览不提交");
        Ensure((await workspace.CommitLayoutAsync(edit)).Succeeded, "分隔线最终高度保存");
        await workspace.ToggleFolderAsync(bottom.Id);
        await workspace.ToggleFolderAsync(bottom.Id);
        Ensure(workspace.Snapshot.Folders.First().Folder.HeaderHeight == 82, "折叠展开保持头部高度");
        edit = workspace.BeginLayout(bottom.Id)!;
        Ensure(edit.ResizeHeaderBy(-100) && edit.Folders.First().Folder.HeaderHeight == 42, "头部下限 42 DIP");
        await workspace.CommitLayoutAsync(edit);
        IDesktopWorkspace restart = new DesktopWorkspace(fixture.Store, new TestStartup());
        await restart.InitializeAsync(displays);
        Ensure(restart.Snapshot.Folders.Select(f => f.Folder).SequenceEqual(workspace.Snapshot.Folders.Select(f => f.Folder)), "调高后重启恢复全部尺寸");
        var cancelled = workspace.BeginLayout(bottom.Id)!;
        cancelled.ResizeHeaderBy(10);
        Ensure(workspace.Snapshot.Folders.First().Folder.HeaderHeight == 42, "未提交会话可直接丢弃");
    }

    internal static async Task DisplayPriorityAndCapacity()
    {
        using var fixture = new Fixture();
        var moving = new FolderRecord(Guid.NewGuid(), "当前屏", -500, 100);
        var obstacle = new FolderRecord(Guid.NewGuid(), "占用落点", -300, 300);
        foreach (var folder in new[] { moving, obstacle }) Directory.CreateDirectory(Path.Combine(fixture.Content, folder.Name));
        DisplayArea[] displays = [new(-1000, 0, 1000, 800), new(0, 0, 1000, 800)];
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [moving, obstacle] });
        IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        await workspace.InitializeAsync(displays);
        var edit = workspace.BeginLayout(moving.Id)!;
        edit.BeginDrag(moving.X, moving.Y); edit.DragTo(moving.X + 400, moving.Y + 200);
        Ensure((await workspace.CommitLayoutAsync(edit)).Succeeded, "跨屏接缝占用落点可释放");
        Ensure(workspace.Snapshot.Folders.First().Folder is { X: -300, Y: 252 }, "按鼠标目标屏完整放置，平局按上后左");
        Ensure(workspace.Snapshot.Folders.Last().Folder == obstacle, "跨屏寻找保持障碍原位");

        moving = moving with { X = -300, Y = 100, BodyHeight = 260 };
        displays = [new(-500, 0, 500, 180), new(200, -100, 1000, 900, 1.5)];
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [moving] });
        workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        await workspace.InitializeAsync(displays);
        Ensure(!(await workspace.ToggleFolderAsync(moving.Id)).Succeeded, "当前屏无法展开时不跳到其他显示器");
        Ensure(workspace.Snapshot.Folders.Single() is { Folder.X: -300, Folder.Y: 100, DisplayScale: 1 }, "保留当前位置、折叠状态和 DPI");
        moving = moving with { X = 0, Y = 0 };
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [moving] });
        workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        await workspace.InitializeAsync([new(0, 0, 300, 48)]);
        var result = await workspace.ToggleFolderAsync(moving.Id);
        Ensure(!result.Succeeded && result.Message.Contains("保持折叠") && workspace.Snapshot.Folders.Single().Folder == moving, "无空位保持折叠并返回原因");
        edit = workspace.BeginLayout(moving.Id)!;
        edit.BeginDrag(0, 0); edit.DragTo(100, 100);
        Ensure(!(await workspace.CommitLayoutAsync(edit)).Succeeded && workspace.Snapshot.Folders.Single().Folder == moving, "屏幕空隙松手回退原位");
    }

    internal static async Task ExactNearest()
    {
        using var fixture = new Fixture();
        var moving = new FolderRecord(Guid.NewGuid(), "精确落点", 0, 0, 240, 42);
        var obstacle = new FolderRecord(Guid.NewGuid(), "固定障碍", 260, 80, 240, 42);
        foreach (var folder in new[] { moving, obstacle }) Directory.CreateDirectory(Path.Combine(fixture.Content, folder.Name));
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [moving, obstacle] });
        IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        await workspace.InitializeAsync([new(0, 0, 660, 240)]);
        foreach (var (x, y) in new[] { (260, 80), (270, 80), (250, 100), (420, 81), (13, 79), (312, 121) })
        {
            // 独立穷举整个小工作区，作为最近位置和固定平局规则的参考答案。
            var expected = (from py in Enumerable.Range(0, 199)
                from px in Enumerable.Range(0, 421)
                where px + 240 <= 260 || px >= 500 || py + 42 <= 80 || py >= 122
                orderby (px - x) * (px - x) + (py - y) * (py - y), py, px
                select (X: px, Y: py)).First();
            var current = workspace.Snapshot.Folders.First().Folder;
            var edit = workspace.BeginLayout(moving.Id)!;
            edit.BeginDrag(current.X, current.Y); edit.DragTo(x, y);
            Ensure((await workspace.CommitLayoutAsync(edit)).Succeeded, "精确最近位置可提交");
            var placed = workspace.Snapshot.Folders.First().Folder;
            Ensure((placed.X, placed.Y) == expected, $"最近位置与独立穷举一致：落点 {x},{y}，期望 {expected}，实际 {placed.X},{placed.Y}");
        }
    }

    private static void Ensure(bool condition, string message) { if (!condition) throw new Exception(message); }
}
