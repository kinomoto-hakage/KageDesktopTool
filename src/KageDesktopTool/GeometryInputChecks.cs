using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls.Primitives;
using Kage.Workspace;

namespace Kage.Desktop;

internal static class GeometryInputChecks
{
    internal static int Run(bool styleTransitionOnly = false, bool transactionsOnly = false)
    {
        using var session = new DesktopCheckSession("geometry-input");
        var evidence = DesktopCheckSession.EvidenceFor("geometry-input");
        var log = Path.Combine(evidence, "几何输入.txt");
        File.WriteAllText(log, "八向缩放、透明命中、固定边与事务恢复的真实 Windows 检查\n");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null; var exit = 1;
        session.Defer(() => runtime?.Dispose());
        app.Startup += async (_, _) =>
        {
            try
            {
                var displays = WindowsDesktop.Displays();
                foreach (var display in displays) File.AppendAllText(log, $"实际显示：{display}\n");
                var area = displays.OrderByDescending(d => (long)d.Width * d.Height).First();
                var root = Path.Combine(session.DirectoryPath, "内容");
                var record = new FolderRecord(Guid.NewGuid(), "几何隔离", area.X + area.Width / 2, area.Y + area.Height / 2);
                var envelope = Rect.Empty;
                foreach (var direction in Enum.GetValues<HeaderPosition>())
                {
                    var bounds = FolderGeometry.For(record with { X = 0, Y = 0, HeaderPosition = direction, Expanded = true }, area.Scale);
                    envelope.Union(new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height));
                }
                envelope.Inflate(30, 30);
                var reserved = record with { X = 0, Y = 0, HeaderWidth = envelope.Width / area.Scale,
                    HeaderHeight = 0, BodyHeight = envelope.Height / area.Scale, Expanded = true };
                var placed = DesktopCheckSession.PlaceRecords([reserved], area, Rect.Empty).Single();
                record = record with { X = placed.X - (int)envelope.X, Y = placed.Y - (int)envelope.Y };
                File.AppendAllText(log, $"四向及缩放余量避让后锚点：{record.X},{record.Y}；包络={envelope}\n");
                Directory.CreateDirectory(Path.Combine(root, record.Name));
                File.WriteAllBytes(Path.Combine(root, record.Name, "保留.bin"), [0, 42, 255]);
                var disk = new JsonWorkspaceStore(Path.Combine(session.DirectoryPath, "状态"));
                disk.Save(new WorkspaceState { Root = root, Folders = [record] });
                var store = new GeometryStore(disk);
                IDesktopWorkspace workspace = new DesktopWorkspace(store, new NoStartup());
                Require((await workspace.InitializeAsync(displays)).Succeeded, "隔离初始化");
                runtime = new Runtime(workspace); session.ShowDesktop(); await Task.Delay(500);
                var header = runtime.Headers[record.Id];
                FolderRecord Saved() => workspace.Snapshot.Folders.Single(f => f.Folder.Id == record.Id).Folder;
                async Task Seed(FolderRecord next)
                {
                    disk.Save(new WorkspaceState { Root = root, Folders = [next] });
                    Require((await workspace.InitializeAsync(displays)).Succeeded && Saved() == next, "夹具原位且无需恢复");
                    runtime.Render();
                    await Task.Delay(60); header.Surface.UpdateLayout();
                }
                void Bounds(FolderRecord expected)
                {
                    var actual = header.VisibleBounds;
                    var bounds = FolderGeometry.For(expected, area.Scale);
                    Require(actual.Left == bounds.X && actual.Top == bounds.Y && actual.Right == bounds.X + bounds.Width
                        && actual.Bottom == bounds.Y + bounds.Height, "实际绘制与业务物理边界一致");
                }
                foreach (var mode in transactionsOnly ? Array.Empty<string>() : styleTransitionOnly ? new[] { "毛玻璃透明" } : new[] { "普通", "普通透明", "毛玻璃透明" })
                foreach (var direction in styleTransitionOnly ? new[] { HeaderPosition.Top } : Enum.GetValues<HeaderPosition>())
                foreach (var expanded in styleTransitionOnly ? new[] { true } : new[] { false, true })
                {
                    foreach (var edge in header.ResizeHandles.Keys.Where(edge => !styleTransitionOnly || edge == (ResizeEdges.Right | ResizeEdges.Bottom)))
                    {
                        var initial = record with { HeaderPosition = direction, Expanded = expanded,
                            Frosted = mode == "毛玻璃透明", Opacity = mode == "普通" ? .68 : 0 };
                        await Seed(initial);
                        if (initial.Frosted) await DesktopCheckSession.WaitAsync(() => header.FrostedVisible, "毛玻璃真实接入未就绪");
                        if (styleTransitionOnly)
                            await DesktopCheckSession.CaptureAsync(Path.Combine(evidence, "缩放前.png"), () => [header], () => { });
                        var thumb = header.ResizeHandles[edge];
                        var corner = (edge & (ResizeEdges.Left | ResizeEdges.Right)) != 0 && (edge & (ResizeEdges.Top | ResizeEdges.Bottom)) != 0;
                        Point Offset() => corner ? new Point(edge.HasFlag(ResizeEdges.Left) ? 1 / area.Scale : thumb.ActualWidth - 1 / area.Scale,
                            edge.HasFlag(ResizeEdges.Top) ? 1 / area.Scale : thumb.ActualHeight - 1 / area.Scale)
                            : new Point(thumb.ActualWidth / 2, thumb.ActualHeight / 2);
                        var point = thumb.PointToScreen(Offset());
                        Require(header.InputHitTest(header.PointFromScreen(point)) is DependencyObject hit
                            && FolderHeader.FindParent<Thumb>(hit) == thumb, "边角命中属于自身，不落到按钮或邻居");
                        var before = FolderGeometry.For(initial, area.Scale);
                        var saves = store.Saves;
                        await session.Input.HoldPointerAsync(DesktopInputTarget.For(runtime, header, thumb, Offset), async hold =>
                        {
                            await DesktopCheckSession.WaitAsync(() => runtime.Interacting, "真实边缘按下未启动缩放");
                            var dx = edge.HasFlag(ResizeEdges.Left) ? -12 : edge.HasFlag(ResizeEdges.Right) ? 12 : 0;
                            var dy = edge.HasFlag(ResizeEdges.Top) ? -12 : edge.HasFlag(ResizeEdges.Bottom) ? 12 : 0;
                            await hold.MoveAsync(hold.Start + new Vector(dx, dy));
                            await DesktopCheckSession.WaitAsync(() => header.Record != initial, "真实缩放未产生预览");
                            var preview = FolderGeometry.For(header.Record, area.Scale);
                            Require(preview.X == before.X + dx * (edge.HasFlag(ResizeEdges.Left) ? 1 : 0)
                                && preview.Y == before.Y + dy * (edge.HasFlag(ResizeEdges.Top) ? 1 : 0)
                                && preview.Width == before.Width + 12 * ((edge & (ResizeEdges.Left | ResizeEdges.Right)) != 0 ? 1 : 0)
                                && preview.Height == before.Height + 12 * ((edge & (ResizeEdges.Top | ResizeEdges.Bottom)) != 0 ? 1 : 0),
                                "松手前连续预览严格跟随物理像素输入");
                            Require(Saved() == initial && store.Saves == saves, "按住期间不写配置");
                        });
                        await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "真实松手未完成提交");
                        var after = FolderGeometry.For(Saved(), area.Scale);
                        Require(after.X == before.X - (edge.HasFlag(ResizeEdges.Left) ? 12 : 0)
                            && after.X + after.Width == before.X + before.Width + (edge.HasFlag(ResizeEdges.Right) ? 12 : 0)
                            && (edge.HasFlag(ResizeEdges.Top) ? after.Y + after.Height == before.Y + before.Height : after.Y == before.Y)
                            && (expanded && (edge & (ResizeEdges.Top | ResizeEdges.Bottom)) != 0
                                || after.Height == before.Height + ((edge & (ResizeEdges.Top | ResizeEdges.Bottom)) != 0 ? 12 : 0)),
                            $"真实固定边：{mode} {direction} 展开={expanded} {edge}；之前={before}；之后={after}；记录={Saved()}");
                        Require(store.Saves == saves + (Saved() == initial ? 0 : 1), "正常松手至多写一次完整布局，无变化不写");
                        Bounds(Saved());
                    }
                    await DesktopCheckSession.CaptureAsync(Path.Combine(evidence, $"{mode}-{direction}-{expanded}.png"),
                        () => [header], session.ShowDesktop);
                    var start = header.NameDisplay.PointToScreen(new Point());
                    var end = header.NameDisplay.PointToScreen(new Point(header.NameDisplay.ActualWidth, header.NameDisplay.ActualHeight));
                    var white = 0;
                    using (var bitmap = new System.Drawing.Bitmap(Math.Max(1, (int)(end.X - start.X)), Math.Max(1, (int)(end.Y - start.Y))))
                    {
                        using var graphics = System.Drawing.Graphics.FromImage(bitmap);
                        DesktopCheckSession.CopyScreen(graphics, (int)start.X, (int)start.Y, bitmap.Size);
                        for (var y = 0; y < bitmap.Height; y++)
                        for (var x = 0; x < bitmap.Width; x++)
                        {
                            var pixel = bitmap.GetPixel(x, y);
                            if (pixel.R >= 220 && pixel.G >= 220 && pixel.B >= 220) white++;
                        }
                    }
                    Require(white >= 10, $"屏幕标题可见：{mode} {direction} {expanded}；白色像素={white}；区域={start}→{end}");
                }
                if (styleTransitionOnly) { exit = 0; return; }
                var neighbor = new FolderRecord(Guid.NewGuid(), "零间距邻居", record.X, record.Y + 150);
                Directory.CreateDirectory(Path.Combine(root, neighbor.Name));
                disk.Save(new WorkspaceState { Root = root, Folders = [record, neighbor] });
                Require((await workspace.InitializeAsync(displays)).Succeeded, "移动与碰撞隔离夹具初始化");
                runtime.Render(); await Task.Delay(100);
                var foreground = GetForegroundWindow();
                await session.Input.HoldPointerAsync(DesktopInputTarget.For(runtime, header, header.NameDisplay), async hold =>
                {
                    await hold.MoveAsync(hold.Start + new Vector(0, 150));
                    await DesktopCheckSession.WaitAsync(() => header.Record.Y == neighbor.Y, "移动预览未自由进入邻居");
                    Require(runtime.CurrentLayoutForDisplay is { PlacementValid: false }, "占用落点标为非法");
                    var bounds = header.VisibleBounds;
                    await DesktopCheckSession.WaitAsync(() =>
                    {
                        var pixel = DesktopCheckSession.Pixel(new Point(bounds.Left + 25, bounds.Top + 1));
                        return pixel.R > 220 && pixel.G < 120 && pixel.B < 80;
                    }, "非法移动轮廓未呈橙红色", 20, 50);
                    var warning = DesktopCheckSession.Pixel(new Point(bounds.Left + 25, bounds.Top + 1));
                    Require(warning.R > 220 && warning.G < 120 && warning.B < 80, "非法移动轮廓在真实屏幕呈橙红色");
                    Require(GetForegroundWindow() == foreground && (WindowsDesktop.GetWindowLongPtr(header.Handle, -20).ToInt64() & 8) == 0
                        && (WindowsDesktop.GetWindowLongPtr(header.NativeHost.Background, -20).ToInt64() & 8) == 0,
                        "移动预览不抢前台、不进入 topmost 层级");
                    await DesktopCheckSession.CaptureAsync(Path.Combine(evidence, "非法移动警示.png"), () => [header], () => { });
                });
                await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "移动未结束");
                var touching = Saved();
                Require(touching.X == neighbor.X && touching.Y + FolderGeometry.For(touching, area.Scale).Height == neighbor.Y,
                    "非法移动释放按最近上方落点零间距接触");
                Require(workspace.Snapshot.Folders.Last().Folder == neighbor, "不移动邻居");
                var fixedBounds = FolderGeometry.For(touching, area.Scale);
                await session.Input.HoldPointerAsync(DesktopInputTarget.For(runtime, header, header.ResizeHandles[ResizeEdges.Right | ResizeEdges.Bottom]), async hold =>
                {
                    await hold.MoveAsync(hold.Start + new Vector(30, 250));
                    await DesktopCheckSession.WaitAsync(() => header.Record.HeaderWidth > touching.HeaderWidth, "角部未受阻轴没有继续");
                    var preview = FolderGeometry.For(header.Record, area.Scale);
                    Require(preview.Y + preview.Height == fixedBounds.Y + fixedBounds.Height && preview.Width == fixedBounds.Width + 30,
                        "真实角部缩放停在首次接触，另一轴继续");
                });
                await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "碰撞缩放未结束");
                await DesktopCheckSession.CaptureAsync(Path.Combine(evidence, "像素紧贴与首次接触.png"), () => [header], () => { });
                await Seed(record with { Expanded = true, Opacity = 0 });
                var original = Saved();
                var handle = header.ResizeHandles[ResizeEdges.Left | ResizeEdges.Top];
                await session.Input.HoldPointerAsync(DesktopInputTarget.For(runtime, header, handle), async hold =>
                {
                    await hold.MoveAsync(hold.Start - new Vector(24, 18));
                    await DesktopCheckSession.WaitAsync(() => header.Record != original, "刷新前未产生预览");
                    var preview = header.Record;
                    File.WriteAllText(Path.Combine(root, record.Name, "刷新.txt"), "普通目录刷新");
                    var refreshed = await runtime.RefreshDisplayEnvironmentAsync();
                    Require(refreshed?.Succeeded == true && runtime.Interacting && header.Record == preview
                        && header.Contents.Items.Items.Count == 2, "真实缩放期间目录刷新继续且不改变几何或视图");
                    ReleaseCapture();
                    await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "刷新后捕获丢失未取消");
                });
                await session.Input.HoldPointerAsync(DesktopInputTarget.For(runtime, header, handle), async hold =>
                {
                    await hold.MoveAsync(hold.Start - new Vector(24, 18));
                    await DesktopCheckSession.WaitAsync(() => header.Record != original, "捕获取消前未产生预览");
                    ReleaseCapture();
                    await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "捕获丢失未取消");
                    Require(Saved() == original && header.Record == original, "真实捕获丢失恢复整个原布局");
                });
                await session.Input.HoldPointerAsync(DesktopInputTarget.For(runtime, header, handle), async hold =>
                {
                    await hold.MoveAsync(hold.Start - new Vector(24, 18));
                    await DesktopCheckSession.WaitAsync(() => header.Record != original, "保存失败前未产生预览");
                    store.Fail = true;
                });
                await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "保存失败未结束手势");
                Require(Saved() == original && header.Record == original, "保存失败恢复正式状态与实际窗口");
                Bounds(original);
                IDesktopWorkspace restarted = new DesktopWorkspace(disk, new NoStartup());
                Require((await restarted.InitializeAsync(displays)).Succeeded && restarted.Snapshot.Folders.Single().Folder == original,
                    "重新读取配置保留失败前完整布局");
                Require(File.ReadAllBytes(Path.Combine(root, record.Name, "保留.bin")).SequenceEqual(new byte[] { 0, 42, 255 }), "内容原字节保留");
                File.AppendAllText(log, "环境限制：实际多屏、混合 DPI、负坐标及拔屏不由本机单屏结果冒充实测；业务模拟另记。\n");
                exit = 0;
            }
            catch (Exception error) { File.AppendAllText(log, "失败：" + error + "\n"); }
            finally
            {
                try { await session.RestoreAsync(); File.AppendAllText(log, "输入、窗口、桌面与光标恢复完成。\n"); }
                catch (Exception error) { exit = 1; File.AppendAllText(log, "恢复失败：" + error + "\n"); }
                app.Shutdown();
            }
        };
        app.Run(); return exit;
        void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); File.AppendAllText(log, "通过：" + message + "\n"); }
    }

    private sealed class NoStartup : IStartupRegistration
    {
        public string LaunchCommand => "几何隔离检查不注册自启";
        public string? ReadCommand() => null;
        public void WriteCommand(string? command) => throw new InvalidOperationException();
    }

    private sealed class GeometryStore(IWorkspaceStore inner) : IWorkspaceStore
    {
        internal int Saves;
        internal bool Fail;
        public StateRead Read() => inner.Read();
        public void Save(WorkspaceState state)
        { if (Fail) { Fail = false; throw new IOException("指定几何保存失败"); } inner.Save(state); Saves++; }
        public void RestoreBackup() => inner.RestoreBackup();
    }
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
}
