using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Kage.Workspace;

namespace Kage.Desktop;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--notes-restart-child-check") return NotesEditorChecks.RunRestart(args[1], args[2]);
        if (args.Contains("--notes-editor-check")) return NotesEditorChecks.Run();
        if (args.Contains("--notes-layout-check")) return NotesEditorChecks.Run("notes-layout");
        if (args.Contains("--notes-images-check")) return NotesEditorChecks.Run("notes-images");
        if (args.Contains("--notes-resources-check")) return NotesEditorChecks.Run("notes-resources");
        if (args.Contains("--notes-migration-check")) return NotesEditorChecks.Run("notes-migration");
        if (args.Length == 3 && args[0] == "--notes-clipboard-receiver-check") return NotesResourceChecks.ReceiveClipboard(args[1], args[2]);
        if (args.Length == 1 && args[0] == "--notes-manual-check") return NotesManualChecks.Run();
        if (args.Length == 1 && args[0] == "--unified-task-manual-check") return NotesManualChecks.Run(unifiedTask: true);
        if (args.Contains("--unified-task-check")) return UnifiedTaskWindowsChecks.Run(args.Contains("--entry-only"),
            args.Contains("--activation-exit"), args.Contains("--cold-start-only"), args.Contains("--style-preview-only"));
        if (args.Length is 2 or 3 && args[0] == "--unified-task-restart-child-check") return UnifiedTaskProbeChecks.Run("restart-child", args[1], args.Contains("--product"));
        if (args.Contains("--unified-task-probe-check")) return UnifiedTaskProbeChecks.Run(args.FirstOrDefault(a => a.StartsWith("--phase="))?[8..] ?? "preview", product: args.Contains("--product"));
        if (args.Contains("--backdrop-frames-check")) return BackdropFrameChecks.Run(args);
        if (args.Contains("--folder-surface-check")) return FolderSurfaceChecks.Run();
        if (args.Contains("--row-snapping-check")) return RowSnappingChecks.Run(args.Contains("--smoke"), args.Contains("--cases-only"));
        if (args.Contains("--views-appearance-check")) return ViewsAppearanceChecks.Run(args.Contains("--rename-only"));
        if (args.Contains("--about-settings-check")) return AboutSettingsChecks.Run(args.Contains("--recovery-probe"));
        if (args.Contains("--desktop-gestures-recovery-check")) return DesktopGestureRecoveryWindowsChecks.Run();
        if (args.Contains("--desktop-held-gestures-protocol-check")) return DesktopHeldGestureProtocolChecks.Run();
        if (args.Contains("--desktop-held-gestures-check")) return DesktopHeldGestureWindowsChecks.Run();
        if (args.Contains("--desktop-gestures-protocol-check")) return DesktopGestureProtocolChecks.Run();
        if (args.Contains("--desktop-gestures-check")) return DesktopGestureWindowsChecks.Run();
        if (args.Contains("--desktop-keyboard-check")) return DesktopKeyboardWindowsChecks.Run();
        if (args.Contains("--effective-display-transition-check")) return EffectiveDisplayTransitionChecks.Run();
        if (args.Contains("--native-host-check")) return NativeFolderHostChecks.Run();
        if (args.Contains("--native-host-retention-check")) return NativeFolderRetentionChecks.Run();
        if (args.Contains("--native-host-failure-check")) return NativeFolderFailureChecks.Run();
        if (args.Contains("--native-host-failure-ole-check")) return FileMoveChecks.Run(true, nativeFailures: true);
        if (args.Contains("--frosted-strength-check")) return FrostedStrengthChecks.Run();
        if (args.Contains("--frosted-strength-controls-check")) return FrostedStrengthControlsChecks.Run();
        if (args.Contains("--frosted-system-check")) return FrostedSystemChecks.Run(args.Contains("--real-settings"), args.Contains("--real-energy"));
        if (args.Contains("--frosted-input-check")) return FrostedInputChecks.Run(args.Contains("--unavailable"));
        if (args.Contains("--frosted-four-way-check")) return ContentInputChecks.RunFourWay(true,
            Enum.TryParse<HeaderPosition>(args.FirstOrDefault(a => a.StartsWith("--direction="))?[12..], out var checkedDirection) ? checkedDirection : null);
        if (args.Contains("--frosted-restart-check")) return ContentInputChecks.RunFourWayRestart(true);
        if (args.Contains("--frosted-content-check")) return ContentInputChecks.Run(frosted: true, doubleClickOnly: args.Contains("--double-click-only"));
        if (args.Contains("--frosted-ole-check")) return FileMoveChecks.Run(true, tile: args.Contains("--tile"));
        if (args.Contains("--frosted-desktop-recovery-check")) return DesktopRecoveryChecks.Run(true, args.Contains("--manual-wind"));
        if (args.Contains("--frosted-lifecycle-check")) return FrostedLifecycleChecks.Run(args.Contains("--drag-only"));
        if (args.Contains("--frosted-combined-check")) return FrostedCombinedChecks.Run();
        if (args.Contains("--frosted-dpi-check")) return DisplayDpiChecks.Run(true);
        if (args.Contains("--frosted-capture-check")) return FrostedCaptureChecks.Run();
        if (args.Length == 2 && args[0] == "--selection-target-check") return ContentInputChecks.SelectionTarget(args[1]);
        if (args.Contains("--publish-check")) return PublishChecks.Run();
        if (args.Contains("--tray-icon-check")) return TrayIconChecks.Run();
        if (args.Contains("--tray-session-check")) return TraySessionChecks.Run();
        if (args.Contains("--desktop-visibility-check")) return DesktopVisibilityChecks.Run(args.Contains("--explorer-recovery"));
        if (args.Contains("--release-workflow-check")) return ReleaseWorkflowChecks.Run().GetAwaiter().GetResult();
        if (args.Contains("--session-check")) return SessionChecks.Run(args.Contains("--instance-only"));
        if (args.Contains("--desktop-recovery-check")) return DesktopRecoveryChecks.Run(manualWinD: args.Contains("--manual-wind"));
        if (args.Contains("--manual-desktop-check")) return ManualDesktopChecks.Run();
        if (args.Contains("--content-layout-check")) return ContentLayoutChecks.Run();
        if (args.Length == 2 && args[0] == "--geometry-restart-child-check") return GeometryRestartChecks.Run(args[1]);
        if (args.Contains("--geometry-restart-check")) return GeometryRestartChecks.Run();
        if (args.Contains("--geometry-input-check")) return GeometryInputChecks.Run(args.Contains("--style-transition-only"), args.Contains("--transactions-only"));
        if (args.Contains("--layout-input-check")) return LayoutInputChecks.Run();
        if (args.Contains("--four-way-input-check")) return ContentInputChecks.RunFourWay();
        if (args.Contains("--style-layout-feedback-check")) return ContentInputChecks.RunStyleLayoutFeedback();
        if (args.Contains("--four-way-restart-check")) return ContentInputChecks.RunFourWayRestart();
        if (args.Contains("--content-input-check")) return ContentInputChecks.Run(args.Contains("--identity-only"), args.Contains("--refresh-only"), args.Contains("--menu-placement-only"), args.Contains("--menu-latency-only"), args.Contains("--grid-names-only"), args.Contains("--selection-only"));
        if (args.Contains("--shell-diagnostics-check")) return ShellDiagnosticsChecks.Run(args.Contains("--icons-only"), args.Contains("--cancel-only"));
        if (args.Contains("--shell-image-check")) return ShellImageChecks.Run();
        if (args.Contains("--display-dpi-check")) return DisplayDpiChecks.Run();
        if (args.Contains("--appearance-check")) return AppearanceChecks.Run();
        if (args.Contains("--settings-notification-check")) return SettingsNotificationChecks.Run(args.Contains("--notification-only"), args.Contains("--settings-only"));
        if (args.Contains("--file-move-check")) return FileMoveChecks.Run(transparent: args.Contains("--transparent"), tile: args.Contains("--tile"));
        if (args.Contains("--move-progress-check")) return MoveProgressChecks.Run(args.Contains("--quick-only"));
        if (args.Contains("--folder-action-check")) return FolderActionChecks.Run();
        if (args.Contains("--root-migration-check")) return RootMigrationChecks.Run();
        if (args.Contains("--migration-recovery-check")) return MigrationRecoveryChecks.Run();
        if (args.Length == 2 && args[0] == "--open-target-check")
        {
            File.WriteAllText(args[1], "隔离目标已被 Windows Shell 打开");
            return 0;
        }
        if (args.Length == 2 && args[0] == "--instance-check")
        {
            using var check = new SingleInstance(args[1]);
            if (check.IsOwner) return 2;
            check.SendSettingsAsync().GetAwaiter().GetResult();
            return 0;
        }
        if (args.Length == 3 && args[0] == "--instance-result-check" && Guid.TryParse(args[2], out var resultId))
        {
            using var check = new SingleInstance(args[1]);
            if (check.IsOwner) return 2;
            check.SendResultAsync(resultId).GetAwaiter().GetResult();
            return 0;
        }
        var stateDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KageDesktopTool");
        Runtime? runtime = null;
        var activation = new TaskCompletionSource<Guid?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var toastLaunch = false;
        string? notificationRegistrationError = null;
        try
        {
            WindowsNotifications.Register(argument =>
            {
                var id = WindowsNotifications.ResultId(argument);
                activation.TrySetResult(id);
                runtime?.Dispatch(() => runtime.ShowResults(id));
            });
            toastLaunch = WindowsNotifications.WasActivated;
        }
        catch (Exception e) { notificationRegistrationError = e.Message; }
        using var instance = new SingleInstance(stateDirectory);
        if (!instance.IsOwner)
        {
            try
            {
                if (toastLaunch)
                {
                    var id = activation.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                    instance.SendResultAsync(id).GetAwaiter().GetResult();
                }
                else instance.SendSettingsAsync().GetAwaiter().GetResult();
                return 0;
            }
            catch (Exception e) { MessageBox.Show($"程序已运行，但设置请求未送达：{e.Message}", "Kage 桌面整理"); return 1; }
        }
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.DispatcherUnhandledException += (_, e) =>
        {
            runtime?.Complete("操作异常", new OperationResult(Outcome.Failed, e.Exception.Message));
            e.Handled = true;
        };
        application.Startup += async (_, _) =>
        {
            var workspace = new DesktopWorkspace(new JsonWorkspaceStore(stateDirectory),
                new WindowsStartup(Path.Combine(AppContext.BaseDirectory, "KageDesktopTool.exe")));
            runtime = await StartDesktopRuntimeAsync(workspace, stateDirectory);
            if (notificationRegistrationError != null)
                runtime.Complete("通知注册", new OperationResult(Outcome.Failed, "系统通知注册不可用；操作结果仍会保存：" + notificationRegistrationError));
            instance.Listen(() => runtime.Dispatch(runtime.ShowSettings), message => runtime.Dispatch(() => runtime.ReportStatus(message)), id => runtime.Dispatch(() => runtime.ShowResults(id)));
            if (activation.Task.IsCompletedSuccessfully) runtime.ShowResults(activation.Task.Result);
            else if (!toastLaunch && (workspace.Snapshot.Notices.Count != 0 || workspace.Snapshot.RecoveryRequired)) runtime.ShowSettings();
        };
        try { application.Run(); }
        finally { runtime?.Dispose(); WindowsNotifications.Unregister(); }
        return 0;
    }

    internal static async Task<Runtime> StartDesktopRuntimeAsync(IDesktopWorkspace workspace, string? resultDirectory = null)
    {
        await workspace.InitializeAsync(WindowsDesktop.Displays(), enableNotesLayout: true);
        // 只恢复已登记的便签区。首次建立数据由用户从托盘明确打开。
        return new Runtime(workspace, resultDirectory, enableNotes: true, enableUnifiedTask: true,
            openNotesOnStartup: workspace.Snapshot.NotesConfigured);
    }
}
