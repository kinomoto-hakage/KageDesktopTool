using Kage.Workspace;

internal static class ThreeViewChecks
{
    internal static async Task RenameKeepsPosition()
    {
        using var fixture = new Fixture();
        IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        DisplayArea[] areas = [new(0, 0, 1200, 900)];
        await workspace.InitializeAsync(areas); await workspace.SelectRootAsync(fixture.Content);
        await workspace.CreateFolderAsync("原位改名");
        var folder = workspace.Snapshot.Folders.Single();
        foreach (var name in new[] { "a.txt", "b.txt", "c.txt" }) File.WriteAllText(Path.Combine(folder.ActualPath, name), name);
        await workspace.RefreshAsync(areas);
        Check((await workspace.RenameContentAsync(folder.Folder.Id, Path.Combine(folder.ActualPath, "a.txt"), "z.txt")).Succeeded,
            "真实文件可改名");
        Check(workspace.Snapshot.Folders.Single().Entries.Select(e => e.Name).SequenceEqual(["z.txt", "b.txt", "c.txt"]),
            "确认后在原项目位置更新名称，不推动其他图标");
        workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        await workspace.InitializeAsync(areas);
        Check(workspace.Snapshot.Folders.Single().Entries.Select(e => e.Name).SequenceEqual(["z.txt", "b.txt", "c.txt"])
            && workspace.Snapshot.Folders.Single().Folder.SortKey == ContentSortKey.Name, "重启保留原位顺序，不擅自改排序选项");
        await workspace.SetContentViewAsync(folder.Folder.Id, ContentView.Tile, 96, ContentSortKey.Name, false);
        Check(workspace.Snapshot.Folders.Single().Entries.Select(e => e.Name).SequenceEqual(["z.txt", "b.txt", "c.txt"]),
            "视图及档位切换保留原位改名顺序");
        File.Delete(Path.Combine(folder.ActualPath, "b.txt"));
        File.WriteAllText(Path.Combine(folder.ActualPath, "e.txt"), "新增e");
        File.WriteAllText(Path.Combine(folder.ActualPath, "d.txt"), "新增d");
        await workspace.RefreshAsync(areas);
        Check(workspace.Snapshot.Folders.Single().Entries.Select(e => e.Name).SequenceEqual(["z.txt", "c.txt", "d.txt", "e.txt"]),
            "删除清理旧项，新增沿当前排序附在已有项目后");
        await workspace.SetContentViewAsync(folder.Folder.Id, ContentView.Tile, 96, ContentSortKey.Name, false, reapplySort: true);
        Check(workspace.Snapshot.Folders.Single().Entries.Select(e => e.Name).SequenceEqual(["c.txt", "d.txt", "e.txt", "z.txt"]),
            "显式重选同一个排序键重新排列");
        var failure = new FailingStore(fixture.Store);
        workspace = new DesktopWorkspace(failure, new TestStartup());
        await workspace.InitializeAsync(areas);
        failure.FailOnSave = failure.Saves + 2;
        Check((await workspace.RenameContentAsync(folder.Folder.Id, Path.Combine(folder.ActualPath, "c.txt"), "x.txt")).Outcome == Outcome.RecoveryRequired,
            "文件已改名而最终状态保存失败时保留顺序意图");
        workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        Check((await workspace.InitializeAsync(areas)).Succeeded
            && workspace.Snapshot.Folders.Single().Entries.Select(e => e.Name).SequenceEqual(["x.txt", "d.txt", "e.txt", "z.txt"]),
            "中断后按身份恢复改名及原位置，其他图标不移位");
    }

