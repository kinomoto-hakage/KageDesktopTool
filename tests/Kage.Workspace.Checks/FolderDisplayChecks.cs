using Kage.Desktop;
using Kage.Workspace;

internal static class FolderDisplayChecks
{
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
        display.Refresh();
        Require(!edit.Closed && target.Last!.State.Folder.Color == "#234567"
            && store.Read().State.Folders.SequenceEqual(beforeSave.Folders), "保存失败保留可重试草稿且磁盘未提前提交");
        Require((await workspace.ApplyAppearanceAsync(edit)).Succeeded, "重试成功"); display.Refresh();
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
}
