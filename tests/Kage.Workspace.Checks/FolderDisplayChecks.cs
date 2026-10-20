using Kage.Desktop;
using Kage.Workspace;

internal static class FolderDisplayChecks
{
    internal static async Task WindowLifetime()
    {
        using var fixture = new Fixture();
        IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        await workspace.InitializeAsync([new(0, 0, 1800, 1200)]); await workspace.SelectRootAsync(fixture.Content);
        await workspace.CreateFolderAsync("窗口代际");
        var folder = workspace.Snapshot.Folders.Single();
        var edit = workspace.BeginAppearance(folder.Folder.Id)!; edit.SetHex("#123456");
        var current = true; var reads = 0; var target = new RecordingTarget();
        IFolderDisplay old = new FolderDisplay(workspace, folder.Folder.Id, () => { reads++; return edit; },
            target, () => { }, isCurrent: () => current);
        old.Refresh();
        Require(target.Last!.State.Folder.Color == "#123456", "首次窗口从当前有效业务草稿初始化");
        var before = target.Last; var readBefore = reads;
        current = false; edit.SetHex("#ABCDEF");
        old.Refresh(); old.Preview(); old.RefreshEnvironment(true); old.ReprojectDpi();
        Require(ReferenceEquals(target.Last, before) && reads == readBefore,
            "关闭、替换或身份失效后所有旧请求在读取草稿及应用前失效");
        var freshTarget = new RecordingTarget();
        IFolderDisplay fresh = new FolderDisplay(workspace, folder.Folder.Id, () => edit, freshTarget, () => { });
        fresh.RefreshEnvironment();
        Require(freshTarget.Last!.State.Folder.Color == "#ABCDEF" && freshTarget.Last.Source == FolderDisplaySource.Appearance,
            "新窗口重新读取仍有效业务草稿，不复制旧缓存或失效标记");
        old.Preview(); Require(freshTarget.Last.State.Folder.Color == "#ABCDEF", "旧请求不会转发给新目标");
    }

    internal static async Task LayoutAndEnvironment()
    {
        using var fixture = new Fixture();
        using var store = new PausingStore(fixture.Store);
        IDesktopWorkspace workspace = new DesktopWorkspace(store, new TestStartup());
        DisplayArea[] areas = [new(0, 0, 1800, 1200)];
        await workspace.InitializeAsync(areas); await workspace.SelectRootAsync(fixture.Content);
        await workspace.CreateFolderAsync("布局来源"); await workspace.CreateFolderAsync("同会话其他目标");
        var folder = workspace.Snapshot.Folders.First();
        LayoutInteraction? layout = null;
        var target = new RecordingTarget();
        IFolderDisplay display = new FolderDisplay(workspace, folder.Folder.Id, () => null, target, () => { }, () => layout);
        display.Refresh();
        layout = workspace.BeginLayout(folder.Folder.Id)!;
        layout.BeginDrag(0, 0); layout.DragTo(600, 450); display.Preview();
        Require(target.Last is { Source: FolderDisplaySource.Layout, RefreshContents: false, Preview: true }
            && target.Last.State.Folder.X == 600 && target.Last.State.Folder.Y == 450, "当前真实布局会话通过同一 seam 显示");
        display.RefreshEnvironment();
        Require(target.Last is { Purpose: FolderDisplayPurpose.EnvironmentRetry, Source: FolderDisplaySource.Layout, RefreshContents: false }
            && target.Last.State.Folder.X == 600, "环境重试保持当前布局且不授权内容刷新");
        var other = workspace.Snapshot.Folders.Last(); var otherTarget = new RecordingTarget();
        IFolderDisplay otherDisplay = new FolderDisplay(workspace, other.Folder.Id, () => null, otherTarget, () => { }, () => layout);
        otherDisplay.Preview();
        Require(otherTarget.Last is { Source: FolderDisplaySource.Layout } && otherTarget.Last.State.Folder == other.Folder,
            "同会话相关 Folder 各读取对应快照，目标不必是拥有窗口");
        store.PauseNextSave = true;
        var committing = workspace.CommitLayoutAsync(layout);
        try
        {
            await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            display.RefreshEnvironment(true);
            Require(!committing.IsCompleted && target.Last is { Source: FolderDisplaySource.Layout, RefreshContents: false }
                && target.Last.State.Folder.X == 600 && workspace.Snapshot.Folders.First().Folder.X == folder.Folder.X
                && fixture.Store.Read().State.Folders.First().X == folder.Folder.X,
                "真实工作区提交暂停在存储边界时，环境恢复仍读取当前会话预览且正式状态未提前改变");
        }
        finally { store.Continue.Set(); }
        Require((await committing).Succeeded, "释放存储边界后真实布局提交完成");
        layout = null;
        display.RefreshEnvironment(true);
        Require(target.Last is { Purpose: FolderDisplayPurpose.EnvironmentRecreate, Preview: true, RefreshContents: false }
            && target.Last.State.Folder.X == 600, "会话结束本身不清最近预览，环境重建不退回旧正式位置");
        display.Refresh();
        Require(target.Last is { Source: FolderDisplaySource.Formal, Preview: false, RefreshContents: true }
            && target.Last.State.Folder.X == 600, "获准完整刷新交接到真实布局提交结果");
        var changed = workspace.BeginLayout(folder.Folder.Id)!; changed.BeginDrag(0, 0); changed.DragTo(100, 50);
        await workspace.CommitLayoutAsync(changed);
        File.WriteAllText(Path.Combine(folder.ActualPath, "避让.txt"), "等待正式刷新");
        display.RefreshEnvironment();
        Require(target.Last!.State.Folder.X == 600 && !target.Last.RefreshContents && target.Last.State.FileCount == 0,
            "完整刷新被输入避让期间不提前采用正式几何或枚举目录");
        await workspace.RefreshAsync(areas); display.Refresh();
        Require(target.Last!.State.Folder.X == 700 && target.Last.State.FileCount == 1 && target.Last.RefreshContents,
            "避让结束后完整刷新交接新正式位置与真实内容");
        display.ReprojectDpi();
        Require(target.Last is { Purpose: FolderDisplayPurpose.DpiReprojection, RefreshContents: false, Preview: false, UpdateContentsOnScale: true },
            "正式 DPI 重投影仅在目标缩放变化时授权既有图标更新");
        layout = workspace.BeginLayout(folder.Folder.Id)!; layout.BeginDrag(0, 0); layout.DragTo(30, 20);
        display.ReprojectDpi();
        Require(target.Last is { Source: FolderDisplaySource.Layout, Preview: true, UpdateContentsOnScale: false, RefreshContents: false }
            && target.Last.State.Folder.X == 730, "DPI 重投影重新取得当前布局但复用预览内容图标");
    }

