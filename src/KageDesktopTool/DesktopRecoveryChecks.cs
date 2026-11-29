using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using Kage.Workspace;

namespace Kage.Desktop;

// 验收真实 HWND 命中、物理鼠标和 OLE；Explorer 重启前拒绝存在文件操作的会话。
internal static class DesktopRecoveryChecks
{
    internal static DesktopRecoveryJournal CreateJournal(string fixture, string evidence, string? shortcut = null)
    {
        if (!WindowsDesktop.GetCursorPos(out var cursor)) throw new IOException("无法保存入口光标位置。");
        return new(Path.Combine(evidence, "recovery.json"), fixture, cursor.X, cursor.Y, ExplorerPaths(), shortcut);
    }

    internal static async Task RestartExplorerAsync(DesktopRecoveryJournal journal, Func<Task> unavailable, Func<Task> restored)
    {
        GetWindowThreadProcessId(WindowsDesktop.Host(), out var shellId);
        using var shell = Process.GetProcessById((int)shellId);
        if (shell.SessionId != Process.GetCurrentProcess().SessionId) throw new InvalidOperationException("桌面宿主不属于当前交互会话。");
        var reopen = ExplorerPaths();
        EnsureNoFileOperations(shell.Id);
        journal.BeforeExplorerRestart(reopen);
        var attempted = false;
        try
        {
            attempted = true; shell.Kill();
            await shell.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
            await unavailable();
            await EnsureExplorer();
            await restored();
        }
        finally
        {
            if (attempted)
            {
                await EnsureExplorer();
                var existing = ExplorerPaths();
                foreach (var path in reopen)
                    if (!existing.Contains(path, StringComparer.OrdinalIgnoreCase)) OpenExplorer(path);
            }
        }
    }

