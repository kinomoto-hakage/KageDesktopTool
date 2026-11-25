using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Kage.Workspace;

namespace Kage.Desktop;

internal sealed partial class Runtime
{
    private bool exitQueued;
    private bool checkingExit;

    internal void RequestExit()
    {
        if (Exiting || exitQueued || checkingExit) return;
        exitQueued = true;
        Controller.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(async () =>
        {
            exitQueued = false;
            await ExitAsync();
        }));
    }

    internal async Task ExitAsync()
    {
        if (Exiting || checkingExit) return;
        checkingExit = true;
        try
        {
            taskBlockedStatus = null;
            if (RequestSafeCancellation() is { } reason) { ReportTaskBlocked(reason); return; }
            if (TaskEntry?.ModalAllows(appearance) == false) return;
            CancelLayoutPreview();
            NotesLayout?.CancelGesture();
            if (NotesPanel is not { } notes) await FinishExitAsync();
            else if (!await notes.TryExitAsync(FinishExitAsync))
                ReportTaskBlocked("请先完成便签操作并保存修改，再退出。");
        }
        finally { checkingExit = false; }
    }

    private string? RequestSafeCancellation()
    {
        if (rootMigration is { } migration)
        {
            migration.Cancel();
            return "请等待根目录迁移或恢复的最终结果，再次退出。";
        }
        if (Workspace.Snapshot.RootMigration != null) return "请先在设置恢复原存储位置，再正常退出。";
        if (moveDialog is { } move)
        {
            move.Cancel();
            return "正在结束文件移动，请等待逐项结果后再退出。";
        }
        if (folderAction is { IsRename: false } or { Busy: true })
            return "请先完成或关闭 Folder 操作窗口再退出。";
        if (DraggingFiles || Headers.Values.Any(header => header.ReceivingFiles || header.NativeHost.ReceivingFiles
            || header.Contents.PointerInput.ActiveOutsideRename || header.MenuOpen || header.Contents.ViewMenuOpen))
            return "请先完成文件拖放或关闭操作菜单，再次退出。";
        if (creating || openingNotes || committingInteraction != null || applyingFolderVisibility.HasValue
            || restoringFolderVisibility || savingDesktopDoubleClick || appearance?.Saving == true)
            return "请等待当前工作区操作完成，再次退出。";
        return null;
    }

    private async Task FinishExitAsync()
    {
        if (Exiting) return;
        if (RequestSafeCancellation() is { } reason) { ReportTaskBlocked(reason); return; }
        if (TaskEntry is { } task) await task.RefreshShellAsync();
        if (RequestSafeCancellation() is { } afterShell) { ReportTaskBlocked(afterShell); return; }
        if (TaskEntry?.ModalAllows(appearance) == false) return;
        if (folderAction is { } action && !await action.SaveRenameForExitAsync())
        {
            ReportTaskBlocked("Folder 改名尚未保存，请处理后再次退出。");
            return;
        }
        foreach (var contents in Headers.Values.Select(header => header.Contents).ToArray())
        {
            if (!await contents.SaveRenameAsync())
            {
                ReportTaskBlocked("项目改名尚未保存，请处理后再次退出。");
                return;
            }
        }
        if (RequestSafeCancellation() is { } busy) { ReportTaskBlocked(busy); return; }
        if (TaskEntry?.ModalAllows(appearance) == false) return;
        if (folderAction?.HasRenameDraft == true || Headers.Values.Any(header => header.Contents.Renaming))
        {
            ReportTaskBlocked("请先完成新输入的改名，再次退出。");
            return;
        }
        if (appearance is { HasDraft: true } style)
        {
            var discard = MessageBox.Show(style, "放弃未应用的 Folder 样式并退出 KageDesktopTool？\n选择“否”返回样式窗口。",
                "退出 KageDesktopTool", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (discard != MessageBoxResult.Yes) return;
        }

        // 保存失败时保留窗口和草稿，等待下一次明确的退出请求。
        var renameInput = folderAction?.NameInput;
        if (renameInput != null) renameInput.IsReadOnly = true;
        exiting = true;
        try
        {
            var result = await Workspace.RefreshAsync(WindowsDesktop.Displays());
            if (result.Outcome == Outcome.Failed || Workspace.Snapshot.RootMigration != null)
            { ReportTaskBlocked("退出前保存未完成。" + result.Message); return; }
            Dispose();
            try { if (onIsolatedShutdown != null) await onIsolatedShutdown(); }
            finally { Application.Current.Shutdown(); }
        }
        finally
        {
            if (renameInput != null && !disposed) renameInput.IsReadOnly = false;
            exiting = false;
        }
    }
}
