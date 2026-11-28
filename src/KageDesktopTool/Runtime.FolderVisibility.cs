using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Kage.Workspace;

namespace Kage.Desktop;

internal sealed partial class Runtime
{
    private bool restoringFolderVisibility;
    private bool savingDesktopDoubleClick;
    private string? folderVisibilityFailure;
    private bool? applyingFolderVisibility;

    internal bool ApplyingFolderVisibility => applyingFolderVisibility.HasValue;
    internal bool FoldersVisibleForDisplay => applyingFolderVisibility ?? Workspace.Snapshot.FoldersVisible;
    internal bool AcceptsDesktopDoubleClick => !Exiting && !ApplyingFolderVisibility && !restoringFolderVisibility
        && !savingDesktopDoubleClick && Workspace.Snapshot is { DesktopDoubleClickEnabled: true, Folders.Count: > 0 };

    internal string? FolderVisibilityBlockReason(bool visible)
    {
        if (Interacting || committingInteraction != null) return "Folder 移动或缩放进行中，请稍后重试。";
        if (Migrating) return "存储根目录迁移或恢复进行中，请稍后重试。";
        if (Moving || Headers.Values.Any(header => header.ReceivingFiles || header.NativeHost.ReceivingFiles))
            return "文件拖放或移动进行中，请稍后重试。";
        if (ChangingFolder || ContentInputActive || !visible && (appearance != null || Headers.Values.Any(header => header.MenuOpen)))
            return "请先完成当前 Folder 操作或关闭菜单、样式窗口，再切换显隐。";
        return null;
    }

    internal void ToggleFolderVisibility(string? inputBlock = null) =>
        ChangeFolderVisibility(!Workspace.Snapshot.FoldersVisible, inputBlock);

    private OperationResult ChangeFolderVisibility(bool visible, string? inputBlock = null)
    {
        if (Exiting || ApplyingFolderVisibility || restoringFolderVisibility || savingDesktopDoubleClick
            || Workspace.Snapshot.Folders.Count == 0)
            return new(Outcome.Skipped, "全体显示状态未改变。");
        selectionInput?.ResetDesktopGesture();
        var blocked = inputBlock ?? FolderVisibilityBlockReason(visible);
        var result = blocked != null ? new OperationResult(Outcome.Conflict, blocked)
            : Workspace.SetFoldersVisible(visible, () => ApplyFolderVisibility(visible));
        RememberFolderVisibilityResult(result);
        if (result.Outcome != Outcome.Skipped) Complete("Folder 显隐", result);
        return result;
    }

    internal async Task<OperationResult> SetDesktopDoubleClickAsync(bool enabled)
    {
        if (Exiting || savingDesktopDoubleClick) return new(Outcome.Skipped, "双击显隐设置未改变。");
        if (!enabled && !Workspace.Snapshot.FoldersVisible && FolderVisibilityBlockReason(visible: true) is { } blocked)
            return new(Outcome.Conflict, blocked);
        savingDesktopDoubleClick = true;
        selectionInput?.ResetDesktopGesture();
        try
        {
            var result = await Workspace.SetDesktopDoubleClickAsync(enabled);
            if (result.Succeeded && !enabled)
            {
                var restored = await RestoreFolderVisibilityAsync();
                if (restored.Outcome is Outcome.Failed or Outcome.Conflict)
                {
                    var reverted = await Workspace.SetDesktopDoubleClickAsync(true);
                    var message = reverted.Succeeded ? "已恢复原双击开关。" : result.Message + "可从托盘重试展示。";
                    return new(restored.Outcome, restored.Message + "\n" + message);
                }
                if (restored.Succeeded) return new(Outcome.Success, result.Message + restored.Message);
            }
            return result;
        }
        finally { savingDesktopDoubleClick = false; }
    }

    private async Task<OperationResult> RestoreFolderVisibilityAsync()
    {
        if (Workspace.Snapshot.FoldersVisible || Exiting || restoringFolderVisibility)
            return new(Outcome.Skipped, "全体显示状态未改变。");
        restoringFolderVisibility = true;
        selectionInput?.ResetDesktopGesture();
        try
        {
            var result = await Workspace.RestoreFoldersVisibleAsync(() =>
            {
                if (Exiting) return new(Outcome.Skipped, "程序正在退出。");
                var blocked = FolderVisibilityBlockReason(visible: true);
                return blocked != null ? new(Outcome.Conflict, blocked) : ApplyFolderVisibility(visible: true);
            });
            RememberFolderVisibilityResult(result);
            return result;
        }
        finally { restoringFolderVisibility = false; }
    }

    private void RememberFolderVisibilityResult(OperationResult result)
    {
        if (result.Succeeded)
        {
            folderVisibilityFailure = null;
            TaskEntry?.InvalidatePreview();
        }
        if (result.Outcome == Outcome.Failed) folderVisibilityFailure = result.Message;
    }

    private OperationResult ApplyFolderVisibility(bool visible)
    {
        TaskEntry?.InvalidatePreview(force: true);
        var snapshot = Workspace.Snapshot;
        var foreground = WindowsDesktop.GetForegroundWindow();
        var wasFolder = Headers.Values.Any(header => header.OwnsInputWindow(foreground));
        var began = unchecked((uint)Environment.TickCount);
        try
        {
            var hostAvailable = WindowsDesktop.Host() != IntPtr.Zero;
            var failures = ApplyToHeaders(snapshot, visible && hostAvailable);
            if (visible && hostAvailable && WindowsDesktop.Host() == IntPtr.Zero)
            {
                hostAvailable = false;
                failures = ApplyToHeaders(snapshot, visible: false);
            }
            if (failures.Count != 0)
            {
                var rollback = ApplyToHeaders(snapshot, snapshot.FoldersVisible && WindowsDesktop.Host() != IntPtr.Zero);
                var status = rollback.Count == 0 ? "已恢复原显示状态。" : "部分窗口尚未恢复，可从设置刷新展示。";
                return new(Outcome.Failed, $"Folder 显隐切换失败。{status}\n" + string.Join("\n", failures.Concat(rollback)));
            }
            if (!visible) return new(Outcome.Success, "已主动隐藏全部 Folder。");
            if (!hostAvailable) return new(Outcome.Success, "已请求显示全部 Folder，等待桌面宿主恢复。");
            var unplaced = snapshot.Folders.Count(folder => !folder.Visible);
            return new(Outcome.Success, unplaced == 0 ? "已显示全部 Folder。" : $"已恢复展示，另有 {unplaced} 个 Folder 暂无法放置。");
        }
        finally
        {
            applyingFolderVisibility = null;
            var currentForeground = WindowsDesktop.GetForegroundWindow();
            if (wasFolder || foreground == currentForeground)
                selectionInput?.PreserveVisibilitySelection(currentForeground, began, unchecked((uint)Environment.TickCount));
        }
    }

    private List<string> ApplyToHeaders(WorkspaceSnapshot snapshot, bool visible)
    {
        applyingFolderVisibility = visible;
        var failures = new List<string>();
        foreach (var folder in snapshot.Folders)
        {
            var show = visible && folder.Visible;
            try
            {
                if (Headers.TryGetValue(folder.Folder.Id, out var header))
                {
                    header.ApplySessionVisibility(folder, show);
                    if (header.NativeHost.MatchesVisibility(show)) continue;
                }
                else if (!show) continue;
                failures.Add($"{folder.Folder.Name}：窗口未达到要求的显示状态。");
            }
            catch (Exception e) { failures.Add($"{folder.Folder.Name}：{e.Message}"); }
        }
        return failures;
    }
}