    internal static int Run(bool frosted = false, bool manualWinD = false)
    {
        using var inputSession = new DesktopCheckSession("desktop-recovery-input");
        var fixture = Path.Combine(Path.GetTempPath(), "Kage-desktop-recovery-" + Guid.NewGuid().ToString("N"));
        var evidence = DesktopCheckSession.EvidenceFor("desktop-folder");
        Directory.CreateDirectory(fixture);
        Directory.CreateDirectory(evidence);
        var log = Path.Combine(evidence, "desktop-recovery-session.txt");
        File.WriteAllText(log, $"11 桌面会话恢复，{DateTimeOffset.Now:O}，{Environment.OSVersion}\n");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null;
        Window? covering = null;
        IntPtr explorerWindow = IntPtr.Zero;
        string[] reopen = [];
        var retainedName = "Kage-recovery-" + Guid.NewGuid().ToString("N");
        var plannedShortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), retainedName + ".lnk");
        if (File.Exists(plannedShortcut)) throw new IOException("随机夹具快捷方式已存在。");
        var journal = CreateJournal(fixture, evidence, plannedShortcut);
        string? retainedShortcut = null;
        var restartAttempted = false;
        var restorationFailed = false;
        var restorationErrors = new List<Exception>();
        var exit = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                FileMoveChecks.DesktopVisibility(true);
                IDesktopWorkspace workspace = new DesktopWorkspace(new JsonWorkspaceStore(Path.Combine(fixture, "状态")), new NoStartup());
                Check((await workspace.InitializeAsync(WindowsDesktop.Displays())).Succeeded, "初始化隔离工作区");
                Check((await workspace.SelectRootAsync(Path.Combine(fixture, "内容"))).Succeeded, "选择隔离内容目录");
                await workspace.CreateFolderAsync("恢复后可操作");
                var firstId = workspace.Snapshot.Folders.Single().Folder.Id;
                if (frosted)
                {
                    var style = workspace.BeginAppearance(firstId)!;
                    style.SetFrosted(true); style.SetOpacity(0);
                    Check((await workspace.ApplyAppearanceAsync(style)).Succeeded, "Explorer 恢复夹具保存完全透明毛玻璃");
                }
                await workspace.ToggleFolderAsync(firstId);
                await workspace.CreateFolderAsync(retainedName);
                var retainedId = workspace.Snapshot.Folders.Last().Folder.Id;
                var retainedPath = workspace.Snapshot.Folders.Last().ActualPath;
                File.WriteAllText(Path.Combine(retainedPath, "保留.txt"), "保留状态及字节");
                Check((await workspace.DeleteFolderAsync(retainedId, FolderDeleteChoice.KeepContents)).Succeeded, "创建随机保留内容及真实链接");
                retainedShortcut = new JsonWorkspaceStore(Path.Combine(fixture, "状态")).Read().State.RetainedFolders.Single().ShortcutPath;
                journal.ShortcutCreated(retainedShortcut);
                // 与用户既有实例共存；仅重排隔离状态中的活动记录，不移动真实用户 Folder。
                var fixtureStore = new JsonWorkspaceStore(Path.Combine(fixture, "状态"));
                var fixtureState = fixtureStore.Read().State;
                fixtureStore.Save(fixtureState with { Folders = DesktopCheckSession.PlaceRecords(fixtureState.Folders, WindowsDesktop.Displays().First(), Rect.Empty) });
                workspace = new DesktopWorkspace(fixtureStore, new NoStartup());
                Check((await workspace.InitializeAsync(WindowsDesktop.Displays())).Succeeded, "避开已有实例后重新加载隔离布局");
                runtime = new Runtime(workspace);
                runtime.Tray.Text = "Kage 恢复检查 " + Guid.NewGuid().ToString("N")[..8];
                await WaitUntil(() => runtime.DesktopAvailable && workspace.Snapshot.DesktopAvailable);
                var first = runtime.Headers[firstId];
                var hotkeyProbe = WindowsDesktop.RegisterHotKey(new WindowInteropHelper(runtime.Controller).Handle, 98, 0x4003, 0x4B);
                if (hotkeyProbe) WindowsDesktop.UnregisterHotKey(new WindowInteropHelper(runtime.Controller).Handle, 98);
                Check(runtime.HotkeyRegistered || !hotkeyProbe, "热键由控制器或现有应用占用，托盘创建入口继续有效");
                var fixtureScale = WindowsDesktop.Displays().First().Scale;
                covering = new Window { Title = "Kage 会话验收普通应用", Left = first.Record.X / fixtureScale,
                    Top = first.Record.Y / fixtureScale, Width = first.Surface.ActualWidth + 60, Height = first.Surface.ActualHeight + 60,
                    Background = Brushes.DarkBlue };
                if (manualWinD)
                {
                    covering.Title = "Kage Win+D 实体按键检查";
                    covering.Content = new TextBlock { Text = "请先点击此蓝色窗口。\n按一次 Win+D。\n不要切回其他窗口；等提示音或约8秒后，再按一次 Win+D。\n检查会自动记录，无需回复。",
                        Foreground = Brushes.White, FontSize = 18, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(18) };
                }
                covering.Show();
                covering.Activate();
                await Task.Delay(300);
                await inputSession.Input.ClickAsync(DesktopInputTarget.For(null, covering, covering, () => new Point(40, 60)));
                await WaitUntil(() => GetForegroundWindow() == new WindowInteropHelper(covering).Handle);
                Check(true, "普通覆盖窗口通过真实点击取得前台");
                var coverPoint = HeaderPoint(first);
                Check(Hit(coverPoint) == new WindowInteropHelper(covering).Handle, "普通应用覆盖测试区域，不抢占正常应用");
                await ToggleDesktop(true);
                await Task.Delay(700);
                first = await VerifyInput(first, "Win+D 进入");
                Screenshot("11-WinD-进入.png");
                File.AppendAllText(log, $"Win+D 退出前：前台={GetForegroundWindow()}；Folder={first.Handle}；覆盖窗口={new WindowInteropHelper(covering).Handle}；状态={covering.WindowState}；可见={covering.IsVisible}\n");
                await ToggleDesktop(false);
                await WaitUntil(() => covering.WindowState != WindowState.Minimized);
                Check(Hit(coverPoint) == new WindowInteropHelper(covering).Handle,
                    $"Win+D 退出恢复普通应用的覆盖顺序：命中={Hit(coverPoint)}；覆盖={new WindowInteropHelper(covering).Handle}；状态={covering.WindowState}；可见={covering.IsVisible}；前台={GetForegroundWindow()}");
                covering.Hide();
                first = await VerifyInput(first, "Win+D 退出后显露");
                runtime.ShowSettings();
                await Task.Delay(200);
                var settings = app.Windows.OfType<SettingsWindow>().Single();
                Check(settings.IsVisible && GetForegroundWindow() == new WindowInteropHelper(settings).Handle,
                    "设置独立显示并获得前台焦点");
                settings.Close();
                first = await VerifyInput(first, "关闭设置");

                Check((await runtime.SelectIconAsync("b")).Succeeded, "Explorer 重启前保存非默认 B 方案");
                var savedFolders = workspace.Snapshot.Folders.Select(item => item.Folder).ToArray();
                var saved = new JsonWorkspaceStore(Path.Combine(fixture, "状态")).Read().State;
                var controller = new WindowInteropHelper(runtime.Controller).Handle;
                var hotkeyRegistered = runtime.HotkeyRegistered;
                var tray = runtime.Tray;
                var menu = tray.ContextMenuStrip;
                // 只结束当前会话桌面宿主所属进程，不结束无关 Explorer 或子进程。
                GetWindowThreadProcessId(WindowsDesktop.Host(), out var shellId);
                using var shellProcess = Process.GetProcessById((int)shellId);
                Check(shellProcess.SessionId == Process.GetCurrentProcess().SessionId, "宿主属于当前交互会话");
                reopen = ExplorerPaths();
                EnsureNoFileOperations(shellProcess.Id);
                Check(!runtime.Moving && !runtime.Interacting && !runtime.ChangingFolder, "重启前本工具没有未完成文件或布局操作");
                File.AppendAllText(log, $"准备重启：Explorer PID {shellId}，需恢复 {reopen.Length} 个实际目录窗口。\n");
                journal.BeforeExplorerRestart(reopen);
                restartAttempted = true;
                shellProcess.Kill();
                await shellProcess.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
                await runtime.RefreshDesktopSessionAsync();
                Check(!runtime.DesktopAvailable && !workspace.Snapshot.DesktopAvailable, "宿主退出后报告展示不可用");
                Check(runtime.SessionStatus.Contains("实际目录", StringComparison.Ordinal), "不可用时说明内容保留和实际目录入口");
                Check(runtime.Headers.Values.All(header => !WindowsDesktop.IsWindowVisible(header.Handle)), "宿主不可用期间不浮到普通应用上");
                runtime.ShowSettings();
                Check(app.Windows.OfType<SettingsWindow>().Single().IsVisible, "宿主不可用时设置仍能显示内容入口");
                app.Windows.OfType<SettingsWindow>().Single().Close();
                Check(File.ReadAllText(Path.Combine(retainedPath, "保留.txt")) == "保留状态及字节"
                    && new JsonWorkspaceStore(Path.Combine(fixture, "状态")).Read().State.RetainedFolders.SequenceEqual(saved.RetainedFolders), "不可用期间保留内容及关联不丢失");
                await EnsureExplorer();
                await WaitUntil(() => runtime.DesktopAvailable && workspace.Snapshot.DesktopAvailable);
                first = runtime.Headers[firstId];
                Check(runtime.Headers.Count == 1 && workspace.Snapshot.Folders.Select(item => item.Folder).SequenceEqual(savedFolders), "恢复后无重复窗口且活动布局状态一致");
                if (frosted) Check(first.FrostedVisible, "Explorer 实际重启后保存的毛玻璃背景自动重建");
                Check(new WindowInteropHelper(runtime.Controller).Handle == controller && runtime.HotkeyRegistered == hotkeyRegistered
                    && !WindowsDesktop.RegisterHotKey(controller, 98, 0x4003, 0x4B), "控制器及原热键保留，不重复登记");
                WindowsDesktop.UnregisterHotKey(controller, 98);
                Check(ReferenceEquals(tray, runtime.Tray) && ReferenceEquals(menu, runtime.Tray.ContextMenuStrip), "恢复复用原托盘及菜单");
                TraySessionChecks.Verify(runtime, "b");
                Check(workspace.Snapshot.IconChoice == "b", "Explorer 恢复保留已提交 B 图标及任务栏 DPI 尺寸");
                await CheckTray();
                await TraySessionChecks.SelectAsync(runtime, inputSession.Input, "c");
                Check(workspace.Snapshot.IconChoice == "c", "Explorer 恢复后真实菜单仍可切换并保存方案");
                FileMoveChecks.DesktopVisibility(true);
                first = await VerifyInput(first, "Explorer 重启恢复");
                Screenshot("11-Explorer-恢复.png");
                await VerifyOle(first);
                Check(new JsonWorkspaceStore(Path.Combine(fixture, "状态")).Read().State.RetainedFolders.SequenceEqual(saved.RetainedFolders), "恢复及真实拖放后保留内容关联一致");
                exit = 0;
            }
            catch (Exception e) { File.AppendAllText(log, "失败：" + e + "\n"); Screenshot("11-会话失败.png"); }
            finally
            {
                try { await inputSession.RestoreAsync(); }
                catch (Exception error) { restorationErrors.Add(error); restorationFailed = true; exit = 1; }
                if (restartAttempted)
                {
                    try
                    {
                        await EnsureExplorer();
                        var existing = ExplorerPaths();
                        foreach (var path in reopen)
                            if (!existing.Contains(path, StringComparer.OrdinalIgnoreCase)) OpenExplorer(path);
                    }
                    catch (Exception e) { restorationErrors.Add(e); exit = 1; restorationFailed = true; }
                }
                Restore(() => { if (explorerWindow != IntPtr.Zero) WindowsDesktop.PostMessage(explorerWindow, 0x10, IntPtr.Zero, IntPtr.Zero); });
                Restore(() => covering?.Close());
                Restore(() => runtime?.Dispose());
                Restore(() => FileMoveChecks.DesktopVisibility(false));
                Restore(() => journal.RestoreCursor((x, y) => { if (!SetCursorPos(x, y)) throw new IOException("恢复入口光标失败。"); }));
                try
                {
                    if (!journal.TryCheckpoint(restorationFailed ? "NeedsAttention" : "RestoringFiles", restorationErrors)) { restorationFailed = true; exit = 1; }
                    if (restorationErrors.Count != 0) File.AppendAllText(log, "恢复错误：" + new AggregateException(restorationErrors) + "\n");
                }
                catch (Exception diagnostic) { restorationErrors.Add(diagnostic); Console.Error.WriteLine(new AggregateException(restorationErrors)); exit = 1; }
                finally { app.Shutdown(); }
            }
        };
        try { app.Run(); }
        finally
        {
            if (retainedShortcut != null)
            {
                var desktop = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
                var shortcut = Path.GetFullPath(retainedShortcut);
                if (!string.Equals(Path.GetDirectoryName(shortcut), Path.TrimEndingDirectorySeparator(desktop), StringComparison.OrdinalIgnoreCase)
                    || !Path.GetFileName(shortcut).StartsWith(retainedName, StringComparison.Ordinal))
                    throw new IOException("拒绝清理非夹具快捷方式。");
                File.Delete(shortcut);
            }
            var full = Path.GetFullPath(fixture);
            if (!full.StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase)
                || !Path.GetFileName(full).StartsWith("Kage-desktop-recovery-", StringComparison.Ordinal))
                throw new IOException("拒绝清理隔离目录之外的内容。");
            Directory.Delete(full, true);
            if (!journal.TryCheckpoint(restorationFailed ? "NeedsAttention" : exit == 0 ? "Completed" : "FailedAndRestored", restorationErrors))
            { Console.Error.WriteLine(new AggregateException(restorationErrors)); exit = 1; }
        }
        return exit;

        void Restore(Action action)
        {
            try { action(); }
            catch (Exception error) { restorationErrors.Add(error); restorationFailed = true; exit = 1; }
        }

        void Check(bool condition, string description)
        { if (!condition) throw new Exception(description); File.AppendAllText(log, "通过：" + description + "\n"); }

        async Task<FolderHeader> VerifyInput(FolderHeader header, string stage)
        {
            var folderId = header.FolderId;
            await Task.Delay(250);
            header.UpdateLayout();
            Check(WindowsDesktop.IsWindowVisible(header.Handle) && header.OwnsInputWindow(Hit(HeaderPoint(header))), stage + "：头部实际命中");
            Check(header.OwnsInputWindow(Hit(header.Contents.PointToScreen(new Point(25, 20)))), stage + "：展示部分实际命中");
            var toggle = header.ExpandButton;
            await app.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            header.UpdateLayout();
            var togglePoint = toggle.PointToScreen(new Point(toggle.ActualWidth / 2, toggle.ActualHeight / 2));
            Check(header.OwnsInputWindow(Hit(togglePoint)), stage + "：折叠按钮真实命中");
            await inputSession.Input.ClickAsync(DesktopInputTarget.For(runtime!, header, toggle));
            await WaitExpanded(false);
            toggle = header.ExpandButton;
            await app.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            header.UpdateLayout();
            togglePoint = toggle.PointToScreen(new Point(toggle.ActualWidth / 2, toggle.ActualHeight / 2));
            Check(header.OwnsInputWindow(Hit(togglePoint)), stage + $"：展开按钮真实命中；目标={header.Handle}；命中={Hit(togglePoint)}；落点={togglePoint}");
            await inputSession.Input.ClickAsync(DesktopInputTarget.For(runtime!, header, toggle));
            await WaitExpanded(true);
            File.AppendAllText(log, $"{stage} 按钮后：前台={GetForegroundWindow()}；Folder={header.Handle}\n");
            await app.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            Check(true, stage + "：真实点击展开／折叠");
            var startX = header.Record.X;
            var startY = header.Record.Y;
            await inputSession.Input.HoldPointerAsync(DesktopInputTarget.For(runtime!, header, header.NameDisplay), async hold =>
            {
                await hold.MoveAsync(hold.Start + new Vector(24, 10));
                await DesktopCheckSession.WaitAsync(() => runtime!.Interacting && header.Record.X == startX + 24 && header.Record.Y == startY + 10,
                    stage + "：真实拖动未产生预期的位置预览");
            });
            await WaitUntil(() => !runtime!.Interacting);
            var moved = ReadSaved();
            Check(moved.X == startX + 24 && moved.Y == startY + 10 && moved.X == header.Record.X && moved.Y == header.Record.Y,
                stage + "：真实鼠标拖动位置已保存");
            var grip = header.ResizeGrip;
            var width = header.Record.HeaderWidth;
            var height = header.Record.BodyHeight;
            await inputSession.Input.HoldPointerAsync(DesktopInputTarget.For(runtime!, header, grip), async hold =>
            {
                // 纵向拖过完整行吸附的间隔，避免短拖预览增高但松手合法吸附回原高度。
                await hold.MoveAsync(hold.Start + new Vector(18, 120));
                await DesktopCheckSession.WaitAsync(() => runtime!.Interacting && header.Record.HeaderWidth > width + 10 && header.Record.BodyHeight > height + 7,
                    stage + "：真实缩放未产生预期的宽高预览");
                File.AppendAllText(log, $"{stage} 缩放预览：{width:F2}×{height:F2} → {header.Record.HeaderWidth:F2}×{header.Record.BodyHeight:F2}\n");
            });
            await WaitUntil(() => !runtime!.Interacting);
            var resized = ReadSaved();
            File.AppendAllText(log, $"{stage} 缩放落盘：{resized.HeaderWidth:F2}×{resized.BodyHeight:F2}；窗口：{header.Record.HeaderWidth:F2}×{header.Record.BodyHeight:F2}\n");
            Check(resized.HeaderWidth > width + 10 && resized.BodyHeight > height + 7
                && resized.HeaderWidth == header.Record.HeaderWidth && resized.BodyHeight == header.Record.BodyHeight,
                stage + "：真实鼠标缩放已保存");
            return header;

            FolderRecord ReadSaved() => new JsonWorkspaceStore(Path.Combine(fixture, "状态")).Read().State.Folders
                .Single(folder => folder.Id == folderId);

            async Task WaitExpanded(bool expanded)
            {
                var originalHandle = header.Handle;
                try
                {
                    await WaitUntil(() => runtime!.Headers.TryGetValue(folderId, out var current)
                        && WindowsDesktop.IsWindowVisible(current.Handle) && current.Record.Expanded == expanded);
                }
                catch (TimeoutException error)
                {
                    var current = runtime!.Headers.GetValueOrDefault(folderId);
                    var feedback = string.Join("；", runtime.Feedback.Entries.Take(3).Select(item => item.Title + " " + item.Summary));
                    bool saved;
                    try { saved = ReadSaved().Expanded; }
                    catch (Exception readError) { throw new AggregateException($"{stage}：展开状态超时且未能读取落盘状态。", error, readError); }
                    throw new InvalidOperationException($"{stage}：期待展开={expanded}；原 HWND={originalHandle}；当前 HWND={current?.Handle}；当前展开={current?.Record.Expanded}；磁盘展开={saved}；近期结果={feedback}。", error);
                }
                header = runtime!.Headers[folderId];
                Check(ReadSaved().Expanded == expanded, stage + $"：真实展开标记已持久化={expanded}；HWND {originalHandle}→{header.Handle}");
            }
        }

        async Task VerifyOle(FolderHeader header)
        {
            var targetPath = Path.Combine(fixture, "OLE 目录");
            Directory.CreateDirectory(targetPath);
            File.WriteAllBytes(Path.Combine(targetPath, "恢复拖放.bin"), [0, 42, 255]);
            OpenExplorer(targetPath);
            await WaitUntil(() => (explorerWindow = FileMoveChecks.ExplorerWindow(targetPath)) != IntPtr.Zero);
            var screen = WindowsDesktop.Displays().First();
            WindowsDesktop.SetWindowPos(explorerWindow, IntPtr.Zero, screen.X + screen.Width / 2, screen.Y + 80,
                screen.Width / 2 - 30, screen.Height - 150, 0x40);
            SetForegroundWindow(explorerWindow);
            await Task.Delay(700);
            FileMoveChecks.SelectShellItems(targetPath, ["恢复拖放.bin"]);
            var item = AutomationElement.FromHandle(explorerWindow).FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem)).Cast<AutomationElement>()
                .Single(element => element.Current.Name is "恢复拖放.bin" or "恢复拖放");
            var rectangle = item.Current.BoundingRectangle;
            await FileMoveChecks.PhysicalDrag(new Point(rectangle.Left + rectangle.Width / 2, rectangle.Top + rectangle.Height / 2), HeaderPoint(header));
            var content = runtime!.Workspace.Snapshot.Folders.Single().ActualPath;
            await WaitUntil(() => File.Exists(Path.Combine(content, "恢复拖放.bin")) && runtime.ActiveMove == null);
            CloseResults();
            Check(!File.Exists(Path.Combine(targetPath, "恢复拖放.bin"))
                && File.ReadAllBytes(Path.Combine(content, "恢复拖放.bin")).SequenceEqual(new byte[] { 0, 42, 255 }), "恢复后 Explorer 实际 OLE 拖入字节及源消失");
            await header.Contents.IconsLoaded;
            header.UpdateLayout();
            var outgoing = header.Contents.Items.Items.Cast<ListBoxItem>().Single();
            outgoing.IsSelected = true;
            await FileMoveChecks.PhysicalDrag(outgoing.PointToScreen(new Point(outgoing.ActualWidth / 2, outgoing.ActualHeight / 2)),
                FileMoveChecks.ExplorerBackground(explorerWindow));
            await WaitUntil(() => File.Exists(Path.Combine(targetPath, "恢复拖放.bin")) && runtime.ActiveMove == null);
            CloseResults();
            Check(!File.Exists(Path.Combine(content, "恢复拖放.bin"))
                && File.ReadAllBytes(Path.Combine(targetPath, "恢复拖放.bin")).SequenceEqual(new byte[] { 0, 42, 255 }), "恢复后展示部分实际 OLE 拖出字节及源消失");
        }

        async Task ToggleDesktop(bool enter)
        {
            if (!manualWinD) { await WinD(inputSession, app); return; }
            var phase = enter ? "EnterReady" : "ExitReady";
            File.WriteAllText(Path.Combine(evidence, "manual-wind.json"), JsonSerializer.Serialize(new
            { phase, processId = Environment.ProcessId, window = new WindowInteropHelper(covering!).Handle.ToInt64(), utc = DateTime.UtcNow }));
            File.AppendAllText(log, $"等待实体 Win+D：{phase}。\n");
            if (!enter) System.Media.SystemSounds.Beep.Play();
            await DesktopCheckSession.WaitAsync(() => covering!.WindowState == (enter ? WindowState.Minimized : WindowState.Normal)
                && (WindowsDesktop.GetAsyncKeyState(0x5B) & 0x8000) == 0 && (WindowsDesktop.GetAsyncKeyState(0x5C) & 0x8000) == 0
                && (WindowsDesktop.GetAsyncKeyState(0x44) & 0x8000) == 0,
                "尚未观察到实体显示桌面操作及按键释放", 1800, 100);
            File.AppendAllText(log, $"实体 Win+D 已观察：{phase}；状态={covering!.WindowState}；按键已释放。\n");
        }

        async Task CheckTray()
        {
            using var input = new DesktopCheckSession("desktop-recovery-tray");
            GetWindowThreadProcessId(FindWindow("Shell_TrayWnd", null), out var shellId);
            bool Tray(string name) => name.Contains(runtime!.Tray.Text, StringComparison.Ordinal);
            bool Overflow(string name) => name is "显示隐藏的图标" or "Show hidden icons";
            AutomationElement? Find(Func<string, bool> matches) => AutomationElement.RootElement
                .FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, (int)shellId)).Cast<AutomationElement>()
                .SelectMany(window => window.FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)).Cast<AutomationElement>())
                .FirstOrDefault(element => matches(element.Current.Name) && !element.Current.IsOffscreen
                    && element.Current.BoundingRectangle.Width > 0);
            Point Verify(Func<string, bool> matches, AutomationElement? known = null)
            {
                var button = known ?? Find(matches) ?? throw new InvalidOperationException("托盘目标尚未可见。");
                if (!matches(button.Current.Name) || button.Current.IsOffscreen) throw new InvalidOperationException("托盘目标已变化。");
                var bounds = button.Current.BoundingRectangle;
                var point = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
                var nativeHit = Hit(point);
                var nativeRoot = GetAncestor(nativeHit, 2);
                GetWindowThreadProcessId(nativeRoot, out var actualProcess);
                if (actualProcess != shellId) throw new InvalidOperationException($"托盘落点被非 Shell 窗口遮挡：{nativeHit}/{nativeRoot}。");
                // 全局 UIA.FromPoint 会把整屏透明 WPF 视口当作命中对象；
                // 先按物理像素取得真实 Shell HWND，再在该窗口内核对按钮。
                var root = AutomationElement.FromHandle(nativeRoot);
                var identity = button.GetRuntimeId();
                var actualButtons = root.FindAll(TreeScope.Subtree,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)).Cast<AutomationElement>()
                    .Where(element => !element.Current.IsOffscreen && element.Current.BoundingRectangle.Contains(point)).ToArray();
                if (actualButtons.Any(element => element.GetRuntimeId().SequenceEqual(identity))) return point;
                throw new InvalidOperationException($"原生窗口内未命中目标托盘按钮：目标={button.Current.Name}；矩形={bounds}；落点={point}；窗口={nativeHit}/{nativeRoot}；实际候选={string.Join(',', actualButtons.Select(element => element.Current.Name))}");
            }
            async Task<DesktopInputTarget> Ready(Func<string, bool> matches, string description)
            {
                Point? previous = null; var stable = 0;
                string? lastFailure = null;
                try { await WaitUntil(() =>
                {
                    try
                    {
                        var point = Verify(matches);
                        stable = previous == point ? stable + 1 : 1; previous = point;
                        return stable >= 4;
                    }
                    catch (InvalidOperationException error) { lastFailure = error.Message; stable = 0; return false; }
                    catch (ElementNotAvailableException error) { lastFailure = error.Message; stable = 0; return false; }
                }); }
                catch { File.AppendAllText(log, $"托盘目标准备失败：{description}；最后观测={lastFailure}\n"); throw; }
                var prepared = previous!.Value;
                var current = Find(matches) ?? throw new InvalidOperationException("稳定后的托盘目标已消失。");
                File.AppendAllText(log, $"托盘稳定命中：{description}；落点={prepared}；实际窗口={Hit(prepared)}。\n");
                return new DesktopInputTarget(app.Dispatcher, description, () => Task.FromResult(Verify(matches, current)), () => Verify(matches, current),
                    observe: point =>
                    {
                        if (point == null) { WindowsDesktop.GetCursorPos(out var cursor); point = new Point(cursor.X, cursor.Y); }
                        var hit = Hit(point.Value); GetWindowThreadProcessId(hit, out var process);
                        return new(point.Value, hit, $"目标={description}；Shell PID={shellId}；现场窗口PID={process}");
                    });
            }
            var overflowOpened = false;
            try
            {
                var trayVisible = false;
                try { Verify(Tray); trayVisible = true; }
                catch (InvalidOperationException) { }
                catch (ElementNotAvailableException) { }
                if (!trayVisible)
                {
                    await input.Input.ClickAsync(await Ready(Overflow, "Explorer 托盘溢出入口"));
                    overflowOpened = true;
                }
                var target = await Ready(Tray, "恢复后唯一的隔离托盘按钮");
                Check(true, "Explorer 原生通知区域有稳定且真实命中的恢复托盘按钮");
                File.AppendAllText(log, $"系统双击间隔={System.Windows.Forms.SystemInformation.DoubleClickTime}ms。\n");
                await input.Input.DoubleClickAsync(target, System.Windows.Forms.SystemInformation.DoubleClickTime);
                await WaitUntil(() => app.Windows.OfType<SettingsWindow>().Any(window => window.IsVisible));
                Check(true, "恢复后真实双击托盘打开唯一设置窗口");
                app.Windows.OfType<SettingsWindow>().Single().Close();
            }
            finally
            {
                try
                {
                    if (overflowOpened)
                    {
                        var visible = false;
                        try { Verify(Tray); visible = true; }
                        catch (InvalidOperationException) { }
                        catch (ElementNotAvailableException) { }
                        GetWindowThreadProcessId(GetForegroundWindow(), out var foregroundProcess);
                        if (visible && foregroundProcess == shellId)
                        {
                            Point Cursor() { WindowsDesktop.GetCursorPos(out var cursor); return new Point(cursor.X, cursor.Y); }
                            await input.Input.KeyAsync(new DesktopInputTarget(app.Dispatcher, "本次打开的托盘溢出面板", () => Task.FromResult(Cursor()), Cursor,
                                () =>
                                {
                                    GetWindowThreadProcessId(GetForegroundWindow(), out var active);
                                    if (active != shellId) throw new InvalidOperationException("托盘面板已失去前台，停止发送 Esc。");
                                }), 0x1B);
                        }
                    }
                }
                finally { await input.RestoreAsync(); }
            }
        }

        void CloseResults() { foreach (var window in app.Windows.OfType<MoveDialog>().ToArray()) window.Close(); }
        void Screenshot(string name)
        {
            var area = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
            using var bitmap = new System.Drawing.Bitmap(area.Width, area.Height);
            using var graphics = System.Drawing.Graphics.FromImage(bitmap);
            graphics.CopyFromScreen(area.Left, area.Top, 0, 0, area.Size);
            bitmap.Save(Path.Combine(evidence, name));
        }
    }

    private static void EnsureNoFileOperations(int shellId)
    {
        foreach (AutomationElement window in AutomationElement.RootElement.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition))
        {
            if (window.Current.ProcessId != shellId) continue;
            // 任务栏会投影其他应用的下载进度；只核对独立 Explorer 操作窗口。
            if (window.Current.ClassName is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW") continue;
            var name = window.Current.Name;
            if (window.Current.ClassName == "#32770" || window.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ProgressBar)) != null
                || name.Contains("复制", StringComparison.Ordinal) || name.Contains("移动", StringComparison.Ordinal)
                || name.Contains("删除", StringComparison.Ordinal))
                throw new InvalidOperationException($"检测到 Explorer 对话框或未完成文件操作：{name}（{window.Current.ClassName}），请结束后重试会话验收。");
        }
    }

    internal static string[] ExplorerPaths()
    {
        var paths = new List<string>();
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        dynamic windows = shell.Windows();
        try
        {
            for (var i = 0; i < (int)windows.Count; i++)
            {
                dynamic window = windows.Item(i);
                if (window == null) continue;
                try
                {
                    string location = window.LocationURL;
                    if (Uri.TryCreate(location, UriKind.Absolute, out var uri) && uri.IsFile) paths.Add(uri.LocalPath);
                    else
                    {
                        dynamic document = window.Document;
                        dynamic folder = document.Folder;
                        dynamic self = folder.Self;
                        try
                        {
                            string path = self.Path;
                            if (!path.StartsWith("::{", StringComparison.Ordinal))
                                throw new InvalidOperationException("存在无法恢复的 Explorer 位置，先关闭该窗口再验收。");
                            paths.Add(path);
                        }
                        finally { Marshal.FinalReleaseComObject(self); Marshal.FinalReleaseComObject(folder); Marshal.FinalReleaseComObject(document); }
                    }
                }
                finally { Marshal.FinalReleaseComObject(window); }
            }
        }
        finally { Marshal.FinalReleaseComObject(windows); Marshal.FinalReleaseComObject(shell); }
        return paths.ToArray();
    }

    private static async Task EnsureExplorer()
    {
        if (WindowsDesktop.Host() != IntPtr.Zero) return;
        using var explorer = Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
        await WaitUntil(() => WindowsDesktop.Host() != IntPtr.Zero);
    }
    private static void OpenExplorer(string path)
    { using var process = Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true, ArgumentList = { path } }); }
    private static IEnumerable<T> VisualChildren<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) yield return found;
            foreach (var nested in VisualChildren<T>(child)) yield return nested;
        }
    }
    private static Point HeaderPoint(FolderHeader header)
    { header.TryGetVisibleBounds(out var rectangle); return new(rectangle.Left + 65, rectangle.Top + 24); }
    private static IntPtr Hit(Point point) => WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)point.X, Y = (int)point.Y });
    private static Task WinD(DesktopCheckSession session, Application app)
    {
        Point Cursor() { WindowsDesktop.GetCursorPos(out var cursor); return new Point(cursor.X, cursor.Y); }
        return session.Input.KeyAsync(new DesktopInputTarget(app.Dispatcher, "真实 Win+D 系统快捷键",
            () => Task.FromResult(Cursor()), Cursor), 0x44, 0x5B);
    }
    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(18);
        while (DateTime.UtcNow < deadline) { if (condition()) return; await Task.Delay(100); }
        throw new TimeoutException("桌面恢复操作未在时限内完成。");
    }
    private sealed class NoStartup : IStartupRegistration
    {
        public string LaunchCommand => "隔离检查不注册自启";
        public string? ReadCommand() => null;
        public void WriteCommand(string? command) => throw new InvalidOperationException("会话检查不应修改自启。");
    }
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string className, string? title);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
}