    internal static async Task ContentAndPreview()
    {
        using var fixture = new Fixture();
        IDesktopWorkspace workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        await workspace.InitializeAsync([new(0, 0, 1800, 1200)]);
        await workspace.SelectRootAsync(fixture.Content);
        await workspace.CreateFolderAsync("显示内容");
        var folder = workspace.Snapshot.Folders.Single();
        AppearanceInteraction? edit = null;
        var target = new RecordingTarget();
        IFolderDisplay display = new FolderDisplay(workspace, folder.Folder.Id, () => edit, target, () => { });
        display.Refresh();
        Require(target.Last is { RefreshContents: true, Preview: false } && target.Last.State.Folder.Name == "显示内容",
            "正式完整刷新携带名称、内容和正式策略");
        edit = workspace.BeginAppearance(folder.Folder.Id)!;
        edit.SetHex("#123456"); edit.SetOpacity(.3); edit.SetFrosted(true); edit.SetFrostedStrength(83);
        display.Preview();
        Require(target.Last is { RefreshContents: false, Preview: true } && target.Last.State.Folder.Color == "#123456"
            && target.Last.State.Folder.Opacity == .3 && target.Last.State.Folder.FrostedStrength == 83,
            "样式预览向一个目标交付一致状态且复用内容图标");
        File.WriteAllText(Path.Combine(folder.ActualPath, "新增.txt"), "目录变化");
        display.Preview();
        Require(target.Last!.State.FileCount == 0 && !target.Last.RefreshContents,
            "单次预览不重新枚举真实目录");
        await workspace.RefreshAsync([new(0, 0, 1800, 1200)]);
        display.Refresh();
        Require(target.Last is { RefreshContents: true, Source: FolderDisplaySource.Appearance } && target.Last.State.Folder.Color == "#123456"
            && target.Last.State.FileCount == 1 && target.Last.State.Entries.Single().Name == "新增.txt"
            && workspace.Snapshot.Folders.Single().Folder.Color != "#123456",
            "完整刷新仍显示有效草稿和真实新增内容，不提前保存");
        Require(!target.Last.Preview, "完整刷新即使来自草稿也保留原有目标 DPI 图标刷新策略");
    }

