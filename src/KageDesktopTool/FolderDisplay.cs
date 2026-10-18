using System;
using System.Linq;
using Kage.Workspace;

namespace Kage.Desktop;

// 调用方表达刷新目的；业务工作区仍是正式状态和有效草稿的唯一来源。
internal interface IFolderDisplay
{
    void Refresh();
    void Preview();
}

internal sealed record FolderDisplayApplication(FolderSnapshot State, bool RefreshContents, bool Preview);

// 内部目标只观察并应用本次解析结果，不参与草稿有效性或事务裁定。
internal interface IFolderDisplayTarget
{
    void Apply(FolderDisplayApplication application);
}

internal sealed class FolderDisplay(IDesktopWorkspace workspace, Guid folderId,
    Func<AppearanceInteraction?> appearance, IFolderDisplayTarget target, Action verifyAccess) : IFolderDisplay
{
    // 这是最近交给窗口的意图，不证明原生效果成功，也不替代业务状态。
    internal FolderDisplayApplication? LastApplied { get; private set; }

    public void Refresh() => Apply(refreshContents: true);
    public void Preview() => Apply(refreshContents: false);

    private void Apply(bool refreshContents)
    {
        verifyAccess();
        var current = workspace.Snapshot.Folders.FirstOrDefault(folder => folder.Folder.Id == folderId);
        if (current == null) return;
        var edit = appearance();
        var preview = edit is { Closed: false } && edit.FolderId == folderId;
        // Error 表示当前文本不合法；Preview 仍由工作区返回最后有效草稿或过期回退。
        var application = new FolderDisplayApplication(preview ? edit!.Preview : current, refreshContents, preview);
        target.Apply(application);
        LastApplied = application;
    }
}
