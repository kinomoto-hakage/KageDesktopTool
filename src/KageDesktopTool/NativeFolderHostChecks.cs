using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using Kage.Workspace;

namespace Kage.Desktop;

// 与生产调用方共用显示意图 seam，观察真实 HWND 和父子关系。
internal static class NativeFolderHostChecks
{
    internal static int Run()
    {
        using var session = new DesktopCheckSession("native-host");
        var evidence = DesktopCheckSession.EvidenceFor("folder-native-host");
        Directory.CreateDirectory(evidence);
        var log = Path.Combine(evidence, "01-host.txt");
        File.WriteAllText(log, "原生宿主显示意图与实时状态\n");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null; var exit = 1;
        session.Defer(() => runtime?.Dispose());
        app.Startup += async (_, _) =>
        {
            try
            {
                IDesktopWorkspace workspace = new DesktopWorkspace(new JsonWorkspaceStore(Path.Combine(session.DirectoryPath, "状态")), new NoStartup());
                await workspace.InitializeAsync(WindowsDesktop.Displays());
                await workspace.SelectRootAsync(Path.Combine(session.DirectoryPath, "内容"));
                await workspace.CreateFolderAsync("宿主显示意图");
                session.ShowDesktop(); runtime = new Runtime(workspace);
                var header = runtime.Headers.Values.Single();
                var native = header.NativeHost;
                var folder = workspace.Snapshot.Folders.Single();
                var bounds = FolderGeometry.For(folder.Folder, folder.DisplayScale);
                var intent = new NativeFolderDisplay(bounds.X, bounds.Y, bounds.Width, bounds.Height, folder.DisplayScale, true, false, 50, true);
                native.Display(intent);
                Require(native.ForegroundValid && native.Attached && !native.FrostedAttached
                    && WindowsDesktop.Attached(header.Handle, native.Host), "普通显示意图挂接真实 Explorer child");
                Require(native.OwnsInputWindow(header.Handle) && !native.OwnsInputWindow(IntPtr.Zero), "输入归属识别真实前景并拒绝空句柄");
                native.Display(intent with { Frosted = true });
                for (var attempt = 0; attempt < 30 && !native.FrostedAttached; attempt++)
                {
                    await Task.Delay(100);
                    native.Display(intent with { Frosted = true }, NativeFolderRefresh.Retry);
                }
                var background = native.Host;
                Require(native.FrostedAttached && native.OwnsInputWindow(background)
                    && WindowsDesktop.OwnedPopup(header.Handle, background)
                    && WindowsDesktop.GetAncestor(background, 1) == native.ActualParent
                    && !WindowsDesktop.Attached(header.Handle, background), "毛玻璃显示意图建立真实owned popup并统一输入归属");
                native.Display(intent with { Frosted = true, Visible = false });
                Require(native.Attached && !WindowsDesktop.IsWindowVisible(header.Handle)
                    && !WindowsDesktop.IsWindowVisible(background), "请求隐藏与实际挂接分别表达");
                native.Display(intent with { Frosted = true });
                Require(native.Host == background && WindowsDesktop.IsWindowVisible(header.Handle), "普通更新保留背景并恢复前景显示");
                new WindowInteropHelper(header).Owner = new WindowInteropHelper(runtime.Controller).Handle;
                Require(native.ForegroundValid && !native.Attached && !native.FrostedAttached
                    && native.Host == IntPtr.Zero && !native.OwnsInputWindow(background), "显示更新之间发生的真实脱离立即反映在查询中");
                native.Display(intent);
                Require(native.Attached && !native.FrostedAttached && !WindowsDesktop.IsWindow(background), "普通模式恢复释放旧背景而保留前景");
                native.Display(intent with { Frosted = true });
                background = native.Host;
                header.Close();
                Require(!native.ForegroundValid && !native.Attached && !native.FrostedAttached
                    && !WindowsDesktop.IsWindow(background) && !native.OwnsInputWindow(header.Handle), "常规关闭同步释放自有背景并清空实时归属");
                native.Dispose();
                Require(!native.Attached, "重复释放保持终结状态");
                exit = 0;
            }
            catch (Exception error) { File.AppendAllText(log, "失败：" + error + "\n"); }
            finally
            {
                try { await session.RestoreAsync(); }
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
}
