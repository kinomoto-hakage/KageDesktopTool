using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Kage.Workspace;
using PixelFormat = System.Drawing.Imaging.PixelFormat;

namespace Kage.Desktop;

// 只采集真实屏幕与真实系统输入；正式源码保持原样。
internal static class BackdropFlicker
{
    internal static readonly Stopwatch Clock = Stopwatch.StartNew();
    [STAThread]
    public static int Main(string[] args)
    {
        if (!args.Contains("--backdrop-flicker-check")) throw new ArgumentException("仅允许隔离诊断入口。");
        var evidence = DesktopCheckSession.EvidenceFor("backdrop-flicker");
        var log = Path.Combine(evidence, "diagnostic.txt");
        using var session = new DesktopCheckSession("backdrop-flicker");
        var fixture = session.DirectoryPath;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null; Window? background = null;
        var handles = new List<IntPtr>(); var results = new List<object>(); var exit = 2;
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
                var envelopeWidth = (int)Math.Ceiling(456 * area.Scale) + 160;
                var envelopeHeight = (int)Math.Ceiling(268 * area.Scale) + 160;
                var envelope = source with { HeaderWidth = envelopeWidth / area.Scale, HeaderHeight = 0, BodyHeight = envelopeHeight / area.Scale };
                var placed = DesktopCheckSession.PlaceRecords([envelope], area, Rect.Empty)[0];
                var originX = placed.X; var originY = placed.Y;
                background = new Window { WindowStyle = WindowStyle.None, ShowActivated = false, ShowInTaskbar = false,
                    Width = envelopeWidth / area.Scale, Height = envelopeHeight / area.Scale, Background = new SolidColorBrush(Color.FromRgb(17, 51, 85)) };
                background.Show(); var bg = new WindowInteropHelper(background).Handle;
                var bgHost = WindowsDesktop.Attach(bg); WindowsDesktop.Position(bg, bgHost, originX, originY, envelopeWidth, envelopeHeight);
                handles.Add(bg);
                var root = Path.Combine(fixture, "内容"); var content = Path.Combine(root, source.Name);
                Directory.CreateDirectory(content);
                var marker = Path.Combine(content, ".kage-folder-id"); File.WriteAllText(marker, source.Id.ToString("N"));
                var disk = new JsonWorkspaceStore(Path.Combine(fixture, "状态"));
                var selectedStyles = Environment.GetEnvironmentVariable("KAGE_FLICKER_STYLES")?.Split(',') ?? new[] { "frosted-transparent", "frosted-tinted", "plain" };
                var selectedDirections = Environment.GetEnvironmentVariable("KAGE_FLICKER_DIRECTIONS")?.Split(',').Select(Enum.Parse<HeaderPosition>).ToArray() ?? Enum.GetValues<HeaderPosition>();
                var cycles = int.Parse(Environment.GetEnvironmentVariable("KAGE_FLICKER_CYCLES") ?? "4", CultureInfo.InvariantCulture);
                var largeSteps = Environment.GetEnvironmentVariable("KAGE_FLICKER_LARGE") == "1";
                File.AppendAllText(log, "配置=" + JsonSerializer.Serialize(new { selectedStyles, selectedDirections, cycles, largeSteps,
                    probe = Environment.GetEnvironmentVariable("KAGE_FLICKER_PROBE") ?? "observe" }) + "\n");
                foreach (var style in selectedStyles)
                foreach (var direction in selectedDirections)
                {
                    // 无内容文件、一个 Folder、恒定深色实景是最小夹具；隐藏标识仍由正式工作区读取。
                    var record = source with { X = originX + 60 + (direction == HeaderPosition.Right ? (int)Math.Ceiling(source.HeaderWidth * area.Scale) : 0),
                        Y = originY + 60 + (direction == HeaderPosition.Bottom ? (int)Math.Ceiling(source.BodyHeight * area.Scale) : 0), HeaderPosition = direction,
                        Frosted = style != "plain", Opacity = style == "frosted-transparent" ? 0 : .68 };
                    disk.Save(new WorkspaceState { Root = root, Folders = [record] });
                    IDesktopWorkspace workspace = new DesktopWorkspace(disk, new NoStartup());
                    Require((await workspace.InitializeAsync(displays)).Succeeded, "工作区初始化");
                    runtime = new Runtime(workspace); var header = runtime.Headers[record.Id];
                    await Task.Delay(600); header.UpdateLayout();
                    if (record.Frosted) Require(header.FrostedVisible, "真实毛玻璃背景可见");
                    handles.Add(header.Handle); if (header.NativeHost.Background != IntPtr.Zero) handles.Add(header.NativeHost.Background);
                    var key = style + "-" + direction;
                    using var probe = new MessageProbe(header.NativeHost.Background, header.Handle,
                        Environment.GetEnvironmentVariable("KAGE_FLICKER_PROBE") ?? "observe");
                    File.AppendAllText(log, $"场景={key}；HWND={header.Handle}；背景={header.NativeHost.Background}；DPI={area.Scale * 96}\n");
                    await DesktopCheckSession.CaptureAsync(Path.Combine(evidence, key + "-stable.png"), () => [header], () => { });
                    foreach (var operation in new[] { "toggle", "resize", "divider" })
                    {
                        var name = key + "-" + operation;
                        using var capture = new ScreenCapture(evidence, name, header.Handle);
                        capture.Start(); await Task.Delay(180);
                        probe.Scenario = name;
                        for (var repetition = 0; repetition < cycles; repetition++)
                        {
                            probe.Mark("input-start", repetition);
                            if (operation == "toggle")
                            {
                                var expanded = header.Record.Expanded;
                                await session.Input.ClickAsync(DesktopInputTarget.For(runtime, header, header.ExpandButton));
                                await DesktopCheckSession.WaitAsync(() => header.Record.Expanded != expanded && !runtime.Interacting,
                                    "真实展开／折叠未发生", 30, 30);
                            }
                            else
                            {
                                var before = header.Record;
                                var thumb = operation == "divider" ? header.HeaderDivider : header.ResizeGrip;
                                var sign = repetition % 2 == 0 ? 1 : -1;
                                var delta = operation == "divider"
                                    ? direction switch { HeaderPosition.Top => new Vector(0, largeSteps ? 40 : 18), HeaderPosition.Bottom => new Vector(0, largeSteps ? -40 : -18),
                                        HeaderPosition.Left => new Vector(largeSteps ? 40 : 18, 0), _ => new Vector(largeSteps ? -40 : -18, 0) }
                                    : new Vector((direction == HeaderPosition.Right ? -1 : 1) * (largeSteps ? 90 : 30),
                                        (direction == HeaderPosition.Bottom ? -1 : 1) * (largeSteps ? 65 : 24));
                                delta *= sign * area.Scale;
                                await session.Input.HoldPointerAsync(DesktopInputTarget.For(runtime, header, thumb), async hold =>
                                {
                                    await DesktopCheckSession.WaitAsync(() => runtime.Interacting, "真实按下未启动尺寸交互", 20, 20);
                                    var steps = largeSteps ? 2 : 10;
                                    for (var step = 1; step <= steps; step++) await hold.MoveAsync(hold.Start + delta * (step / (double)steps), 12);
                                });
                                await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "尺寸交互未结束", 30, 30);
                                Require(header.Record != before, "真实拖动改变尺寸");
                            }
                            probe.Mark("input-end", repetition);
                            await Task.Delay(100);
                        }
                        await Task.Delay(180); capture.Stop();
                        var summary = capture.Summary(); results.Add(summary);
                        File.AppendAllText(log, JsonSerializer.Serialize(summary) + "\n");
                    }
                    probe.Save(Path.Combine(evidence, key + "-messages.csv"));
                    runtime.Dispose(); runtime = null; await Task.Delay(100);
                }
                File.WriteAllText(Path.Combine(evidence, "results.json"), JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
                exit = results.Any(r => JsonSerializer.Serialize(r).Contains("\"anomalousFrames\":0", StringComparison.Ordinal) == false) ? 1 : 0;
                File.AppendAllText(log, $"判定退出码={exit}（1=发现白色异常帧，0=本次未捕获，2=夹具或恢复失败）。\n");
            }
            catch (Exception error) { File.AppendAllText(log, "夹具失败：" + error + "\n"); exit = 2; }
            finally
            {
                try
                {
                    await session.RestoreAsync();
                    WindowsDesktop.GetCursorPos(out var cursor);
                    Require(cursor.X == originalCursor.X && cursor.Y == originalCursor.Y, "光标恢复");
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

    // 独立线程抓取屏幕上的物理像素；不等待 UI 空闲，不使用 RenderTargetBitmap。
    private sealed class ScreenCapture(string directory, string name, IntPtr target) : IDisposable
    {
        private readonly List<string> rows = new();
        private readonly Stopwatch watch = new();
        private readonly List<double> intervals = new();
        private readonly List<(int Frame, System.Drawing.Bitmap Bitmap)> frames = new();
        private volatile bool running; private Thread? worker; private Exception? error;
        private int count, anomalies; private double maxWhite, maxLight, lastTime;
        private System.Drawing.Bitmap? peak; private int peakFrame; private double peakRatio = -1;
        internal void Start() { running = true; watch.Start(); worker = new Thread(Loop) { IsBackground = true }; worker.Start(); }
        private void Loop()
        {
            try
            {
                while (running)
                {
                    var started = Clock.Elapsed.TotalMilliseconds;
                    if (!WindowsDesktop.GetWindowRect(target, out var rect)) throw new IOException("无法读取采样窗口边界");
                    var width = rect.Right - rect.Left; var height = rect.Bottom - rect.Top;
                    if (width <= 0 || height <= 0) { Thread.Sleep(2); continue; }
                    using var bitmap = new System.Drawing.Bitmap(width, height, PixelFormat.Format32bppArgb);
                    using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
                        graphics.CopyFromScreen(rect.Left, rect.Top, 0, 0, bitmap.Size);
                    var data = bitmap.LockBits(new System.Drawing.Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    var bytes = new byte[data.Stride * height]; Marshal.Copy(data.Scan0, bytes, 0, bytes.Length); bitmap.UnlockBits(data);
                    var white = 0; var light = 0; var total = 0;
                    // 避开边缘、按钮、名称；恒定深色背景内不应出现大片接近白色的像素。
                    for (var y = 8; y < height - 8; y += 3)
                    for (var x = width / 3; x < width * 2 / 3; x += 3)
                    { var i = y * data.Stride + x * 4; total++; if (bytes[i] > 235 && bytes[i + 1] > 235 && bytes[i + 2] > 235) white++;
                        if (bytes[i] > 100 && bytes[i + 1] > 90 && bytes[i + 2] > 75) light++; }
                    var ratio = total == 0 ? 0 : (double)white / total; maxWhite = Math.Max(maxWhite, ratio);
                    var lightRatio = total == 0 ? 0 : (double)light / total; maxLight = Math.Max(maxLight, lightRatio);
                    if (lightRatio > peakRatio)
                    { peak?.Dispose(); peak = (System.Drawing.Bitmap)bitmap.Clone(); peakFrame = count; peakRatio = lightRatio; }
                    if (ratio > .12 || lightRatio > .12)
                    {
                        anomalies++;
                        if (frames.Count < 16) frames.Add((count, (System.Drawing.Bitmap)bitmap.Clone()));
                    }
                    if (count != 0) intervals.Add(started - lastTime); lastTime = started;
                    rows.Add(FormattableString.Invariant($"{count},{started:F3},{Clock.Elapsed.TotalMilliseconds:F3},{rect.Left},{rect.Top},{width},{height},{ratio:F6},{lightRatio:F6}"));
                    count++; Thread.Sleep(2);
                }
            }
            catch (Exception caught) { error = caught; }
        }
        internal void Stop()
        {
            running = false; worker?.Join(); worker = null;
            File.WriteAllLines(Path.Combine(directory, name + "-frames.csv"), new[] { "frame,startMs,endMs,x,y,width,height,whiteRatio,lightRatio" }.Concat(rows));
            foreach (var frame in frames) { frame.Bitmap.Save(Path.Combine(directory, name + $"-anomaly-{frame.Frame}.png")); frame.Bitmap.Dispose(); }
            frames.Clear(); if (error != null) throw new IOException("屏幕采集失败", error);
            if (peak != null) { peak.Save(Path.Combine(directory, name + $"-peak-{peakFrame}.png")); peak.Dispose(); peak = null; }
        }
        internal object Summary() => new { scenario = name, samples = count, anomalousFrames = anomalies, maxWhiteRatio = maxWhite, maxLightRatio = maxLight,
            meanIntervalMs = intervals.Count == 0 ? 0 : intervals.Average(), maxIntervalMs = intervals.Count == 0 ? 0 : intervals.Max() };
        public void Dispose() { if (worker != null) Stop(); }
    }
    private sealed class NoStartup : IStartupRegistration
    { public string LaunchCommand => "闪烁隔离夹具不注册自启"; public string? ReadCommand() => null; public void WriteCommand(string? command) => throw new InvalidOperationException(); }
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
}
