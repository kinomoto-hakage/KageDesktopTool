using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Kage.Workspace;
using Forms = System.Windows.Forms;

namespace Kage.Desktop;

internal static class DesktopVisibilityChecks
{
    internal static int Run(bool restartExplorer)
    {
        using var session = new DesktopCheckSession("desktop-visibility");
        var evidence = DesktopCheckSession.EvidenceFor("desktop-visibility");
        var log = Path.Combine(evidence, "显隐检查.txt");
        var journal = restartExplorer ? DesktopRecoveryChecks.CreateJournal(session.DirectoryPath, evidence) : null;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null;
        Window? overlay = null;
        session.Defer(() => runtime?.Dispose());
        session.Defer(() => overlay?.Close());
        var exit = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                var displays = WindowsDesktop.Displays();
                var area = displays.First();
                Log($"{Environment.OSVersion}；Windows 会话 {System.Diagnostics.Process.GetCurrentProcess().SessionId}");
                foreach (var display in displays) Log("实际显示器：" + display);
                Require(area.Scale == 1.5, "实际显示缩放为 150%");
                session.ShowDesktop();
                var root = Path.Combine(session.DirectoryPath, "内容");
                FolderRecord[] records = DesktopCheckSession.PlaceRecords([
                    new(Guid.NewGuid(), "普通显隐夹具", 0, 0, Expanded: true, Opacity: .55),
                    new(Guid.NewGuid(), "毛玻璃显隐夹具", 0, 0, Expanded: true, Frosted: true, Opacity: .25)
                ], area, Rect.Empty);
                foreach (var record in records) Directory.CreateDirectory(Path.Combine(root, record.Name));
                var file = Path.Combine(root, records[0].Name, "保留.txt");
                File.WriteAllText(file, "显隐保留内容");
                if (!restartExplorer)
                    for (var index = 0; index < 28; index++) File.WriteAllText(Path.Combine(root, records[0].Name, $"项目 {index}.txt"), "滚动夹具");
                var disk = new JsonWorkspaceStore(Path.Combine(session.DirectoryPath, "状态"));
                disk.Save(new WorkspaceState { Root = root, Folders = records, NotificationsEnabled = false });
                var store = new VisibilityCheckStore(disk);
                IDesktopWorkspace workspace = new DesktopWorkspace(store, new NoStartup());
                Require((await workspace.InitializeAsync(displays)).Succeeded, "加载隔离工作区");
                runtime = new Runtime(workspace);
                var plain = runtime.Headers[records[0].Id];
                var glass = runtime.Headers[records[1].Id];
                await DesktopCheckSession.WaitAsync(() => glass.FrostedVisible && WindowsDesktop.IsWindowVisible(plain.Handle)
                    && WindowsDesktop.IsWindowVisible(glass.Handle) && workspace.Snapshot.DesktopAvailable, "普通及真实毛玻璃 Folder 未就绪");
                var dpi = WindowsDesktop.GetDpiForWindow(plain.Handle);
                Require(dpi == 144, $"实际 Folder HWND DPI 为 {dpi}");
                var formal = workspace.Snapshot.Folders.Select(folder => folder.Folder).ToArray();
                var tray = runtime.Tray.ContextMenuStrip!.Items.OfType<Forms.ToolStripMenuItem>()
                    .Single(item => item.Text?.EndsWith("全部 Folder", StringComparison.Ordinal) == true);
                var blank = await FindBlank(app, area, Log);
                var interval = checked((int)WindowsDesktop.GetDoubleClickTime());
                await session.Input.DoubleClickAsync(blank, interval);
                await ShowState(false, "真实桌面空白双击隐藏普通与毛玻璃 Folder");
                Require(!glass.FrostedVisible, "主动隐藏时暂停毛玻璃背景捕获");
                DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, "01-全体隐藏.png"));

                if (journal != null)
                {
                    var oldList = blank.Observe(null).HitWindow;
                    await DesktopRecoveryChecks.RestartExplorerAsync(journal, async () =>
                    {
                        await runtime.RefreshDesktopSessionAsync();
                        Require(!workspace.Snapshot.FoldersVisible, "Explorer 中断期间保留主动隐藏");
                    }, async () =>
                    {
                        await runtime.RefreshDesktopSessionAsync();
                        await ShowState(false, "Explorer 重建后仍保持全体隐藏");
                        await DesktopCheckSession.WaitAsync(() => runtime.DesktopAvailable && workspace.Snapshot.DesktopAvailable,
                            "等待新 Explorer 宿主挂接和会话可用");
                        blank = await FindBlank(app, area, Log);
                        Require(blank.Observe(null).HitWindow != oldList, "识别目标从旧桌面列表转到重建后的 HWND");
                        await session.Input.DoubleClickAsync(blank, interval);
                        await ShowState(true, "真实重建后的桌面双击恢复展示");
                    });
                    exit = 0;
                    return;
                }

                runtime.ShowSettings();
                var settings = app.Windows.OfType<SettingsWindow>().Single();
                Require(!workspace.Snapshot.FoldersVisible, "普通设置保持隐藏");
                ContentPointerInput.Descendant<ListBox>(settings)!.SelectedIndex = 1;
                var settingsCheck = settings.DesktopDoubleClick;
                var toggle = (IToggleProvider)new CheckBoxAutomationPeer(settingsCheck).GetPattern(PatternInterface.Toggle);
                store.RejectNext = true;
                var failureCount = runtime.Feedback.Entries.Count;
                toggle.Toggle();
                await DesktopCheckSession.WaitAsync(() => runtime.Feedback.Entries.Count > failureCount, "等待开关保存失败结果");
                Require(workspace.Snapshot is { DesktopDoubleClickEnabled: true, FoldersVisible: false }
                    && settingsCheck.IsChecked == true, "保存失败保留开关、界面与隐藏状态");
                toggle.Toggle();
                await ShowState(true, "保存关闭开关后恢复全体显示");
                Require(!workspace.Snapshot.DesktopDoubleClickEnabled, "双击开关已关闭");
                settings.Close();
                blank = await FindBlank(app, area, Log);
                await session.Input.DoubleClickAsync(blank, interval);
                await RemainsVisible("关闭开关后真实桌面双击不切换");
                tray.PerformClick();
                await ShowState(false, "双击关闭时托盘仍能隐藏");
                Require(tray.Text == "显示全部 Folder", "隐藏后托盘提供显示入口");
                var dialog = runtime.CreateAppearance(records[1].Id) ?? throw new InvalidOperationException("明确打开样式未恢复展示");
                dialog.Show();
                await ShowState(true, "明确打开样式恢复全体显示");
                dialog.Interaction.SetHex("#13579B");
                dialog.UpdatePreview();
                tray.PerformClick();
                Require(workspace.Snapshot.FoldersVisible && dialog.IsVisible && !dialog.Interaction.Closed
                    && glass.Record.Color == "#13579B" && workspace.Snapshot.Folders[1].Folder == formal[1], "样式草稿打开时拒绝隐藏，草稿和正式状态独立");
                dialog.Close();
                Require((await runtime.SetDesktopDoubleClickAsync(true)).Succeeded, "重新开启双击");

                await session.Input.HoldPointerAsync(DesktopInputTarget.For(runtime, plain, plain.HeaderInput,
                    () => new Point(64, 18)), async _ =>
                {
                    await DesktopCheckSession.WaitAsync(() => runtime.Interacting, "实际按下未开始布局");
                    tray.PerformClick();
                    Require(workspace.Snapshot.FoldersVisible && runtime.Interacting, "真实布局持有期间拒绝托盘显隐");
                });
                await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "等待完成布局");
                await RemainsVisible("布局操作完成后无积压切换");

                blank = await FindBlank(app, area, Log);
                foreach (var modifier in new[] { 0x10, 0x11, 0x12 })
                {
                    await session.Input.ClickAsync(blank, modifier);
                    await session.Input.ClickAsync(blank, modifier);
                    await RemainsVisible($"带修饰键 {modifier:X2} 的两次真实点击不切换");
                }
                await session.Input.HoldPointerAsync(blank, move => move.MoveAsync(new Point(move.Start.X + 55, move.Start.Y + 40)));
                await session.Input.ClickAsync(blank);
                await RemainsVisible("真实框选后立即点击不切换");
                var button = new Button { Content = "普通窗口点击夹具", Background = Brushes.SlateBlue };
                var clicks = 0;
                button.Click += (_, _) => clicks++;
                overlay = new Window { Content = button, Width = 250, Height = 130, Topmost = true };
                overlay.Show(); overlay.Activate();
                await session.Input.DoubleClickAsync(DesktopInputTarget.For(null, overlay, button), interval);
                Require(clicks == 2 && workspace.Snapshot.FoldersVisible, "普通窗口两次原始点击均被送达，显隐保持");
                var foreground = new WindowInteropHelper(overlay).Handle;
                Require(WindowsDesktop.GetForegroundWindow() == foreground, "普通窗口是当前前台窗口");

                tray.PerformClick();
                await ShowState(false, "再次隐藏");
                using (NativeFolderFailures.Inject(glass.NativeHost, NativeFolderFailure.PositionForeground, NativeFolderFailure.PositionFallback))
                {
                    tray.PerformClick();
                    await ShowState(false, "第二个窗口失败后已显示的第一个窗口回退");
                    Require(runtime.Feedback.Entries[0].Summary.Contains("显隐切换失败", StringComparison.Ordinal), "部分失败有独立反馈");
                }
                tray.PerformClick();
                await ShowState(true, "部分失败后托盘可重试并恢复");
                Require(WindowsDesktop.GetForegroundWindow() == foreground, "托盘恢复显示保留普通窗口前台");
                overlay.Close(); overlay = null;

                var selection = (ListBoxItem)plain.Contents.Items.Items[^1];
                plain.Contents.Items.ScrollIntoView(selection);
                plain.Contents.Items.UpdateLayout();
                var scroll = ContentPointerInput.Descendant<ScrollViewer>(plain.Contents.Items)!;
                await DesktopCheckSession.WaitAsync(() => scroll.VerticalOffset > 0, "真实内容已滚动");
                var offset = scroll.VerticalOffset;
                runtime.Selection.Claim(plain.Contents);
                selection.IsSelected = true;
                var selected = plain.Contents.SelectedPaths();
                tray.PerformClick();
                await ShowState(false, "托盘隐藏时保留内容视图");
                tray.PerformClick();
                await ShowState(true, "托盘恢复同一个内容视图");
                Require(plain.Contents.SelectedPaths().SequenceEqual(selected) && scroll.VerticalOffset == offset,
                    "显隐本身保留选择和滚动位置");
                await DesktopCheckSession.WaitAsync(() => glass.FrostedVisible, "恢复显示后毛玻璃重新挂接");
                Require(workspace.Snapshot.Folders.Select(folder => folder.Folder).SequenceEqual(formal)
                    && File.ReadAllText(file) == "显隐保留内容", "显隐保留正式布局、展开及实际文件");
                DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, "02-恢复显示.png"));

                tray.PerformClick();
                await ShowState(false, "新建前主动隐藏");
                await CreateFolder(null);
                Require(!workspace.Snapshot.FoldersVisible && workspace.Snapshot.Folders.Count == 2, "取消新建保持隐藏及原 Folder 数量");
                await CreateFolder("显隐新建夹具");
                await ShowState(true, "成功新建后恢复全体显示");
                Require(workspace.Snapshot.Folders.Count == 3 && Directory.Exists(Path.Combine(root, "显隐新建夹具")), "新建走真实目录流程");
                exit = 0;

                async Task CreateFolder(string? name)
                {
                    var creation = app.Dispatcher.InvokeAsync(runtime.CreateAsync).Task.Unwrap();
                    Window? createDialog = null;
                    await DesktopCheckSession.WaitAsync(() => (createDialog = app.Windows.OfType<Window>()
                        .FirstOrDefault(window => window.Title == "新建 Folder" && window.IsVisible)) != null, "等待新建对话框");
                    if (name == null) createDialog!.Close();
                    else
                    {
                        var panel = (StackPanel)createDialog!.Content;
                        panel.Children.OfType<TextBox>().Single().Text = name;
                        panel.Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    }
                    await creation;
                }

                async Task ShowState(bool showing, string message)
                {
                    try
                    {
                        await DesktopCheckSession.WaitAsync(() => workspace.Snapshot.FoldersVisible == showing
                            && runtime.Headers.Values.All(header => header.NativeHost.MatchesVisibility(showing)), message, attempts: 55);
                    }
                    catch
                    {
                        Log($"当前请求显示={workspace.Snapshot.FoldersVisible}；宿主={runtime.DesktopAvailable}；"
                            + $"窗口状态={string.Join("、", runtime.Headers.Values.Select(header => $"{header.Record.Name} {header.NativeHost.MatchesVisibility(showing)}"))}");
                        foreach (var result in runtime.Feedback.Entries.Take(6)) Log($"{result.Title} · {result.Summary}");
                        throw;
                    }
                    Log(message);
                }

                async Task RemainsVisible(string message)
                {
                    await Task.Delay(420);
                    Require(workspace.Snapshot.FoldersVisible, message);
                }
            }
            catch (Exception e) { Log("失败：" + e); }
            finally
            {
                try
                {
                    await session.RestoreAsync();
                    journal?.Checkpoint("Restored");
                    Log("已释放输入、关闭隔离窗口并恢复入口光标。");
                }
                catch (Exception e) { Log("恢复失败：" + e); exit = 1; }
                app.Shutdown();
            }
        };
        app.Run();
        return exit;

        void Log(string message) => File.AppendAllText(log, message + "\n");
        void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
            Log(message);
        }
    }

    private static async Task<DesktopInputTarget> FindBlank(Application app, DisplayArea area, Action<string> log)
    {
        var observed = new HashSet<IntPtr>();
        for (var y = area.Y + area.Height / 3; y < area.Y + area.Height - 40; y += 80)
            for (var x = area.X + area.Width * 2 / 3; x < area.X + area.Width - 40; x += 80)
            {
                var point = new WindowsDesktop.POINT { X = x, Y = y };
                var window = WindowsDesktop.WindowFromPoint(point);
                if (observed.Add(window))
                {
                    var classes = new List<string>();
                    for (var current = window; current != IntPtr.Zero && classes.Count < 6; current = WindowsDesktop.GetParent(current))
                    {
                        var name = new StringBuilder(150);
                        GetClassName(current, name, name.Capacity);
                        classes.Add($"{name}({current})");
                    }
                    var automation = await Task.Run(() =>
                    {
                        try
                        {
                            var element = AutomationElement.FromPoint(new Point(x, y)).Current;
                            return $"{element.ControlType.ProgrammaticName}，HWND={element.NativeWindowHandle}，离屏={element.IsOffscreen}，边界={element.BoundingRectangle}";
                        }
                        catch (Exception error) { return error.Message; }
                    });
                    log($"命中 {x},{y}：{string.Join(" → ", classes)}；UI Automation {automation}。");
                }
                if (!WindowsDesktop.IsDesktopIconList(window) || !await Task.Run(() => WindowsDesktop.AreDesktopPointsBlank(window, [point]))) continue;
                var screen = new Point(x, y);
                log($"真实桌面空白 {screen}，图标列表 HWND={window}。");
                Point Verify() => WindowsDesktop.WindowFromPoint(point) == window ? screen
                    : throw new IOException("桌面空白处已被遮挡或宿主已重建。");
                return new(app.Dispatcher, "真实 Explorer 桌面空白", () => Task.FromResult(Verify()), Verify,
                    observe: _ => new(screen, WindowsDesktop.WindowFromPoint(point), $"要求真实桌面列表 {window}"));
            }
        DesktopCheckSession.SaveScreenshot(Path.Combine(DesktopCheckSession.EvidenceFor("desktop-visibility"), "未找到空白.png"));
        throw new IOException("没有找到可确认的真实桌面空白。");
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);

    private sealed class VisibilityCheckStore(IWorkspaceStore store) : IWorkspaceStore
    {
        internal bool RejectNext { get; set; }
        public StateRead Read() => store.Read();
        public void Save(WorkspaceState state)
        {
            if (RejectNext && !state.DesktopDoubleClickEnabled)
            {
                RejectNext = false;
                throw new IOException("定向拒绝保存双击开关。");
            }
            store.Save(state);
        }
        public void RestoreBackup() => store.RestoreBackup();
    }

    private sealed class NoStartup : IStartupRegistration
    {
        public string LaunchCommand => "隔离检查";
        public string? ReadCommand() => null;
        public void WriteCommand(string? command) => throw new InvalidOperationException("显隐检查不应改动自启。");
    }
}