    internal static async Task LegacyViews()
    {
        using var fixture = new Fixture();
        IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        DisplayArea[] areas = [new(0, 0, 1600, 1000)];
        await workspace.InitializeAsync(areas);
        await workspace.SelectRootAsync(fixture.Content);
        await workspace.CreateFolderAsync("旧网格");
        await workspace.CreateFolderAsync("旧列表");
        var records = workspace.Snapshot.Folders.Select(f => f.Folder).ToArray();
        await workspace.SetContentViewAsync(records[0].Id, true, 16, ContentSortKey.Size, true);
        await workspace.SetContentViewAsync(records[1].Id, false, 96, ContentSortKey.Modified, false);
        var path = Path.Combine(fixture.Home, "状态", "workspace.json");
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        foreach (var folder in json["Folders"]!.AsArray())
        { folder!.AsObject().Remove("ViewMode"); folder.AsObject().Remove("TileIconSize"); }
        File.WriteAllText(path, json.ToJsonString());
        var legacyBytes = File.ReadAllBytes(path);
        workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        Check((await workspace.InitializeAsync(areas)).Succeeded, "读取仅含旧Grid布尔字段的配置");
        var folders = workspace.Snapshot.Folders.Select(f => f.Folder).ToArray();
        Check(folders[0].View == ContentView.Grid && folders[0].GridIconSize == 16 && folders[0].SortKey == ContentSortKey.Size && folders[0].SortDescending
            && folders[1].View == ContentView.List && folders[1].ListIconSize == 96 && folders[1].SortKey == ContentSortKey.Modified,
            "旧视图、独立档位及排序正确映射");
        Check(folders.Zip(records).All(pair => pair.First.X == pair.Second.X && pair.First.Y == pair.Second.Y
            && pair.First.Color == pair.Second.Color && pair.First.HeaderWidth == pair.Second.HeaderWidth)
            && File.ReadAllBytes(path).SequenceEqual(legacyBytes), "合法旧布局外观保持，单纯读取不改写历史配置");
        foreach (var invalid in new[] { "ViewMode", "TileIconSize" })
        {
            var saved = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
            saved["Folders"]![0]![invalid] = 99;
            File.WriteAllText(path, saved.ToJsonString());
            Check(fixture.Store.Read().NeedsBackupRestore, "未知视图或档位进入只读备份保护而非静默重置：" + invalid);
            File.WriteAllBytes(path, legacyBytes);
        }
    }

    internal static async Task ThreeViews()
    {
        using var fixture = new Fixture();
        var store = new FailingStore(fixture.Store);
        IDesktopWorkspace workspace = new DesktopWorkspace(store, new TestStartup());
        DisplayArea[] areas = [new(0, 0, 1200, 900)];
        await workspace.InitializeAsync(areas);
        await workspace.SelectRootAsync(fixture.Content);
        await workspace.CreateFolderAsync("三视图");
        var original = workspace.Snapshot.Folders.Single().Folder;
        Check((await workspace.SetContentViewAsync(original.Id, ContentView.Tile, 96, ContentSortKey.Name, false)).Succeeded,
            "平铺可通过正式工作区提交");
        var tile = workspace.Snapshot.Folders.Single().Folder;
        Check(tile.View == ContentView.Tile && tile.TileIconSize == 96 && tile.ListIconSize == 32 && tile.GridIconSize == 48
            && tile.X == original.X && tile.HeaderWidth == original.HeaderWidth && tile.Color == original.Color,
            "三视图档位独立，切换不改外观与几何");
        store.FailOnSave = store.Saves + 1;
        Check(!(await workspace.SetContentViewAsync(original.Id, ContentView.Grid, 16, ContentSortKey.Size, true)).Succeeded
            && workspace.Snapshot.Folders.Single().Folder == tile, "失败原子保留平铺与排序");
        workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        await workspace.InitializeAsync(areas);
        Check(workspace.Snapshot.Folders.Single().Folder == tile, "重启读取明确的平铺表示");
        Check((await workspace.SetViewAsync(original.Id, false)).Succeeded
            && workspace.Snapshot.Folders.Single().Folder.View == ContentView.List, "兼容旧布尔命令可退出平铺");
        Check(!(await workspace.SetContentViewAsync(original.Id, (ContentView)99, 32, ContentSortKey.Name, false)).Succeeded,
            "拒绝未知视图而不保存");
    }

    private static void Check(bool passed, string message)
    { if (!passed) throw new Exception(message); }
}
