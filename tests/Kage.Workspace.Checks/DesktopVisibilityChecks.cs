using Kage.Workspace;
using System.Text.Json.Nodes;

internal static class DesktopVisibilityChecks
{
    internal static async Task Session()
    {
        using var fixture = new Fixture();
        var store = new FailingStore(fixture.Store);
        IDesktopWorkspace workspace = new DesktopWorkspace(store, new TestStartup());
        DisplayArea[] displays = [new(0, 0, 1500, 1000, 1.5)];
        await workspace.InitializeAsync(displays);
        await workspace.SelectRootAsync(fixture.Content);
        OperationResult Applied() => new(Outcome.Success, "窗口已切换");
        Check(workspace.SetFoldersVisible(false, () => throw new Exception("零 Folder 不调用窗口")).Outcome == Outcome.Skipped
            && workspace.Snapshot.FoldersVisible, "零 Folder 保留会话状态");
        var creation = await workspace.CreateFolderAsync("显隐夹具");
        Check(creation.Succeeded, "建立隔离 Folder：" + creation.Message);
        await workspace.ToggleFolderAsync(workspace.Snapshot.Folders.Single().Folder.Id);
        var before = workspace.Snapshot.Folders.Single();
        var saves = store.Saves;
        var layout = workspace.BeginLayout(before.Folder.Id)!;
        Check(workspace.SetFoldersVisible(false, Applied).Outcome == Outcome.Conflict && !layout.Closed,
            "编辑布局时拒绝显隐，布局会话保留");
        layout.Cancel();
        OperationResult AppliedOnce()
        {
            Check(workspace.SetFoldersVisible(false, Applied).Outcome == Outcome.Conflict, "切换中不接受重复请求");
            return Applied();
        }
        Check(workspace.SetFoldersVisible(false, AppliedOnce).Succeeded && !workspace.Snapshot.FoldersVisible
            && workspace.Snapshot.Folders.Single() == before && before.Visible && store.Saves == saves, "主动隐藏保留占位和展开状态，不写配置");
        var failed = workspace.SetFoldersVisible(true, () => new(Outcome.Failed, "窗口切换失败"));
        Check(failed.Outcome == Outcome.Failed && !workspace.Snapshot.FoldersVisible, "窗口切换失败保留原请求");
        await workspace.ReportDesktopAvailabilityAsync(false);
        await workspace.RefreshAsync([new DisplayArea(-900, 0, 900, 800)]);
        await workspace.ReportDesktopAvailabilityAsync(true);
        Check(!workspace.Snapshot.FoldersVisible && workspace.Snapshot.Folders.Single().Visible
            && workspace.Snapshot.Folders.Single().Folder.X < 0, "隐藏期间修复布局并保持隐藏");
        IDesktopWorkspace restarted = new DesktopWorkspace(store, new TestStartup());
        await restarted.InitializeAsync(displays);
        Check(restarted.Snapshot.FoldersVisible, "重启显示");
    }

    internal static async Task Preference()
    {
        using var fixture = new Fixture();
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content });
        var statePath = Path.Combine(fixture.Home, "状态", "workspace.json");
        var json = JsonNode.Parse(File.ReadAllText(statePath))!.AsObject();
        json.Remove(nameof(WorkspaceState.DesktopDoubleClickEnabled));
        File.WriteAllText(statePath, json.ToJsonString());
        var store = new FailingStore(fixture.Store);
        IDesktopWorkspace workspace = new DesktopWorkspace(store, new TestStartup());
        DisplayArea[] displays = [new(0, 0, 1500, 1000, 1.5)];
        await workspace.InitializeAsync(displays);
        Check(workspace.Snapshot.DesktopDoubleClickEnabled, "已有配置缺少开关时默认开启");
        var creation = await workspace.CreateFolderAsync("开关夹具");
        Check(creation.Succeeded, "建立隔离 Folder：" + creation.Message);
        Check(workspace.SetFoldersVisible(false, () => new(Outcome.Success, "已隐藏")).Succeeded, "先隐藏 Folder");
        store.FailOnSave = store.Saves + 1;
        Check((await workspace.SetDesktopDoubleClickAsync(false)).Outcome == Outcome.Failed
            && workspace.Snapshot is { DesktopDoubleClickEnabled: true, FoldersVisible: false }, "保存失败保留原开关及隐藏状态");
        Check((await workspace.SetDesktopDoubleClickAsync(false)).Succeeded, "可重试保存关闭");
        IDesktopWorkspace restarted = new DesktopWorkspace(store, new TestStartup());
        await restarted.InitializeAsync(displays);
        Check(restarted.Snapshot is { DesktopDoubleClickEnabled: false, FoldersVisible: true }, "仅持久化开关，重启恢复显示");
    }

    internal static async Task TaskDesktopScope()
    {
        using var fixture = new Fixture();
        fixture.Store.Save(new WorkspaceState { Root = fixture.Content });
        var store = new FailingStore(fixture.Store);
        DisplayArea[] displays = [new(0, 0, 1200, 900)];
        IDesktopWorkspace workspace = new DesktopWorkspace(store, new TestStartup());
        await workspace.InitializeAsync(displays);
        Check(!workspace.Snapshot.TaskOnCurrentDesktopOnly, "缺少桌面范围设置时默认全桌面共享");
        Check((await workspace.CreateFolderAsync("共享内容")).Succeeded, "建立共享 Folder");
        var record = workspace.Snapshot.Folders.Single().Folder;
        var layout = workspace.BeginLayout(record.Id)!;
        store.FailOnSave = store.Saves + 1;
        Check((await workspace.SetTaskOnCurrentDesktopOnlyAsync(true)).Outcome == Outcome.Failed
            && !workspace.Snapshot.TaskOnCurrentDesktopOnly && !layout.Closed, "范围保存失败保留原状态与布局交互");
        Check((await workspace.SetTaskOnCurrentDesktopOnlyAsync(true)).Succeeded && !layout.Closed, "范围可重试并在布局交互期间保存");
        layout.Cancel();
        IDesktopWorkspace restarted = new DesktopWorkspace(store, new TestStartup());
        await restarted.InitializeAsync(displays);
        Check(restarted.Snapshot.TaskOnCurrentDesktopOnly && restarted.Snapshot.Folders.Single().Folder == record,
            "重启记住 Windows 范围选择，并沿用原内容与布局");
        Check((await restarted.SetTaskOnCurrentDesktopOnlyAsync(false)).Succeeded && !restarted.Snapshot.TaskOnCurrentDesktopOnly,
            "再次选择全桌面显示可恢复默认范围");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
