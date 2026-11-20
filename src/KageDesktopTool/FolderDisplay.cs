using System;
using System.Linq;
using Kage.Workspace;

namespace Kage.Desktop;

// 调用方表达刷新目的；业务工作区仍是正式状态和有效草稿的唯一来源。
internal interface IFolderDisplay
{
    void Refresh();
    void Preview();
    void RefreshEnvironment(bool recreateBackdrop = false);
    void ReprojectDpi();
}

internal enum FolderDisplaySource { Formal, Appearance, Layout }
internal enum FolderDisplayPurpose { FullRefresh, Preview, EnvironmentRetry, EnvironmentRecreate, DpiReprojection }

internal sealed record FolderDisplayApplication(FolderSnapshot State, FolderDisplaySource Source, FolderDisplayPurpose Purpose)
{
    internal bool RefreshContents => Purpose == FolderDisplayPurpose.FullRefresh;
    // 此策略只取决于刷新目的；草稿来源的完整刷新仍读取适用目标 DPI 图标。
    internal bool Preview { get; init; } = Purpose == FolderDisplayPurpose.Preview;
    internal bool UpdateContentsOnScale => Purpose == FolderDisplayPurpose.DpiReprojection && !Preview;
}

// 内部目标只观察并应用本次解析结果，不参与草稿有效性或事务裁定。
internal interface IFolderDisplayTarget
{
    void Apply(FolderDisplayApplication application);
}

internal sealed class FolderDisplay(IDesktopWorkspace workspace, Guid folderId,
    Func<AppearanceInteraction?> appearance, IFolderDisplayTarget target, Action verifyAccess,
    Func<LayoutInteraction?>? layout = null, Func<bool>? isCurrent = null) : IFolderDisplay
{
    // 这是最近交给窗口的意图，不证明原生效果成功，也不替代业务状态。
    internal FolderDisplayApplication? LastApplied { get; private set; }

    public void Refresh() => Apply(FolderDisplayPurpose.FullRefresh);
    public void Preview() => Apply(FolderDisplayPurpose.Preview);
    public void RefreshEnvironment(bool recreateBackdrop = false) => Apply(recreateBackdrop
        ? FolderDisplayPurpose.EnvironmentRecreate : FolderDisplayPurpose.EnvironmentRetry);
    public void ReprojectDpi() => Apply(FolderDisplayPurpose.DpiReprojection);

    private void Apply(FolderDisplayPurpose purpose)
    {
        verifyAccess();
        if (isCurrent?.Invoke() == false) return;
        var current = workspace.Snapshot.Folders.FirstOrDefault(folder => folder.Folder.Id == folderId);
        if (current == null) return;
        var edit = appearance();
        var draft = edit is { Closed: false } && edit.FolderId == folderId ? edit.TryGetPreview() : null;
        var preview = draft != null;
        var moving = layout?.Invoke()?.Folders.FirstOrDefault(folder => folder.Folder.Id == folderId);
        if (moving != null) moving = moving with { Entries = current.Entries, FileCount = current.FileCount,
            ActualPath = current.ActualPath, Notice = current.Notice };
        // Error 表示当前文本不合法；Preview 仍由工作区返回最后有效草稿或过期回退。
        var application = new FolderDisplayApplication(draft ?? moving ?? current,
            preview ? FolderDisplaySource.Appearance : moving != null ? FolderDisplaySource.Layout : FolderDisplaySource.Formal, purpose)
        { Preview = purpose != FolderDisplayPurpose.FullRefresh && (preview || moving != null || purpose == FolderDisplayPurpose.Preview) };
        if (purpose is FolderDisplayPurpose.EnvironmentRetry or FolderDisplayPurpose.EnvironmentRecreate or FolderDisplayPurpose.DpiReprojection
            && !preview && moving == null && LastApplied is { } last)
            application = last with { Purpose = purpose };
        target.Apply(application);
        LastApplied = application;
    }
}
