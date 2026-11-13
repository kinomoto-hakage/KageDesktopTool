using Kage.Workspace;

internal static class LayoutChecks
{
    internal static async Task Expansion()
    {
        using var fixture = new Fixture();
        var a = new FolderRecord(Guid.NewGuid(), "固定头部", 12, 12);
        var b = new FolderRecord(Guid.NewGuid(), "下方", 12, 90);
        Directory.CreateDirectory(Path.Combine(fixture.Content, a.Name));
        Directory.CreateDirectory(Path.Combine(fixture.Content, b.Name));
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [a, b] });
        IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        await workspace.InitializeAsync([new(0, 0, 1000, 800)]);
        Ensure(!(await workspace.ToggleFolderAsync(a.Id)).Succeeded && workspace.Snapshot.Folders.First().Folder == a,
            "邻居阻挡展开时保留折叠和原位置");
        var move = workspace.BeginLayout(a.Id)!; move.BeginDrag(0, 0); move.DragTo(400, 0);
        Ensure((await workspace.CommitLayoutAsync(move)).Succeeded, "用户移动到可展开位置");
        Ensure((await workspace.ToggleFolderAsync(a.Id)).Succeeded, "移动后原地展开成功");
        var expanded = workspace.Snapshot.Folders.Single(f => f.Folder.Id == a.Id).Folder;
        Ensure(expanded.Expanded && expanded.X == 412 && expanded.Y == 12, "展开保持用户移动后的锚点");
        Ensure(workspace.Snapshot.Folders.Single(f => f.Folder.Id == b.Id).Folder == b, "展开不移动冲突头部");
        Ensure((await workspace.ToggleFolderAsync(b.Id)).Succeeded && workspace.Snapshot.Folders.All(f => f.Folder.Expanded), "多个 Folder 可同时展开");
        Ensure((await workspace.ToggleFolderAsync(a.Id)).Succeeded && workspace.Snapshot.Folders.Single(f => f.Folder.Id == b.Id).Folder.Expanded, "折叠一个不折叠其他");

        var narrow = new DisplayArea(0, 0, 320, 180);
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [a, b] });
        workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        await workspace.InitializeAsync([narrow]);
        var before = workspace.Snapshot.Folders.Select(f => f.Folder).ToArray();
        Ensure(!(await workspace.ToggleFolderAsync(a.Id)).Succeeded, "空间不足拒绝展开");
        Ensure(workspace.Snapshot.Folders.Select(f => f.Folder).SequenceEqual(before), "失败恢复全部原布局");
    }

    private static void Ensure(bool condition, string message) { if (!condition) throw new Exception(message); }

    internal static async Task ScreenEdges()
    {
        using var fixture = new Fixture();
        var folder = new FolderRecord(Guid.NewGuid(), "轨迹", 100, 100);
        Directory.CreateDirectory(Path.Combine(fixture.Content, folder.Name));
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [folder] });
        IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        await workspace.InitializeAsync([new(0, 0, 1000, 800)]);
        foreach (var (dx, dy) in new[] { (-2000, 0), (2000, 0), (0, -2000), (0, 2000) })
        {
            var edit = workspace.BeginLayout(folder.Id)!;
            edit.BeginDrag(folder.X, folder.Y);
            edit.DragTo(folder.X + dx, folder.Y + dy);
            Ensure(edit.Folders.Single().Folder.X == folder.X + dx && edit.Folders.Single().Folder.Y == folder.Y + dy
                && !edit.PlacementValid, "四边越界保留自由预览并警示");
            edit.DragTo(folder.X + dx - Math.Sign(dx), folder.Y + dy - Math.Sign(dy));
            Ensure(edit.Folders.Single().Folder.X == folder.X + dx - Math.Sign(dx)
                && edit.Folders.Single().Folder.Y == folder.Y + dy - Math.Sign(dy), "自由预览反向一像素立即响应");
            edit.EndDrag();
            var final = edit.Folders.Single().Folder;
            edit.DragTo(999, 999);
            Ensure(edit.Folders.Single().Folder == final, "结束拖动后忽略输入");
            Ensure(!(await workspace.CommitLayoutAsync(edit)).Succeeded && workspace.Snapshot.Folders.Single().Folder == folder,
                "鼠标在屏幕外松手回退完整布局");
        }
    }

    internal static async Task ContactAndPersistence()
    {
        using var fixture = new Fixture();
        var moving = new FolderRecord(Guid.NewGuid(), "移动", 100, 100);
        var obstacle = new FolderRecord(Guid.NewGuid(), "接触", 500, 100);
        Directory.CreateDirectory(Path.Combine(fixture.Content, moving.Name));
        Directory.CreateDirectory(Path.Combine(fixture.Content, obstacle.Name));
        foreach (var expanded in new[] { false, true })
        foreach (var (mx, my, ox, oy, dx, dy, expectedX, expectedY) in new[]
        {
            (100, 100, 500, 100, 3000, 0, 1500, 100),
            (500, 100, 100, 100, -3000, 0, 0, 100),
            (100, 100, 100, 500, 0, 3000, 100, expanded ? 892 : 1152),
            (100, 600, 100, 100, 0, -3000, 100, 0)
        })
        {
            moving = moving with { X = mx, Y = my, Expanded = expanded };
            obstacle = obstacle with { X = ox, Y = oy, Expanded = expanded };
            fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [moving, obstacle] });
            IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
            await workspace.InitializeAsync([new(0, 0, 1800, 1200)]);
            var edit = workspace.BeginLayout(moving.Id)!;
            edit.BeginDrag(mx, my);
            edit.DragTo(mx + dx, my + dy);
            var actual = edit.Folders.Single(f => f.Folder.Id == moving.Id).Folder;
            Ensure(actual.X == mx + dx && actual.Y == my + dy, "大步预览穿越其他 Folder 和工作区边界");
            edit.DragTo(mx + dx * 2, my + dy * 2);
            edit.DragTo(mx + dx * 2 - Math.Sign(dx), my + dy * 2 - Math.Sign(dy));
            actual = edit.Folders.Single(f => f.Folder.Id == moving.Id).Folder;
            Ensure(actual.X == mx + dx * 2 - Math.Sign(dx) && actual.Y == my + dy * 2 - Math.Sign(dy), "屏幕边界立即反向一像素");
            edit.DragTo(mx + dx * 2 - Math.Sign(dx) + (dy == 0 ? 0 : 5), my + dy * 2 - Math.Sign(dy) + (dx == 0 ? 0 : 5));
            actual = edit.Folders.Single(f => f.Folder.Id == moving.Id).Folder;
            Ensure(actual.X == mx + dx * 2 - Math.Sign(dx) + (dy == 0 ? 0 : 5) && actual.Y == my + dy * 2 - Math.Sign(dy) + (dx == 0 ? 0 : 5), "屏幕边界沿边滑动");
            var saved = workspace.Snapshot.Folders.Single(f => f.Folder.Id == moving.Id).Folder;
            Ensure(saved == moving, "鼠标轨迹未提交前不改变持久布局");
            edit.DragTo(expectedX, expectedY);
            Ensure((await workspace.CommitLayoutAsync(edit)).Succeeded, "回到目标屏合法落点后保存位置");
            var restart = new DesktopWorkspace(fixture.Store, new TestStartup());
            await restart.InitializeAsync([new(0, 0, 1800, 1200)]);
            Ensure(restart.Snapshot.Folders.Select(f => f.Folder).SequenceEqual(workspace.Snapshot.Folders.Select(f => f.Folder)), "重启恢复最终位置和展开状态");
            Ensure(workspace.Snapshot.Folders.Last().Folder == obstacle, "穿越与释放保持其他 Folder 不变");
        }

        moving = moving with { X = 12, Y = 20, Expanded = false };
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [moving] });
        IDesktopWorkspace resizing = new DesktopWorkspace(fixture.Store, new TestStartup());
        await resizing.InitializeAsync([new(0, 0, 1000, 800)]);
        var resize = resizing.BeginLayout(moving.Id)!;
        Ensure(resize.ResizeBy(100, 20), "折叠时调整头部宽高");
        await resizing.CommitLayoutAsync(resize);
        await resizing.ToggleFolderAsync(moving.Id);
        resize = resizing.BeginLayout(moving.Id)!;
        Ensure(resize.ResizeBy(60, 80), "展开时调整共享宽度和内容高度");
        var changed = resize.Folders.Single().Folder;
        Ensure(changed.X == 12 && changed.HeaderWidth == 460 && changed.HeaderHeight == 68 && changed.BodyHeight == 340, "尺寸含义正确且左侧不变");
        Ensure(resize.ResizeBy(300, 500) && resize.Folders.Single().Folder is { X: 12, Y: 20, HeaderWidth: 760, BodyHeight: 712 },
            "大步缩放止于工作区首次接触且固定对角");
        changed = resize.Folders.Single().Folder;
        await resizing.CommitLayoutAsync(resize);
        await resizing.SetViewAsync(moving.Id, false);
        var restored = new DesktopWorkspace(fixture.Store, new TestStartup());
        await restored.InitializeAsync([new(0, 0, 1000, 800)]);
        Ensure(restored.Snapshot.Folders.Single().Folder == changed with { Grid = false }, "重启恢复尺寸、位置、展开和查看方式");
        var stale = resizing.BeginLayout(moving.Id)!;
        await resizing.ToggleFolderAsync(moving.Id);
        Ensure(!(await resizing.CommitLayoutAsync(stale)).Succeeded, "旧输入会话不覆盖并发新布局");
    }

    internal static async Task DiagonalPath()
    {
        using var fixture = new Fixture();
        var moving = new FolderRecord(Guid.NewGuid(), "对角移动", 0, 0);
        var obstacle = new FolderRecord(Guid.NewGuid(), "路径中间", 400, 100);
        Directory.CreateDirectory(Path.Combine(fixture.Content, moving.Name));
        Directory.CreateDirectory(Path.Combine(fixture.Content, obstacle.Name));
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [moving, obstacle] });
        IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        await workspace.InitializeAsync([new(0, 0, 1400, 800)]);
        var edit = workspace.BeginLayout(moving.Id)!;
        edit.BeginDrag(0, 0);
        edit.DragTo(800, 200);
        var stopped = edit.Folders.Single(f => f.Folder.Id == moving.Id).Folder;
        Ensure(stopped.X == 800 && stopped.Y == 200, "直线对角轨迹直接穿越 Folder");
        edit.DragTo(800, 199);
        Ensure(edit.Folders.Single(f => f.Folder.Id == moving.Id).Folder.Y == 199, "对角穿越后立即反向一像素");
    }

    internal static async Task HiddenAndExpansion()
    {
        using var fixture = new Fixture();
        var a = new FolderRecord(Guid.NewGuid(), "可见", 150, 380, 600, 48, 400);
        var b = new FolderRecord(Guid.NewGuid(), "暂未展示", 340, 150, 300, 48, 400, true);
        var c = new FolderRecord(Guid.NewGuid(), "展开目标", 350, 120, 300, 48, 400);
        foreach (var folder in new[] { a, b, c }) Directory.CreateDirectory(Path.Combine(fixture.Content, folder.Name));
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [a, b, c] });
        IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        DisplayArea[] areas = [new(0, 0, 1000, 600)];
        await workspace.InitializeAsync(areas);
        Ensure(!workspace.Snapshot.Folders.Single(f => f.Folder.Id == b.Id).Visible, "空间不足保留展开记录但暂不展示");
        var before = workspace.Snapshot.Folders.Select(f => f.Folder).ToArray();
        Ensure(!(await workspace.ToggleFolderAsync(c.Id)).Succeeded, "保留其他可见入口时没有完整展开空位");
        var target = workspace.Snapshot.Folders.Single(f => f.Folder.Id == c.Id);
        Ensure(target.Visible && !target.Folder.Expanded && workspace.Snapshot.Folders.Select(f => f.Folder).SequenceEqual(before), "无空位保持折叠及隐藏记录，不移动其他入口");
        var visible = workspace.Snapshot.Folders.Where(f => f.Visible).Select(f => f.Folder).ToArray();
        await workspace.RefreshAsync(areas);
        Ensure(visible.All(saved => workspace.Snapshot.Folders.Single(f => f.Folder.Id == saved.Id).Folder == saved), "正常刷新恢复其他记录时保留此前可见布局");
        var expected = workspace.Snapshot.Folders.Select(f => f.Folder).ToArray();
        workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        await workspace.InitializeAsync(areas);
        Ensure(workspace.Snapshot.Folders.Select(f => f.Folder).SequenceEqual(expected), "重启恢复与此前实际显示布局完全一致");
    }

    internal static async Task SaveFailure()
    {
        using var fixture = new Fixture();
        var store = new FailingStore(fixture.Store);
        IDesktopWorkspace workspace = new DesktopWorkspace(store, new TestStartup());
        DisplayArea[] areas = [new(0, 0, 1000, 800)];
        await workspace.InitializeAsync(areas);
        await workspace.SelectRootAsync(fixture.Content);
        await workspace.CreateFolderAsync("保存失败");
        var folder = workspace.Snapshot.Folders.Single();
        File.WriteAllText(Path.Combine(folder.ActualPath, "真实内容.txt"), "不丢失");
        var edit = workspace.BeginLayout(folder.Folder.Id)!;
        edit.BeginDrag(0, 0);
        edit.DragTo(70, 30);
        store.FailOnSave = store.Saves + 1;
        Ensure(!(await workspace.CommitLayoutAsync(edit)).Succeeded && workspace.Snapshot.Folders.Single().Folder == folder.Folder, "输入保存失败保留原位置");
        store.FailOnSave = store.Saves + 1;
        Ensure(!(await workspace.ToggleFolderAsync(folder.Folder.Id)).Succeeded && !workspace.Snapshot.Folders.Single().Folder.Expanded, "展开保存失败保留原布局");
        var restarted = new DesktopWorkspace(fixture.Store, new TestStartup());
        await restarted.InitializeAsync(areas);
        Ensure(restarted.Snapshot.Folders.Single().Folder == folder.Folder && File.ReadAllText(Path.Combine(folder.ActualPath, "真实内容.txt")) == "不丢失", "失败后重启保留先前持久状态与真实内容");
    }
}
