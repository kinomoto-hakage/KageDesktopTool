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
    internal static int Run()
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
                Directory.CreateDirectory(Path.Combine(root, record.Name));
                File.WriteAllBytes(Path.Combine(root, record.Name, "保留.bin"), [0, 42, 255]);
                var disk = new JsonWorkspaceStore(Path.Combine(session.DirectoryPath, "状态"));
                disk.Save(new WorkspaceState { Root = root, Folders = [record] });
                var store = new GeometryStore(disk);
                IDesktopWorkspace workspace = new DesktopWorkspace(store, new NoStartup());
                Require((await workspace.InitializeAsync(displays)).Succeeded, "隔离初始化");
                runtime = new Runtime(workspace); session.ShowDesktop(); await Task.Delay(500);
                var header = runtime.Headers[record.Id];
                FolderRecord Saved() => workspace.Snapshot.Folders.Single().Folder;
                async Task Seed(FolderRecord next)
                {
                    disk.Save(new WorkspaceState { Root = root, Folders = [next] });
                    Require((await workspace.InitializeAsync(displays)).Succeeded && Saved() == next, "夹具原位且无需恢复");
                    runtime.Render(); await Task.Delay(60); header.Surface.UpdateLayout();
                }
                void Bounds(FolderRecord expected)
                {
                    var actual = header.VisibleBounds;
                    var bounds = FolderGeometry.For(expected, area.Scale);
                    Require(actual.Left == bounds.X && actual.Top == bounds.Y && actual.Right == bounds.X + bounds.Width
                        && actual.Bottom == bounds.Y + bounds.Height, "实际绘制与业务物理边界一致");
                }
                foreach (var mode in new[] { "普通", "普通透明", "毛玻璃透明" })
                foreach (var direction in Enum.GetValues<HeaderPosition>())
                foreach (var expanded in new[] { false, true })
                {
                    foreach (var edge in header.ResizeHandles.Keys)
                    {
                        var initial = record with { HeaderPosition = direction, Expanded = expanded,
                            Frosted = mode == "毛玻璃透明", Opacity = mode == "普通" ? .68 : 0 };
                        await Seed(initial);
                        var thumb = header.ResizeHandles[edge];
                        var point = thumb.PointToScreen(new Point(thumb.ActualWidth / 2, thumb.ActualHeight / 2));
                        Require(header.InputHitTest(header.PointFromScreen(point)) is DependencyObject hit
                            && FolderHeader.FindParent<Thumb>(hit) == thumb, "边角命中属于自身，不落到按钮或邻居");
                        var before = FolderGeometry.For(initial, area.Scale);
                        var saves = store.Saves;
                        await session.Input.HoldPointerAsync(DesktopInputTarget.For(runtime, header, thumb), async hold =>
                        {
                            await DesktopCheckSession.WaitAsync(() => runtime.Interacting, "真实边缘按下未启动缩放");
                            var dx = edge.HasFlag(ResizeEdges.Left) ? -12 : edge.HasFlag(ResizeEdges.Right) ? 12 : 0;
                            var dy = edge.HasFlag(ResizeEdges.Top) ? -12 : edge.HasFlag(ResizeEdges.Bottom) ? 12 : 0;
                            await hold.MoveAsync(hold.Start + new Vector(dx, dy));
                            await DesktopCheckSession.WaitAsync(() => header.Record != initial, "真实缩放未产生预览");
                            Require(Saved() == initial && store.Saves == saves, "按住期间不写配置");
                        });
                        await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "真实松手未完成提交");
                        var after = FolderGeometry.For(Saved(), area.Scale);
                        Require(after.X == before.X - (edge.HasFlag(ResizeEdges.Left) ? 12 : 0)
                            && after.Y == before.Y - (edge.HasFlag(ResizeEdges.Top) ? 12 : 0)
                            && after.X + after.Width == before.X + before.Width + (edge.HasFlag(ResizeEdges.Right) ? 12 : 0)
                            && after.Y + after.Height == before.Y + before.Height + (edge.HasFlag(ResizeEdges.Bottom) ? 12 : 0),
                            $"真实固定边：{mode} {direction} 展开={expanded} {edge}；之前={before}；之后={after}；记录={Saved()}");
                        Require(store.Saves == saves + 1, "正常松手只写一次完整布局");
                        Bounds(Saved());
                    }
                    await DesktopCheckSession.CaptureAsync(Path.Combine(evidence, $"{mode}-{direction}-{expanded}.png"),
                        () => [header], session.ShowDesktop);
                }
                await Seed(record with { Expanded = true, Opacity = 0 });
                var original = Saved();
                var handle = header.ResizeHandles[ResizeEdges.Left | ResizeEdges.Top];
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
}
