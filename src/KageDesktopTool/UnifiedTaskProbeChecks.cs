using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kage.Workspace;
using Condition = System.Windows.Automation.Condition;

namespace Kage.Desktop;

// 隔离的原生接入实验，不向正式 Runtime 加入统一任务，不以取证完成表示合同通过。
internal static class UnifiedTaskProbeChecks
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    internal static Point FindMarkedTaskPoint(bool close, double dpi) => Representative.FindTaskViewPoint(close, dpi, product: true);

    internal static void PaintTaskMarkers(DrawingContext draw)
    {
        draw.DrawRectangle(Brushes.Magenta, null, new Rect(8, 8, 20, 20));
        draw.DrawRectangle(Brushes.Cyan, null, new Rect(612, 372, 20, 20));
    }

    internal static int Run(string phase = "preview", string? existingFixture = null, bool product = false)
    {
        if (phase is not ("preview" or "desktops" or "desktops-modal" or "dialogs" or "close" or "peek" or "peek-transparent" or "peek-minimized" or "recovery" or "restart-child" or "lock")) throw new ArgumentException("未知统一任务实验阶段", nameof(phase));
        if (product && phase is not ("desktops" or "desktops-modal" or "recovery" or "restart-child" or "lock")) throw new ArgumentException("未知正式统一任务恢复阶段", nameof(phase));
        using var session = new DesktopCheckSession("unified-task-probe", new PointerEventAdapter());
        var evidence = DesktopCheckSession.EvidenceFor("unified-task-probe");
        var workspaceFixture = phase == "recovery" ? Path.Combine(evidence, "recovery-fixture") : existingFixture ?? session.DirectoryPath;
        if (phase == "restart-child")
        {
            var expected = Path.Combine(Directory.GetParent(evidence)!.FullName, "recovery-fixture");
            Require(existingFixture != null && string.Equals(Path.GetFullPath(existingFixture), expected, StringComparison.OrdinalIgnoreCase), "重启子进程的隔离工作区边界不符");
            using var owner = JsonDocument.Parse(File.ReadAllText(Path.Combine(workspaceFixture, "restart-owner.json")));
            var restartToken = Environment.GetEnvironmentVariable("KAGE_UNIFIED_RESTART_TOKEN");
            Require(Guid.TryParseExact(restartToken, "N", out _)
                && owner.RootElement.GetProperty("token").GetString() == restartToken, "重启夹具归属不符");
        }
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var originalForeground = GetForegroundWindow();
        Runtime? runtime = null;
        Representative? representative = null;
        Process? restartChild = null;
        var exit = 1;
        var shellOpen = false;
        Func<Task>? desktopRecovery = null;
        var trace = new List<object>();
        var restoreErrors = new List<string>();
        var systemRecoveryVerified = phase is not ("recovery" or "lock");
        var globalKeys = new DesktopInputTarget(app.Dispatcher, "统一任务实验的系统快捷键", Cursor,
            () => Cursor().GetAwaiter().GetResult());
        session.Defer(() => { if (WindowsDesktop.IsWindow(originalForeground)) SetForegroundWindow(originalForeground); });
        session.Defer(() => runtime?.Dispose());
        session.Defer(() => representative?.Dispose());
        session.Defer(async () =>
        {
            if (restartChild == null) return;
            var reported = false;
            while (true)
            {
                try { await restartChild.WaitForExitAsync(); break; }
                catch (Exception error)
                {
                    if (!reported)
                    {
                        trace.Add(new { operation = "RestartChildStateUnknown", error = error.ToString() });
                        try { Write("restart-wait-needs-attention.json", new { status = "NeedsAttention", error = error.ToString() }); }
                        catch { /* 证据写入失败仍保留父检查，不能释放串行边界。 */ }
                        reported = true;
                    }
                    await Task.Delay(1000);
                }
            }
            restartChild.Dispose();
        });
        app.Startup += async (_, _) =>
        {
            try
            {
                using var windowsVersion = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
                Write("environment.json", new { windows = Environment.OSVersion.ToString(),
                    windowsBuild = $"{windowsVersion?.GetValue("CurrentBuild")}.{windowsVersion?.GetValue("UBR")}", displays = WindowsDesktop.Displays(),
                    processId = Environment.ProcessId, processStarted = Process.GetCurrentProcess().StartTime.ToUniversalTime(),
                    executable = Environment.ProcessPath, fixture = session.DirectoryPath, workspaceFixture,
                    phase, product, candidate = product ? "正式 Runtime、Folder、便签与统一任务" : "屏内全透明 WPF 代表窗口＋真实 Folder＋DWM 自定义位图",
                    contractRevision = "2026-11-13：仅允许用户从全部桌面列表显式选择已移动远端任务时由 Shell 原生切换" });
                var shortcuts = Directory.CreateDirectory(Path.Combine(workspaceFixture, "快捷方式")).FullName;
                IDesktopWorkspace workspace = new DesktopWorkspace(new JsonWorkspaceStore(Path.Combine(workspaceFixture, "状态")), new NoStartup(), new WindowsFolderShell(shortcuts));
                var desktopStartup = product && phase == "restart-child";
                if (!desktopStartup)
                {
                    Require((await workspace.InitializeAsync(WindowsDesktop.Displays(), enableNotesLayout: product)).Succeeded, "隔离工作区初始化失败");
                    if (phase != "restart-child")
                        Require((await workspace.SelectRootAsync(Path.Combine(workspaceFixture, "内容"))).Succeeded, "隔离根目录建立失败");
                }
                session.ShowDesktop();
                var results = Path.Combine(session.DirectoryPath, "结果");
                runtime = desktopStartup ? await Program.StartDesktopRuntimeAsync(workspace, results)
                    : new Runtime(workspace, results, enableUnifiedTask: product);
                if (product)
                {
                    Require(runtime.TaskEntry != null, "正式 Runtime 未建立统一任务");
                    if (!desktopStartup) await runtime.OpenNotesPanelAsync(activate: false);
                    await DesktopCheckSession.WaitAsync(() => runtime.NotesPanel != null, "正式 Runtime 未建立便签区");
                }
                else
                {
                    representative = new Representative(trace, phase != "peek-minimized", phase == "peek-minimized");
                    representative.Activated = () =>
                    {
                        var root = new WindowInteropHelper(representative.Window).Handle;
                        if (GetForegroundWindow() != root || runtime.Exiting) return;
                        var popup = root;
                        for (var depth = 0; depth < 8; depth++)
                        {
                            var next = GetLastActivePopup(popup);
                            if (next == IntPtr.Zero || next == popup) break;
                            popup = next;
                        }
                        if (popup != root && IsWindowEnabled(popup) && WindowsDesktop.IsWindowVisible(popup)
                            && DwmGetWindowAttribute(popup, 14, out var cloaked, 4) == 0 && cloaked == 0)
                        { SetForegroundWindow(popup); return; }
                        var panel = runtime.Headers.Values.FirstOrDefault(header => header.IsVisible && IsWindowEnabled(header.Handle));
                        if (panel != null) { panel.Activate(); panel.Focus(); }
                        else SetForegroundWindow(FindWindow("Progman", null));
                    };
                    representative.Update([], "没有可见面板");
                }
                if (phase == "restart-child")
                {
                    Require(workspace.Snapshot.Folders.Count == 1 && workspace.Snapshot.Folders[0].Folder.Frosted
                        && File.ReadAllText(Path.Combine(workspace.Snapshot.Folders[0].ActualPath, "恢复保留.txt")) == "统一任务恢复字节\r\n中文",
                        "真实新进程未恢复原隔离记录、样式或文件字节");
                    if (product)
                        Require(workspace.Snapshot.FoldersVisible && workspace.Snapshot.NotesLayout is { Pinned: false, Panel: null, Bookmark: not null }
                            && workspace.Notes!.Items.Single().Body == "统一任务恢复便签", "新进程未恢复 Folder 全体显示或保留便签收纳与正文");
                    representative?.Update(runtime.Headers.Values, "真实新进程恢复原内容与样式");
                    await Snapshot("28-process-restarted");
                    Write("restart-result.json", new { status = "NeedsReview", gatePassed = false, restoredContents = true, processId = Environment.ProcessId });
                    exit = 2;
                    return;
                }
                if (phase == "recovery")
                {
                    await ProbeRecovery(workspace);
                    exit = 2;
                    return;
                }
                if (phase == "lock")
                {
                    await ProbeLock(workspace);
                    exit = 2;
                    return;
                }
                if (phase == "desktops")
                {
                    await ProbeVirtualDesktop(workspace);
                    exit = 2;
                    return;
                }
                if (phase == "desktops-modal")
                {
                    await ProbeModalDesktops(workspace);
                    exit = 2;
                    return;
                }
                if (phase is "dialogs" or "close")
                {
                    await ProbeDialogs(workspace);
                    exit = 2;
                    return;
                }
                if (phase is "peek" or "peek-transparent" or "peek-minimized")
                {
                    Require((await workspace.CreateFolderAsync("统一任务夹具甲")).Succeeded, "Peek 夹具建立失败");
                    runtime.Render();
                    representative!.Update(runtime.Headers.Values, "任务栏与 Peek 候选");
                    await Task.Delay(1200);
                    await HoverTaskbar("21-visible");
                    var released = runtime.Headers.Values.ToArray();
                    runtime.Dispose();
                    await DesktopCheckSession.WaitAsync(() => released.All(header => header.NativeHost.Finalized), "无面板夹具的原生视口尚未释放");
                    representative.Update([], "没有可见面板 · 隔离记录保留");
                    await HoverTaskbar("22-hidden");
                    await HoverTaskbar("23-control-chatgpt", control: true);
                    await Snapshot("20-peek-baseline");
                    exit = 2;
                    return;
                }
                await Snapshot("01-empty");
                await ActivateFromTaskView(null, "01-empty-activation");

                Require((await workspace.CreateFolderAsync("统一任务夹具甲")).Succeeded, "首个真实 Folder 建立失败");
                runtime.Render();
                await Task.Delay(600);
                representative!.Update(runtime.Headers.Values, "一个普通 Folder");
                await Snapshot("02-one-plain");

                Require((await workspace.CreateFolderAsync("统一任务夹具乙")).Succeeded, "第二个真实 Folder 建立失败");
                runtime.Render();
                await Task.Delay(600);
                representative.Update(runtime.Headers.Values, "多个普通 Folder");
                await Snapshot("03-multiple-plain");

                foreach (var folder in workspace.Snapshot.Folders.ToArray())
                {
                    var appearance = workspace.BeginAppearance(folder.Folder.Id)!;
                    appearance.SetFrosted(true);
                    Require((await workspace.ApplyAppearanceAsync(appearance)).Succeeded, "毛玻璃正式样式保存失败");
                }
                runtime.Render();
                await Task.Delay(1200);
                Require(runtime.Headers.Values.All(h => h.NativeHost.FrostedAttached), "毛玻璃候选未实际挂接");
                representative.Update(runtime.Headers.Values, "多个毛玻璃 Folder");
                await Snapshot("04-multiple-frosted");

                foreach (var header in runtime.Headers.Values)
                {
                    var current = ((FolderDisplay)header.Display).LastApplied!;
                    ((IFolderDisplayTarget)header).Apply(current with { State = current.State with { Visible = false } });
                }
                representative.Update([], "Folder 已隐藏 · 便签候选未接入");
                await Snapshot("05-hidden");
                runtime.Render();
                var settings = new SettingsWindow(runtime) { Owner = representative.Window, ShowInTaskbar = false };
                settings.Show();
                representative.UpdateDialog(settings);
                await Snapshot("06-settings");
                settings.Close();
                representative.Update(runtime.Headers.Values, "对话框关闭后的面板组合");
                await Snapshot("07-dialog-closed");
                Write("result.json", new { status = "NeedsReview", gatePassed = false,
                    reason = "已采集真实 Shell 画面和枚举；必须逐图复核，不能把取证完成判为可行。跨桌面等完整合同仍未验证。" });
                // 保持非零退出，避免诊断入口被执行器误记为整个可行性门槛通过。
                exit = 2;
            }
            catch (Exception error)
            {
                try { Write("failure.json", new { error = error.ToString(), gatePassed = false }); }
                catch (Exception evidenceError) { restoreErrors.Add(new AggregateException("检查失败且证据未写入。", error, evidenceError).ToString()); }
            }
            finally
            {
                try
                {
                    if (shellOpen)
                    {
                        try { await session.Input.KeyAsync(globalKeys, 0x1B); shellOpen = false; }
                        catch (Exception error) { restoreErrors.Add(error.ToString()); }
                    }
                    try { await session.RestoreAsync(); }
                    catch (Exception error) { restoreErrors.Add(error.ToString()); }
                    try { Write("trace.json", trace); }
                    catch (Exception error) { restoreErrors.Add(error.ToString()); }
                    try
                    {
                        Write("recovery.json", new { status = restoreErrors.Count == 0 && systemRecoveryVerified ? "Restored" : "NeedsAttention",
                            systemRecoveryVerified,
                            inputPending = session.Input.HasPendingInput, fixture = session.DirectoryPath, errors = restoreErrors,
                            remainingWindows = app.Windows.Cast<Window>().Where(w => w.IsVisible).Select(w => w.Title).ToArray() });
                    }
                    catch (Exception error) { restoreErrors.Add(error.ToString()); }
                    if (restoreErrors.Count != 0)
                    {
                        exit = 1;
                        foreach (var error in restoreErrors) Console.Error.WriteLine(error);
                    }
                }
                finally { app.Shutdown(); }
            }
        };
        app.Run();
        return exit;

        IntPtr TaskHandle() => runtime!.TaskEntry?.Handle ?? new WindowInteropHelper(representative!.Window).Handle;

        async Task Snapshot(string name)
        {
            var previousForeground = GetForegroundWindow();
            await Task.Delay(500);
            Write(name + "-windows.json", OwnWindows());
            await session.Input.KeyAsync(globalKeys, 0x09, 0x5B);
            shellOpen = true;
            await Task.Delay(1300);
            DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, name + "-task-view.png"));
            Write(name + "-task-view.json", await Task.Run(ShellElements));
            await session.Input.KeyAsync(globalKeys, 0x1B);
            shellOpen = false;
            await Task.Delay(400);
            await session.Input.HoldKeysAsync(globalKeys, [0x12, 0x09], async () =>
            {
                shellOpen = true;
                await Task.Delay(900);
                DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, name + "-alt-tab.png"));
                Write(name + "-alt-tab.json", await Task.Run(ShellElements));
                shellOpen = false;
            });
            if (WindowsDesktop.IsWindow(previousForeground)) SetForegroundWindow(previousForeground);
            await Task.Delay(300);
            Write("trace.json", trace);
        }

        async Task HoverTaskbar(string name, bool control = false)
        {
            var buttons = await Task.Run(() =>
            {
                var taskbar = AutomationElement.FromHandle(FindWindow("Shell_TrayWnd", null));
                return taskbar.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button))
                    .Cast<AutomationElement>().Select(element => element.Current)
                    .Where(current => current.Name.StartsWith(control ? "ChatGPT -" : "KageDesktopTool -", StringComparison.Ordinal) && !current.IsOffscreen)
                    .Select(current => new { name = current.Name, bounds = current.BoundingRectangle }).ToArray();
            });
            Write(name + "-taskbar-buttons.json", buttons.Select(button => new { button.name, bounds = button.bounds.ToString() }));
            Require(buttons.Length == 1, "真实任务栏没有恰好一个候选按钮");
            var rectangle = buttons[0].bounds;
            var point = new Point(rectangle.X + rectangle.Width / 2, rectangle.Y + rectangle.Height / 2);
            DesktopInputTarget At(Point location) => new(app.Dispatcher, "候选任务栏缩略图／Peek 的真实 Shell 落点",
                () => Task.FromResult(location), () =>
                {
                    var hwnd = WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)location.X, Y = (int)location.Y });
                    GetWindowThreadProcessId(hwnd, out var processId);
                    using var process = Process.GetProcessById(processId);
                    Require(process.ProcessName is "explorer" or "ShellHost", "缩略图落点不属于真实 Shell");
                    return location;
                });
            var outside = new Point(point.X, point.Y - 120);
            await session.Input.HoverAsync(new DesktopInputTarget(app.Dispatcher, "离开任务栏后重新进入候选按钮",
                () => Task.FromResult(outside), () => outside));
            await Task.Delay(200);
            await session.Input.HoverAsync(At(point));
            await Task.Delay(1400);
            WindowsDesktop.GetCursorPos(out var cursor);
            GetPhysicalCursorPos(out var physicalCursor);
            var hit = WindowsDesktop.WindowFromPoint(cursor);
            var hitClass = new StringBuilder(128); GetClassName(hit, hitClass, hitClass.Capacity);
            Write(name + "-hover-input.json", new { requested = point.ToString(), actual = new { cursor.X, cursor.Y },
                physical = new { physicalCursor.X, physicalCursor.Y }, threadDpiContext = GetThreadDpiAwarenessContext().ToInt64(),
                hit = hit.ToInt64(), hitClass = hitClass.ToString(),
                underPointer = await Task.Run(() => AutomationElement.FromPoint(point).Current.Name) });
            DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, name + "-taskbar.png"));
            Point? markedPreview = null;
            if (!control)
            {
                try { markedPreview = representative!.FindTaskViewPoint(close: false); }
                catch (InvalidOperationException) { }
            }
            if (markedPreview == null)
            {
                await session.Input.KeyAsync(globalKeys, 0x54, 0x5B);
                await Task.Run(() =>
                {
                    var taskbar = AutomationElement.FromHandle(FindWindow("Shell_TrayWnd", null));
                    var button = taskbar.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button))
                        .Cast<AutomationElement>().Single(element => element.Current.Name == buttons[0].name);
                    button.SetFocus();
                });
                var focusedProcess = await Task.Run(() => AutomationElement.FocusedElement.Current.ProcessId);
                GetWindowThreadProcessId(FindWindow("Shell_TrayWnd", null), out var shellProcess);
                Require(focusedProcess == shellProcess, "任务栏键盘焦点未进入 Shell，拒绝发送方向键");
                await session.Input.KeyAsync(globalKeys, 0x26);
                await Task.Delay(1000);
                DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, name + "-taskbar-keyboard.png"));
                if (!control)
                {
                    try { markedPreview = representative!.FindTaskViewPoint(close: false); }
                    catch (InvalidOperationException) { }
                }
            }
            var popup = FindWindow("TaskListThumbnailWnd", null);
            if (markedPreview != null || popup != IntPtr.Zero && WindowsDesktop.IsWindowVisible(popup))
            {
                Require(markedPreview != null || WindowsDesktop.GetWindowRect(popup, out _), "缩略图宿主没有可读范围");
                WindowsDesktop.GetWindowRect(popup, out var bounds);
                var previewPoint = markedPreview ?? new Point((bounds.Left + bounds.Right) / 2.0, (bounds.Top + bounds.Bottom) / 2.0);
                await session.Input.HoverAsync(At(previewPoint));
                await Task.Delay(1800);
                DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, name + "-peek.png"));
                Write(name + "-peek.json", new { popup = popup.ToInt64(), status = "NeedsReview", gatePassed = false });
            }
            else Write(name + "-peek.json", new { status = "NotObserved", gatePassed = false, reason = "未找到原生任务栏缩略图宿主，不能宣称 Peek 通过" });
            await session.Input.KeyAsync(globalKeys, 0x1B);
            await session.Input.HoverAsync(At(point));
            await Task.Delay(300);
            Write("trace.json", trace);
        }

        async Task ProbeRecovery(IDesktopWorkspace workspace)
        {
            Require((await workspace.CreateFolderAsync("统一任务恢复夹具")).Succeeded, "恢复夹具建立失败");
            var folder = workspace.Snapshot.Folders.Single();
            File.WriteAllText(Path.Combine(folder.ActualPath, "恢复保留.txt"), "统一任务恢复字节\r\n中文");
            var style = workspace.BeginAppearance(folder.Folder.Id)!; style.SetFrosted(true);
            Require((await workspace.ApplyAppearanceAsync(style)).Succeeded && (await workspace.ToggleFolderAsync(folder.Folder.Id)).Succeeded, "恢复夹具样式／展开保存失败");
            await workspace.RefreshAsync(WindowsDesktop.Displays()); runtime!.Render();
            var before = workspace.Snapshot.Folders.Select(item => item.Folder).ToArray();
            var root = TaskHandle();
            using (var pin = new DesktopPinCandidate())
            {
                if (!product) pin.Pin(root);
                await DesktopCheckSession.WaitAsync(() => pin.IsPinned(root), "恢复前统一任务固定失败");
            }
            if (product)
            {
                var notes = runtime.NotesPanel!;
                notes.Body.Text = "统一任务恢复便签";
                Require(await runtime.NotesLayout!.RequestStowAsync(), "Explorer 检查前便签未保存收纳");
                runtime.ToggleFolderVisibility();
                Require(!workspace.Snapshot.FoldersVisible, "Explorer 检查前 Folder 未隐藏");
            }
            representative?.Update(runtime.Headers.Values, "Explorer 重建前的真实面板组合");
            await Snapshot("24-before-explorer");
            var journal = DesktopRecoveryChecks.CreateJournal(session.DirectoryPath, Path.Combine(evidence, "explorer"));
            var originalExplorerPaths = DesktopRecoveryChecks.ExplorerPaths();
            Exception? explorerFailure = null;
            try
            {
            await DesktopRecoveryChecks.RestartExplorerAsync(journal, async () =>
            {
                await runtime.RefreshDesktopSessionAsync();
                Write("explorer-unavailable.json", new { retainedFolders = workspace.Snapshot.Folders.Count, trayIntent = runtime.Tray.Visible });
            }, async () =>
            {
                await DesktopCheckSession.WaitAsync(() => WindowsDesktop.Host() != IntPtr.Zero, "Explorer 宿主未恢复");
                await runtime.RefreshDesktopSessionAsync();
                await DesktopCheckSession.WaitAsync(() => runtime.DesktopAvailable, "Folder 未随 Explorer 重建恢复");
                representative?.RegisterWithShell();
                await Task.Delay(600);
                using var pin = await DesktopPinCandidate.WaitReadyAsync((attempt, error) =>
                    trace.Add(new { operation = "WaitForShellServices", attempt, hresult = error.HResult, error = error.Message }));
                var fixedBeforeRepair = pin.IsPinned(root);
                if (!product && !fixedBeforeRepair) pin.Pin(root);
                Write("explorer-pin-recovery.json", new { fixedBeforeRepair, fixedAfterRepair = pin.IsPinned(root) });
                if (product)
                {
                    await DesktopCheckSession.WaitAsync(() => pin.IsPinned(root) && runtime.TaskEntry?.ShellNotice == null,
                        "正式 Runtime 未恢复原统一任务的固定显示");
                    Require(runtime.TaskEntry?.Handle == root && !workspace.Snapshot.FoldersVisible
                        && workspace.Snapshot.NotesLayout is { Pinned: false, Panel: null, Bookmark: not null }, "Explorer 改变代表身份或会话显隐");
                }
                Require(workspace.Snapshot.Folders.Select(item => item.Folder).SequenceEqual(before), "Explorer 重建改变了隔离记录或有效几何／样式");
                representative?.Update(runtime.Headers.Values, "Explorer 重建后的面板组合");
                await Snapshot("25-explorer-restored");
                await ObserveTray();
            });
            }
            catch (Exception error) { explorerFailure = error; throw; }
            finally
            {
                try
                {
                    await DesktopCheckSession.WaitAsync(() => WindowsDesktop.Host() != IntPtr.Zero
                        && originalExplorerPaths.All(path => DesktopRecoveryChecks.ExplorerPaths().Contains(path, StringComparer.OrdinalIgnoreCase)),
                        "Explorer 宿主或原位置尚未恢复");
                    systemRecoveryVerified = true;
                    journal.Checkpoint(explorerFailure == null ? "Restored" : "FailedAndRestored");
                }
                catch (Exception restoration)
                {
                    journal.Checkpoint("NeedsAttention");
                    if (explorerFailure != null) throw new AggregateException(explorerFailure, restoration);
                    throw;
                }
            }
            Require(File.ReadAllText(Path.Combine(workspace.Snapshot.Folders.Single().ActualPath, "恢复保留.txt")) == "统一任务恢复字节\r\n中文", "Explorer 恢复改变文件字节");
            runtime.Dispose(); representative?.CompleteExit();
            var token = Guid.NewGuid().ToString("N");
            File.WriteAllText(Path.Combine(workspaceFixture, "restart-owner.json"), JsonSerializer.Serialize(new { token }));
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true,
                ArgumentList = { "--unified-task-restart-child-check", workspaceFixture } };
            if (product) start.ArgumentList.Add("--product");
            start.Environment["KAGE_CHECK_EVIDENCE_DIRECTORY"] = Path.Combine(evidence, "restart-child");
            start.Environment["KAGE_UNIFIED_RESTART_TOKEN"] = token;
            var child = restartChild = Process.Start(start)!;
            Write("restart-process.json", new { processId = child.Id, processStarted = child.StartTime.ToUniversalTime(), executable = Environment.ProcessPath,
                command = start.ArgumentList.Prepend(Environment.ProcessPath) });
            // 子进程存活时保留父检查；外层执行器超时后仍由父身份阻断后续输入。
            await child.WaitForExitAsync();
            Write("restart-exit.json", new { processId = child.Id, child.ExitCode, processExited = child.HasExited });
            Require(child.ExitCode == 2, "真实重启子进程未完整采集并恢复");
            Write("recovery-result.json", new { status = "NeedsReview", gatePassed = false, restartChild = child.Id,
                scope = "Explorer 重建、实际托盘与同完整包新进程；锁屏仍须单独实测。" });
        }

        async Task ObserveTray()
        {
            async Task<(string Name, Rect Bounds)[]> Buttons() => await Task.Run(() =>
            {
                GetWindowThreadProcessId(FindWindow("Shell_TrayWnd", null), out var shellId);
                return AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, shellId))
                    .Cast<AutomationElement>().SelectMany(window => window.FindAll(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)).Cast<AutomationElement>())
                    .Select(button => button.Current).Where(current => !current.IsOffscreen)
                    .Select(current => (current.Name, current.BoundingRectangle)).ToArray();
            });
            var buttons = await Buttons();
            var tray = buttons.FirstOrDefault(button => button.Name.Contains(runtime!.Tray.Text, StringComparison.Ordinal));
            if (tray == default)
            {
                var overflow = buttons.Single(button => button.Name is "显示隐藏的图标" or "Show hidden icons");
                var point = new Point(overflow.Bounds.X + overflow.Bounds.Width / 2, overflow.Bounds.Y + overflow.Bounds.Height / 2);
                await session.Input.ClickAsync(new DesktopInputTarget(app.Dispatcher, "系统托盘溢出入口", () => Task.FromResult(point), () => point));
                await Task.Delay(700);
                buttons = await Buttons();
                tray = buttons.Single(button => button.Name.Contains(runtime!.Tray.Text, StringComparison.Ordinal));
            }
            Require(tray != default && tray.Bounds.Width > 0, "Explorer 恢复后没有实际可见的托盘入口");
            Write("26-tray-restored.json", new { tray.Name, bounds = tray.Bounds.ToString() });
            DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, "26-tray-restored.png"));
            await session.Input.KeyAsync(globalKeys, 0x1B);
        }

        async Task ProbeLock(IDesktopWorkspace workspace)
        {
            Require(Environment.GetEnvironmentVariable("KAGE_CHECK_LOCK_APPROVED") == "1", "锁屏验收须先确认用户在场并能解锁");
            Require((await workspace.CreateFolderAsync("锁屏恢复夹具")).Succeeded, "锁屏夹具创建失败");
            var folder = workspace.Snapshot.Folders.Single();
            var appearance = workspace.BeginAppearance(folder.Folder.Id)!; appearance.SetFrosted(true);
            Require((await workspace.ApplyAppearanceAsync(appearance)).Succeeded, "锁屏夹具样式保存失败");
            runtime!.Render();
            var before = workspace.Snapshot.Folders.Select(item => item.Folder).ToArray();
            var root = TaskHandle();
            var cursor = await Cursor();
            var journal = new DesktopRecoveryJournal(Path.Combine(evidence, "lock-recovery.json"), session.DirectoryPath, (int)cursor.X, (int)cursor.Y, []);
            var locked = false; var unlocked = false;
            var eventErrors = new List<Exception>();
            using var currentProcess = Process.GetCurrentProcess();
            var targetSession = currentProcess.SessionId;
            Require(WTSRegisterSessionNotification(root, 0), "锁屏会话通知注册失败");
            var source = HwndSource.FromHwnd(root);
            HwndSourceHook sessionHook = (IntPtr hwnd, int message, IntPtr reason, IntPtr sessionId, ref bool handled) =>
            {
                if (message != 0x2B1 || sessionId.ToInt32() != targetSession) return IntPtr.Zero;
                var change = reason.ToInt32();
                // 先保存会话事实；证据 IO 错误交主流程处理，不能逃出原生窗口消息。
                if (change == 7) locked = true;
                if (change == 8) unlocked = true;
                try
                {
                    if (change == 7) journal.Checkpoint("Locked");
                    if (change == 8) journal.Checkpoint("Unlocked");
                    trace.Add(new { operation = "WtsSessionChange", change, sessionId = sessionId.ToInt32(), time = DateTimeOffset.Now });
                }
                catch (Exception error) { eventErrors.Add(error); }
                return IntPtr.Zero;
            };
            session.Defer(() => { source.RemoveHook(sessionHook); if (!WTSUnRegisterSessionNotification(root)) throw new InvalidOperationException("会话通知注销失败"); });
            source.AddHook(sessionHook);
            representative?.Update(runtime.Headers.Values, "真实锁屏前的组合");
            await Snapshot("32-before-lock");
            journal.Checkpoint("LockRequested");
            if (!LockWorkStation())
            {
                systemRecoveryVerified = true;
                throw new InvalidOperationException("系统拒绝锁屏请求");
            }
            // 只能由用户解锁；等待期间保留父进程与执行器边界，不向安全桌面发送输入。
            while (!unlocked) await Task.Delay(250);
            await Task.Delay(1200);
            await DesktopCheckSession.WaitAsync(() => runtime.DesktopAvailable, "解锁后原生桌面宿主未恢复");
            Require(workspace.Snapshot.Folders.Select(item => item.Folder).SequenceEqual(before), "锁屏／解锁改变隔离记录、样式或几何");
            representative?.Update(runtime.Headers.Values, "真实解锁后的组合");
            await Snapshot("33-after-unlock");
            await ObserveTray();
            systemRecoveryVerified = true;
            journal.Checkpoint("Restored");
            Require(locked, "已收到解锁，但缺少真实锁屏通知，本次不能判为通过");
            if (eventErrors.Count != 0) throw new AggregateException("锁屏证据回调发生错误，已等解锁并恢复后保留失败", eventErrors);
            Write("lock-result.json", new { status = "NeedsReview", gatePassed = false, locked, unlocked, recordsUnchanged = true });
        }

        async Task ProbeVirtualDesktop(IDesktopWorkspace workspace)
        {
            var desktops = new DesktopPinCandidate();
            session.Defer(desktops.Dispose);
            var before = desktops.DesktopIds();
            var original = desktops.CurrentDesktop();
            var hwnd = TaskHandle();
            if (!product) desktops.Pin(hwnd);
            await DesktopCheckSession.WaitAsync(() => desktops.IsPinned(hwnd), "默认 Shell 窗口固定没有生效");
            Write("desktop-before.json", new { original, before, pinned = desktops.IsPinned(hwnd) });
            Guid? created = null;
            // 只允许删除本次新建且仍为当前的桌面，不能用快捷键猜测用户桌面身份。
            desktopRecovery = async () =>
            {
                if (created == null)
                {
                    Require(desktops.DesktopIds().Order().SequenceEqual(before.Order()), "桌面集合发生未识别变化，保留现场待恢复");
                    return;
                }
                desktops.RemoveFixtureDesktop(created.Value, original, before);
                await Task.Delay(1000);
                Require(desktops.DesktopIds().Order().SequenceEqual(before.Order()), "新建桌面关闭后的桌面集合不一致");
                Write("desktop-restored.json", new { original, current = desktops.CurrentDesktop(), ids = desktops.DesktopIds() });
                created = null;
            };
            session.Defer(desktopRecovery);
            Write("desktop-checkpoint.json", new { phase = "BeforeCreate", original, before });
            await session.Input.KeyAsync(globalKeys, 0x44, 0x5B, 0x11);
            await Task.Delay(1200);
            var after = desktops.DesktopIds();
            var added = after.Except(before).ToArray();
            Require(added.Length == 1 && after.Length == before.Length + 1, "无法唯一识别新建虚拟桌面，停止系统操作");
            created = added[0];
            Write("desktop-checkpoint.json", new { phase = "Created", original, before, created });
            Require(desktops.CurrentDesktop() == created, "新建桌面未成为当前桌面，停止系统操作");
            representative?.Update([], "第二个虚拟桌面的空状态");
            await Snapshot("08-second-desktop");
            var pinnedOnCurrent = desktops.OnCurrent(hwnd);
            desktops.Unpin(hwnd);
            representative?.Update([], "用户取消全桌面显示的候选");
            await Snapshot("09-unpinned");
            if (product)
                Require(pinnedOnCurrent && !desktops.IsPinned(hwnd) && workspace.Snapshot.TaskOnCurrentDesktopOnly
                    && runtime!.TaskEntry!.Handle == hwnd && !runtime.Exiting, "正式 Runtime 抢回用户取消固定或未记录其选择");
            Write("desktop-result.json", new { gatePassed = false, status = "NeedsReview", original, created,
                pinnedOnCurrent, unpinned = !desktops.IsPinned(hwnd),
                scope = "未改变系统 Alt+Tab 与任务栏的当前／全部桌面范围。需要分别核对真实 Shell 画面。" });
        }

        async Task ProbeModalDesktops(IDesktopWorkspace workspace)
        {
            Require((await workspace.CreateFolderAsync("跨桌面模态夹具")).Succeeded, "跨桌面 Folder 夹具创建失败");
            runtime!.Render();
            var desktops = new DesktopPinCandidate(); session.Defer(desktops.Dispose);
            var before = desktops.DesktopIds(); var original = desktops.CurrentDesktop(); Guid? created = null;
            var root = TaskHandle();
            var cursor = await Cursor();
            var journal = new DesktopRecoveryJournal(Path.Combine(evidence, "scope-recovery.json"), session.DirectoryPath, (int)cursor.X, (int)cursor.Y, []);
            var scopes = new DesktopScopeProbeSettings();
            journal.CaptureSystemState(new { original, before, scope = scopes.Original });
            scopes.BeforeFirstUiMutation = uiOriginal => journal.CaptureSystemState(new { original, before, created, scope = scopes.Original, uiOriginal, settingsWindows = scopes.Windows });
            scopes.BeforeWindowMutation = () => journal.CaptureSystemState(new { original, before, created, scope = scopes.Original, uiOriginal = scopes.OriginalUi, settingsWindows = scopes.Windows });
            session.Defer(async () =>
            {
                await scopes.RestoreAsync();
                Require(desktops.DesktopIds().Order().SequenceEqual(before.Order()), "模态桌面集合尚未恢复");
                journal.Checkpoint("Restored");
            });
            desktopRecovery = async () =>
            {
                if (created != null)
                {
                    desktops.RemoveFixtureDesktop(created.Value, original, before);
                    await Task.Delay(700);
                }
                Require(desktops.DesktopIds().Order().SequenceEqual(before.Order()), "模态夹具桌面未完整恢复");
                Write("modal-desktops-restored.json", new { current = desktops.CurrentDesktop(), ids = desktops.DesktopIds() });
            };
            session.Defer(desktopRecovery);
            var style = runtime.CreateAppearance(workspace.Snapshot.Folders.Single().Folder.Id)!;
            if (product)
            {
                runtime.TaskEntry!.DrawCheckMarkers = PaintTaskMarkers;
                runtime.TaskEntry.InvalidatePreview();
            }
            else { style.Owner = representative!.Window; style.ShowInTaskbar = false; }
            await ObserveWpfModal(style, async () =>
            {
                var modal = new WindowInteropHelper(style).Handle;
                if (!product) desktops.Pin(root);
                await DesktopCheckSession.WaitAsync(() => desktops.IsPinned(root), "默认统一任务在模态打开前未固定");
                representative?.UpdateDialog(style);
                await session.Input.KeyAsync(globalKeys, 0x44, 0x5B, 0x11);
                await Task.Delay(1200);
                var added = desktops.DesktopIds().Except(before).ToArray();
                Require(added.Length == 1, "模态场景无法唯一确认新增桌面");
                created = added[0];
                journal.CaptureSystemState(new { original, before, created, scope = scopes.Original });
                Require(desktops.CurrentDesktop() == created, "模态场景未进入新增桌面");
                Write("29-modal-desktop-state.json", new { current = desktops.CurrentDesktop(), rootOnCurrent = desktops.OnCurrent(root), modalOnCurrent = desktops.OnCurrent(modal) });
                if (desktops.OnCurrent(modal)) representative?.UpdateDialog(style);
                else representative?.Update(runtime.Headers.Values, "当前桌面无可交互对话框，保留面板组合");
                var activationBefore = desktops.CurrentDesktop();
                await ActivateFromTaskView(style, "30-pinned-modal-activation", requireExpected: desktops.OnCurrent(modal));
                var activationAfter = desktops.CurrentDesktop();
                Write("30-desktop-activation.json", new { activationBefore, activationAfter, switched = activationBefore != activationAfter });
                Require(activationAfter == activationBefore, "选择统一任务时 Shell 跳到其他虚拟桌面的模态，当前候选违反合同");

                desktops.Unpin(root);
                desktops.MoveToDesktop(root, original);
                desktops.MoveToDesktop(modal, original);
                desktops.SwitchFixtureDesktop(original);
                style.Activate();
                await Task.Delay(300);
                desktops.SwitchFixtureDesktop(created.Value);
                await Task.Delay(800);
                if (product)
                {
                    runtime.ShowSettings();
                    Require(desktops.CurrentDesktop() == created && !app.Windows.OfType<SettingsWindow>().Any()
                        && runtime.Feedback.Entries.Any(item => item.Summary.Contains("其他虚拟桌面上的工具对话框")),
                        "远端模态应提示并保留所在桌面，设置不另开窗口");
                    Write("30-remote-modal-block.json", new { desktop = desktops.CurrentDesktop(), modalOnCurrent = desktops.OnCurrent(modal), blocked = true });
                }
                foreach (var mode in new[] { 1, 0 })
                {
                    desktops.SwitchFixtureDesktop(original);
                    await scopes.ApplyAsync(mode);
                    style.Activate();
                    await Task.Delay(300);
                    desktops.SwitchFixtureDesktop(created.Value);
                    await Task.Delay(800);
                    Require(desktops.CurrentDesktop() == created, "范围验收前不在夹具桌面");
                    representative?.Update(runtime.Headers.Values, "用户移动任务后：远端模态不应自动召回");
                    await session.Input.HoldKeysAsync(globalKeys, [0x12, 0x09], async () =>
                    {
                        await Task.Delay(900);
                        DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, "31-scope-" + mode + "-alt-tab.png"));
                    });
                    await Task.Delay(800);
                    var current = desktops.CurrentDesktop();
                    var active = GetForegroundWindow();
                    var selectedTool = active == modal || active == root;
                    var pinned = desktops.IsPinned(root);
                    var explicitRemoteSelection = mode == 0 && selectedTool && !pinned;
                    Write("31-scope-" + mode + ".json", new { mode, before = created, after = current, selectedTool,
                        active = active.ToInt64(), modal = modal.ToInt64(), root = root.ToInt64(), rootPinned = pinned,
                        switched = current != created, explicitRemoteSelection, globalValues = scopes.Current() });
                    if (mode == 0)
                    {
                        Require(explicitRemoteSelection, "全部桌面范围未实际选中已移动的工具任务，不能按例外判为通过");
                        Require(current == created || current == original, "远端任务选择切到了不属于夹具的桌面");
                        Require(active == modal && IsWindowEnabled(modal), "远端任务选择未保留最上层可交互模态");
                        Write("31-confirmed-exception.json", new { acceptedException = true, current,
                            source = "用户显式 Alt+Tab 选择，选择区间无应用桌面切换调用", active = active.ToInt64() });
                    }
                    else if (selectedTool) Require(current == created, "当前桌面范围下不得套用远端显式选择例外");
                    desktops.SwitchFixtureDesktop(created.Value);
                }
                Write("modal-desktops-result.json", new { status = "NeedsReview", gatePassed = false });
            });
        }

        async Task ProbeDialogs(IDesktopWorkspace workspace)
        {
            Require((await workspace.CreateFolderAsync("统一任务夹具甲")).Succeeded, "对话框夹具建立失败");
            runtime!.Render();
            var noteText = new TextBox { Text = "隔离原生便签候选\n正文只用于验证归属、预览和收纳；不是正式便签功能。",
                AcceptsReturn = true, Margin = new Thickness(12), TextWrapping = TextWrapping.Wrap };
            var note = new Window { Title = "统一任务便签候选", Owner = representative!.Window, ShowInTaskbar = false,
                Width = 380, Height = 220, Left = 800, Top = 180, Content = noteText };
            var bookmark = new Window { Title = "统一任务收纳书签候选", Owner = representative.Window, ShowInTaskbar = false,
                Width = 48, Height = 100, Left = 0, Top = 200, WindowStyle = WindowStyle.None,
                Content = new TextBlock { Text = "便\n签", Margin = new Thickness(10) } };
            session.Defer(() => { bookmark.Close(); note.Close(); });
            note.Show();
            representative.UpdatePanels(runtime.Headers.Values.Select(h => (FrameworkElement)h.Surface).Append(noteText), "真实原生便签固定候选");
            await Snapshot("10-note-fixed");
            note.Hide(); bookmark.Show();
            representative.UpdatePanels(runtime.Headers.Values.Select(h => (FrameworkElement)h.Surface).Append((FrameworkElement)bookmark.Content), "便签候选已收纳，正文不得出现在预览");
            await Snapshot("11-note-collected");
            bookmark.Hide();

            var style = runtime.CreateAppearance(workspace.Snapshot.Folders.Single().Folder.Id)!;
            style.Owner = representative.Window;
            style.ShowInTaskbar = false;
            await ObserveWpfModal(style, async () =>
            {
                representative.UpdateDialog(style);
                Write("12-style-modal-state.json", new { ownerEnabled = IsWindowEnabled(new WindowInteropHelper(representative.Window).Handle),
                    dialogEnabled = IsWindowEnabled(new WindowInteropHelper(style).Handle) });
                await Snapshot("12-style-modal");
                await ActivateFromTaskView(style, "12-style-activation");
                if (phase == "close")
                {
                    await ProbeCloseProtection(style, noteText);
                    return;
                }
                var choose = Descendants(style).OfType<Button>().Single(button => Equals(button.Content, "打开调色盘…"));
                await ObserveNativeModal("13-native-color", () => session.Input.ClickAsync(DesktopInputTarget.For(runtime, style, choose)));
                representative.UpdateDialog(style);
                using (var picker = new System.Windows.Forms.OpenFileDialog { InitialDirectory = session.DirectoryPath,
                    Title = "隔离统一任务文件选择", CheckFileExists = true })
                    await ObserveNativeModal("14-native-file", () =>
                    {
                        picker.ShowDialog(new NativeOwner(new WindowInteropHelper(style).Handle));
                        return Task.CompletedTask;
                    });
                representative.UpdateDialog(style);
                await ObserveNativeModal("15-native-prompt", () =>
                {
                    MessageBox.Show(style, "隔离提示：关闭仅影响此提示窗口。", "统一任务提示候选", MessageBoxButton.OKCancel);
                    return Task.CompletedTask;
                });
            });
            if (phase == "close") return;
            Require(runtime.Headers.Count == 1 && representative.Window.IsVisible && noteText.Text.Contains("隔离原生便签候选"), "关闭选择器／样式后夹具内容或统一入口丢失");
            representative.Update(runtime.Headers.Values, "全部对话框关闭，恢复面板组合");
            await Snapshot("16-dialogs-closed");
            Write("dialogs-result.json", new { status = "NeedsReview", gatePassed = false,
                scope = "使用真实样式窗口、原生颜色／文件选择器和提示；便签是原生候选，不是实际便签功能。" });
        }

        async Task ProbeCloseProtection(StyleDialog style, TextBox noteText)
        {
            var savedPath = Path.Combine(session.DirectoryPath, "候选便签.txt");
            File.WriteAllText(savedPath, "已保存的上一版");
            var failures = 0; var returned = 0; var approved = 0; var active = false;
            var originalColor = style.Interaction.Color;
            representative!.ExitRequested = () =>
            {
                if (active) { trace.Add(new { operation = "RepeatedExitIgnored" }); return; }
                active = true;
                try
                {
                    try { File.WriteAllText(savedPath, noteText.Text); }
                    catch (IOException error)
                    {
                        failures++;
                        trace.Add(new { operation = "RealCandidateSaveFailed", error = error.Message });
                        return;
                    }
                    if (style.Interaction.Color != originalColor)
                    {
                        var confirmation = new Window { Title = "统一任务退出草稿保护候选", Owner = style, ShowInTaskbar = false,
                            Width = 400, Height = 180, WindowStartupLocation = WindowStartupLocation.CenterScreen };
                        var body = new StackPanel { Margin = new Thickness(18) };
                        body.Children.Add(new TextBlock { Text = "存在未应用样式草稿。", Margin = new Thickness(0, 0, 0, 14) });
                        var discard = new Button { Content = "放弃草稿并退出", Margin = new Thickness(0, 0, 0, 8) };
                        var back = new Button { Content = "返回", IsCancel = true };
                        discard.Click += (_, _) => confirmation.DialogResult = true;
                        back.Click += (_, _) => confirmation.DialogResult = false;
                        body.Children.Add(discard); body.Children.Add(back); confirmation.Content = body;
                        confirmation.Loaded += (_, _) => representative.UpdateDialog(confirmation);
                        if (confirmation.ShowDialog() != true)
                        {
                            returned++; representative.UpdateDialog(style); return;
                        }
                    }
                    approved++;
                    runtime!.Dispose();
                    representative.CompleteExit();
                }
                finally { active = false; }
            };
            using (var occupied = new FileStream(savedPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                await CloseFromTaskView("17-save-failure-close", () => style.IsVisible);
                Require(failures == 1 && approved == 0 && style.IsVisible && File.ReadAllText(savedPath) == "已保存的上一版",
                    "真实保存失败未阻止 Shell 关闭，或覆盖了上一版候选内容");
            }
            style.Hex.Text = "#315B72";
            Require(style.Interaction.Color == "#315B72", "真实样式窗口未形成有效新草稿");
            await CloseFromTaskView("18-draft-return", () => style.IsVisible, async () =>
            {
                var confirmation = app.Windows.Cast<Window>().Single(window => window.Title == "统一任务退出草稿保护候选");
                var back = Descendants(confirmation).OfType<Button>().Single(button => Equals(button.Content, "返回"));
                await session.Input.ClickAsync(DesktopInputTarget.For(runtime, confirmation, back));
            });
            Require(returned == 1 && approved == 0 && style.IsVisible && style.Interaction.Color == "#315B72"
                && noteText.Text.Contains("隔离原生便签候选"), "返回后草稿或候选便签输入丢失");
            await CloseFromTaskView("19-draft-discard-exit", () => style.IsVisible, async () =>
            {
                var confirmation = app.Windows.Cast<Window>().Single(window => window.Title == "统一任务退出草稿保护候选");
                var discard = Descendants(confirmation).OfType<Button>().Single(button => Equals(button.Content, "放弃草稿并退出"));
                await session.Input.ClickAsync(DesktopInputTarget.For(runtime, confirmation, discard));
            });
            Require(approved == 1 && !representative.Window.IsVisible && runtime!.Headers.Count == 0
                && File.ReadAllText(savedPath) == noteText.Text, "正常退出没有保存候选文字或未关闭全部工具夹具");
            Write("close-result.json", new { status = "NeedsReview", gatePassed = false, failures, returned, approved,
                candidateTextSaved = File.ReadAllText(savedPath) == noteText.Text,
                scope = "保存失败使用真实隔离文件占用；便签保存为原生候选，实际便签与全部业务退出仍由后续阶段验收。" });
        }

        async Task ActivateFromTaskView(Window? expected, string name, bool requireExpected = true)
        {
            await session.Input.KeyAsync(globalKeys, 0x09, 0x5B);
            shellOpen = true;
            await Task.Delay(1300);
            var dpi = WindowsDesktop.GetDpiForWindow(TaskHandle()) / 96d;
            Point FindPoint() => product ? FindMarkedTaskPoint(close: false, dpi) : representative!.FindTaskViewPoint(close: false);
            var point = FindPoint();
            var target = new DesktopInputTarget(app.Dispatcher, "经双角标定位的统一任务激活入口",
                () => Task.FromResult(Validate()), Validate);
            Point Validate()
            {
                Require((FindPoint() - point).Length <= 4 && WindowsDesktop.IsTaskSwitchSurface(GetForegroundWindow())
                    && WindowsDesktop.IsTaskSwitchSurface(WindowsDesktop.WindowFromPoint(new() { X = (int)point.X, Y = (int)point.Y })),
                    "已无法核对隔离任务卡片的实时位置");
                return point;
            }
            DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, name + "-before.png"));
            await session.Input.ClickAsync(target);
            shellOpen = false;
            await Task.Delay(700);
            var active = GetForegroundWindow();
            DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, name + "-after.png"));
            var expectedHandle = expected == null ? FindWindow("Progman", null) : new WindowInteropHelper(expected).Handle;
            Write(name + ".json", new { expected = expectedHandle.ToInt64(), actual = active.ToInt64(),
                expectedEnabled = IsWindowEnabled(expectedHandle),
                ownerEnabled = IsWindowEnabled(TaskHandle()),
                correct = active == expectedHandle });
            Require(!requireExpected || active == expectedHandle, "从真实统一任务激活未返回当前合法目标");
        }

        async Task CloseFromTaskView(string name, Func<bool> childVisible, Func<Task>? handlePrompt = null)
        {
            var beforeMessages = representative!.CloseMessages;
            var beforeClosing = representative.CloseRequests;
            await session.Input.KeyAsync(globalKeys, 0x09, 0x5B);
            shellOpen = true;
            await Task.Delay(1300);
            DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, name + "-before.png"));
            var targetPoint = representative.FindTaskViewPoint(close: true);
            Point ValidateTarget()
            {
                var hit = WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)targetPoint.X, Y = (int)targetPoint.Y });
                GetWindowThreadProcessId(hit, out var processId);
                using var process = Process.GetProcessById(processId);
                Require(process.ProcessName is "explorer" or "ShellHost", "任务视图关闭落点不属于 Shell，拒绝发送点击");
                return targetPoint;
            }
            var target = new DesktopInputTarget(app.Dispatcher, "经双角标定位的隔离统一任务关闭按钮",
                () => Task.FromResult(ValidateTarget()), ValidateTarget);
            await session.Input.HoverAsync(target);
            await Task.Delay(800);
            DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, name + "-hover.png"));
            await session.Input.ClickAsync(target);
            await Task.Delay(1000);
            if (handlePrompt != null)
            {
                await DismissTaskViewIfVisible();
                await handlePrompt();
            }
            DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, name + "-after.png"));
            Write(name + ".json", new { status = "NeedsReview", gatePassed = false, targetPoint = targetPoint.ToString(),
                rootCloseMessages = representative.CloseMessages - beforeMessages, rootClosingEvents = representative.CloseRequests - beforeClosing,
                childStillVisible = childVisible(), representativeVisible = representative.Window.IsVisible });
            await DismissTaskViewIfVisible();
            shellOpen = false;
            await Task.Delay(600);
        }

        async Task DismissTaskViewIfVisible()
        {
            try { representative!.FindTaskViewPoint(close: false); }
            catch (InvalidOperationException) { shellOpen = false; return; }
            await session.Input.KeyAsync(globalKeys, 0x1B);
            shellOpen = false;
            await Task.Delay(600);
        }

        async Task ObserveWpfModal(Window dialog, Func<Task> observe)
        {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            timer.Tick += async (_, _) =>
            {
                timer.Stop();
                try { await observe(); completion.TrySetResult(); }
                catch (Exception error) { completion.TrySetException(error); }
                finally { dialog.Close(); }
            };
            timer.Start();
            try { dialog.ShowDialog(); await completion.Task; }
            finally
            {
                timer.Stop();
                foreach (var owned in dialog.OwnedWindows.Cast<Window>().ToArray()) owned.Close();
                if (dialog.IsVisible) dialog.Close();
            }
        }

        async Task ObserveNativeModal(string name, Func<Task> open)
        {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            timer.Tick += async (_, _) =>
            {
                var hwnd = GetForegroundWindow();
                var className = new StringBuilder(128);
                GetClassName(hwnd, className, className.Capacity);
                GetWindowThreadProcessId(hwnd, out var nativeProcessId);
                // 真实点击仍可能处于目标准备阶段，不能把原样式窗口当成新选择器。
                if (nativeProcessId != Environment.ProcessId || className.ToString() != "#32770") return;
                timer.Stop();
                try
                {
                    GetWindowThreadProcessId(hwnd, out var processId);
                    Require(processId == Environment.ProcessId && IsWindowEnabled(hwnd), "原生模态窗口未成为本进程可交互前景");
                    representative!.UpdateNativeDialog(hwnd);
                    Write(name + "-modal-state.json", new { hwnd = hwnd.ToInt64(), owner = GetWindow(hwnd, 4).ToInt64(),
                        ownerEnabled = IsWindowEnabled(GetWindow(hwnd, 4)), dialogEnabled = IsWindowEnabled(hwnd) });
                    await Snapshot(name);
                    completion.TrySetResult();
                }
                catch (Exception error) { completion.TrySetException(error); }
                finally
                {
                    GetWindowThreadProcessId(hwnd, out var processId);
                    if (processId == Environment.ProcessId) PostMessage(hwnd, 0x10, IntPtr.Zero, IntPtr.Zero);
                }
            };
            timer.Start();
            try { await open(); await completion.Task.WaitAsync(TimeSpan.FromSeconds(30)); }
            finally { timer.Stop(); }
        }

        void Write(string file, object value) => File.WriteAllText(Path.Combine(evidence, file), JsonSerializer.Serialize(value, Json));
    }

    internal static Task<Point> Cursor()
    {
        if (!WindowsDesktop.GetCursorPos(out var cursor)) throw new InvalidOperationException("无法读取真实鼠标位置");
        return Task.FromResult(new Point(cursor.X, cursor.Y));
    }

    // 这是实际 Shell UIA 列表，不能用自建 Alt+Tab 启发式算法冒充枚举。
    internal static object[] ShellElements()
    {
        var result = new List<object>();
        result.Add(new { source = "Shell UIA 可访问元素", completeness = "Unknown", doNotInferTaskCounts = true,
            note = "现代任务卡片未必暴露在此树中；入口数量以物理画面独立复核。" });
        var foreground = GetForegroundWindow();
        GetWindowThreadProcessId(foreground, out var foregroundProcess);
        using (var process = Process.GetProcessById(foregroundProcess))
        {
            result.Add(new { foreground = foreground.ToInt64(), process = process.ProcessName });
        }
        var windows = AutomationElement.RootElement.FindAll(TreeScope.Children, Condition.TrueCondition);
        var roots = windows.Cast<AutomationElement>().Prepend(AutomationElement.FromHandle(foreground));
        foreach (AutomationElement window in roots)
        {
            var processId = window.Current.ProcessId;
            using var process = Process.GetProcessById(processId);
            if (processId != foregroundProcess && process.ProcessName is not ("explorer" or "ShellExperienceHost" or "ShellHost")) continue;
            var elements = window.FindAll(TreeScope.Descendants, Condition.TrueCondition);
            foreach (AutomationElement item in elements)
            {
                try
                {
                    var current = item.Current;
                    if (current.Name.Length == 0) continue;
                    result.Add(new { name = current.Name, type = current.ControlType.ProgrammaticName,
                        className = current.ClassName, bounds = current.BoundingRectangle.ToString(CultureInfo.InvariantCulture),
                        offscreen = current.IsOffscreen, processId, rootClass = window.Current.ClassName });
                }
                catch (ElementNotAvailableException) { }
            }
        }
        return result.ToArray();
    }

    internal static object[] OwnWindows()
    {
        var result = new List<object>();
        bool Collect(IntPtr hwnd, IntPtr _)
        {
            GetWindowThreadProcessId(hwnd, out var processId);
            if (processId != Environment.ProcessId) return true;
            var title = new StringBuilder(512); GetWindowText(hwnd, title, title.Capacity);
            WindowsDesktop.GetWindowRect(hwnd, out var bounds);
            result.Add(new { hwnd = hwnd.ToInt64(), parent = WindowsDesktop.GetParent(hwnd).ToInt64(),
                owner = GetWindow(hwnd, 4).ToInt64(), title = title.ToString(),
                style = GetWindowLongPtr(hwnd, -16).ToInt64().ToString("X"),
                extendedStyle = GetWindowLongPtr(hwnd, -20).ToInt64().ToString("X"),
                visible = WindowsDesktop.IsWindowVisible(hwnd),
                bounds = new { bounds.Left, bounds.Top, bounds.Right, bounds.Bottom } });
            return true;
        }
        EnumWindows((hwnd, parameter) => { Collect(hwnd, parameter); EnumChildWindows(hwnd, Collect, IntPtr.Zero); return true; }, IntPtr.Zero);
        return result.ToArray();
    }

    private sealed class Representative : IDisposable
    {
        internal Window Window { get; }
        private readonly Image image = new();
        private readonly IntPtr handle;
        private readonly HwndSource source;
        private readonly List<object> trace;
        private BitmapSource? frame;
        private bool disposing;
        private bool registered;
        internal int CloseRequests { get; private set; }
        internal int CloseMessages { get; private set; }
        internal Action? ExitRequested { get; set; }
        internal Action? Activated { get; set; }

        internal Representative(List<object> trace, bool transparent = false, bool minimized = false)
        {
            this.trace = trace;
            Window = new Window { Title = "KageDesktopTool", Width = 640, Height = 400,
                Left = transparent || minimized ? SystemParameters.WorkArea.Left + 80 : SystemParameters.VirtualScreenLeft - 2000, Top = SystemParameters.VirtualScreenTop,
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false,
                WindowState = minimized ? WindowState.Minimized : WindowState.Normal,
                ShowInTaskbar = true, AllowsTransparency = transparent, Opacity = transparent ? 0 : 1,
                Background = Brushes.WhiteSmoke, Content = image, Icon = Runtime.ApplicationIcon };
            handle = new WindowInteropHelper(Window).EnsureHandle();
            source = HwndSource.FromHwnd(handle);
            source.AddHook(Hook);
            Window.Closing += (_, args) =>
            {
                if (disposing) return;
                CloseRequests++;
                args.Cancel = true;
                Record("RootClosingCancelledForRoutingProbe", 0);
            };
            var enabled = 1;
            Record("FORCE_ICONIC", DwmSetWindowAttribute(handle, 7, ref enabled, 4));
            Record("HAS_ICONIC_BITMAP", DwmSetWindowAttribute(handle, 10, ref enabled, 4));
            Window.Show();
        }

        internal void Update(IEnumerable<FolderHeader> headers, string status)
            => UpdatePanels(headers.Select(h => (FrameworkElement)h.Surface), status);

        internal void UpdatePanels(IEnumerable<FrameworkElement> panels, string status)
        {
            var items = panels.Where(h => h.IsVisible).ToArray();
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen())
            {
                drawing.DrawRectangle(Brushes.WhiteSmoke, null, new Rect(0, 0, 640, 400));
                drawing.DrawText(new FormattedText("KageDesktopTool\n" + status, CultureInfo.GetCultureInfo("zh-CN"),
                    FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), 22, Brushes.Black, 1), new Point(20, 15));
                if (items.Length != 0)
                {
                    var origins = items.Select(h => h.PointToScreen(new Point())).ToArray();
                    var left = origins.Min(p => p.X); var top = origins.Min(p => p.Y);
                    var width = items.Select((h, i) => origins[i].X - left + h.ActualWidth * VisualTreeHelper.GetDpi(h).DpiScaleX).Max();
                    var height = items.Select((h, i) => origins[i].Y - top + h.ActualHeight * VisualTreeHelper.GetDpi(h).DpiScaleY).Max();
                    var scale = Math.Min(600 / width, 280 / height);
                    foreach (var (header, index) in items.Select((h, i) => (h, i)))
                    {
                        // 只绘制本工具的 WPF 前景；不截取桌面、图标或后方应用。
                        var snapshot = RenderPanel(header);
                        var dpi = VisualTreeHelper.GetDpi(header);
                        drawing.DrawImage(snapshot, new Rect(20 + (origins[index].X - left) * scale,
                            100 + (origins[index].Y - top) * scale, header.ActualWidth * dpi.DpiScaleX * scale, header.ActualHeight * dpi.DpiScaleY * scale));
                    }
                }
            }
            SetFrame(Render(visual, 640, 400));
        }

        internal void UpdateDialog(Window dialog)
        {
            dialog.UpdateLayout();
            SetFrame(Render(dialog, (int)Math.Ceiling(dialog.ActualWidth), (int)Math.Ceiling(dialog.ActualHeight)));
        }

        internal void UpdateNativeDialog(IntPtr hwnd)
        {
            Require(WindowsDesktop.GetWindowRect(hwnd, out var bounds), "原生对话框范围不可读");
            using var bitmap = new System.Drawing.Bitmap(bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
            using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
            {
                var dc = graphics.GetHdc();
                try { Require(PrintWindow(hwnd, dc, 2), "原生对话框无法提供本窗口预览"); }
                finally { graphics.ReleaseHdc(dc); }
            }
            var native = bitmap.GetHbitmap();
            try
            {
                var snapshot = Imaging.CreateBitmapSourceFromHBitmap(native, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                snapshot.Freeze(); SetFrame(snapshot);
            }
            finally { DeleteObject(native); }
        }

        private void SetFrame(BitmapSource value)
        {
            var marked = new DrawingVisual();
            using (var drawing = marked.RenderOpen())
            {
                drawing.DrawRectangle(Brushes.WhiteSmoke, null, new Rect(0, 0, 640, 400));
                var scale = Math.Min(640.0 / value.PixelWidth, 400.0 / value.PixelHeight);
                drawing.DrawImage(value, new Rect(0, 0, value.PixelWidth * scale, value.PixelHeight * scale));
                // 仅隔离实验用双角标，供真实 Shell 点击前确定本候选的缩略图范围。
                PaintTaskMarkers(drawing);
            }
            frame = Render(marked, 640, 400); image.Source = frame;
            Record("Invalidate", DwmInvalidateIconicBitmaps(handle));
        }

        internal Point FindTaskViewPoint(bool close) => FindTaskViewPoint(close, VisualTreeHelper.GetDpi(Window).DpiScaleX);

        internal static Point FindTaskViewPoint(bool close, double dpi, bool product = false)
        {
            var screen = System.Windows.Forms.SystemInformation.VirtualScreen;
            using var bitmap = new System.Drawing.Bitmap(screen.Width, screen.Height);
            using (var graphics = System.Drawing.Graphics.FromImage(bitmap)) graphics.CopyFromScreen(screen.Location, System.Drawing.Point.Empty, screen.Size);
            var magenta = new List<Point>(); var cyan = new List<Point>();
            for (var y = 0; y < bitmap.Height; y += 2)
            for (var x = 0; x < bitmap.Width; x += 2)
            {
                var color = bitmap.GetPixel(x, y);
                if (color.R > 250 && color.G < 5 && color.B > 250) magenta.Add(new Point(x + screen.Left, y + screen.Top));
                if (color.R < 5 && color.G > 250 && color.B > 250) cyan.Add(new Point(x + screen.Left, y + screen.Top));
            }
            Require(magenta.Count > 4 && cyan.Count > 4, "真实任务视图未找到候选双角标，拒绝猜测关闭目标");
            var a = new Rect(magenta.Min(p => p.X), magenta.Min(p => p.Y), magenta.Max(p => p.X) - magenta.Min(p => p.X), magenta.Max(p => p.Y) - magenta.Min(p => p.Y));
            var b = new Rect(cyan.Min(p => p.X), cyan.Min(p => p.Y), cyan.Max(p => p.X) - cyan.Min(p => p.X), cyan.Max(p => p.Y) - cyan.Min(p => p.Y));
            Require(a.Width is > 2 and < 50 && a.Height is > 2 and < 50 && b.Width is > 2 and < 50 && b.Height is > 2 and < 50,
                "角标存在歧义，拒绝点击其他应用");
            var scaleX = (b.X + b.Width / 2 - a.X - a.Width / 2) / 604;
            var scaleY = (b.Y + b.Height / 2 - a.Y - a.Height / 2) / 364;
            var tolerance = product ? Math.Max(scaleX, scaleY) * .2 : .02;
            Require(scaleX is > .1 and < 3 && scaleY is > .1 and < 3 && Math.Abs(scaleX - scaleY) < tolerance,
                $"双角标比例不符合任务卡片（{scaleX:F3}，{scaleY:F3}），拒绝点击");
            var left = a.X + a.Width / 2 - 18 * scaleX;
            var top = a.Y + a.Height / 2 - 18 * scaleY;
            return close ? new Point(left + 640 * scaleX - 20 * dpi, top - 18 * dpi)
                : new Point(left + 320 * scaleX, top + 200 * scaleY);
        }

        private IntPtr Hook(IntPtr hwnd, int message, IntPtr wp, IntPtr lp, ref bool handled)
        {
            if (message == WindowsDesktop.TaskbarCreated && !disposing)
                Window.Dispatcher.BeginInvoke(() =>
                {
                    try { RegisterWithShell(); }
                    catch (Exception error) { trace.Add(new { operation = "TaskbarRegistrationPending", error = error.ToString() }); }
                });
            if (message == 0x6 && (wp.ToInt64() & 0xffff) != 0 && !disposing && Activated != null)
                Window.Dispatcher.BeginInvoke(Activated);
            if (message == 0x10 || message == 0x112 && (wp.ToInt64() & 0xfff0) == 0xf060)
            {
                CloseMessages++;
                Record("RootCloseMessage-" + message.ToString("X"), 0);
                if (!disposing && ExitRequested != null)
                {
                    handled = true;
                    Window.Dispatcher.BeginInvoke(ExitRequested);
                    return IntPtr.Zero;
                }
            }
            if (message is not (0x323 or 0x326) || frame == null) return IntPtr.Zero;
            var width = message == 0x323 ? (int)((lp.ToInt64() >> 16) & 0xffff) : 640;
            var height = message == 0x323 ? (int)(lp.ToInt64() & 0xffff) : 400;
            using var bitmap = new System.Drawing.Bitmap(Math.Max(1, width), Math.Max(1, height), System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var memory = new MemoryStream())
            {
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(frame)); encoder.Save(memory); memory.Position = 0;
                using var original = System.Drawing.Image.FromStream(memory);
                using var graphics = System.Drawing.Graphics.FromImage(bitmap);
                graphics.Clear(System.Drawing.Color.WhiteSmoke);
                var scale = Math.Min((double)bitmap.Width / original.Width, (double)bitmap.Height / original.Height);
                graphics.DrawImage(original, 0, 0, (int)(original.Width * scale), (int)(original.Height * scale));
            }
            var nativeBitmap = bitmap.GetHbitmap();
            try
            {
                Record(message == 0x323 ? "Thumbnail" : "Peek", message == 0x323
                    ? DwmSetIconicThumbnail(hwnd, nativeBitmap, 0) : DwmSetIconicLivePreviewBitmap(hwnd, nativeBitmap, IntPtr.Zero, 0));
            }
            finally { DeleteObject(nativeBitmap); }
            handled = true;
            return IntPtr.Zero;
        }

        private void Record(string operation, int hr) => trace.Add(new { time = DateTimeOffset.Now, operation, hr });
        internal void RegisterWithShell()
        {
            if (disposing || !WindowsDesktop.IsWindow(handle)) return;
            var taskbar = (ITaskbarList)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("56FDF344-FD6D-11D0-958A-006097C9A090"))!)!;
            try { taskbar.HrInit(); taskbar.AddTab(handle); registered = true; Record("ShellAddTab", 0); }
            finally { Marshal.ReleaseComObject(taskbar); }
        }

        private void RemoveShellRegistration()
        {
            if (!registered) return;
            var taskbar = (ITaskbarList)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("56FDF344-FD6D-11D0-958A-006097C9A090"))!)!;
            try { taskbar.HrInit(); taskbar.DeleteTab(handle); registered = false; }
            finally { Marshal.ReleaseComObject(taskbar); }
        }

        [ComImport, Guid("56FDF342-FD6D-11D0-958A-006097C9A090"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ITaskbarList
        {
            void HrInit();
            void AddTab(IntPtr hwnd);
            void DeleteTab(IntPtr hwnd);
            void ActivateTab(IntPtr hwnd);
            void SetActiveAlt(IntPtr hwnd);
        }
        internal void CompleteExit() => Dispose();
        public void Dispose()
        {
            disposing = true;
            try { if (WindowsDesktop.IsWindow(handle)) RemoveShellRegistration(); }
            finally { if (!source.IsDisposed) source.RemoveHook(Hook); Window.Close(); }
        }
        private static BitmapSource Render(Visual visual, int width, int height)
        {
            var local = new DrawingVisual();
            using (var drawing = local.RenderOpen())
                drawing.DrawRectangle(new VisualBrush(visual), null, new Rect(0, 0, Math.Max(1, width), Math.Max(1, height)));
            var result = new RenderTargetBitmap(Math.Max(1, width), Math.Max(1, height), 96, 96, PixelFormats.Pbgra32);
            result.Render(local); result.Freeze(); return result;
        }

        private static BitmapSource RenderPanel(FrameworkElement panel)
        {
            var width = (int)Math.Ceiling(panel.ActualWidth); var height = (int)Math.Ceiling(panel.ActualHeight);
            if (panel is not FolderSurface surface) return Render(panel, width, height);
            var header = Window.GetWindow(surface) as FolderHeader ?? throw new InvalidOperationException("Folder 预览缺少所属窗口");
            // 材质采样不进入任务预览：重绘本工具的着色与前景，避免后方应用或桌面图标混入。
            var background = new FolderSurface { Width = panel.ActualWidth, Height = panel.ActualHeight };
            background.Apply(header.Record);
            background.Measure(new Size(width, height)); background.Arrange(new Rect(0, 0, width, height));
            var local = new DrawingVisual();
            using (var drawing = local.RenderOpen())
            {
                drawing.DrawRectangle(Brushes.WhiteSmoke, null, new Rect(0, 0, width, height));
                drawing.DrawRectangle(new VisualBrush(background), null, new Rect(0, 0, width, height));
                if (surface.Child != null) drawing.DrawRectangle(new VisualBrush(surface.Child), null, new Rect(0, 0, width, height));
            }
            return Render(local, width, height);
        }
    }

    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    internal static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i); yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
    private sealed record NativeOwner(IntPtr Handle) : System.Windows.Forms.IWin32Window;
    // 继续使用共用手势的责任与释放协议；另发真实移动事件，覆盖 XAML Shell 的悬停。
    internal sealed class PointerEventAdapter : IDesktopInputAdapter
    {
        private readonly WindowsDesktopInputAdapter windows = new();
        public bool IsDown(DesktopInputCode code) => windows.IsDown(code);
        public void Send(DesktopInputCode code, bool down) => windows.Send(code, down);
        public Task PauseAsync(int milliseconds) => windows.PauseAsync(milliseconds);
        public void Move(Point point)
        {
            var screen = System.Windows.Forms.SystemInformation.VirtualScreen;
            var input = new MouseEventInput { Data = new MouseEvent
            {
                X = (int)Math.Round((point.X - screen.Left) * 65535 / Math.Max(1, screen.Width - 1)),
                Y = (int)Math.Round((point.Y - screen.Top) * 65535 / Math.Max(1, screen.Height - 1)), Flags = 0xc001
            } };
            if (SendInput(1, [input], Marshal.SizeOf<MouseEventInput>()) != 1) throw new IOException("真实 Shell 鼠标移动事件发送失败");
        }
        [StructLayout(LayoutKind.Sequential)] private struct MouseEventInput { internal uint Type; internal MouseEvent Data; }
        [StructLayout(LayoutKind.Sequential)] private struct MouseEvent
        { internal int X, Y; internal uint Data, Flags, Time; internal UIntPtr Extra; }
        [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, MouseEventInput[] input, int size);
    }
    private sealed class NoStartup : IStartupRegistration
    { public string LaunchCommand => "隔离候选不注册自启"; public string? ReadCommand() => null; public void WriteCommand(string? command) => throw new InvalidOperationException(); }

    private delegate bool EnumCallback(IntPtr hwnd, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumCallback callback, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumCallback callback, IntPtr parameter);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", SetLastError = true)] private static extern bool LockWorkStation();
    [DllImport("wtsapi32.dll", SetLastError = true)] private static extern bool WTSRegisterSessionNotification(IntPtr hwnd, uint flags);
    [DllImport("wtsapi32.dll", SetLastError = true)] private static extern bool WTSUnRegisterSessionNotification(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetLastActivePopup(IntPtr hwnd);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    [DllImport("user32.dll")] private static extern bool GetPhysicalCursorPos(out WindowsDesktop.POINT point);
    [DllImport("user32.dll")] private static extern IntPtr GetThreadDpiAwarenessContext();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string className, string? title);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wp, IntPtr lp);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int processId);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder title, int capacity);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder className, int capacity);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmInvalidateIconicBitmaps(IntPtr hwnd);
    [DllImport("dwmapi.dll")] private static extern int DwmSetIconicThumbnail(IntPtr hwnd, IntPtr bitmap, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmSetIconicLivePreviewBitmap(IntPtr hwnd, IntPtr bitmap, IntPtr offset, uint flags);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr value);
}
