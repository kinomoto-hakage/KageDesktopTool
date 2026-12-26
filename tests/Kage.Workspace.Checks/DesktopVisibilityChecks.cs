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

    internal static async Task SharedLayout()
    {
        foreach (var oldScope in new bool?[] { null, false, true })
        {
            using var fixture = new Fixture();
            var folder = new FolderRecord(Guid.NewGuid(), "既有布局", 0, 0, HeaderWidth: 1100, BodyHeight: 752, Expanded: true);
            Directory.CreateDirectory(Path.Combine(fixture.Content, folder.Name));
            fixture.Store.Save(new WorkspaceState { Root = fixture.Content, Folders = [folder] });
            var path = Path.Combine(fixture.Home, "状态", "workspace.json");
            var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            if (oldScope.HasValue) json["TaskOnCurrentDesktopOnly"] = oldScope.Value;
            else json.Remove("TaskOnCurrentDesktopOnly");
            File.WriteAllText(path, json.ToJsonString());

            DisplayArea[] compact = [new(0, 0, 1100, 800)];
            DisplayArea[] expanded = [.. compact, new(1100, 0, 1200, 900)];
            var store = new FailingStore(fixture.Store);
            IDesktopWorkspace workspace = new DesktopWorkspace(store, new TestStartup());
            await workspace.InitializeAsync(compact, enableNotesLayout: true);
            await workspace.OpenNotesAsync();
            await workspace.EnableNotesLayoutAsync();
            Check((await workspace.CreateNoteAsync()).Succeeded, "新增并选中非默认便签");
            var move = workspace.BeginNotesLayout(NotesLayoutGesture.Move)!;
            move.Update(-80, -50);
            Check((await workspace.CommitNotesLayoutAsync(move)).Succeeded, "保存非居中的重叠位置");
            var selected = workspace.Notes!.SelectedId;
            Check((await workspace.CreateFolderAsync("空间不足")).Succeeded
                && !workspace.Snapshot.Folders.Last().Visible, "主屏已满时仍保留新 Folder 的记录");

            workspace = new DesktopWorkspace(store, new TestStartup());
            await workspace.InitializeAsync(expanded, enableNotesLayout: true);
            await workspace.OpenNotesAsync();
            await workspace.EnableNotesLayoutAsync();
            Check(workspace.Snapshot.Folders.First().Folder == folder
                && workspace.Snapshot.Folders.Last() is { Visible: true, Folder.X: >= 1100 }
                && workspace.Notes!.SelectedId == selected
                && workspace.Snapshot.NotesLayout is { Pinned: true, Panel.Bounds: { X: 110, Y: 100, Width: 720, Height: 500 } },
                "重启重试原先未显示的 Folder，保留主屏重叠位置与便签选择");

            Check(workspace.SetFoldersVisible(false, () => new(Outcome.Success, "")).Succeeded, "全体隐藏");
            store.FailOnSave = store.Saves + 1;
            Check((await workspace.RefreshAsync(compact)).Outcome == Outcome.Failed
                && !workspace.Snapshot.Folders.Last().Visible && !fixture.Store.Read().State.Folders.Last().LayoutHidden,
                "拔屏保存失败时临时隐藏，保留已保存的位置");
            Check((await workspace.RefreshAsync(compact)).Succeeded && fixture.Store.Read().State.Folders.Last().LayoutHidden
                && (await workspace.RefreshAsync(expanded)).Succeeded && workspace.Snapshot.Folders.Last().Visible
                && !workspace.Snapshot.FoldersVisible && workspace.Snapshot.Folders.First().Folder == folder
                && workspace.Snapshot.NotesLayout is { Pinned: true, Panel.Bounds.X: 110 },
                "恢复显示器后重试放置，保留主动隐藏与重叠状态");
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
