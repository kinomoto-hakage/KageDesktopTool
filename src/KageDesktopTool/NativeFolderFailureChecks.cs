using System;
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

// 定向拒绝一个原生步骤后，仍通过生产 seam 观察真实窗口、内容和恢复。
internal static class NativeFolderFailureChecks
{
    internal static int Run()
    {
        using var session = new DesktopCheckSession("native-host-failure");
        var log = Path.Combine(DesktopCheckSession.EvidenceFor("folder-native-host"), "02-failures.txt");
        File.WriteAllText(log, "原生中途失败与真实降级恢复\n");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null; Window? background = null; var exit = 1;
        session.Defer(() => background?.Close());
        session.Defer(() => runtime?.Dispose());
        session.Defer(() => { ReleaseCapture(); mouse_event(4, 0, 0, 0, UIntPtr.Zero); WindowsDesktop.keybd_event(0x1b, 0, 2, UIntPtr.Zero); });
        app.Startup += async (_, _) =>
        {
            try
            {
                var displays = WindowsDesktop.Displays(); var area = displays.OrderByDescending(a => a.Width * a.Height).First();
                File.AppendAllText(log, $"环境 {Environment.OSVersion}；{string.Join("；", displays.Select(d => d.ToString()))}\n");
                var root = Path.Combine(session.DirectoryPath, "内容"); Directory.CreateDirectory(root);
                var records = DesktopCheckSession.PlaceRecords([
                    new FolderRecord(Guid.NewGuid(), "失败恢复", HeaderWidth: 300, BodyHeight: 180, Expanded: true, Opacity: 0, Frosted: true),
                    new FolderRecord(Guid.NewGuid(), "共享来源对照", HeaderWidth: 300, BodyHeight: 180, Expanded: true, Opacity: 0, Frosted: true)
                ], area, new Rect(area.X, area.Y, 0, 0));
                foreach (var record in records)
                {
                    var path = Path.Combine(root, record.Name); Directory.CreateDirectory(path);
                    File.WriteAllText(Path.Combine(path, ".kage-folder-id"), record.Id.ToString("N"));
                }
                var file = Path.Combine(root, records[0].Name, "保留.bin"); File.WriteAllBytes(file, [0, 42, 255]);
                var disk = new JsonWorkspaceStore(Path.Combine(session.DirectoryPath, "状态"));
                disk.Save(new WorkspaceState { Root = root, Folders = records });
                IDesktopWorkspace workspace = new DesktopWorkspace(disk, new NoStartup());
                await workspace.InitializeAsync(displays);
                session.ShowDesktop();
                var canvas = new Canvas { Background = Brushes.DarkBlue };
                background = new Window { WindowStyle = WindowStyle.None, ShowActivated = false, ShowInTaskbar = false,
                    Content = canvas, Width = area.Width / area.Scale, Height = area.Height / area.Scale };
                background.Show(); var wall = new WindowInteropHelper(background).Handle;
                var desktop = WindowsDesktop.Attach(wall); WindowsDesktop.Position(wall, desktop, area.X, area.Y, area.Width, area.Height);
                runtime = new Runtime(workspace);
                var header = runtime.Headers[records[0].Id];
                var other = runtime.Headers[records[1].Id];
                await DesktopCheckSession.WaitAsync(() => runtime.Headers.Values.All(h => h.FrostedVisible), "初始真实背景未就绪");
                var otherHost = other.Host;
                var native = header.NativeHost;
                var item = workspace.Snapshot.Folders.First();
                var bounds = FolderGeometry.For(item.Folder, item.DisplayScale);
                var intent = new NativeFolderDisplay(bounds.X, bounds.Y, bounds.Width, bounds.Height, item.DisplayScale, true, true, 50, true);
                using (var failure = NativeFolderFailures.Inject(native, NativeFolderFailure.BeforeCreate))
                {
                    native.Display(intent, NativeFolderRefresh.Recreate);
                    Require(failure.Hits == 1 && native.ForegroundValid && native.Attached && !native.FrostedAttached
                        && WindowsDesktop.GetParent(header.Handle) == WindowsDesktop.Host(), "创建前失败降级到真实 Explorer 并保留有效前景");
                    native.Display(intent);
                    Require(failure.Hits == 1, "普通几何更新不清除背景失败抑制");
                }
                for (var i = 0; i < 30 && !native.FrostedAttached; i++)
                { native.Display(intent, NativeFolderRefresh.Retry); await Task.Delay(100); }
                Require(native.FrostedAttached && WindowsDesktop.GetParent(header.Handle) == native.Host,
                    "解除失败后允许重试恢复真实背景父子关系");
                await Healthy("BeforeCreate");
                foreach (var point in new[] { NativeFolderFailure.AfterWindow, NativeFolderFailure.AfterSource })
                {
                    using (var failure = NativeFolderFailures.Inject(native, point))
                    {
                        native.Display(intent, NativeFolderRefresh.Recreate);
                        Require(failure.Hits == 1 && failure.Windows.Count == 1 && failure.Windows.All(w => !WindowsDesktop.IsWindow(w))
                            && native.ForegroundValid && native.Attached && !native.FrostedAttached,
                            point + "：取得真实资源后失败，候选窗口释放且前景安全降级");
                    }
                    native.Display(intent, NativeFolderRefresh.Retry);
                    Require(native.FrostedAttached, point + "：候选释放后可以重新取得共享来源并恢复");
                    await Healthy(point.ToString());
                }
                foreach (var point in new[] { NativeFolderFailure.AttachForeground, NativeFolderFailure.OleInitialize, NativeFolderFailure.RegisterDrop })
                {
                    using (var failure = NativeFolderFailures.Inject(native, point))
                    {
                        native.Display(intent, NativeFolderRefresh.Recreate);
                        Require(failure.Hits == 1 && failure.Windows.Count == 1 && failure.Windows.All(w => !WindowsDesktop.IsWindow(w))
                            && native.ForegroundValid && native.Attached && !native.FrostedAttached
                            && WindowsDesktop.GetParent(header.Handle) == WindowsDesktop.Host(),
                            point + "：部分挂接或 OLE 失败候选安全释放，前景重新挂回 Explorer");
                    }
                    native.Display(intent, NativeFolderRefresh.Retry);
                    Require(native.FrostedAttached, point + "：解除失败后恢复真实父子关系及输入归属");
                    await Healthy(point.ToString());
                }
                foreach (var points in new[] { new[] { NativeFolderFailure.PositionBackground }, new[] { NativeFolderFailure.PositionForeground },
                    new[] { NativeFolderFailure.PositionForeground, NativeFolderFailure.PositionFallback } })
                {
                    using (var failure = NativeFolderFailures.Inject(native, points))
                    {
                        var old = native.Host;
                        native.Display(intent);
                        var hidden = points.Length == 2;
                        Require(failure.Hits == points.Length && native.ForegroundValid && !native.FrostedAttached && !WindowsDesktop.IsWindow(old)
                            && (hidden ? !native.Attached && !WindowsDesktop.IsWindowVisible(header.Handle)
                                : native.Attached && WindowsDesktop.GetParent(header.Handle) == WindowsDesktop.Host()),
                            string.Join("/", points) + "：定位失败安全降级，普通回退仍失败则隐藏");
                    }
                    native.Display(intent, NativeFolderRefresh.Retry);
                    Require(native.FrostedAttached && WindowsDesktop.IsWindowVisible(header.Handle), "定位故障解除后恢复背景与前景可见性");
                    await Healthy(string.Join("-", points));
                }
                using (var failure = NativeFolderFailures.Inject(native, NativeFolderFailure.PositionForeground,
                    NativeFolderFailure.PositionFallback, NativeFolderFailure.BeforeCreate))
                {
                    native.Display(intent);
                    Require(failure.Hits == 2 && !native.Attached, "双重定位失败后实际隐藏并清空可用宿主");
                    native.Display(intent);
                    Require(failure.Hits == 4 && !native.FrostedAttached,
                        "隐藏后重复普通几何仍可重试普通定位，但不再次尝试创建失败背景");
                }
                native.Display(intent, NativeFolderRefresh.Retry);
                Require(native.FrostedAttached, "显式允许重试后可以再次建立毛玻璃背景");
                using (NativeFolderFailures.Inject(native, NativeFolderFailure.PositionForeground, NativeFolderFailure.PositionFallback))
                    native.Display(intent);
                native.Display(intent with { Frosted = false });
                native.Display(intent);
                Require(native.FrostedAttached, "隐藏后显式关闭再开启效果不保留失败标志");
                using (NativeFolderFailures.Inject(native, NativeFolderFailure.BeforeCreate))
                    native.Display(intent, NativeFolderRefresh.Recreate);
                WindowsDesktop.SetParent(header.Handle, new WindowInteropHelper(runtime.Controller).Handle);
                native.Display(intent);
                native.Display(intent with { Frosted = false }); native.Display(intent);
                Require(native.FrostedAttached, "失败后外部实际脱离再重挂清除失败标志，效果开关继续可用");

                // 正式布局与草稿独立；恢复机会必须采用当前有效草稿而非磁盘记录。
                var formal = workspace.Snapshot.Folders.First().Folder;
                var originalJson = File.ReadAllBytes(Path.Combine(session.DirectoryPath, "状态", "workspace.json"));
                var dialog = runtime.CreateAppearance(header.FolderId)!;
                dialog.Interaction.SetFrostedStrength(25); dialog.Interaction.SetHeaderHeight(64);
                runtime.PreviewAppearance(dialog.Interaction);
                using (NativeFolderFailures.Inject(native, NativeFolderFailure.RegisterDrop))
                    runtime.RefreshFrostedEnvironment(recreateBackdrop: true);
                Require(!native.FrostedAttached && header.Record.FrostedStrength == 25, "OLE 失败期间保留当前未应用草稿");
                runtime.RefreshFrostedEnvironment();
                var draftBounds = FolderGeometry.For(dialog.Interaction.Draft, item.DisplayScale);
                Require(native.FrostedAttached && header.Record == dialog.Interaction.Draft
                    && header.TryGetVisibleBounds(out var draftRect) && draftRect.Left == draftBounds.X
                    && draftRect.Top == draftBounds.Y && draftRect.Bottom - draftRect.Top == draftBounds.Height
                    && workspace.Snapshot.Folders.First().Folder == formal
                    && File.ReadAllBytes(Path.Combine(session.DirectoryPath, "状态", "workspace.json")).SequenceEqual(originalJson),
                    "现有环境恢复机会使用最新25%及几何草稿，正式记录和磁盘不提前保存");
                dialog.Close(); runtime.Render();
                Require(header.Record == formal, "关闭未应用草稿恢复正式状态");

                var start = await DesktopCheckSession.InputPointAsync(runtime, header, header.HeaderDivider, new Point(20, 1));
                var feedback = runtime.Feedback.Entries.Count(e => e.Title == "Folder 布局");
                var capturedOriginal = workspace.Snapshot.Folders.First().Folder;
                SetCursorPos((int)start.X, (int)start.Y); mouse_event(2, 0, 0, 0, UIntPtr.Zero);
                await DesktopCheckSession.WaitAsync(() => runtime.Interacting && native.OwnsInputWindow(GetCapture()), "真实按下未取得背景捕获");
                SetCursorPos((int)start.X, (int)start.Y + 12); await Task.Delay(150);
                using (NativeFolderFailures.Inject(native, NativeFolderFailure.PositionBackground))
                    native.Display(intent);
                mouse_event(4, 0, 0, 0, UIntPtr.Zero);
                await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "故障回退后捕获未结束");
                await Task.Delay(200);
                Require(runtime.Feedback.Entries.Count(e => e.Title == "Folder 布局") == feedback
                    && workspace.Snapshot.Folders.First().Folder == capturedOriginal,
                    "定位失败释放实际捕获背景并取消整个预览，不提交几何");
                runtime.RefreshFrostedEnvironment();
                var beforeEscape = workspace.Snapshot.Folders.First().Folder;
                start = await DesktopCheckSession.InputPointAsync(runtime, header, header.HeaderDivider, new Point(20, 1));
                SetCursorPos((int)start.X, (int)start.Y); mouse_event(2, 0, 0, 0, UIntPtr.Zero);
                await DesktopCheckSession.WaitAsync(() => runtime.Interacting, "恢复后真实缩放未开始");
                SetCursorPos((int)start.X, (int)start.Y + 12); await Task.Delay(120);
                WindowsDesktop.keybd_event(0x1b, 0, 0, UIntPtr.Zero);
                await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "恢复后 Esc 未取消布局");
                WindowsDesktop.keybd_event(0x1b, 0, 2, UIntPtr.Zero);
                mouse_event(4, 0, 0, 0, UIntPtr.Zero);
                await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "恢复后 Esc 未取消布局");
                Require(workspace.Snapshot.Folders.First().Folder == beforeEscape, "故障恢复后真实 Esc 取消仍保持正式布局");
                Require(workspace.Snapshot.Root == root && Directory.Exists(item.ActualPath)
                    && File.ReadAllBytes(file).SequenceEqual(new byte[] { 0, 42, 255 }), "故障、隐藏和恢复保持根目录、实际目录入口和内容字节");
                exit = 0;

