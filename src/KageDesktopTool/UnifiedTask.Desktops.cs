using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Kage.Workspace;

namespace Kage.Desktop;

internal sealed partial class UnifiedTask
{
    private uint explorerProcess;
    private bool restoringRegistration;
    private bool pinPending;
    private bool? lastPinned;
    private Task<OperationResult>? scopeSave;
    private bool scopeSaveFailed;
    internal string? ShellNotice { get; private set; }

    internal async Task RefreshShellAsync()
    {
        if (disposed || runtime.Exiting) return;
        var process = WindowsDesktop.ExplorerProcessId();
        if (process == 0)
        {
            ReportShellUnavailable();
            return;
        }
        if (process != explorerProcess)
        {
            if (explorerProcess != 0)
            {
                restoringRegistration = true;
                shellRegistered = false;
            }
            explorerProcess = process;
        }
        try
        {
            if (restoringRegistration)
            {
                RegisterWithShell();
                restoringRegistration = false;
            }
            using var views = new WindowsTaskViews();
            lastPinned = ReadAndRestorePin(views);
            ShellNotice = null;
            if (clearFailed) InvalidatePreview();
        }
        catch (Exception error) when (error is COMException or InvalidCastException)
        {
            ReportShellUnavailable();
            return;
        }
        await RememberDesktopScopeAsync();
    }

    private bool ReadAndRestorePin(WindowsTaskViews views)
    {
        var pinned = views.IsPinned(Handle);
        // 首次登记设默认值。Explorer 重建复用同一个 HWND，沿用 Shell 保留的选择。
        if (!pinned && pinPending)
        {
            views.Pin(Handle);
            if (!views.IsPinned(Handle)) throw new COMException("Shell 尚未确认统一任务的跨桌面固定。");
            pinned = true;
        }
        pinPending = false;
        return pinned;
    }

    private async Task RememberDesktopScopeAsync()
    {
        while (scopeSave is { } pending)
        {
            await pending;
            if (ReferenceEquals(scopeSave, pending)) scopeSave = null;
        }
        if (disposed || lastPinned is not { } pinned || runtime.Workspace.Snapshot.RecoveryRequired
            || runtime.Workspace.Snapshot.RootMigration != null || runtime.Migrating
            || runtime.Workspace.Snapshot.TaskOnCurrentDesktopOnly == !pinned) return;
        var save = scopeSave = runtime.Workspace.SetTaskOnCurrentDesktopOnlyAsync(!pinned);
        try
        {
            var result = await save;
            if (result.Outcome is Outcome.Success or Outcome.Skipped) scopeSaveFailed = false;
            else if (!scopeSaveFailed)
            {
                scopeSaveFailed = true;
                runtime.Complete("统一任务桌面范围", result);
            }
        }
        finally { if (ReferenceEquals(scopeSave, save)) scopeSave = null; }
    }

    private void ReportShellUnavailable()
    {
        if (ShellNotice != null) return;
        ShellNotice = "统一任务暂无法与 Windows 桌面连接，可继续从托盘操作。";
        runtime.ReportStatus(ShellNotice);
    }
}