    internal static async Task Transactions()
    {
        using var fixture = new Fixture();
        var store = new FailingStore(fixture.Store);
        IDesktopWorkspace workspace = new DesktopWorkspace(store, new TestStartup());
        DisplayArea[] displays = [new(0, 0, 1800, 1200)];
        await workspace.InitializeAsync(displays); await workspace.SelectRootAsync(fixture.Content);
        await workspace.CreateFolderAsync("样式事务"); await workspace.CreateFolderAsync("独立目标");
        var original = workspace.Snapshot.Folders.First();
        var other = workspace.Snapshot.Folders.Last();
        AppearanceInteraction? edit = workspace.BeginAppearance(original.Folder.Id)!;
        var target = new RecordingTarget(); var independent = new RecordingTarget();
        IFolderDisplay display = new FolderDisplay(workspace, original.Folder.Id, () => edit, target, () => { });
        IFolderDisplay otherDisplay = new FolderDisplay(workspace, other.Folder.Id, () => edit, independent, () => { });
        edit.SetHex("#234567"); edit.SetFrostedStrength(75); display.Preview();
        edit.SetHex("非法"); edit.SetFrostedStrength(101); display.Preview();
        otherDisplay.Refresh();
        Require(target.Last!.State.Folder.Color == "#234567" && target.Last.State.Folder.FrostedStrength == 75
            && independent.Last!.State.Folder == other.Folder && !independent.Last.Preview,
            "输入错误保留有效草稿，其他 Folder 独立读取正式状态");
        edit.SetHex("#234567"); edit.SetFrostedStrength(75);
        var layout = workspace.BeginLayout(original.Folder.Id)!;
        layout.BeginDrag(0, 0); layout.DragTo(600, 500);
        Require((await workspace.CommitLayoutAsync(layout)).Succeeded, "准备后来布局");
        await workspace.SetContentViewAsync(original.Folder.Id, true, 96, ContentSortKey.Size, true);
        display.Refresh();
        Require(target.Last!.State.Folder.X == 600 && target.Last.State.Folder.Y == 500
            && target.Last.State.Folder.Grid && target.Last.State.Folder.GridIconSize == 96
            && target.Last.State.Folder.Color == "#234567", "纯样式草稿由工作区合并后来布局和查看变化");
        var beforeSave = store.Read().State;
        store.FailOnSave = store.Saves + 1;
        Require(!(await workspace.ApplyAppearanceAsync(edit)).Succeeded, "注入真实存储边界保存失败");
        display.RefreshEnvironment(true);
        Require(target.Last is { RefreshContents: false } && target.Last.State.Folder.Color == "#234567",
            "保存失败后环境重建仍显示可重试草稿");
        display.Refresh();
        Require(!edit.Closed && target.Last!.State.Folder.Color == "#234567"
            && store.Read().State.Folders.SequenceEqual(beforeSave.Folders), "保存失败保留可重试草稿且磁盘未提前提交");
        Require((await workspace.ApplyAppearanceAsync(edit)).Succeeded, "重试成功");
        display.RefreshEnvironment();
        Require(target.Last!.State.Folder.Color == "#234567" && !target.Last.RefreshContents,
            "样式会话已关闭而完整刷新未到时沿最近显示交接");
        display.Refresh();
        Require(target.Last is { Preview: false, RefreshContents: true } && target.Last.State.Folder.Color == "#234567",
            "应用成功后完整刷新交接到正式状态");
        edit = workspace.BeginAppearance(original.Folder.Id)!; edit.SetHex("#ABCDEF");
        var newer = workspace.BeginAppearance(original.Folder.Id)!; newer.SetHex("#334455");
        Require((await workspace.ApplyAppearanceAsync(newer)).Succeeded, "准备后来正式样式"); display.Preview();
        Require(target.Last!.State.Folder.Color == "#334455" && !(await workspace.ApplyAppearanceAsync(edit)).Succeeded,
            "过期草稿通过工作区回退，缓存不覆盖后来正式样式");
        workspace.CancelAppearance(edit); display.Refresh();
        edit = workspace.BeginAppearance(original.Folder.Id)!; edit.SetHex("#ABCDEF"); display.Preview();
        workspace.CancelAppearance(edit); display.Refresh();
        Require(target.Last is { Preview: false } && target.Last.State.Folder.Color == "#334455", "取消恢复正式样式");
    }

    private static void Require(bool condition, string message)
    { if (!condition) throw new Exception(message); }

    private sealed class RecordingTarget : IFolderDisplayTarget
    {
        internal FolderDisplayApplication? Last { get; private set; }
        public void Apply(FolderDisplayApplication application) => Last = application;
    }

    // 只控制外部存储边界，布局有效性、合法放置和提交仍由真实工作区裁定。
    private sealed class PausingStore(IWorkspaceStore inner) : IWorkspaceStore, IDisposable
    {
        internal bool PauseNextSave;
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal ManualResetEventSlim Continue { get; } = new(false);
        public StateRead Read() => inner.Read();
        public void Save(WorkspaceState state)
        {
            if (PauseNextSave)
            {
                PauseNextSave = false; Entered.TrySetResult();
                if (!Continue.Wait(TimeSpan.FromSeconds(10))) throw new IOException("存储边界检查未及时释放");
            }
            inner.Save(state);
        }
        public void RestoreBackup() => inner.RestoreBackup();
        public void Dispose() { Continue.Set(); Continue.Dispose(); }
    }
}
