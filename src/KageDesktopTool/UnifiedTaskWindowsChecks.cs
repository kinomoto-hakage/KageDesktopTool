using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using Kage.Workspace;

namespace Kage.Desktop;

internal static class UnifiedTaskWindowsChecks
{
    internal static int Run(bool entryOnly)
    {
        using var session = new DesktopCheckSession("unified-task-product", new UnifiedTaskProbeChecks.PointerEventAdapter());
        var evidence = DesktopCheckSession.EvidenceFor("unified-task-product");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var keys = new DesktopInputTarget(app.Dispatcher, "隔离统一任务的真实 Shell 快捷键",
            UnifiedTaskProbeChecks.Cursor, () => UnifiedTaskProbeChecks.Cursor().GetAwaiter().GetResult());
        Runtime? runtime = null;
        var original = WindowsDesktop.GetForegroundWindow();
        var shellOpen = false;
        var exit = 1;
        session.Defer(() => { if (WindowsDesktop.IsWindow(original)) SetForegroundWindow(original); });
        session.Defer(() => runtime?.Dispose());
        app.Startup += async (_, _) =>
        {
            try
            {
                using var os = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
                Write("environment", new
                {
                    windowsBuild = $"{os?.GetValue("CurrentBuild")}.{os?.GetValue("UBR")}", displays = WindowsDesktop.Displays(),
                    processId = Environment.ProcessId, executable = Environment.ProcessPath, fixture = session.DirectoryPath, entryOnly
                });
                var content = Path.Combine(session.DirectoryPath, "内容");
                Directory.CreateDirectory(content);
                var state = new JsonWorkspaceStore(Path.Combine(session.DirectoryPath, "状态"));
                state.Save(new WorkspaceState { Root = content, NotificationsEnabled = false });
                var workspace = new DesktopWorkspace(state, new NoStartup(), new WindowsFolderShell(Path.Combine(session.DirectoryPath, "快捷方式")));
                var displays = WindowsDesktop.Displays();
                Require((await workspace.InitializeAsync(displays, enableNotesLayout: true)).Succeeded, "初始化隔离工作区失败");
                session.ShowDesktop();
                runtime = new Runtime(workspace, enableUnifiedTask: true);
                var entry = runtime.TaskEntry ?? throw new InvalidOperationException("正式 Runtime 没有建立统一任务。");
                var representative = entry.Handle;
                Require(WindowsDesktop.IsWindowVisible(representative), "零 Folder 时代表窗口不可见");
                await CaptureShell("01-零窗口");
                await CaptureTaskbar("01-零窗口", peek: false);

                Require((await workspace.CreateFolderAsync("统一任务普通夹具")).Succeeded, "建立普通 Folder 失败");
                runtime.Render();
                var folder = workspace.Snapshot.Folders.Single().Folder;
                await DesktopCheckSession.WaitAsync(() => runtime.Headers.Values.Single().NativeHost.MatchesVisibility(true), "普通 Folder 未挂接");
                runtime.ShowSettings();
                var settings = app.Windows.OfType<SettingsWindow>().Single();
                RequireOwned(settings, representative);
                await CaptureShell("02-设置");
                settings.Close();
                Require(!runtime.Exiting && WindowsDesktop.IsWindow(representative), "关闭设置影响统一任务");

                var openStyle = app.Dispatcher.InvokeAsync(() => runtime.ShowAppearance(folder.Id)).Task;
                try
                {
                    await DesktopCheckSession.WaitAsync(() => app.Windows.OfType<StyleDialog>().Any(window => window.IsVisible), "样式对话框没有打开");
                    var style = app.Windows.OfType<StyleDialog>().Single();
                    RequireOwned(style, representative);
                    await CaptureShell("03-样式");
                    await CaptureNative("04-原生调色盘", style, style.ColorPicker);
                    Require(style.IsVisible && WindowsDesktop.IsWindow(representative), "关闭原生模态窗口连带关闭样式或任务");
                }
                finally
                {
                    foreach (var style in app.Windows.OfType<StyleDialog>().ToArray()) style.Close();
                    await openStyle;
                }

                if (!entryOnly)
                {
                    Require((await workspace.CreateFolderAsync("统一任务毛玻璃夹具")).Succeeded, "建立毛玻璃 Folder 失败");
                    var frosted = workspace.Snapshot.Folders.Single(item => item.Folder.Name == "统一任务毛玻璃夹具").Folder;
                    var draft = workspace.BeginAppearance(frosted.Id)!;
                    draft.SetFrosted(true);
                    Require((await workspace.ApplyAppearanceAsync(draft)).Succeeded, "无法保存毛玻璃样式");
                    runtime.Render();
                    await runtime.OpenNotesPanelAsync(activate: true);
                    var notes = runtime.NotesPanel!;
                    RequireOwned(notes, representative);
                    await DesktopCheckSession.WaitAsync(() => notes.IsVisible && runtime.Headers[frosted.Id].FrostedVisible,
                        "真实便签或毛玻璃 Folder 没有显示");
                    await CaptureShell("05-普通与毛玻璃及便签");
                    await CaptureNative("06-便签原生文件选择", notes, notes.ImportImagesButton);
                    notes.Body.Text = "仅收纳前能预览的隔离正文 7741";
                    await DesktopCheckSession.WaitAsync(() => workspace.Notes!.Items[0].Body.Contains("7741", StringComparison.Ordinal), "隔离便签未保存");
                    await CaptureTaskbar("07-收纳前", peek: true);

                    Require(await runtime.NotesLayout!.RequestStowAsync(), "便签未能收纳");
                    runtime.ToggleFolderVisibility();
                    Require(!notes.IsVisible && runtime.NotesLayout.Bookmark.IsVisible && !workspace.Snapshot.FoldersVisible,
                        "收纳后须仅保留书签，Folder 须全部隐藏");
                    RequireOwned(runtime.NotesLayout.Bookmark, representative);
                    await CaptureShell("08-立即收纳及隐藏", settle: false);
                    await CaptureTaskbar("08-立即收纳及隐藏", peek: true);
                    Require((await workspace.DeleteFolderAsync(frosted.Id, FolderDeleteChoice.KeepContents)).Succeeded, "隔离 Folder 删除失败");
                    runtime.Render();
                    runtime.ToggleFolderVisibility();
                    await CaptureShell("09-删除后恢复显示", settle: false);
                    await CaptureTaskbar("09-删除后恢复显示", peek: true);
                }
                Require(!runtime.Exiting && WindowsDesktop.IsWindowVisible(representative), "场景变化后统一任务消失");
                Write("result", new { status = "NeedsReview", gatePassed = false, hwnd = representative.ToInt64(),
                    reason = "已采集真实 Shell 与窗口归属。须逐图核对入口数量、预览和缓存，完成自动取证不能判为通过。" });
                exit = 2;
            }
            catch (Exception error)
            {
                Write("failure", new { error = error.ToString(), gatePassed = false });
            }
            finally
            {
                string? error = null;
                try { await DismissShell(); }
                catch (Exception failure) { error = failure.ToString(); }
                try { await session.RestoreAsync(); }
                catch (Exception failure) { error += failure.ToString(); }
                if (error != null) exit = 1;
                Write("recovery", new { restored = error == null, error, inputPending = session.Input.HasPendingInput,
                    remaining = app.Windows.OfType<Window>().Where(window => window.IsVisible).Select(window => window.Title).ToArray() });
                app.Shutdown();
            }
        };
        app.Run();
        return exit;

        async Task CaptureShell(string name, bool settle = true)
        {
            if (settle) await Task.Delay(400);
            var previous = WindowsDesktop.GetForegroundWindow();
            Write(name + "-HWND", UnifiedTaskProbeChecks.OwnWindows());
            await session.Input.KeyAsync(keys, 0x09, 0x5B);
            shellOpen = true;
            await Task.Delay(1050);
            Capture(name + "-WinTab");
            Write(name + "-WinTab", await Task.Run(UnifiedTaskProbeChecks.ShellElements));
            await DismissShell();
            await Task.Delay(250);
            await session.Input.HoldKeysAsync(keys, [0x12, 0x09], async () =>
            {
                await Task.Delay(700);
                Capture(name + "-AltTab");
                Write(name + "-AltTab", await Task.Run(UnifiedTaskProbeChecks.ShellElements));
            });
            if (WindowsDesktop.IsWindow(previous)) SetForegroundWindow(previous);
        }

        async Task CaptureTaskbar(string name, bool peek)
        {
            var taskbar = FindWindow("Shell_TrayWnd", null);
            var buttons = await Task.Run(() => AutomationElement.FromHandle(taskbar).FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button))
                .Cast<AutomationElement>().Select(element => element.Current)
                .Where(item => !item.IsOffscreen && item.Name.StartsWith(UnifiedTask.Title + " -", StringComparison.Ordinal))
                .Select(item => new { item.Name, Bounds = item.BoundingRectangle }).ToArray());
            Write(name + "-任务栏", buttons.Select(item => new { item.Name, bounds = item.Bounds.ToString() }));
            Require(buttons.Length == 1, "实际任务栏未找到恰好一个统一任务按钮");
            var bounds = buttons[0].Bounds;
            var button = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
            await Hover(button, taskbar);
            await Task.Delay(1300);
            Capture(name + "-任务栏");
            if (!peek) return;
            var popup = FindWindow("TaskListThumbnailWnd", null);
            if (WindowsDesktop.IsWindowVisible(popup) && WindowsDesktop.GetWindowRect(popup, out var thumbnail))
            {
                await Hover(new Point((thumbnail.Left + thumbnail.Right) / 2d, (thumbnail.Top + thumbnail.Bottom) / 2d), popup);
                await Task.Delay(1500);
                Capture(name + "-Peek");
            }
            else Write(name + "-Peek", new { observed = false, reason = "未定位到可见缩略图 HWND。" });
            await session.Input.HoverAsync(new DesktopInputTarget(app.Dispatcher, "离开任务栏",
                () => Task.FromResult(new Point(button.X, Math.Max(0, button.Y - 220))),
                () => new Point(button.X, Math.Max(0, button.Y - 220))));
            await Task.Delay(200);
        }

        Task Hover(Point point, IntPtr expected)
        {
            Point Verify()
            {
                var hit = WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)point.X, Y = (int)point.Y });
                Require(hit == expected || WindowsDesktop.IsChild(expected, hit), "鼠标落点不属于指定 Shell 窗口");
                return point;
            }
            return session.Input.HoverAsync(new DesktopInputTarget(app.Dispatcher, "实际 Shell 缩略图区域", () => Task.FromResult(Verify()), Verify));
        }

        async Task CaptureNative(string name, Window owner, Button button)
        {
            var handle = new WindowInteropHelper(owner).Handle;
            IntPtr dialog = IntPtr.Zero;
            try
            {
                await session.Input.ClickAsync(DesktopInputTarget.For(runtime, owner, button));
                await DesktopCheckSession.WaitAsync(() =>
                {
                    var active = WindowsDesktop.GetForegroundWindow();
                    if (GetWindow(active, 4) != handle) return false;
                    dialog = active;
                    return true;
                }, "真实原生模态窗口未出现或归属不符");
                await CaptureShell(name);
            }
            finally
            {
                await DismissShell();
                if (WindowsDesktop.IsWindow(dialog))
                {
                    PostMessage(dialog, 0x0010, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE
                    await DesktopCheckSession.WaitAsync(() => !WindowsDesktop.IsWindow(dialog), "原生模态窗未关闭");
                }
            }
            Require(owner.IsVisible, "关闭原生模态后所属窗口消失");
        }

        async Task DismissShell()
        {
            if (!shellOpen) return;
            await session.Input.KeyAsync(keys, 0x1B);
            shellOpen = false;
        }

        void Write(string name, object data) => File.WriteAllText(Path.Combine(evidence, name + ".json"),
            JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
        void Capture(string name) => DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, name + ".png"));
    }

    private static void RequireOwned(Window window, IntPtr representative)
        => Require(!window.ShowInTaskbar && GetWindow(new WindowInteropHelper(window).Handle, 4) == representative,
            $"窗口未归入统一任务：{window.Title}");

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class NoStartup : IStartupRegistration
    {
        public string LaunchCommand => "统一任务隔离检查";
        public string? ReadCommand() => null;
        public void WriteCommand(string? command) => throw new NotSupportedException();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? title);
    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wp, IntPtr lp);
}
