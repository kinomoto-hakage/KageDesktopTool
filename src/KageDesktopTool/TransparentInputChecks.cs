using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Kage.Workspace;

namespace Kage.Desktop;

// 完全透明普通样式的留白必须收到真实系统输入；不增加颜色 alpha。
internal static class TransparentInputChecks
{
    internal static int Run()
    {
        using var session = new DesktopCheckSession("transparent-input");
        var evidence = DesktopCheckSession.EvidenceFor("transparent-input");
        var log = Path.Combine(evidence, "透明输入.txt");
        File.WriteAllText(log, "普通样式、完全透明、真实留白输入\n");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null;
        var exit = 1;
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
                        Expanded: true, Opacity: 0, Frosted: false)
                ], area, Rect.Empty)[0];
                var content = Path.Combine(root, folder.Name); Directory.CreateDirectory(content);
                File.WriteAllText(Path.Combine(content, ".kage-folder-id"), folder.Id.ToString("N"));
                var disk = new JsonWorkspaceStore(Path.Combine(session.DirectoryPath, "状态"));
                disk.Save(new WorkspaceState { Root = root, Folders = [folder] });
                IDesktopWorkspace workspace = new DesktopWorkspace(disk, new NoStartup());
                Require((await workspace.InitializeAsync(displays)).Succeeded, "隔离工作区初始化");
                session.ShowDesktop(); runtime = new Runtime(workspace);
                var header = runtime.Headers[folder.Id];
                await Task.Delay(450); header.UpdateLayout();
                Require(!header.FrostedVisible && ((SolidColorBrush)header.Surface.Background).Color.A == 0,
                    "普通模式没有材质且背景着色 alpha 为零");
                var offset = new Point(header.HeaderInput.ActualWidth / 2, 4);
                var point = header.HeaderInput.PointToScreen(offset);
                var hit = WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)point.X, Y = (int)point.Y });
                File.AppendAllText(log, $"留白位置={point}；前景={header.Handle}；背景={header.NativeHost.Background}；实际命中={hit}；环境={Environment.OSVersion}；比例={area.Scale}\n");
                DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, "普通完全透明留白.png"));
                Require(header.OwnsInputWindow(hit), "普通完全透明头部留白由当前 Folder 命中");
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
                Require(((SolidColorBrush)header.Surface.Background).Color.A == 0 && !header.FrostedVisible,
                    "输入后仍为普通模式与零着色 alpha");
                exit = 0;
            }
            catch (Exception error) { File.AppendAllText(log, "失败：" + error + "\n"); }
            finally
            {
                try
                {
                    await session.RestoreAsync();
                    Require(!session.Input.HasPendingInput && (WindowsDesktop.GetAsyncKeyState(1) & 0x8000) == 0,
                        "输入责任与左键已释放");
                    File.AppendAllText(log, "恢复完成：运行时、隔离窗口、桌面与输入。\n");
                }
                catch (Exception error) { exit = 1; File.AppendAllText(log, "恢复失败：" + error + "\n"); }
                app.Shutdown();
            }
        };
        app.Run(); return exit;
        void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); File.AppendAllText(log, "通过：" + message + "\n"); }
    }

    private sealed class NoStartup : IStartupRegistration
    { public string LaunchCommand => "隔离检查不注册自启"; public string? ReadCommand() => null; public void WriteCommand(string? command) => throw new InvalidOperationException(); }
}
