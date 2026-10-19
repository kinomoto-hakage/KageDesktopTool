using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Kage.Desktop;

internal static class DesktopKeyboardWindowsChecks
{
    internal static int Run()
    {
        var evidence = DesktopCheckSession.EvidenceFor("desktop-keyboard");
        var log = Path.Combine(evidence, "真实键盘.txt");
        File.WriteAllText(log, "同一手势 interface 的真实 Windows 按键、组合键与局部释放检查\n");
        var adapter = new FaultKeys();
        using var session = new DesktopCheckSession("desktop-keyboard", adapter, detail => File.AppendAllText(log, detail + "\n"));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Window? window = null, closing = null; var exit = 1;
        session.Defer(() => window?.Close()); session.Defer(() => closing?.Close());
        app.Startup += async (_, _) =>
        {
            try
            {
                var field = new TextBox { Text = "由场景准备焦点" };
                var button = new Button { Content = "真实键盘目标", Height = 65, Margin = new Thickness(20) };
                var panel = new StackPanel(); panel.Children.Add(field); panel.Children.Add(button);
                var area = SystemParameters.WorkArea;
                window = new Window { Title = "Kage 键盘隔离检查", Width = 420, Height = 230, Content = panel, Topmost = true,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = area.Left + 50, Top = area.Top + 50 };
                window.Show(); window.Activate(); field.Focus();
                // 后台检查进程的 Activate 可能被 Windows 拒绝；由场景真实点击准备前景与初始焦点。
                await session.Input.ClickAsync(DesktopInputTarget.For(null, window, field));
                var target = DesktopInputTarget.For(null, window, button);
                await session.Input.HoverAsync(target);
                Require(field.IsKeyboardFocused, "真实悬停保留颜色框对应的初始焦点");
                await session.Input.KeyAsync(target, 0x09);
                Require(button.IsKeyboardFocused && !adapter.IsDown(new(0x09)), "真实 Tab 经统一入口移动焦点且局部松开");
                var clicks = 0; button.Click += (_, _) => clicks++;
                await session.Input.KeyAsync(target, 0x20);
                Require(clicks == 1 && !adapter.IsDown(new(0x20)), "普通 Space 实际激活按钮一次，未重放");
                var combinations = 0;
                window.PreviewKeyDown += (_, e) =>
                {
                    if (e.Key == Key.F6 && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) combinations++;
                };
                await session.Input.KeyAsync(target, 0x75, 0x11, 0x10);
                Require(combinations == 1 && Released(0x11, 0x10, 0x75), "真实 Ctrl+Shift+F6 被窗口接收一次且全部松开");

                var error = await Failure(() => session.Input.HoldKeysAsync(target, [0x11, 0x10], () =>
                {
                    Require(adapter.IsDown(new(0x11)) && adapter.IsDown(new(0x10)), "持有回调观察到真实修饰键按住");
                    throw new IOException("修饰键中途场景异常");
                }));
                Require(error.ToString().Contains("中途场景异常") && Released(0x11, 0x10) && !session.Input.HasPendingInput,
                    "修饰键中途异常在会话恢复前局部松开");

                foreach (var after in new[] { false, true })
                {
                    adapter.FailDownKey = 0x10; adapter.FailAfterSend = after;
                    error = await Failure(() => session.Input.KeyAsync(target, 0x75, 0x11, 0x10));
                    adapter.FailDownKey = 0;
                    Require(error.ToString().Contains("部分发送异常") && Released(0x11, 0x10, 0x75)
                        && !session.Input.HasPendingInput && combinations == 1,
                        $"真实部分修饰键发送{(after ? "后" : "前")}异常清理，主键未发送且无重放");
                }

                adapter.Send(new(0x12), true); await Task.Delay(80);
                try
                {
                    error = await Failure(() => session.Input.KeyAsync(target, 0x75, 0x12));
                    Require(error.ToString().Contains("外部按住") && adapter.IsDown(new(0x12)), "真实外部 Alt 被拒绝且未代为松开");
                }
                finally { adapter.Send(new(0x12), false); await Task.Delay(100); }

                var closeButton = new Button { Content = "Alt+F4 关闭目标" };
                closing = new Window { Title = "Kage 关闭目标", Content = closeButton, Width = 280, Height = 150, Topmost = true,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = area.Left + 540, Top = area.Top + 80 };
                closing.Show(); closing.Activate(); closeButton.Focus();
                await session.Input.ClickAsync(DesktopInputTarget.For(null, closing, closeButton));
                error = await Failure(() => session.Input.KeyAsync(target, 0x73, 0x12));
                Require(error.ToString().Contains("失去活动焦点") && window.IsVisible && closing.IsVisible && Released(0x12, 0x73),
                    "旧目标仍可见但失去焦点时拒绝 Alt+F4，两个窗口均未误关");
                await session.Input.KeyAsync(DesktopInputTarget.For(null, closing, closeButton), 0x73, 0x12);
                await DesktopCheckSession.WaitAsync(() => !closing.IsVisible, "Alt+F4 未关闭隔离窗口");
                Require(Released(0x12, 0x73) && !session.Input.HasPendingInput,
                    "Alt+F4 目标实际关闭后局部松开，不重新命中旧窗口");

                window.Activate(); button.Focus();
                await session.Input.ClickAsync(target);
                adapter.FailReleaseKey = 0x11;
                error = await Failure(() => session.Input.HoldKeysAsync(target, [0x11, 0x10], () => throw new IOException("释放场景主因")));
                Require(error.ToString().Contains("释放场景主因") && error.ToString().Contains("指定按键释放异常")
                    && adapter.IsDown(new(0x11)) && Released(0x10) && session.Input.HasPendingInput,
                    "真实释放失败保留 Ctrl 与主因，其他修饰键仍局部松开");
                await Failure(() => session.Input.KeyAsync(target, 0x75));
                Require(adapter.IsDown(new(0x11)), "未清理按键责任拒绝新手势");
                var sceneObservedReleased = false;
                session.Defer(() => sceneObservedReleased = Released(0x11, 0x10, 0x12, 0x73, 0x75));
                adapter.FailReleaseKey = 0;
                await session.RestoreAsync(); await session.RestoreAsync();
                Require(sceneObservedReleased && !session.Input.HasPendingInput,
                    "会话优先松开真实残留按键，再恢复窗口和鼠标，重复恢复幂等");
                exit = 0;
            }
            catch (Exception error) { File.AppendAllText(log, "失败：" + error + "\n"); }
            finally
            {
                adapter.FailDownKey = adapter.FailReleaseKey = 0;
                try { await session.RestoreAsync(); File.AppendAllText(log, "恢复完成。\n"); }
                catch (Exception error) { exit = 1; File.AppendAllText(log, "恢复失败：" + error + "\n"); }
                app.Shutdown();
            }
        };
        app.Run(); return exit;
        bool Released(params int[] keys) => Array.TrueForAll(keys, key => !adapter.IsDown(new(key)));
        void Require(bool value, string message)
        { if (!value) throw new InvalidOperationException(message); File.AppendAllText(log, "通过：" + message + "\n"); }
    }

    private static async Task<Exception> Failure(Func<Task> action)
    { try { await action(); } catch (Exception error) { return error; } throw new InvalidOperationException("预期失败但手势成功。"); }

    private sealed class FaultKeys : IDesktopInputAdapter
    {
        private readonly WindowsDesktopInputAdapter windows = new();
        internal int FailDownKey, FailReleaseKey;
        internal bool FailAfterSend;
        public bool IsDown(DesktopInputCode code) => windows.IsDown(code);
        public void Move(Point point) => windows.Move(point);
        public void Send(DesktopInputCode code, bool down)
        {
            if (!down && code.VirtualKey == FailReleaseKey) throw new IOException("指定按键释放异常");
            if (down && code.VirtualKey == FailDownKey && !FailAfterSend) throw new IOException("指定部分发送异常");
            windows.Send(code, down);
            if (down && code.VirtualKey == FailDownKey) throw new IOException("指定部分发送异常");
        }
        public Task PauseAsync(int milliseconds) => windows.PauseAsync(milliseconds);
    }
}
