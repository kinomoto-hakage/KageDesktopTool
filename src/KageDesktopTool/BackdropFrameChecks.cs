using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Kage.Workspace;
using PixelFormat = System.Drawing.Imaging.PixelFormat;

namespace Kage.Desktop;

// 使用正式 Folder、真实鼠标与物理屏幕采样；窗口消息探针不参与检查。
internal static class BackdropFrameChecks
{
    internal static readonly Stopwatch Clock = Stopwatch.StartNew();
    internal static int Run(string[] args)
    {
        var evidence = DesktopCheckSession.EvidenceFor("backdrop-frames");
        var log = Path.Combine(evidence, "diagnostic.txt");
        using var session = new DesktopCheckSession("backdrop-frames");
        var fixture = session.DirectoryPath;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null; Window? background = null;
        var handles = new List<IntPtr>(); var results = new List<CaptureResult>(); var exit = 2;
        WindowsDesktop.GetCursorPos(out var originalCursor);
        var originalForeground = GetForegroundWindow();
        session.Defer(() => background?.Close()); session.Defer(() => runtime?.Dispose());
        app.Startup += async (_, _) =>
        {
            try
            {
                var displays = WindowsDesktop.Displays();
                File.WriteAllText(log, $"开始 UTC={DateTime.UtcNow:o}；OS={Environment.OSVersion}；PID={Environment.ProcessId}；夹具={fixture}\n"
                    + string.Join("\n", displays.Select(d => d.ToString())) + "\n");
                session.ShowDesktop();
                var area = displays.OrderByDescending(d => (long)d.Width * d.Height).First();
                var source = new FolderRecord(Guid.NewGuid(), "闪烁隔离夹具", HeaderWidth: 360, BodyHeight: 220,
                    Expanded: true, Frosted: true, Opacity: 0, Color: "#18334A");
                // 四向及尺寸变化均放入预留区域，避开已运行的正式 Folder。
                // 同时覆盖“新尺寸、旧锚点”的错误中间矩形，避免异常漏出取景外。
                var envelopeWidth = (int)Math.Ceiling((source.HeaderWidth * 2 + source.SideHeaderWidth) * area.Scale) + 320;
                var envelopeHeight = (int)Math.Ceiling((source.BodyHeight * 2 + source.HeaderHeight) * area.Scale) + 320;
                var envelope = source with { HeaderWidth = envelopeWidth / area.Scale, HeaderHeight = 0, BodyHeight = envelopeHeight / area.Scale };
                var placed = DesktopCheckSession.PlaceRecords([envelope], area, Rect.Empty)[0];
                var originX = placed.X; var originY = placed.Y;
                var backdropPattern = new Canvas { Background = new SolidColorBrush(Color.FromRgb(17, 51, 85)) };
                for (var stripe = 0; stripe < envelopeWidth / area.Scale; stripe += 16)
                {
                    var band = new Border { Width = 8, Height = envelopeHeight / area.Scale,
                        Background = new SolidColorBrush(Color.FromRgb(35, 65, 95)) };
                    Canvas.SetLeft(band, stripe); backdropPattern.Children.Add(band);
                }
                background = new Window { WindowStyle = WindowStyle.None, ShowActivated = false, ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize,
                    Width = envelopeWidth / area.Scale, Height = envelopeHeight / area.Scale, Content = backdropPattern };
                background.Show(); var bg = new WindowInteropHelper(background).Handle;
                var bgHost = WindowsDesktop.Attach(bg); WindowsDesktop.Position(bg, bgHost, originX, originY, envelopeWidth, envelopeHeight);
                handles.Add(bg);
                var contentRoot = Path.Combine(fixture, "内容");
                var disk = new JsonWorkspaceStore(Path.Combine(fixture, "状态"));
                var cases = Cases(args).ToArray();
                var scenarioIndex = 0;
                File.AppendAllText(log, "配置=" + JsonSerializer.Serialize(cases) + "\n");
                foreach (var scenario in cases)
                {
                    var direction = scenario.Direction;
                    var style = scenario.Name;
                    var cycles = scenario.Cycles;
                    var record = source with { X = originX + 160 + (direction == HeaderPosition.Right ? (int)Math.Ceiling(source.HeaderWidth * area.Scale) : 0),
                        Y = originY + 160 + (direction == HeaderPosition.Bottom ? (int)Math.Ceiling(source.BodyHeight * area.Scale) : 0), HeaderPosition = direction,
                        Frosted = scenario.Frosted, Opacity = scenario.Opacity, FrostedStrength = scenario.Strength };
                    var contentCase = scenario.Name == "original-tint" ? 0 : scenarioIndex % 3;
                    var root = Path.Combine(contentRoot, (scenarioIndex++).ToString("D3"));
                    var content = Path.Combine(root, source.Name); Directory.CreateDirectory(content);
                    File.WriteAllText(Path.Combine(content, ".kage-folder-id"), source.Id.ToString("N"));
                    var sampleFile = Path.Combine(content, "真实内容.bin");
                    var sampleShortcut = Path.Combine(content, "真实快捷方式.lnk");
                    if (contentCase == 0) { File.Delete(sampleFile); File.Delete(sampleShortcut); }
                    else { File.WriteAllBytes(sampleFile, [0, 42, 255]); CreateShortcut(sampleShortcut, sampleFile); }
                    var sampleShortcutBytes = contentCase == 0 ? Array.Empty<byte>() : File.ReadAllBytes(sampleShortcut);
                    var records = new List<FolderRecord> { record };
                    if (contentCase == 2)
                    {
                        var other = DesktopCheckSession.PlaceRecords([new FolderRecord(Guid.NewGuid(), "独立 Folder", Expanded: true,
                            HeaderWidth: 260, BodyHeight: 180, Opacity: .4, Frosted: true)], area,
                            new Rect(originX, originY, envelopeWidth, envelopeHeight))[0];
                        var otherPath = Path.Combine(root, other.Name); Directory.CreateDirectory(otherPath);
                        File.WriteAllText(Path.Combine(otherPath, ".kage-folder-id"), other.Id.ToString("N"));
                        records.Add(other);
                    }
                    disk.Save(new WorkspaceState { Root = root, Folders = records.ToArray() });
                    IDesktopWorkspace workspace = new DesktopWorkspace(disk, new NoStartup());
                    Require((await workspace.InitializeAsync(displays)).Succeeded, "工作区初始化");
                    runtime = new Runtime(workspace); var header = runtime.Headers[record.Id];
                    await header.Contents.IconsLoaded.WaitAsync(TimeSpan.FromSeconds(15));
                    await Task.Delay(600); header.UpdateLayout();
                    if (record.Frosted) await DesktopCheckSession.WaitAsync(() => header.FrostedVisible, "真实毛玻璃背景未就绪");
                    handles.Add(header.Handle); if (header.NativeHost.Background != IntPtr.Zero) handles.Add(header.NativeHost.Background);
                    var key = style + "-" + direction + "-" + scenario.Operation;
                    var trajectoryPath = Path.Combine(evidence, key + "-input.csv");
                    File.WriteAllText(trajectoryPath, "utc,ms,phase,cursorX,cursorY,x,y,width,height\n");
                    void Trace(string phase)
                    {
                        WindowsDesktop.GetCursorPos(out var cursor);
                        header.TryGetVisibleBounds(out var bounds);
                        File.AppendAllText(trajectoryPath, FormattableString.Invariant($"{DateTime.UtcNow:o},{Clock.Elapsed.TotalMilliseconds:F3},{phase},{cursor.X},{cursor.Y},{bounds.Left},{bounds.Top},{bounds.Right - bounds.Left},{bounds.Bottom - bounds.Top}\n"));
                    }
                    File.AppendAllText(log, $"场景={key}；内容={contentCase}；HWND={header.Handle}；背景={header.NativeHost.Background}；DPI={area.Scale * 96}\n");
                    await DesktopCheckSession.CaptureAsync(Path.Combine(evidence, key + "-stable.png"), () => [header], () => { });
                    if (!record.Frosted && record.Opacity == 0)
                    {
                        var beforeInput = header.Record;
                        void TraceProbe(string phase)
                        {
                            header.TryGetVisibleBounds(out var bounds);
                            File.AppendAllText(log, $"透明预检={phase}；记录={header.Record.X},{header.Record.Y}；边界={bounds.Left},{bounds.Top},{bounds.Right-bounds.Left},{bounds.Bottom-bounds.Top}；交互={runtime.Interacting}；捕获={GetCapture()}；输入责任={session.Input.HasPendingInput}\n");
                        }
                        TraceProbe("按下前");
                        await session.Input.HoldPointerAsync(DesktopInputTarget.For(runtime, header, header.HeaderInput, () => new Point(5, 5)), async hold =>
                        {
                            await DesktopCheckSession.WaitAsync(() => runtime.Interacting, "普通全透明头部空白真实按下未启动移动");
                            Require(header.OwnsInputWindow(GetCapture()), "透明头部预检取得本 Folder 的真实捕获");
                            TraceProbe("按下后");
                            await hold.MoveAsync(hold.Start + new Vector(12, 0), 80);
                            TraceProbe("向外12px");
                            Require(header.Record.X == beforeInput.X + 12 && header.Record.Y == beforeInput.Y, "普通全透明头部空白按物理12px预览位移");
                            await hold.MoveAsync(hold.Start, 80);
                            TraceProbe("返回原点");
                        });
                        await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "透明头部往返预检尚未提交结束");
                        TraceProbe("释放完成");
                        Require(header.Record == beforeInput, "透明头部往返预检保持原始几何与样式");
                    }
                    {
                        var operation = scenario.Operation;
                        var name = key;
                        var parking = new Point(originX + envelopeWidth - 25, originY + envelopeHeight - 25);
                        Point ParkingPoint()
                        {
                            var hit = WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)parking.X, Y = (int)parking.Y });
                            if (!WindowsDesktop.IsWindowVisible(bg) || hit != bg && !WindowsDesktop.IsChild(bg, hit))
                                throw new InvalidOperationException("隔离夹具的鼠标停靠留白已失效或被遮挡。");
                            return parking;
                        }
                        var parkingTarget = new DesktopInputTarget(header.Dispatcher, $"隔离背景留白 HWND={bg}",
                            () => Task.FromResult(ParkingPoint()), ParkingPoint, observe: point =>
                            {
                                if (!WindowsDesktop.GetCursorPos(out var cursor)) throw new IOException("无法读取停靠鼠标现场。");
                                var actual = point ?? new Point(cursor.X, cursor.Y);
                                var hit = WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)actual.X, Y = (int)actual.Y });
                                return new DesktopInputObservation(actual, hit, $"隔离背景HWND={bg}；可见={WindowsDesktop.IsWindowVisible(bg)}");
                            });
                        async Task ParkPointer()
                        {
                            await session.Input.HoverAsync(parkingTarget);
                            await DesktopCheckSession.WaitAsync(() => !header.Surface.IsMouseOver, "实际光标离开 Folder 后可见面板悬停状态未退出", 50, 20);
                        }
                        await ParkPointer();
                        await Task.Delay(200);
                        // 用真实后方白底测量当前着色后的白底颜色，而非将正常
                        // 轮廓的固定亮度当作异常。校准完成后恢复条纹再开始操作采样。
                        var white = Colors.White;
                        SetPattern(white, white);
                        await Task.Delay(350);
                        var leakColors = new[] { System.Drawing.Color.FromArgb(240, 240, 240), System.Drawing.Color.White,
                            SampleMedian(header.NameDisplay, new Point(Math.Max(2, header.NameDisplay.ActualWidth - 10),
                                Math.Max(2, header.NameDisplay.ActualHeight - 10))),
                            SampleMedian(header.Contents.Viewport, new Point(header.Contents.Viewport.ActualWidth - 20,
                                header.Contents.Viewport.ActualHeight - 20)) }
                            .Where(c => c.R > 75 && c.G > 90 && c.B > 100).Distinct().ToArray();
                        SetPattern(Color.FromRgb(17, 51, 85), Color.FromRgb(35, 65, 95));
                        await Task.Delay(350);
                        File.AppendAllText(log, $"采样前悬停：窗口={header.IsMouseOver}；面板={header.Surface.IsMouseOver}；目标={System.Windows.Input.Mouse.DirectlyOver?.GetType().Name}\n");
                        Require(!header.Surface.IsMouseOver, "校准后真实光标仍在可见 Folder 面板外");
                        File.AppendAllText(log, "真实白底校准=" + JsonSerializer.Serialize(leakColors.Select(c => new { c.R, c.G, c.B })) + "\n");
                        var nameStart = header.NameDisplay.PointToScreen(new Point());
                        var nameEnd = header.NameDisplay.PointToScreen(new Point(header.NameDisplay.ActualWidth, header.NameDisplay.ActualHeight));
                        var caption = operation == "toggle" ? System.Drawing.Rectangle.FromLTRB((int)Math.Floor(nameStart.X),
                            (int)Math.Floor(nameStart.Y), (int)Math.Ceiling(nameEnd.X), (int)Math.Ceiling(nameEnd.Y)) : (System.Drawing.Rectangle?)null;
                        using var capture = new ScreenCapture(evidence, name, header.NativeHost.Background != IntPtr.Zero ? header.NativeHost.Background : header.Handle,
                            new System.Drawing.Rectangle(originX + 20, originY + 20, envelopeWidth - 40, envelopeHeight - 40), leakColors, caption);
                        capture.Start(); await Task.Delay(180);
                        for (var repetition = 0; repetition < cycles; repetition++)
                        {
                            var samplesBefore = capture.Samples;
                            File.AppendAllText(log, $"输入开始={name}/{repetition}；ms={Clock.Elapsed.TotalMilliseconds:F3}\n");
                            Trace($"start-{repetition}");
                            if (operation == "toggle")
                            {
                                for (var leg = 0; leg < 2; leg++)
                                {
                                    var expanded = header.Record.Expanded;
                                    await session.Input.ClickAsync(DesktopInputTarget.For(runtime, header, header.ExpandButton));
                                    // 完成点击后移到本次夹具的留白，避免长时间停驻按钮
                                    // 产生正常 ToolTip，被亮条筛查误认为背景异常。
                                    await ParkPointer();
                                    await DesktopCheckSession.WaitAsync(() => header.Record.Expanded != expanded && !runtime.Interacting,
                                        "真实展开／折叠未发生", 30, 30);
                                    Trace($"toggle-{repetition}-{leg}");
                                }
                            }
                            else
                            {
                                var before = header.Record;
                                var thumb = operation == "divider" ? header.HeaderDivider : header.ResizeGrip;
                                var delta = operation == "divider"
                                    ? direction switch { HeaderPosition.Top => new Vector(0, 40), HeaderPosition.Bottom => new Vector(0, -40),
                                        HeaderPosition.Left => new Vector(40, 0), _ => new Vector(-40, 0) }
                                    : operation == "snap" ? new Vector(direction == HeaderPosition.Right ? -12 : 12,
                                        direction == HeaderPosition.Bottom ? -12 : 12)
                                    : new Vector((direction == HeaderPosition.Right ? -1 : 1) * (90),
                                        (direction == HeaderPosition.Bottom ? -1 : 1) * (65));
                                delta *= area.Scale;
                                FolderRecord? releasePreview = null;
                                await session.Input.HoldPointerAsync(DesktopInputTarget.For(runtime, header, thumb), async hold =>
                                {
                                    await DesktopCheckSession.WaitAsync(() => runtime.Interacting, "真实按下未启动尺寸交互", 20, 20);
                                    Require(header.OwnsInputWindow(GetCapture()), "尺寸按下取得本 Folder 的真实捕获");
                                    var workArea = new Rect(area.X, area.Y, area.Width, area.Height);
                                    Require(workArea.Contains(hold.Start) && workArea.Contains(hold.Start + delta), "完整缩放轨迹位于真实工作区内");
                                    const int steps = 10;
                                    for (var step = 1; step <= steps; step++)
                                    {
                                        await hold.MoveAsync(hold.Start + delta * (step / (double)steps), 18);
                                        Trace($"out-{repetition}-{step}");
                                    }
                                    Require(header.Record != before, "真实持有期间已更新尺寸，未延后到松开");
                                    for (var step = operation == "snap" ? -1 : steps - 1; step >= 0; step--)
                                    {
                                        await hold.MoveAsync(hold.Start + delta * (step / (double)steps), 18);
                                        Trace($"back-{repetition}-{step}");
                                    }
                                    releasePreview = header.Record;
                                    Trace($"release-preview-{repetition}");
                                });
                                await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "尺寸交互未结束", 30, 30);
                                Require(!session.Input.HasPendingInput, "往返缩放的真实松开已归还输入责任");
                                if (operation == "snap")
                                    Require(releasePreview != null && header.Record.HeaderWidth == releasePreview.HeaderWidth
                                        && header.Record.BodyHeight != releasePreview.BodyHeight,
                                        "物理采样覆盖真实松手后的高度吸附，最终宽度保持");
                            }
                            File.AppendAllText(log, $"输入结束={name}/{repetition}；ms={Clock.Elapsed.TotalMilliseconds:F3}\n");
                            Trace($"end-{repetition}");
                            Require(capture.Samples > samplesBefore, "本轮真实输入期间没有取得物理画面采样");
                            await Task.Delay(100);
                        }
                        await Task.Delay(180); capture.Stop();
                        var summary = capture.Summary(); results.Add(summary);
                        File.AppendAllText(log, JsonSerializer.Serialize(summary) + "\n");
                        if (args.Contains("--matrix=hover"))
                        {
                            var path = workspace.Snapshot.Folders.Single(f => f.Folder.Id == record.Id).ActualPath;
                            bool VisiblePathTip() => PresentationSource.CurrentSources.Cast<PresentationSource>()
                                .Any(source => source.RootVisual != null && HasVisiblePathToolTip(source.RootVisual, path));
                            // 点击结束后仍停在同一提示所有者内时，WPF 不会重复显示；先真实移出再移入。
                            await ParkPointer();
                            await session.Input.HoverAsync(DesktopInputTarget.For(runtime, header, header.Contents.Viewport,
                                () => new Point(header.Contents.Viewport.ActualWidth - 36, header.Contents.Viewport.ActualHeight - 12)));
                            WindowsDesktop.GetCursorPos(out var tipCursor);
                            File.AppendAllText(log, $"路径悬停：窗口={header.IsMouseOver}；面板={header.Surface.IsMouseOver}；目标={System.Windows.Input.Mouse.DirectlyOver?.GetType().Name}；命中={WindowsDesktop.WindowFromPoint(tipCursor)}；前景={header.Handle}；输入面={header.NativeHost.Background}；提示={header.Surface.ToolTip}；延迟={ToolTipService.GetInitialShowDelay(header.Surface)}ms\n");
                            await DesktopCheckSession.WaitAsync(VisiblePathTip, "面板内真实悬停未显示原有路径提示", 60, 50);
                            await Task.Delay(200);
                            Require(VisiblePathTip(), "路径提示在物理截图前保持打开且原生窗口可见");
                            DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, key + "-path-tooltip.png"));
                            await ParkPointer();
                            await DesktopCheckSession.WaitAsync(() => !VisiblePathTip(), "真实移出面板后路径提示未消失", 60, 50);
                            File.AppendAllText(log, "路径提示：真实面板内悬停显示，移出面板后关闭。\n");
                        }
                    }
                    if (contentCase != 0) Require(File.ReadAllBytes(sampleFile).SequenceEqual(new byte[] { 0, 42, 255 })
                        && File.ReadAllBytes(sampleShortcut).SequenceEqual(sampleShortcutBytes), "画面操作保留真实文件及快捷方式字节");
                    if (records.Count > 1) Require(runtime.Headers[records[1].Id].Record == records[1], "其他 Folder 样式与几何独立");
                    runtime.Dispose(); runtime = null; await Task.Delay(100);
                }
                File.WriteAllText(Path.Combine(evidence, "results.json"), JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
                exit = results.Any(r => r.AnomalousFrames != 0 || r.MissingForegroundFrames != 0 || r.MissingCaptionFrames != 0) ? 1 : 0;
                File.AppendAllText(log, $"判定退出码={exit}（1=亮区／细边或前景丢失，0=本次自动筛查未捕获，仍须复核原始画面，2=输入／夹具或恢复失败）。\n");

                void SetPattern(Color fill, Color stripe)
                {
                    backdropPattern.Background = new SolidColorBrush(fill);
                    foreach (Border band in backdropPattern.Children) band.Background = new SolidColorBrush(stripe);
                }
            }
            catch (Exception error)
            {
                File.AppendAllText(log, "夹具失败：" + error + "\n"); exit = 2;
                DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, "failure.png"));
            }
            finally
            {
                try
                {
                    await session.RestoreAsync();
                    WindowsDesktop.GetCursorPos(out var cursor);
                    Require(cursor.X == originalCursor.X && cursor.Y == originalCursor.Y, $"光标恢复：入口={originalCursor.X},{originalCursor.Y}；实际={cursor.X},{cursor.Y}");
                    Require(handles.All(h => !WindowsDesktop.IsWindow(h)), "所有已登记夹具窗口均已销毁");
                    Require((WindowsDesktop.GetAsyncKeyState(1) & 0x8000) == 0 && !session.Input.HasPendingInput, "左键与输入责任已释放");
                    File.AppendAllText(log, $"恢复完成；入口前景={originalForeground}；结束前景={GetForegroundWindow()}；隔离目录将在 Dispose 删除。\n");
                }
                catch (Exception error) { exit = 2; File.AppendAllText(log, "恢复失败：" + error + "\n"); }
                app.Shutdown();
            }
        };
        app.Run(); return exit;
        void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); }
    }

    private sealed record FrameCase(string Name, bool Frosted, double Opacity, int Strength, HeaderPosition Direction, string Operation, int Cycles);

    private static bool HasVisiblePathToolTip(DependencyObject root, string path)
    {
        if (root is ToolTip tip && tip.IsOpen && tip.IsVisible && Equals(tip.Content, path)
            && PresentationSource.FromVisual(tip) is HwndSource source && WindowsDesktop.IsWindowVisible(source.Handle)) return true;
        for (var child = 0; child < VisualTreeHelper.GetChildrenCount(root); child++)
            if (HasVisiblePathToolTip(VisualTreeHelper.GetChild(root, child), path)) return true;
        return false;
    }

    private static System.Drawing.Color SampleMedian(FrameworkElement element, Point offset)
    {
        var colors = new List<System.Drawing.Color>();
        for (var y = 0; y < 3; y++)
        for (var x = 0; x < 3; x++) colors.Add(DesktopCheckSession.Pixel(element.PointToScreen(offset + new Vector(x * 2, y * 2))));
        return System.Drawing.Color.FromArgb(colors.Select(c => c.R).Order().ElementAt(4),
            colors.Select(c => c.G).Order().ElementAt(4), colors.Select(c => c.B).Order().ElementAt(4));
    }

    private static void CreateShortcut(string path, string target)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        try
        {
            dynamic shortcut = shell.CreateShortcut(path);
            try { shortcut.TargetPath = target; shortcut.Save(); }
            finally { Marshal.FinalReleaseComObject(shortcut); }
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }

    private static IEnumerable<FrameCase> Cases(string[] args)
    {
        var layer = args.FirstOrDefault(a => a.StartsWith("--matrix=", StringComparison.Ordinal))?[9..];
        var operations = new[] { "toggle", "resize", "divider" };
        if (layer == "row-snapping")
        {
            foreach (var frosted in new[] { false, true })
            foreach (var direction in Enum.GetValues<HeaderPosition>())
                yield return new($"row-snapping-{frosted}", frosted, 0, 50, direction, "snap", 4);
        }
        else if (layer == "calibration")
        {
            foreach (var frosted in new[] { false, true })
            foreach (var opacity in new[] { .5, 1d })
            {
                yield return new($"calibration-{frosted}-{opacity}", frosted, opacity, 50, HeaderPosition.Left, "toggle", 4);
                yield return new($"calibration-{frosted}-{opacity}", frosted, opacity, 50, HeaderPosition.Bottom, "resize", 4);
            }
        }
        else if (layer == "hover")
        {
            yield return new("hover", false, .5, 50, HeaderPosition.Top, "resize", 4);
            yield return new("hover", false, .5, 50, HeaderPosition.Top, "divider", 4);
            yield return new("hover", false, .5, 50, HeaderPosition.Right, "toggle", 4);
        }
        else if (layer == "core")
        {
            foreach (var frosted in new[] { false, true })
            foreach (var opacity in new[] { 0d, .5, 1 })
            foreach (var direction in Enum.GetValues<HeaderPosition>())
            foreach (var operation in operations)
                yield return new($"core-{frosted}-{opacity}", frosted, opacity, 50, direction, operation, 4);
        }
        else if (layer is "strength" or "tint")
        {
            foreach (var opacity in layer == "strength" ? new[] { 0d } : new[] { .5, 1d })
            foreach (var strength in new[] { 0, 25, 75, 100 })
            foreach (var direction in layer == "strength" ? Enum.GetValues<HeaderPosition>() : new[] { HeaderPosition.Bottom })
            foreach (var operation in operations)
                yield return new($"{layer}-{opacity}-{strength}", true, opacity, strength, direction, operation, 4);
        }
        else if (layer == "hotspots")
        {
            foreach (var direction in new[] { HeaderPosition.Bottom, HeaderPosition.Left, HeaderPosition.Right })
                yield return new("hotspot", true, 0, 50, direction, "toggle", 12);
            foreach (var operation in new[] { "resize", "divider" })
                yield return new("hotspot", true, 0, 50, HeaderPosition.Bottom, operation, 12);
            yield return new("original-tint", true, .68, 50, HeaderPosition.Bottom, "toggle", 12);
        }
        else if (layer != null) throw new ArgumentException("未知画面矩阵分层。");
        else
        {
            var frosted = !args.Contains("--plain-transparent");
            foreach (var operation in args.Contains("--all-operations") ? operations : new[] { "toggle" })
                yield return new(frosted ? "frosted-transparent" : "plain-transparent", frosted, 0, 50, HeaderPosition.Bottom, operation,
                    args.Contains("--all-operations") ? 4 : 12);
        }
    }

    // 独立线程抓取屏幕上的物理像素；不等待 UI 空闲，不使用 RenderTargetBitmap。
    private sealed record CaptureResult(string Scenario, int Samples, int AnomalousFrames, int MissingForegroundFrames,
        int MissingCaptionFrames, double MaxWhiteRatio, double MaxLightRatio, int MaxBrightRun, double MeanIntervalMs, double MaxIntervalMs);

    private sealed class ScreenCapture(string directory, string name, IntPtr target, System.Drawing.Rectangle area,
        System.Drawing.Color[] leakColors, System.Drawing.Rectangle? caption) : IDisposable
    {
        // 场景串行，上一采样线程结束后复用颜色查找表，避免逐像素遍历调色板。
        private static readonly byte[] palette = new byte[1 << 24];
        private readonly List<string> rows = new();
        private readonly List<double> intervals = new();
        private readonly List<(int Frame, System.Drawing.Bitmap Bitmap)> frames = new();
        private readonly BlockingCollection<(int Frame, System.Drawing.Bitmap Bitmap)> archiveQueue = new(64);
        private volatile bool running; private Thread? worker, archiveWorker; private Exception? error, archiveError;
        private int count, anomalies, missingForeground, missingCaption, captionReference, maxBrightRun; private double maxWhite, maxLight, lastTime;
        private System.Drawing.Bitmap? peak; private int peakFrame; private double peakRatio = -1;
        internal int Samples => Volatile.Read(ref count);
        internal void Start()
        {
            Array.Clear(palette);
            foreach (var expected in leakColors)
            for (var r = Math.Max(0, expected.R - 8); r <= Math.Min(255, expected.R + 8); r++)
            for (var g = Math.Max(0, expected.G - 8); g <= Math.Min(255, expected.G + 8); g++)
            for (var b = Math.Max(0, expected.B - 8); b <= Math.Min(255, expected.B + 8); b++)
                palette[(r << 16) | (g << 8) | b] = 1;
            running = true;
            archiveWorker = new Thread(Archive) { IsBackground = true }; archiveWorker.Start();
            worker = new Thread(Loop) { IsBackground = true }; worker.Start();
        }
        private void Archive()
        {
            try
            {
                using var archive = ZipFile.Open(Path.Combine(directory, name + "-frames.zip"), ZipArchiveMode.Create);
                foreach (var frame in archiveQueue.GetConsumingEnumerable())
                    using (frame.Bitmap)
                    using (var output = archive.CreateEntry($"{frame.Frame:D6}.png", CompressionLevel.NoCompression).Open())
                        frame.Bitmap.Save(output, ImageFormat.Png);
            }
            catch (Exception caught) { archiveError = caught; }
        }
        private void Loop()
        {
            try
            {
                while (running)
                {
                    var startedUtc = DateTime.UtcNow;
                    var started = Clock.Elapsed.TotalMilliseconds;
                    if (!WindowsDesktop.GetWindowRect(target, out var rect)) throw new IOException("无法读取采样窗口边界");
                    var width = area.Width; var height = area.Height;
                    if (width <= 0 || height <= 0) { Thread.Sleep(2); continue; }
                    using var bitmap = new System.Drawing.Bitmap(width, height, PixelFormat.Format32bppArgb);
                    using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
                        graphics.CopyFromScreen(area.Left, area.Top, 0, 0, bitmap.Size);
                    WindowsDesktop.GetWindowRect(target, out var after);
                    if (archiveError != null) throw new IOException("连续画面存档失败", archiveError);
                    var archived = (System.Drawing.Bitmap)bitmap.Clone();
                    if (!archiveQueue.TryAdd((count, archived))) { archived.Dispose(); throw new IOException("连续画面存档积压，不能静默丢弃采样帧。"); }
                    var data = bitmap.LockBits(new System.Drawing.Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    var bytes = new byte[data.Stride * height]; Marshal.Copy(data.Scan0, bytes, 0, bytes.Length); bitmap.UnlockBits(data);
                    var white = 0; var light = 0; var total = 0;
                    var foregroundPixels = 0; var brightRun = 0;
                    var columns = new int[width];
                    for (var y = 0; y < height; y++)
                    {
                        var rowRun = 0;
                        for (var x = 0; x < width; x++)
                        {
                            var i = y * data.Stride + x * 4;
                            if (bytes[i] > 200 && bytes[i + 1] > 200 && bytes[i + 2] > 200) foregroundPixels++;
                            if (palette[(bytes[i + 2] << 16) | (bytes[i + 1] << 8) | bytes[i]] != 0)
                            {
                                rowRun++; columns[x]++;
                                brightRun = Math.Max(brightRun, Math.Max(rowRun, columns[x]));
                            }
                            else { rowRun = 0; columns[x] = 0; }
                        }
                    }
                    maxBrightRun = Math.Max(maxBrightRun, brightRun);
                    if (foregroundPixels < 4) missingForeground++;
                    var captionPixels = 0;
                    if (caption is { } nameArea)
                    {
                        for (var y = Math.Max(0, nameArea.Top - area.Top); y < Math.Min(height, nameArea.Bottom - area.Top); y++)
                        for (var x = Math.Max(0, nameArea.Left - area.Left); x < Math.Min(width, nameArea.Right - area.Left); x++)
                        {
                            var i = y * data.Stride + x * 4;
                            if (bytes[i] > 180 && bytes[i + 1] > 180 && bytes[i + 2] > 180) captionPixels++;
                        }
                        if (count == 0)
                        {
                            if (captionPixels < 8) throw new IOException("切换采样前没有实际名称像素，不能建立正确头部参照。");
                            captionReference = captionPixels;
                        }
                    }
                    var captionLost = caption != null && captionPixels < captionReference * .4;
                    if (captionLost) missingCaption++;
                    // 避开边缘、按钮、名称；恒定深色背景内不应出现大片接近白色的像素。
                    for (var y = 8; y < height - 8; y += 3)
                    for (var x = width / 3; x < width * 2 / 3; x += 3)
                    { var i = y * data.Stride + x * 4; total++; if (bytes[i] > 235 && bytes[i + 1] > 235 && bytes[i + 2] > 235) white++;
                        if (bytes[i] > 100 && bytes[i + 1] > 90 && bytes[i + 2] > 75) light++; }
                    var ratio = total == 0 ? 0 : (double)white / total; maxWhite = Math.Max(maxWhite, ratio);
                    var lightRatio = total == 0 ? 0 : (double)light / total; maxLight = Math.Max(maxLight, lightRatio);
                    if (lightRatio > peakRatio)
                    { peak?.Dispose(); peak = (System.Drawing.Bitmap)bitmap.Clone(); peakFrame = count; peakRatio = lightRatio; }
                    if (ratio > .12 || lightRatio > .12 || brightRun >= 96 || foregroundPixels < 4 || captionLost)
                    {
                        anomalies++;
                        if (frames.Count < 16) frames.Add((count, (System.Drawing.Bitmap)bitmap.Clone()));
                    }
                    if (count != 0) intervals.Add(started - lastTime); lastTime = started;
                    rows.Add(FormattableString.Invariant($"{count},{startedUtc:o},{started:F3},{Clock.Elapsed.TotalMilliseconds:F3},{rect.Left},{rect.Top},{rect.Right - rect.Left},{rect.Bottom - rect.Top},{after.Left},{after.Top},{after.Right - after.Left},{after.Bottom - after.Top},{area.Left},{area.Top},{width},{height},{ratio:F6},{lightRatio:F6},{brightRun},{foregroundPixels},{captionPixels},{captionReference}"));
                    count++; Thread.Sleep(2);
                }
            }
            catch (Exception caught) { error = caught; }
        }
        internal void Stop()
        {
            running = false; worker?.Join(); worker = null;
            archiveQueue.CompleteAdding(); archiveWorker?.Join(); archiveWorker = null;
            while (archiveQueue.TryTake(out var pending)) pending.Bitmap.Dispose();
            File.WriteAllLines(Path.Combine(directory, name + "-frames.csv"), new[] { "frame,utc,startMs,endMs,beforeX,beforeY,beforeWidth,beforeHeight,afterX,afterY,afterWidth,afterHeight,sampleX,sampleY,sampleWidth,sampleHeight,whiteRatio,lightRatio,brightRun,foregroundPixels,captionPixels,captionReference" }.Concat(rows));
            foreach (var frame in frames) { frame.Bitmap.Save(Path.Combine(directory, name + $"-anomaly-{frame.Frame}.png")); frame.Bitmap.Dispose(); }
            frames.Clear(); if (error != null || archiveError != null) throw new IOException("屏幕采集或连续存档失败", error ?? archiveError);
            if (count == 0) throw new IOException("没有物理画面采样，拒绝以零异常放行。");
            if (peak != null) { peak.Save(Path.Combine(directory, name + $"-peak-{peakFrame}.png")); peak.Dispose(); peak = null; }
        }
        internal CaptureResult Summary() => new(name, count, anomalies, missingForeground, missingCaption, maxWhite, maxLight, maxBrightRun,
            intervals.Count == 0 ? 0 : intervals.Average(), intervals.Count == 0 ? 0 : intervals.Max());
        public void Dispose() { try { if (worker != null) Stop(); } finally { archiveQueue.Dispose(); } }
    }
    private sealed class NoStartup : IStartupRegistration
    { public string LaunchCommand => "闪烁隔离夹具不注册自启"; public string? ReadCommand() => null; public void WriteCommand(string? command) => throw new InvalidOperationException(); }
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetCapture();
}
