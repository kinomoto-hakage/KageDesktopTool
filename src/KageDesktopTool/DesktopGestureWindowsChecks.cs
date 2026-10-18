using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Kage.Desktop;

internal static class DesktopGestureWindowsChecks
{
    internal static int Run()
    {
        var evidence = DesktopCheckSession.EvidenceFor("desktop-gestures");
        var log = Path.Combine(evidence, "真实指针.txt"); File.WriteAllText(log, "统一手势 interface 的真实 Windows 指针检查\n");
        var adapter = new FaultInput();
        using var session = new DesktopCheckSession("desktop-gestures", adapter);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Window? window = null; var exit = 1;
        session.Defer(() => window?.Close());
        app.Startup += async (_, _) =>
        {
            try
            {
                var panel = new StackPanel(); var field = new TextBox { Text = "场景准备的焦点" };
                var button = new Button { Content = "真实指针目标", Height = 60, Margin = new Thickness(20) };
                panel.Children.Add(field); panel.Children.Add(button);
                var area = SystemParameters.WorkArea;
                window = new Window { Title = "Kage 输入隔离检查", Width = 420, Height = 220, Content = panel,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = area.Left + 40, Top = area.Top + 40, Topmost = true };
                window.Show(); window.Activate(); field.Focus();
                var target = DesktopInputTarget.For(null, window, button);
                var clicks = 0; button.Click += (_, _) => clicks++;
                await session.Input.HoverAsync(target);
                Require(field.IsKeyboardFocused && !adapter.IsDown(DesktopInputCode.LeftButton), "真实悬停不按下且保留场景焦点");
                await session.Input.ClickAsync(target);
                Require(clicks == 1 && !adapter.IsDown(DesktopInputCode.LeftButton), "真实点击命中按钮且松开");

                adapter.FailDownAfterSend = true;
                var error = await Failure(() => session.Input.ClickAsync(target));
                adapter.FailDownAfterSend = false;
                Require(error.ToString().Contains("指定按下后异常") && !adapter.IsDown(DesktopInputCode.LeftButton)
                    && !session.Input.HasPendingInput, "真实按下后异常已局部释放，尚未运行会话恢复");

                error = await Failure(() => session.Input.HoldPointerAsync(target, async hold =>
                {
                    Require(adapter.IsDown(DesktopInputCode.LeftButton), "持有回调观察到真实左键按住");
                    adapter.FailNextMove = true; await hold.MoveAsync(hold.Start + new Vector(20, 0));
                }));
                Require(error.ToString().Contains("指定移动异常") && !adapter.IsDown(DesktopInputCode.LeftButton)
                    && !session.Input.HasPendingInput, "真实移动中异常已在外层恢复前松开");

                adapter.Send(DesktopInputCode.LeftButton, true); await Task.Delay(80);
                try
                {
                    error = await Failure(() => session.Input.ClickAsync(target));
                    Require(error.ToString().Contains("外部按住") && adapter.IsDown(DesktopInputCode.LeftButton), "外部已按住的真实左键被拒绝且未由 module 松开");
                }
                finally { adapter.Send(DesktopInputCode.LeftButton, false); await Task.Delay(80); }

                adapter.FailRelease = true;
                error = await Failure(() => session.Input.ClickAsync(target));
                Require(error.ToString().Contains("指定释放异常") && adapter.IsDown(DesktopInputCode.LeftButton)
                    && session.Input.HasPendingInput, "释放失败保留真实按住状态与待清理责任");
                var recoveredBeforeScene = false;
                session.Defer(() => { recoveredBeforeScene = !adapter.IsDown(DesktopInputCode.LeftButton); });
                adapter.FailRelease = false;
                await session.RestoreAsync();
                Require(recoveredBeforeScene && !session.Input.HasPendingInput && !adapter.IsDown(DesktopInputCode.LeftButton), "会话优先松开真实输入后才恢复场景窗口与鼠标");
                exit = 0;
            }
            catch (Exception error) { File.AppendAllText(log, "失败：" + error + "\n"); }
            finally
            {
                adapter.FailDownAfterSend = adapter.FailNextMove = adapter.FailRelease = false;
                try { await session.RestoreAsync(); File.AppendAllText(log, "恢复完成。\n"); }
                catch (Exception error) { exit = 1; File.AppendAllText(log, "恢复失败：" + error + "\n"); }
                app.Shutdown();
            }
        };
        app.Run(); return exit;
        void Require(bool value, string message)
        { if (!value) throw new InvalidOperationException(message); File.AppendAllText(log, "通过：" + message + "\n"); }
    }

    private static async Task<Exception> Failure(Func<Task> action)
    {
        try { await action(); }
        catch (Exception error) { return error; }
        throw new InvalidOperationException("预期定向失败，但手势成功。");
    }

    private sealed class FaultInput : IDesktopInputAdapter
    {
        private readonly WindowsDesktopInputAdapter windows = new();
        internal bool FailDownAfterSend, FailNextMove, FailRelease;
        public bool IsDown(DesktopInputCode code) => windows.IsDown(code);
        public void Move(Point point)
        {
            if (FailNextMove) { FailNextMove = false; throw new IOException("指定移动异常"); }
            windows.Move(point);
        }
        public void Send(DesktopInputCode code, bool down)
        {
            if (!down && FailRelease) throw new IOException("指定释放异常");
            windows.Send(code, down);
            if (down && FailDownAfterSend) throw new IOException("指定按下后异常");
        }
        public Task PauseAsync(int milliseconds) => windows.PauseAsync(milliseconds);
    }
}
