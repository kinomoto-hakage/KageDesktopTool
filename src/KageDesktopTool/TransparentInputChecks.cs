using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Kage.Workspace;

namespace Kage.Desktop;

// 完全透明普通样式的留白必须收到真实系统输入；不增加颜色 alpha。
internal static class TransparentInputChecks
{
    internal static int Run(bool frosted = false, bool failures = false, bool externalBackground = false)
    {
        using var session = new DesktopCheckSession("transparent-input");
        var evidence = DesktopCheckSession.EvidenceFor("transparent-input");
        var log = Path.Combine(evidence, "透明输入.txt");
        File.WriteAllText(log, $"{(frosted ? "毛玻璃对照" : "普通样式")}、完全透明、真实留白输入\n");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null;
        Window? background = null;
        Process? backdropProcess = null;
        var backdropStarted = false;
        var backdropStartRequested = false;
        var backdropExitConfirmed = false;
        DesktopBackdropCheckTarget.Command? backdropCommand = null;
        var backdropCommandPath = Path.Combine(session.DirectoryPath, "backdrop-command.json");
        var backdropStatusPath = Path.Combine(session.DirectoryPath, "backdrop-status.json");
        var exit = 1;
        var errors = new List<Exception>();
        session.Defer(() => background?.Close());
        session.Defer(() => runtime?.Dispose());
        app.Startup += async (_, _) =>
        {
            try
            {
                var displays = WindowsDesktop.Displays();
                var area = displays.OrderByDescending(item => (long)item.Width * item.Height).First();
                var root = Path.Combine(session.DirectoryPath, "内容");
                var folder = DesktopCheckSession.PlaceRecords([
                    new FolderRecord(Guid.NewGuid(), "普通透明输入", HeaderWidth: 360, BodyHeight: 220,
                        Expanded: true, Opacity: 0, Frosted: frosted)
                ], area, Rect.Empty)[0];
                var content = Path.Combine(root, folder.Name); Directory.CreateDirectory(content);
                File.WriteAllText(Path.Combine(content, ".kage-folder-id"), folder.Id.ToString("N"));
                File.WriteAllBytes(Path.Combine(content, "内容一.bin"), [1, 42, 255]);
                File.WriteAllBytes(Path.Combine(content, "内容二.bin"), [2, 42, 255]);
                var disk = new JsonWorkspaceStore(Path.Combine(session.DirectoryPath, "状态"));
                disk.Save(new WorkspaceState { Root = root, Folders = [folder] });
                IDesktopWorkspace workspace = new DesktopWorkspace(disk, new NoStartup());
                Require((await workspace.InitializeAsync(displays)).Succeeded, "隔离工作区初始化");
                session.ShowDesktop();
                if (externalBackground)
                {
                    using var parent = Process.GetCurrentProcess();
                    backdropCommand = new(Guid.NewGuid().ToString("N"), parent.Id, parent.StartTime.ToUniversalTime().Ticks,
                        area.X, area.Y, area.Width, area.Height, area.Scale, "blue");
                    WriteBackdrop("blue");
                    backdropProcess = new Process { StartInfo = new ProcessStartInfo(Environment.ProcessPath!)
                        { UseShellExecute = false, CreateNoWindow = true, ArgumentList = { "--backdrop-target-check", backdropCommandPath } } };
                    // 先登记，启动或等待失败也走同一有身份的关闭／退出核验。
                    session.Defer(RestoreBackdropAsync);
                    session.KeepDirectoryWhile(() => backdropStartRequested && !backdropExitConfirmed,
                        "独立后方窗口未确认退出，关闭命令仍可能被使用");
                    SaveBackdropState("Starting");
                    backdropStartRequested = true;
                    if (!backdropProcess.Start())
                    {
                        backdropExitConfirmed = true;
                        throw new IOException("独立后方窗口进程没有启动。");
                    }
                    backdropStarted = true;
                    SaveBackdropState("Started");
                    await DesktopCheckSession.WaitAsync(() => File.Exists(backdropStatusPath) || backdropProcess.HasExited,
                        "独立后方窗口没有就绪");
                    Require(!backdropProcess.HasExited, "独立后方窗口进程保持存活");
                    using var ready = System.Text.Json.JsonDocument.Parse(File.ReadAllText(backdropStatusPath));
                    Require(ready.RootElement.GetProperty("processId").GetInt32() == backdropProcess.Id
                        && ready.RootElement.GetProperty("token").GetString() == backdropCommand.Token,
                        "后方窗口来自有归属的另一进程");
                    File.Copy(backdropStatusPath, Path.Combine(evidence, "独立后方窗口身份.json"));
                }
                else
                {
                    background = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                        ShowInTaskbar = false, ShowActivated = false, Width = area.Width / area.Scale, Height = area.Height / area.Scale,
                        Background = new SolidColorBrush(Color.FromRgb(8, 32, 64)) };
                    background.Show(); var wall = new WindowInteropHelper(background).Handle;
                    var wallHost = WindowsDesktop.Attach(wall);
                    Require(WindowsDesktop.Position(wall, wallHost, area.X, area.Y, area.Width, area.Height), "纯色后方画面已真实定位");
                }
                runtime = new Runtime(workspace);
                var header = runtime.Headers[folder.Id];
                await Task.Delay(450); header.UpdateLayout();
                if (frosted) await DesktopCheckSession.WaitAsync(() => header.FrostedVisible, "毛玻璃对照尚未就绪");
                await header.Contents.IconsLoaded;
                Require(header.FrostedVisible == frosted && ((SolidColorBrush)header.Surface.Background).Color.A == 0,
                    "请求样式与实际材质一致且背景着色 alpha 为零");
                var offset = new Point(header.HeaderInput.ActualWidth / 2, 4);
                var point = header.HeaderInput.PointToScreen(offset);
                var hit = WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)point.X, Y = (int)point.Y });
                File.AppendAllText(log, $"留白位置={point}；前景={header.Handle}；背景={header.NativeHost.Background}；实际命中={hit}；环境={Environment.OSVersion}；比例={area.Scale}\n");
                DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, "普通完全透明留白.png"));
                Require(VisibleTitle(header), "普通透明输入宿主保留屏幕上的清晰标题前景");
                var clearPoint = header.Contents.Viewport.PointToScreen(new Point(header.Contents.Viewport.ActualWidth - 35,
                    header.Contents.Viewport.ActualHeight - 20));
                var blue = ScreenPixel(clearPoint);
                Require(blue.R < 12 && Math.Abs(blue.G - 32) < 3 && Math.Abs(blue.B - 64) < 3,
                    "完全透明普通正文直接显示真实蓝色后方画面");
                if (externalBackground) WriteBackdrop("green");
                else background!.Background = new SolidColorBrush(Color.FromRgb(8, 64, 32));
                await Task.Delay(200);
                var green = ScreenPixel(clearPoint);
                File.AppendAllText(log, $"真实后方采样：蓝={blue}；绿={green}；位置={clearPoint}\n");
                DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, "改变后方颜色后.png"));
                Require(green.G > blue.G + 25 && green.B < blue.B - 25,
                    "普通透明输入宿主不冻结或替换后方蓝变绿画面");
                Require(header.OwnsInputWindow(hit), "普通完全透明头部留白由当前 Folder 命中");
                if (failures)
                {
                    await VerifyFailuresAsync(header, area.Scale, log, Require);
                    exit = 0; return;
                }
                var expandPoint = BrightPoint(header.ExpandButton);
                await session.Input.HoverAsync(DesktopInputTarget.For(runtime, header, header.ExpandButton, () => expandPoint));
                await Task.Delay(100);
                Require(header.ExpandButton.IsMouseOver, "有色按钮像素由 WPF 直接接收真实悬停");
                var before = header.Record;
                await session.Input.HoldPointerAsync(DesktopInputTarget.For(runtime, header, header.HeaderInput, () => offset), async hold =>
                {
                    await DesktopCheckSession.WaitAsync(() => runtime.Interacting, "真实留白按下没有启动移动");
                    await hold.MoveAsync(hold.Start + new Vector(24, 12), 80);
                });
                await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "透明留白移动没有结束");
                Require(header.Record.X == before.X + 24 && header.Record.Y == before.Y + 12
                    && workspace.Snapshot.Folders.Single().Folder == header.Record,
                    "普通完全透明留白真实拖动一次保存位置");
                Require(((SolidColorBrush)header.Surface.Background).Color.A == 0 && header.FrostedVisible == frosted,
                    "输入后保留所请求材质与零着色 alpha");
                var viewport = header.Contents.Viewport;
                Point Blank() => new(viewport.ActualWidth - 35, viewport.ActualHeight - 20);
                var blankTarget = DesktopInputTarget.For(runtime, header, viewport, Blank);
                var first = header.Contents.Items.Items.Cast<ListBoxItem>().First();
                await session.Input.ClickAsync(DesktopInputTarget.For(runtime, header, first));
                Require(header.Contents.Items.SelectedItems.Count == 1, "真实点击选中当前内容");
                await session.Input.KeyAsync(DesktopInputTarget.For(runtime, header, first), 0x41, 0x11);
                Require(header.Contents.Items.SelectedItems.Count == 2, "透明面板内容焦点接收真实 Ctrl+A 全选");
                await session.Input.ClickAsync(blankTarget);
                Require(header.Contents.Items.SelectedItems.Count == 0 && !runtime.ContentInputActive,
                    "完全透明正文留白真实点击清除选择并结束输入");
                await session.Input.HoldPointerAsync(blankTarget, async hold =>
                {
                    var end = viewport.PointToScreen(new Point(2, 2));
                    for (var step = 1; step <= 8; step++) await hold.MoveAsync(hold.Start + (end - hold.Start) * (step / 8d), 30);
                });
                await DesktopCheckSession.WaitAsync(() => !runtime.ContentInputActive, "透明正文框选没有结束");
                Require(header.Contents.Items.SelectedItems.Count == 2, "完全透明正文空白起手真实框选两个项目");
                session.Defer(() => { if (header.ContextMenu != null) header.ContextMenu.IsOpen = false; });
                await session.Input.RightClickAsync(blankTarget);
                await DesktopCheckSession.WaitAsync(() => header.ContextMenu?.IsOpen == true, "透明正文右键菜单没有打开");
                Require(header.ContextMenu!.Items.OfType<MenuItem>().Any(item => Equals(item.Header, "样式…")),
                    "完全透明正文留白真实右键显示 Folder 菜单");
                header.ContextMenu.IsOpen = false;
                for (var index = 0; index < 45; index++) File.WriteAllText(Path.Combine(content, $"滚动{index:D2}.txt"), "实际滚动内容");
                Require((await workspace.RefreshAsync(displays)).Succeeded, "刷新真实滚动夹具"); runtime.Render();
                await header.Contents.IconsLoaded; header.UpdateLayout();
                var viewer = ContentPointerInput.Descendant<ScrollViewer>(header.Contents.Items)!;
                Require(viewer.ScrollableHeight > 0, "真实内容超出正文视口");
                var scrollPoint = DesktopInputTarget.For(runtime, header, viewport,
                    () => new Point(viewport.ActualWidth - 30, viewport.ActualHeight / 2));
                await session.Input.HoverAsync(scrollPoint);
                var priorScroll = viewer.VerticalOffset;
                mouse_event(0x800, 0, 0, unchecked((uint)-120), UIntPtr.Zero);
                await DesktopCheckSession.WaitAsync(() => viewer.VerticalOffset > priorScroll, "透明正文真实滚轮没有滚动");
                Require(viewer.VerticalOffset > priorScroll && !runtime.Interacting && !runtime.ContentInputActive,
                    "完全透明正文真实滚轮改变内部偏移并无残留输入");
                viewer.ScrollToTop(); header.Contents.Items.UpdateLayout();
                var bar = ContentPointerInput.Descendant<System.Windows.Controls.Primitives.ScrollBar>(header.Contents.Items)!;
                await session.Input.ClickAsync(DesktopInputTarget.For(runtime, header, bar,
                    () => new Point(bar.ActualWidth / 2, bar.ActualHeight * .75)));
                await DesktopCheckSession.WaitAsync(() => viewer.VerticalOffset > 0, "有色滚动轨道真实点击没有滚动");
                Require(viewer.VerticalOffset > 0, "原有有色滚动轨道继续由 WPF 实际处理");
                DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, "透明正文交互完成.png"));
                exit = 0;
            }
            catch (Exception error) { errors.Add(error); exit = 1; TryLog("失败：" + error + "\n"); }
            finally
            {
                try
                {
                    try { await session.RestoreAsync(); }
                    catch (Exception error) { errors.Add(error); exit = 1; }
                    try
                    {
                        Require(!session.Input.HasPendingInput && (WindowsDesktop.GetAsyncKeyState(1) & 0x8000) == 0
                            && (WindowsDesktop.GetAsyncKeyState(2) & 0x8000) == 0, "输入责任及左右键已释放");
                    }
                    catch (Exception error) { errors.Add(error); exit = 1; }
                    TryLog(errors.Count == 0 ? "恢复完成：运行时、隔离窗口、桌面与输入。\n"
                        : "检查／恢复错误：" + new AggregateException(errors) + "\n");
                    if (errors.Count != 0)
                    {
                        exit = 1;
                        try { Console.Error.WriteLine(new AggregateException("透明输入检查或恢复失败。", errors)); }
                        catch (Exception reporting) { System.Diagnostics.Debug.WriteLine(new AggregateException("标准错误报告也失败。", errors.Append(reporting))); }
                    }
                }
                finally { app.Shutdown(); }
            }
        };
        app.Run(); return exit;
        void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); File.AppendAllText(log, "通过：" + message + "\n"); }
        void TryLog(string message)
        {
            try { File.AppendAllText(log, message); }
            catch (Exception diagnostic) { exit = 1; errors.Add(diagnostic); }
        }
        void WriteBackdrop(string phase)
        {
            backdropCommand = backdropCommand! with { Phase = phase };
            File.WriteAllText(backdropCommandPath + ".tmp", System.Text.Json.JsonSerializer.Serialize(backdropCommand));
            File.Move(backdropCommandPath + ".tmp", backdropCommandPath, true);
        }
        void SaveBackdropState(string phase)
        {
            var path = Path.Combine(evidence, "独立背景恢复.json");
            File.WriteAllText(path + ".tmp", System.Text.Json.JsonSerializer.Serialize(new { phase, token = backdropCommand!.Token,
                processId = backdropStarted ? backdropProcess!.Id : (int?)null,
                processStarted = backdropStarted ? backdropProcess!.StartTime.ToUniversalTime().ToString("o") : null,
                executable = Environment.ProcessPath, commandPath = backdropCommandPath,
                startRequested = backdropStartRequested, exitConfirmed = backdropExitConfirmed }));
            File.Move(path + ".tmp", path, true);
        }
        async Task RestoreBackdropAsync()
        {
            if (backdropProcess == null) return;
            if (!backdropStarted)
            {
                if (backdropStartRequested && !backdropExitConfirmed)
                {
                    try { SaveBackdropState("NeedsAttention"); }
                    catch (Exception diagnostic) { errors.Add(diagnostic); }
                    throw new InvalidOperationException("独立背景进程的启动结果未知，保留命令和隔离目录。");
                }
                backdropProcess.Dispose(); return;
            }
            try
            {
                if (!backdropProcess.HasExited) WriteBackdrop("close");
                if (!await Task.Run(() => backdropProcess.WaitForExit(5000)))
                    throw new InvalidOperationException("独立背景进程未退出；保留身份和现场，禁止继续检查。");
                backdropExitConfirmed = true;
                var childExit = backdropProcess.ExitCode;
                var failurePath = Path.Combine(session.DirectoryPath, "backdrop-error.txt");
                if (File.Exists(failurePath)) File.Copy(failurePath, Path.Combine(evidence, "独立背景错误.txt"), true);
                SaveBackdropState("Exited");
                if (childExit != 0) throw new InvalidOperationException("独立背景进程失败：" + childExit);
            }
            catch
            {
                try { SaveBackdropState("NeedsAttention"); }
                catch (Exception diagnostic) { errors.Add(diagnostic); }
                throw;
            }
            finally { if (backdropExitConfirmed) backdropProcess.Dispose(); }
        }
    }

    private static bool VisibleTitle(FolderHeader header)
    {
        var title = header.NameDisplay;
        var point = title.PointToScreen(new Point());
        var scale = VisualTreeHelper.GetDpi(title).DpiScaleX;
        var width = Math.Max(1, (int)Math.Ceiling(title.ActualWidth * scale));
        var height = Math.Max(1, (int)Math.Ceiling(title.ActualHeight * scale));
        using var pixels = new System.Drawing.Bitmap(width, height);
        using (var graphics = System.Drawing.Graphics.FromImage(pixels))
            graphics.CopyFromScreen((int)point.X, (int)point.Y, 0, 0, new System.Drawing.Size(width, height));
        var bright = 0;
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var pixel = pixels.GetPixel(x, y);
            if (pixel.R > 180 && pixel.G > 180 && pixel.B > 180) bright++;
        }
        return bright > 20;
    }

    private static System.Drawing.Color ScreenPixel(Point point)
    {
        using var pixel = new System.Drawing.Bitmap(1, 1);
        using (var graphics = System.Drawing.Graphics.FromImage(pixel))
            graphics.CopyFromScreen((int)point.X, (int)point.Y, 0, 0, new System.Drawing.Size(1, 1));
        return pixel.GetPixel(0, 0);
    }

    private static Point BrightPoint(FrameworkElement control)
    {
        var start = control.PointToScreen(new Point());
        var end = control.PointToScreen(new Point(control.ActualWidth, control.ActualHeight));
        using var bitmap = new System.Drawing.Bitmap(Math.Max(1, (int)(end.X - start.X)), Math.Max(1, (int)(end.Y - start.Y)));
        using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
            graphics.CopyFromScreen((int)start.X, (int)start.Y, 0, 0, bitmap.Size);
        for (var y = 1; y < bitmap.Height - 1; y++)
            for (var x = 1; x < bitmap.Width - 1; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.R > 180 && pixel.G > 180 && pixel.B > 180)
                    return control.PointFromScreen(new Point((int)start.X + x, (int)start.Y + y));
            }
        throw new InvalidOperationException("按钮没有可见的前景像素，不能用透明留白冒充有色控件。");
    }

    private static async Task VerifyFailuresAsync(FolderHeader header, double scale, string log, Action<bool, string> require)
    {
        var native = header.NativeHost;
        var bounds = FolderGeometry.For(header.Record, scale);
        var display = new NativeFolderDisplay(bounds.X, bounds.Y, bounds.Width, bounds.Height, scale, true, false, 50, true, true);
        Point Blank() => header.HeaderInput.PointToScreen(new Point(header.HeaderInput.ActualWidth / 2, 4));
        foreach (var point in new[] { NativeFolderFailure.BeforeCreate, NativeFolderFailure.AfterWindow,
            NativeFolderFailure.OleInitialize, NativeFolderFailure.RegisterDrop })
        {
            using (var fault = NativeFolderFailures.Inject(native, point))
            {
                native.Display(display, NativeFolderRefresh.Recreate);
                require(fault.Hits >= 1 && fault.Windows.All(window => !WindowsDesktop.IsWindow(window)),
                    point + "：普通透明输入创建或登记失败安全释放候选窗口");
                require(native.ForegroundValid && native.Background == IntPtr.Zero,
                    point + "：保留有效前景且没有遗留透明输入窗口");
            }
            native.Display(display, NativeFolderRefresh.Retry); await Task.Delay(100);
            require(native.Attached && native.Background != IntPtr.Zero && DesktopCheckSession.OwnsPoint(header, Blank()),
                point + "：解除故障后恢复普通透明留白真实命中");
        }
        foreach (var point in new[] { NativeFolderFailure.PositionBackground, NativeFolderFailure.PositionForeground })
        {
            var previous = native.Background;
            using (var fault = NativeFolderFailures.Inject(native, point))
            {
                native.Display(display);
                require(fault.Hits == 1 && !WindowsDesktop.IsWindow(previous) && native.Attached
                    && DesktopCheckSession.OwnsPoint(header, Blank()), point + "：定位失败释放旧层并恢复可命中的普通输入层");
            }
        }
        var before = native.Background;
        SetCapture(before);
        require(GetCapture() == before, "双定位失败前实际捕获属于本 Folder 输入层");
        using (var fault = NativeFolderFailures.Inject(native, NativeFolderFailure.PositionForeground, NativeFolderFailure.PositionFallback))
        {
            native.Display(display);
            var remaining = native.Background;
            var blank = Blank();
            var hit = WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)blank.X, Y = (int)blank.Y });
            File.AppendAllText(log, $"双定位失败：旧层={before}；剩余层={remaining}；剩余可见={WindowsDesktop.IsWindowVisible(remaining)}；实际命中={hit}；捕获={GetCapture()}；Attached={native.Attached}\n");
            require(fault.Hits == 2 && !native.Attached && !WindowsDesktop.IsWindowVisible(header.Handle),
                "前景与回退定位均失败时不冒报挂接且前景隐藏");
            require(!WindowsDesktop.IsWindow(before) && (remaining == IntPtr.Zero || !WindowsDesktop.IsWindowVisible(remaining))
                && hit != remaining, "双定位失败不留下遮挡桌面的幽灵透明输入层");
            require(GetCapture() != before && (remaining == IntPtr.Zero || GetCapture() != remaining), "双定位失败归还本 Folder 捕获");
            var becameVisible = false;
            DependencyPropertyChangedEventHandler visibility = (_, args) => becameVisible |= args.NewValue is true;
            header.IsVisibleChanged += visibility;
            try
            {
                var hits = fault.Hits;
                native.Display(display);
                require(fault.Hits == hits + 2 && !becameVisible && !native.Attached
                    && !WindowsDesktop.IsWindowVisible(header.Handle),
                    "隐藏状态双定位失败重试不先显示未经定位的前景");
                var retryLayer = native.Background;
                require(retryLayer == IntPtr.Zero || !WindowsDesktop.IsWindowVisible(retryLayer),
                    "隐藏状态失败重试不残留透明输入层");
            }
            finally { header.IsVisibleChanged -= visibility; }
        }
        native.Display(display, NativeFolderRefresh.Retry); await Task.Delay(100);
        require(native.Attached && WindowsDesktop.IsWindowVisible(header.Handle) && DesktopCheckSession.OwnsPoint(header, Blank()),
            "双定位故障解除后实际恢复前景和透明留白输入");
    }

    private sealed class NoStartup : IStartupRegistration
    { public string LaunchCommand => "隔离检查不注册自启"; public string? ReadCommand() => null; public void WriteCommand(string? command) => throw new InvalidOperationException(); }
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);
    [DllImport("user32.dll")] private static extern IntPtr SetCapture(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetCapture();
}
