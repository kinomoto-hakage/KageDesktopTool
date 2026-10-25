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

// 通过正式工作区、真实手势与连续物理屏幕采样检查几何变化。
// 自动亮区标记只供定位；visual-review.json 未复核前不能宣称画面验收通过。
internal static class FrostedGeometryChecks
{
    private static readonly Stopwatch clock = Stopwatch.StartNew();
    private sealed record Scene(string Layer, bool Frosted, double Opacity, int Strength, HeaderPosition Direction,
        string Operation, int Rounds)
    {
        internal string Name => FormattableString.Invariant($"{Layer}-{(Frosted ? "frosted" : "plain")}-t{(1 - Opacity) * 100:0}-s{Strength}-{Direction}-{Operation}");
    }

    internal static int Run(bool smoke, bool hotspots)
    {
        var scenes = Scenes(smoke, hotspots).ToArray();
        using var session = new DesktopCheckSession("frosted-geometry");
        var evidence = DesktopCheckSession.EvidenceFor("frosted-geometry");
        var log = Path.Combine(evidence, "geometry.txt");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null; Window? background = null;
        var handles = new List<IntPtr>(); var results = new List<object>(); var exit = 2;
        var errors = new List<Exception>();
        session.Defer(() => background?.Close()); session.Defer(() => runtime?.Dispose());
        app.Startup += async (_, _) =>
        {
            try
            {
                var displays = WindowsDesktop.Displays();
                File.WriteAllText(log, $"开始 UTC={DateTime.UtcNow:o}；OS={Environment.OSVersion}；PID={Environment.ProcessId}；夹具={session.DirectoryPath}\n"
                    + string.Join("\n", displays.Select(d => d.ToString())) + "\n");
                session.ShowDesktop();
                var area = displays.OrderByDescending(d => (long)d.Width * d.Height).First();
                Require(Math.Abs(area.Scale - 1.5) < .001, "本机专项要求真实 150% 显示环境；其他 DPI 必须独立记录");
                var envelopeWidth = (int)Math.Ceiling(640 * area.Scale);
                var envelopeHeight = (int)Math.Ceiling(420 * area.Scale);
                var insetX = (int)Math.Ceiling(80 * area.Scale);
                var insetY = (int)Math.Ceiling(60 * area.Scale);
                var envelope = new FolderRecord(Guid.NewGuid(), "背景采样预留区", HeaderWidth: envelopeWidth / area.Scale,
                    HeaderHeight: 0, BodyHeight: envelopeHeight / area.Scale, Expanded: true);
                var placed = DesktopCheckSession.PlaceRecords([envelope], area, Rect.Empty)[0];
                var originX = placed.X; var originY = placed.Y;
                var captureBounds = new System.Drawing.Rectangle(originX, originY, envelopeWidth, envelopeHeight);
                File.WriteAllText(Path.Combine(evidence, "capture-bounds.json"), JsonSerializer.Serialize(new
                {
                    bounds = captureBounds, insetX, insetY, scale = area.Scale,
                    qpcFrequency = Stopwatch.Frequency,
                    scope = "固定包络覆盖四向变化；实际每帧边界另核对，原生child越出parent的部分不当可见范围"
                }, JsonOptions));
                background = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false, ShowInTaskbar = false,
                    Width = envelopeWidth / area.Scale, Height = envelopeHeight / area.Scale,
                    Background = new SolidColorBrush(Color.FromRgb(17, 51, 85)) };
                background.Show(); var bg = new WindowInteropHelper(background).Handle;
                var bgHost = WindowsDesktop.Attach(bg);
                Require(WindowsDesktop.Position(bg, bgHost, originX, originY, envelopeWidth, envelopeHeight), "真实后方画面定位");
                handles.Add(bg);
                var root = Path.Combine(session.DirectoryPath, "内容");
                var disk = new JsonWorkspaceStore(Path.Combine(session.DirectoryPath, "状态"));
                var source = new FolderRecord(Guid.NewGuid(), "背景连续画面夹具", HeaderWidth: 360, BodyHeight: 220,
                    Expanded: true, Color: "#18334A");
                var content = Path.Combine(root, source.Name); Directory.CreateDirectory(content);
                File.WriteAllText(Path.Combine(content, ".kage-folder-id"), source.Id.ToString("N"));
                var shortcutTarget = Path.Combine(session.DirectoryPath, "快捷方式目标"); Directory.CreateDirectory(shortcutTarget);
                File.WriteAllText(Path.Combine(shortcutTarget, ".kage-folder-id"), Guid.NewGuid().ToString("N"));
                File.WriteAllBytes(Path.Combine(shortcutTarget, "保留.bin"), [0, 42, 255]);
                var neighbor = source with { Id = Guid.NewGuid(), Name = "保持独立的相邻夹具", Opacity = .5, Frosted = false };
                neighbor = DesktopCheckSession.PlaceRecords([neighbor], area,
                    new Rect(originX, originY, envelopeWidth, envelopeHeight))[0];
                var neighborContent = Path.Combine(root, neighbor.Name); Directory.CreateDirectory(neighborContent);
                File.WriteAllText(Path.Combine(neighborContent, ".kage-folder-id"), neighbor.Id.ToString("N"));
                File.WriteAllText(Path.Combine(evidence, "matrix.json"), JsonSerializer.Serialize(scenes, JsonOptions));
                File.WriteAllText(Path.Combine(evidence, "visual-review.json"), JsonSerializer.Serialize(new
                {
                    status = "pending", scope = "连续物理帧、边缘窄条、标题、着色、错位、漏出和残影必须逐场景复核；自动计数为零不等于画面通过",
                    scenes = scenes.Select(s => new { scenario = s.Name, status = "pending", suspectedFrames = Array.Empty<string>(), notes = "" })
                }, JsonOptions));
                for (var sceneIndex = 0; sceneIndex < scenes.Length; sceneIndex++)
                {
                    var scene = scenes[sceneIndex];
                    var fixtureKind = sceneIndex % 3;
                    var file = Path.Combine(content, "真实内容.bin"); var shortcut = Path.Combine(content, "真实快捷方式.lnk");
                    File.Delete(file); File.Delete(shortcut);
                    if (fixtureKind != 0)
                    {
                        File.WriteAllBytes(file, [0, 42, 255]);
                        new WindowsFolderShell().CreateShortcut(shortcut, shortcutTarget);
                    }
                    var record = source with { X = originX + insetX + (scene.Direction == HeaderPosition.Right ? (int)Math.Ceiling(source.HeaderWidth * area.Scale) : 0),
                        Y = originY + insetY + (scene.Direction == HeaderPosition.Bottom ? (int)Math.Ceiling(source.BodyHeight * area.Scale) : 0),
                        HeaderPosition = scene.Direction, Frosted = scene.Frosted, Opacity = scene.Opacity, FrostedStrength = scene.Strength };
                    disk.Save(new WorkspaceState { Root = root, Folders = fixtureKind == 2 ? [record, neighbor] : [record] });
                    IDesktopWorkspace workspace = new DesktopWorkspace(disk, new NoStartup());
                    Require((await workspace.InitializeAsync(displays)).Succeeded, "隔离工作区初始化");
                    runtime = new Runtime(workspace); var header = runtime.Headers[record.Id];
                    await Task.Delay(450); header.UpdateLayout();
                    if (record.Frosted) Require(header.FrostedVisible, "真实毛玻璃背景可用");
                    handles.Add(header.Handle); if (header.NativeHost.Background != IntPtr.Zero) handles.Add(header.NativeHost.Background);
                    if (fixtureKind == 2) handles.Add(runtime.Headers[neighbor.Id].Handle);
                    File.AppendAllText(log, $"场景={scene.Name}；夹具={fixtureKind}（0空，1真实文件及快捷方式，2多Folder）；前景={header.Handle}；背景={header.NativeHost.Background}；父={header.NativeHost.ActualParent}\n");
                    using var capture = new PhysicalFrames(evidence, scene.Name, captureBounds, header.Handle, header.NativeHost.Background, header.FrostedVisible);
                    capture.Start(); await Task.Delay(100);
                    for (var round = 0; round < scene.Rounds; round++)
                    {
                        capture.Mark($"round-{round}-start");
                        if (scene.Operation == "toggle")
                        {
                            // 一轮包含折叠与展开，不能将单向点击数误记为轮数。
                            for (var direction = 0; direction < 2; direction++)
                            {
                                var expanded = header.Record.Expanded;
                                await session.Input.ClickAsync(DesktopInputTarget.For(runtime, header, header.ExpandButton));
                                await DesktopCheckSession.WaitAsync(() => header.Record.Expanded != expanded && !runtime.Interacting,
                                    "真实展开／折叠未发生", 30, 20);
                                await Task.Delay(45);
                            }
                        }
                        else
                        {
                            var before = header.Record;
                            var thumb = scene.Operation == "divider" ? header.HeaderDivider : header.ResizeGrip;
                            var delta = scene.Operation == "divider"
                                ? scene.Direction switch { HeaderPosition.Top => new Vector(0, 22), HeaderPosition.Bottom => new Vector(0, -22),
                                    HeaderPosition.Left => new Vector(38, 0), _ => new Vector(-38, 0) }
                                : new Vector(scene.Direction == HeaderPosition.Right ? -70 : 70, scene.Direction == HeaderPosition.Bottom ? -45 : 45);
                            delta *= area.Scale;
                            await session.Input.HoldPointerAsync(DesktopInputTarget.For(runtime, header, thumb), async hold =>
                            {
                                await DesktopCheckSession.WaitAsync(() => runtime.Interacting, "真实按下未启动尺寸交互", 20, 20);
                                // 持有期间往返，覆盖扩大、缩小及反向；不以分别松手代替连续预览。
                                for (var step = 1; step <= 10; step++) await hold.MoveAsync(hold.Start + delta * (step / 10d), 12);
                                Require(header.Record != before, "真实拖动未产生尺寸预览");
                                capture.Mark($"round-{round}-reverse");
                                for (var step = 9; step >= 0; step--) await hold.MoveAsync(hold.Start + delta * (step / 10d), 12);
                            });
                            await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "尺寸交互未结束", 30, 20);
                        }
                        capture.Mark($"round-{round}-end"); await Task.Delay(70);
                    }
                    await Task.Delay(100); capture.Stop();
                    if (fixtureKind != 0) Require(File.ReadAllBytes(file).SequenceEqual(new byte[] { 0, 42, 255 }) && File.Exists(shortcut), "内容与快捷方式保持完整");
                    if (fixtureKind == 2)
                    {
                        Require(runtime.Headers[neighbor.Id].Record == neighbor, "其他 Folder 的样式与几何保持独立");
                        Require(workspace.Snapshot.Folders.Single(f => f.Folder.Id == neighbor.Id).Folder == neighbor, "其他 Folder 的持久状态保持独立");
                    }
                    var summary = capture.Summary(); results.Add(summary);
                    File.WriteAllText(Path.Combine(evidence, "results.json"), JsonSerializer.Serialize(results, JsonOptions));
                    File.AppendAllText(log, JsonSerializer.Serialize(summary) + "\n");
                    runtime.Dispose(); runtime = null; await Task.Delay(80);
                }
                exit = results.Any(r => JsonSerializer.Serialize(r).Contains("\"suspectedFrames\":0", StringComparison.Ordinal) == false) ? 1 : 0;
                File.AppendAllText(log, $"采样结束 ExitCode={exit}；0 仅表示自动筛查未标记亮区，视觉复核仍待完成。\n");
            }
            catch (Exception error) { errors.Add(error); exit = 2; TryLog("夹具失败：" + error + "\n"); }
            finally
            {
                try
                {
                    try { await session.RestoreAsync(); }
                    catch (Exception error) { errors.Add(error); exit = 2; }
                    try { Require(handles.All(h => !WindowsDesktop.IsWindow(h)), "所有夹具窗口销毁"); }
                    catch (Exception error) { errors.Add(error); exit = 2; }
                    try { Require((WindowsDesktop.GetAsyncKeyState(1) & 0x8000) == 0 && !session.Input.HasPendingInput, "左键与输入责任已释放"); }
                    catch (Exception error) { errors.Add(error); exit = 2; }
                    TryLog(errors.Count == 0 ? "恢复完成：运行时、真实后方窗口、桌面显示及输入；隔离目录由会话清理。\n"
                        : "检查／恢复错误：" + new AggregateException(errors) + "\n");
                    if (errors.Count != 0)
                    {
                        exit = 2;
                        try { Console.Error.WriteLine(new AggregateException("背景几何检查或恢复失败。", errors)); }
                        catch (Exception reporting) { Debug.WriteLine(new AggregateException("标准错误报告也失败。", errors.Append(reporting))); }
                    }
                }
                finally { app.Shutdown(); }
            }
        };
        app.Run(); return exit;
        void TryLog(string message)
        {
            try { File.AppendAllText(log, message); }
            catch (Exception diagnostic) { exit = 2; errors.Add(diagnostic); }
        }
    }

    private static IEnumerable<Scene> Scenes(bool smoke, bool hotspots)
    {
        string[] operations = ["toggle", "resize", "divider"];
        if (smoke)
        {
            foreach (var operation in operations) yield return new("smoke", true, 0, 50, HeaderPosition.Bottom, operation, 4);
            yield break;
        }
        if (hotspots)
        {
            foreach (var direction in new[] { HeaderPosition.Bottom, HeaderPosition.Left, HeaderPosition.Right })
                yield return new("hotspot", true, 0, 50, direction, "toggle", 12);
            yield return new("hotspot", true, .68, 50, HeaderPosition.Bottom, "toggle", 12);
            yield return new("hotspot", true, 0, 50, HeaderPosition.Bottom, "resize", 12);
            yield return new("hotspot", true, 0, 50, HeaderPosition.Bottom, "divider", 12);
            yield break;
        }
        foreach (var frosted in new[] { false, true })
        foreach (var opacity in new[] { 1d, .5, 0 })
        foreach (var direction in Enum.GetValues<HeaderPosition>())
        foreach (var operation in operations)
            yield return new("core", frosted, opacity, 50, direction, operation, 4);
        foreach (var strength in new[] { 0, 25, 75, 100 })
        foreach (var direction in Enum.GetValues<HeaderPosition>())
        foreach (var operation in operations)
            yield return new("strength", true, 0, strength, direction, operation, 4);
        foreach (var opacity in new[] { 1d, .5 })
        foreach (var strength in new[] { 0, 25, 75, 100 })
        foreach (var operation in operations)
            yield return new("tint", true, opacity, strength, HeaderPosition.Bottom, operation, 4);
    }

    // 固定区域覆盖变化前后边界，保存每一张物理采样；不随当前窗口缩小而漏掉残影。
    private sealed class PhysicalFrames(string evidence, string name, System.Drawing.Rectangle bounds, IntPtr foreground, IntPtr background, bool material) : IDisposable
    {
        private readonly string directory = Path.Combine(evidence, name);
        private readonly List<string> rows = new(), marks = new();
        private readonly List<double> intervals = new();
        private Thread? worker; private volatile bool running; private Exception? error;
        private int count, suspects, coverageFailures; private double previous, peakScore = -1; private string? peakPath;
        internal void Start()
        {
            Directory.CreateDirectory(directory); running = true;
            worker = new Thread(Loop) { IsBackground = true }; worker.Start();
        }
        internal void Mark(string text) => marks.Add(FormattableString.Invariant($"{clock.Elapsed.TotalMilliseconds:F3},{text},{Stopwatch.GetTimestamp()}"));
        private void Loop()
        {
            try
            {
                // 固定范围的采样资源在整个场景内复用，避免每帧约 2 MB 的 LOH 分配。
                // 仍记录实际采样间隔与保存耗时；资源复用不等于已保证连续无漏帧。
                using var bitmap = new System.Drawing.Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
                using var graphics = System.Drawing.Graphics.FromImage(bitmap);
                var sampleRectangle = new System.Drawing.Rectangle(0, 0, bounds.Width, bounds.Height);
                var initial = bitmap.LockBits(sampleRectangle, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                var bytes = new byte[initial.Stride * bounds.Height];
                bitmap.UnlockBits(initial);
                var columnLight = new int[bounds.Width];
                while (running)
                {
                    var start = clock.Elapsed.TotalMilliseconds;
                    var qpcStart = Stopwatch.GetTimestamp();
                    var pauseBefore = GC.GetTotalPauseDuration().TotalMilliseconds;
                    var gen0Before = GC.CollectionCount(0); var gen1Before = GC.CollectionCount(1); var gen2Before = GC.CollectionCount(2);
                    var frontValidBefore = WindowsDesktop.GetWindowRect(foreground, out var frontBefore);
                    var backValidBefore = WindowsDesktop.GetWindowRect(background, out var backBefore) || background == IntPtr.Zero;
                    graphics.CopyFromScreen(bounds.Location, System.Drawing.Point.Empty, bounds.Size);
                    graphics.Flush();
                    var captured = clock.Elapsed.TotalMilliseconds;
                    var qpcCaptured = Stopwatch.GetTimestamp();
                    var frontValidAfter = WindowsDesktop.GetWindowRect(foreground, out var frontAfter);
                    var backValidAfter = WindowsDesktop.GetWindowRect(background, out var backAfter) || background == IntPtr.Zero;
                    // 材质前景受 parent 裁切，实际可见外框由背景 HWND 限制；普通前景与输入层均在包络内。
                    var complete = frontValidBefore && frontValidAfter && backValidBefore && backValidAfter
                        && (material ? background != IntPtr.Zero && Inside(backBefore) && Inside(backAfter)
                            : Inside(frontBefore) && Inside(frontAfter)
                                && (background == IntPtr.Zero || Inside(backBefore) && Inside(backAfter)));
                    if (!complete) coverageFailures++;
                    var data = bitmap.LockBits(sampleRectangle, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    try { Marshal.Copy(data.Scan0, bytes, 0, bytes.Length); }
                    finally { bitmap.UnlockBits(data); }
                    var light = 0; var total = 0; var maxRow = 0d;
                    var localLight = 0; var localTotal = 0; var localRowPeak = 0d;
                    var innerLeft = Math.Clamp(frontBefore.Left - bounds.Left + 4, 0, bounds.Width);
                    var innerRight = Math.Clamp(frontBefore.Right - bounds.Left - 4, innerLeft, bounds.Width);
                    var innerTop = Math.Clamp(frontBefore.Top - bounds.Top + 4, 0, bounds.Height);
                    var innerBottom = Math.Clamp(frontBefore.Bottom - bounds.Top - 4, innerTop, bounds.Height);
                    Array.Clear(columnLight);
                    var left = Math.Clamp(frontBefore.Left - bounds.Left + (frontBefore.Right - frontBefore.Left) / 3, 0, bounds.Width);
                    var right = Math.Clamp(frontBefore.Right - bounds.Left - (frontBefore.Right - frontBefore.Left) / 3, left, bounds.Width);
                    for (var y = 0; y < bounds.Height; y++)
                    {
                        var row = 0; var rowTotal = 0;
                        for (var x = left; x < right; x += 2)
                        {
                            var i = y * data.Stride + x * 4; total++; rowTotal++;
                            if (bytes[i] > 120 && bytes[i + 1] > 110 && bytes[i + 2] > 100) { light++; row++; }
                        }
                        maxRow = Math.Max(maxRow, rowTotal == 0 ? 0 : row / (double)rowTotal);
                        if (y >= innerTop && y < innerBottom)
                        {
                            var rowLight = 0; var rowCount = 0;
                            for (var x = innerLeft; x < innerRight; x += 2)
                            {
                                var i = y * data.Stride + x * 4; localTotal++; rowCount++;
                                if (bytes[i] > 150 && bytes[i + 1] > 140 && bytes[i + 2] > 130)
                                { localLight++; rowLight++; columnLight[x]++; }
                            }
                            localRowPeak = Math.Max(localRowPeak, rowCount == 0 ? 0 : rowLight / (double)rowCount);
                        }
                    }
                    var ratio = total == 0 ? 0 : light / (double)total;
                    // 全宽局部面积补充中央采样，覆盖名称／按钮两侧白块；逐行峰值覆盖窄横条。
                    // 不改变旧面积阈值，不以任何一项为零替代实际图像复核。
                    var localRatio = localTotal == 0 ? 0 : localLight / (double)localTotal;
                    var columnPeak = innerBottom == innerTop ? 0 : columnLight.Max() / (double)(innerBottom - innerTop);
                    var suspect = ratio > .12 || localRatio > .15 || localRowPeak > .7 || columnPeak > .7;
                    if (suspect) suspects++;
                    var path = Path.Combine(directory, count.ToString("D6", CultureInfo.InvariantCulture) + ".png");
                    var analyzed = clock.Elapsed.TotalMilliseconds;
                    bitmap.Save(path, ImageFormat.Png);
                    var saved = clock.Elapsed.TotalMilliseconds;
                    var qpcSaved = Stopwatch.GetTimestamp();
                    var gcPause = GC.GetTotalPauseDuration().TotalMilliseconds - pauseBefore;
                    var score = ratio + localRatio + localRowPeak + columnPeak;
                    if (score > peakScore) { peakScore = score; peakPath = path; }
                    if (count > 0) intervals.Add(start - previous); previous = start;
                    rows.Add(FormattableString.Invariant($"{count},{start:F3},{captured:F3},{saved:F3},{Rect(frontBefore)},{Rect(backBefore)},{Rect(frontAfter)},{Rect(backAfter)},{ratio:F6},{maxRow:F6},{localRatio:F6},{localRowPeak:F6},{columnPeak:F6},{suspect},{complete},{analyzed:F3},{gcPause:F3},{GC.CollectionCount(0)-gen0Before},{GC.CollectionCount(1)-gen1Before},{GC.CollectionCount(2)-gen2Before},{qpcStart},{qpcCaptured},{qpcSaved}"));
                    count++; Thread.Sleep(1);
                }
            }
            catch (Exception caught) { error = caught; }
        }
        internal void Stop()
        {
            running = false; worker?.Join(); worker = null;
            File.WriteAllLines(Path.Combine(directory, "frames.csv"), new[] { "frame,startMs,capturedMs,savedMs,frontBeforeX,frontBeforeY,frontBeforeWidth,frontBeforeHeight,backBeforeX,backBeforeY,backBeforeWidth,backBeforeHeight,frontAfterX,frontAfterY,frontAfterWidth,frontAfterHeight,backAfterX,backAfterY,backAfterWidth,backAfterHeight,lightRatio,maxRowLightRatio,localLightRatio,localRowLightRatio,localColumnLightRatio,suspected,coverageComplete,analyzedMs,gcPauseMs,gen0Collections,gen1Collections,gen2Collections,qpcStart,qpcCaptured,qpcSaved" }.Concat(rows));
            File.WriteAllLines(Path.Combine(directory, "gestures.csv"), new[] { "timeMs,action,qpc" }.Concat(marks));
            if (peakPath != null) File.Copy(peakPath, Path.Combine(directory, "peak.png"), true);
            if (error != null) throw new IOException("连续物理屏幕采样失败", error);
            Require(count > 1, "物理屏幕采样不足");
            Require(coverageFailures == 0, "原生窗口或固定包络覆盖不完整，保留全部帧并停止验收");
        }
        internal object Summary() => new { scenario = name, samples = count, suspectedFrames = suspects, coverageFailures,
            meanIntervalMs = intervals.Count == 0 ? 0 : intervals.Average(), maxIntervalMs = intervals.Count == 0 ? 0 : intervals.Max(),
            peak = peakPath, visualReview = "pending" };
        private static string Rect(WindowsDesktop.RECT rect) => $"{rect.Left},{rect.Top},{rect.Right - rect.Left},{rect.Bottom - rect.Top}";
        private bool Inside(WindowsDesktop.RECT rect) => rect.Right > rect.Left && rect.Bottom > rect.Top
            && rect.Left >= bounds.Left && rect.Top >= bounds.Top && rect.Right <= bounds.Right && rect.Bottom <= bounds.Bottom;
        public void Dispose() { if (worker != null) Stop(); }
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static void Require(bool condition, string detail) { if (!condition) throw new InvalidOperationException(detail); }
    private sealed class NoStartup : IStartupRegistration
    { public string LaunchCommand => "几何检查不注册自启"; public string? ReadCommand() => null; public void WriteCommand(string? command) => throw new InvalidOperationException(); }
}