                async Task Healthy(string name)
                {
                    Require(other.Host == otherHost && WindowsDesktop.IsWindow(otherHost) && other.FrostedVisible,
                        name + "：其他 Folder 背景与共享来源保持有效");
                    var wasExpanded = header.Record.Expanded;
                    await Toggle(!wasExpanded); await Toggle(wasExpanded);
                    await DesktopCheckSession.CaptureAsync(Path.Combine(Path.GetDirectoryName(log)!, name + "-蓝.png"), () => [header, other], () => { });
                    var firstPoint = new Point(bounds.X + bounds.Width - 45, bounds.Y + bounds.Height - 45);
                    var otherBounds = FolderGeometry.For(other.Record, workspace.Snapshot.Folders.Last().DisplayScale);
                    var otherPoint = new Point(otherBounds.X + otherBounds.Width - 45, otherBounds.Y + otherBounds.Height - 45);
                    var blue = new[] { DesktopCheckSession.Pixel(firstPoint), DesktopCheckSession.Pixel(otherPoint) };
                    canvas.Background = Brushes.DarkGreen; await Task.Delay(450);
                    var green = new[] { DesktopCheckSession.Pixel(firstPoint), DesktopCheckSession.Pixel(otherPoint) };
                    Require(DesktopCheckSession.FollowsBlueToGreen(blue, green), name + "：恢复实例与共享来源对照均跟随真实后方蓝变绿物理像素");
                    await DesktopCheckSession.CaptureAsync(Path.Combine(Path.GetDirectoryName(log)!, name + "-绿.png"), () => [header, other], () => { });
                    canvas.Background = Brushes.DarkBlue; await Task.Delay(250);
                    Require(workspace.Snapshot.Root == root && workspace.Snapshot.Folders.First().Folder == records[0]
                        && File.ReadAllBytes(file).SequenceEqual(new byte[] { 0, 42, 255 }), name + "：真实输入后正式记录和内容字节保持有效");
                }
                async Task Toggle(bool expanded)
                {
                    var point = await DesktopCheckSession.InputPointAsync(runtime, header, header.ExpandButton,
                        new Point(header.ExpandButton.ActualWidth / 2, header.ExpandButton.ActualHeight / 2));
                    SetCursorPos((int)point.X, (int)point.Y); mouse_event(2, 0, 0, 0, UIntPtr.Zero); mouse_event(4, 0, 0, 0, UIntPtr.Zero);
                    await DesktopCheckSession.WaitAsync(() => header.Record.Expanded == expanded, "恢复后真实展开／折叠未生效");
                }
            }
            catch (Exception error) { File.AppendAllText(log, "失败：" + error + "\n"); }
            finally
            {
                try { await session.RestoreAsync(); File.AppendAllText(log, "恢复完成：隔离窗口与鼠标、桌面现场\n"); }
                catch (Exception error) { exit = 1; File.AppendAllText(log, "恢复失败：" + error + "\n"); }
                finally { app.Shutdown(); }
            }
        };
        app.Run(); return exit;
        void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); File.AppendAllText(log, "通过：" + message + "\n"); }
    }
    private sealed class NoStartup : IStartupRegistration
    { public string LaunchCommand => "隔离检查不注册自启"; public string? ReadCommand() => null; public void WriteCommand(string? command) => throw new InvalidOperationException(); }
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);
    [DllImport("user32.dll")] private static extern IntPtr GetCapture();
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
}
