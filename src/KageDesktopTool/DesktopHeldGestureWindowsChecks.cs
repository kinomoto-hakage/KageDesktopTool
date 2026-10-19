using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace Kage.Desktop;

internal static class DesktopHeldGestureWindowsChecks
{
    internal static int Run()
    {
        var log = Path.Combine(DesktopCheckSession.EvidenceFor("desktop-held-gestures"), "真实持有.txt");
        File.WriteAllText(log, "同一手势 interface 的真实 Windows 持有检查。\n");
        var adapter = new FaultInput();
        using var session = new DesktopCheckSession("desktop-held-gestures", adapter);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; var exit = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                var (window, button) = CreateWindow("真实持有目标");
                var target = DesktopInputTarget.For(null, window, button);
                DesktopPointerHold? escaped = null;
                var error = await Failure(() => session.Input.HoldPointerAsync(target, async hold =>
                {
                    escaped = hold;
                    Require(adapter.IsDown(DesktopInputCode.LeftButton), "持有回调实际观察左键按下");
                    await hold.MoveAsync(hold.Start + new Vector(10, 0));
                    throw new IOException("指定回调中断");
                }));
                Require(error.Message.Contains("回调中断"), "回调异常保留原始原因");
                Released("回调异常局部松开，尚未运行场景恢复");

                error = await Failure(() => session.Input.HoldPointerAsync(target, async hold =>
                {
                    adapter.FailMoveAfterSend = true;
                    await hold.MoveAsync(hold.Start + new Vector(10, 0));
                }));
                Require(error.Message.Contains("移动后故障"), "真实移动已生效后异常保留主因");
                Released("移动中异常在外层恢复前实际松开");

                await session.Input.HoldPointerAsync(target, async hold =>
                {
                    var moves = adapter.Moves;
                    await Failure(() => escaped!.MoveAsync(new Point(5, 5)));
                    await Failure(() => Task.Run(() => hold.MoveAsync(new Point(5, 5))));
                    await Failure(() => session.Input.ClickAsync(target));
                    Require(adapter.Moves == moves && adapter.IsDown(DesktopInputCode.LeftButton),
                        "旧对象、跨线程及竞争动作均未发送或松开当前真实输入");
                    await hold.MoveAsync(hold.Start + new Vector(8, 0));
                });
                Released("拒绝无效调用后合法持有仍配对完成");

                // 原生接收方不在 mouse-up 时执行 WPF 自有的捕获释放逻辑。
                var recipient = new CaptureRecipient(); session.Defer(recipient.Dispose);
                var recipientHandle = recipient.Handle;
                await session.Input.HoldPointerAsync(target, _ =>
                {
                    SetCapture(recipientHandle);
                    Require(GetCapture() == recipientHandle, "场景通过 Win32 真实转移捕获");
                    return Task.CompletedTask;
                });
                Released("真实捕获转移后仍局部松开本次左键");
                Require(GetCapture() == recipientHandle, "局部输入清理保留其他窗口的场景捕获");
                ReleaseCapture();

                error = await Failure(() => session.Input.HoldPointerAsync(target, _ =>
                {
                    SetCapture(recipientHandle);
                    throw new IOException("诊断：捕获转移后中断");
                }));
                var diagnostic = Diagnostic("诊断：捕获转移后中断");
                Require(error.Message.Contains("捕获转移后中断") && GetCapture() == recipientHandle
                    && diagnostic.Contains($"捕获HWND={recipientHandle}") && diagnostic.Contains("现场=当前落点="),
                    "真实转移捕获后的诊断记录当前接收HWND，局部释放保留场景捕获");
                Released("转移捕获中断后真实左键已局部释放");
                ReleaseCapture();

                await session.Input.HoldPointerAsync(target, _ => { window.Hide(); return Task.CompletedTask; });
                Released("持有目标隐藏后无需重建或重新命中旧目标即可松开");
                window.Show(); window.Activate();
                var oldHandle = new WindowInteropHelper(window).Handle;
                await session.Input.HoldPointerAsync(DesktopInputTarget.For(null, window, button), _ =>
                { window.Close(); return Task.CompletedTask; });
                Require(!WindowsDesktop.IsWindow(oldHandle), "持有期间目标 HWND 确实已销毁");
                Released("目标关闭及销毁后仍局部松开，不重放点击");

                (window, button) = CreateWindow("目标销毁诊断");
                oldHandle = new WindowInteropHelper(window).Handle;
                error = await Failure(() => session.Input.HoldPointerAsync(DesktopInputTarget.For(null, window, button), _ =>
                { window.Close(); throw new IOException("诊断：目标销毁后中断"); }));
                diagnostic = Diagnostic("诊断：目标销毁后中断");
                Require(error.Message.Contains("目标销毁后中断") && !WindowsDesktop.IsWindow(oldHandle)
                    && diagnostic.Contains($"目标HWND={oldHandle}；当前目标HWND=0；目标存活=False")
                    && diagnostic.Contains("现场=当前落点=") && !diagnostic.Contains("现场采集失败"),
                    "真实销毁目标后的诊断保留原HWND并如实标明当前零句柄与新命中，不访问旧控件坐标");
                Released("销毁目标的诊断不阻断局部释放");

                (window, button) = CreateWindow("后续合法业务目标");
                var menu = new ContextMenu(); menu.Items.Add(new MenuItem { Header = "合法保持打开的菜单" });
                session.Defer(() => menu.IsOpen = false);
                button.Click += (_, _) => { menu.PlacementTarget = button; menu.IsOpen = true; };
                await session.Input.ClickAsync(DesktopInputTarget.For(null, window, button));
                Require(menu.IsOpen, "松开后合法菜单仍活跃，手势结束不等待业务空闲");
                Released("合法菜单活跃时输入责任已完成");
                menu.IsOpen = false;

                adapter.FailRelease = true;
                error = await Failure(() => session.Input.HoldPointerAsync(DesktopInputTarget.For(null, window, button),
                    _ => throw new IOException("指定持有主因")));
                Require(error.ToString().Contains("持有主因") && error.ToString().Contains("释放故障")
                    && adapter.IsDown(DesktopInputCode.LeftButton) && session.Input.HasPendingInput,
                    "回调及释放同时失败保留原因与真实按住状态，兜底尚未执行");
                var beforeRefusal = adapter.Moves;
                await Failure(() => session.Input.ClickAsync(DesktopInputTarget.For(null, window, button)));
                Require(adapter.Moves == beforeRefusal, "真实待清理责任阻止新动作发送");
                var restoredAfterRelease = false;
                session.Defer(() => restoredAfterRelease = !adapter.IsDown(DesktopInputCode.LeftButton));
                adapter.FailRelease = false;
                await session.RestoreAsync();
                Require(restoredAfterRelease && !session.Input.HasPendingInput && !adapter.IsDown(DesktopInputCode.LeftButton),
                    "会话优先完成真实持有释放，再恢复场景资源");
                exit = 0;
            }
            catch (Exception error) { File.AppendAllText(log, "失败：" + error + "\n"); }
            finally
            {
                adapter.FailRelease = adapter.FailMoveAfterSend = false;
                try { await session.RestoreAsync(); File.AppendAllText(log, "恢复完成。\n"); }
                catch (Exception error) { exit = 1; File.AppendAllText(log, "恢复失败：" + error + "\n"); }
                app.Shutdown();
            }
        };
        app.Run(); return exit;

        (Window, Button) CreateWindow(string title, int offset = 40)
        {
            var button = new Button { Content = title, Margin = new Thickness(25) };
            var area = SystemParameters.WorkArea;
            var window = new Window { Title = "Kage 持有隔离检查", Width = 400, Height = 200, Content = button,
                Left = area.Left + offset, Top = area.Top + 40, Topmost = true, WindowStartupLocation = WindowStartupLocation.Manual };
            session.Defer(window.Close); session.Defer(() => ReleaseCapture());
            window.Show(); window.Activate(); return (window, button);
        }
        void Released(string message) => Require(!adapter.IsDown(DesktopInputCode.LeftButton) && !session.Input.HasPendingInput, message);
        string Diagnostic(string reason) => Directory.GetFiles(Path.GetDirectoryName(log)!, "gesture-*.txt")
            .Select(File.ReadAllText).Single(detail => detail.Contains(reason));
        void Require(bool value, string message)
        { if (!value) throw new InvalidOperationException(message); File.AppendAllText(log, "通过：" + message + "\n"); }
    }

    private static async Task<Exception> Failure(Func<Task> action)
    {
        try { await action(); } catch (Exception error) { return error; }
        throw new InvalidOperationException("预期失败，但手势成功。");
    }

    private sealed class FaultInput : IDesktopInputAdapter
    {
        private readonly WindowsDesktopInputAdapter windows = new();
        internal bool FailMoveAfterSend, FailRelease; internal int Moves;
        public bool IsDown(DesktopInputCode code) => windows.IsDown(code);
        public void Move(Point point)
        {
            Moves++; windows.Move(point);
            if (FailMoveAfterSend) { FailMoveAfterSend = false; throw new IOException("指定移动后故障"); }
        }
        public void Send(DesktopInputCode code, bool down)
        {
            if (!down && FailRelease) throw new IOException("指定释放故障");
            windows.Send(code, down);
        }
        public Task PauseAsync(int milliseconds) => windows.PauseAsync(milliseconds);
    }
    private sealed class CaptureRecipient : System.Windows.Forms.NativeWindow, IDisposable
    {
        internal CaptureRecipient() => CreateHandle(new System.Windows.Forms.CreateParams
        { Caption = "Kage 原生捕获隔离接收方", Style = unchecked((int)0x80000000), X = -32000, Y = -32000, Width = 1, Height = 1 });
        public void Dispose() => DestroyHandle();
    }
    [DllImport("user32.dll")] private static extern IntPtr SetCapture(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetCapture();
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
}
