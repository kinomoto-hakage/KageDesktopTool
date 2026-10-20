using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Kage.Desktop;

// 真实窗口边界及跨键盘／持有／中断恢复；所有输入仍经调用方使用的同一 interface。
internal static class DesktopGestureRecoveryWindowsChecks
{
    internal static int Run()
    {
        var evidence = DesktopCheckSession.EvidenceFor("desktop-gestures-recovery");
        var log = Path.Combine(evidence, "真实准备与联合恢复.txt");
        File.WriteAllText(log, "真实 Windows 准备边界与联合恢复；预期定向失败不代表自然平台故障。\n");
        var adapter = new FaultInput();
        WindowsDesktop.GetCursorPos(out var originalCursor);
        var failDiagnostic = false;
        using var session = new DesktopCheckSession("gesture-recovery", adapter, detail =>
        {
            File.AppendAllText(log, detail + "\n");
            if (failDiagnostic) throw new IOException("指定截图诊断故障");
        });
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Window? window = null, overlay = null; DispatcherTimer? moving = null; var exit = 1;
        session.Defer(() => window?.Close()); session.Defer(() => overlay?.Close());
        app.Startup += async (_, _) =>
        {
            try
            {
                var button = OpenTarget();
                var target = DesktopInputTarget.For(null, window!, button);
                // 真实点击取得前景；场景不能假定后台启动进程的 Activate 一定获准。
                await session.Input.ClickAsync(target);
                var clicks = 0; button.Click += (_, _) => clicks++;
                var foreground = GetForegroundWindow();
                File.AppendAllText(log, $"准备完成：目标={new WindowInteropHelper(window).Handle}，前景={foreground}，焦点={Keyboard.FocusedElement}。\n");
                Require(foreground == new WindowInteropHelper(window).Handle && window!.IsKeyboardFocusWithin,
                    "场景已准备真实前景窗口及键盘焦点");
                overlay = new Window { Title = "Kage 真实遮挡", Content = new Border { Background = Brushes.DarkRed },
                    Width = window!.Width, Height = window.Height, Left = window.Left, Top = window.Top,
                    WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Topmost = true, ShowActivated = false,
                    ShowInTaskbar = false };
                overlay.Show(); await Task.Delay(100);
                var beforeDown = adapter.Downs; var beforeMoves = adapter.Moves;
                WindowsDesktop.GetCursorPos(out var beforeCursor);
                var error = await Failure(() => session.Input.ClickAsync(target));
                Require(error.ToString().Contains("未稳定") && adapter.Downs == beforeDown && adapter.Moves == beforeMoves
                    && clicks == 0 && GetForegroundWindow() == foreground && SameCursor(beforeCursor),
                    "真实遮挡直到准备超时，零新增按下、不移动鼠标、不激活替代窗口");
                error = await Failure(() => session.Input.KeyAsync(target, 0x75));
                Require(error.ToString().Contains("未稳定") && adapter.Downs == beforeDown && adapter.Moves == beforeMoves
                    && GetForegroundWindow() == foreground, "真实遮挡同样阻止键盘发送，没有改点或改变焦点");
                DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, "01-真实遮挡.png"));
                overlay.Close(); overlay = null;

                // 目标保持可见但每 70ms 移动；不能以命中同一 HWND 代替落点稳定。
                var left = window.Left; var alternate = false;
                moving = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70) };
                moving.Tick += (_, _) => { alternate = !alternate; window.Left = left + (alternate ? 40 : 0); };
                moving.Start();
                try { error = await Failure(() => session.Input.ClickAsync(target)); }
                finally { moving.Stop(); window.Left = left; }
                Require(error.ToString().Contains("未稳定") && adapter.Downs == beforeDown && adapter.Moves == beforeMoves
                    && clicks == 0 && GetForegroundWindow() == foreground,
                    "真实布局持续变化直到准备超时，未向移动目标重试发送或激活窗口");

                // 准备已完成，定位后且实际按下前改变真实布局。
                adapter.AfterMove = () => window.Left += 110;
                error = await Failure(() => session.Input.ClickAsync(target));
                Require(error.ToString().Contains("落点已变化") && adapter.Downs == beforeDown
                    && adapter.Moves == beforeMoves + 1 && clicks == 0 && GetForegroundWindow() == foreground,
                    "实际定位后布局变化由发送前复核拒绝，只定位一次且不追踪改点");

                var oldHandle = new WindowInteropHelper(window).Handle;
                adapter.AfterMove = () => window.Close();
                error = await Failure(() => session.Input.ClickAsync(target));
                Require(error.ToString().Contains("目标已经失效") && !WindowsDesktop.IsWindow(oldHandle)
                    && adapter.Downs == beforeDown && clicks == 0,
                    "实际发送前目标 HWND 销毁后零新增按下，没有重建或替换目标");
                var closedForeground = GetForegroundWindow();
                beforeMoves = adapter.Moves;
                error = await Failure(() => session.Input.ClickAsync(target));
                Require(adapter.Downs == beforeDown && adapter.Moves == beforeMoves && GetForegroundWindow() == closedForeground,
                    "已经失效的旧目标在准备阶段拒绝，不定位或激活其他窗口");

                button = OpenTarget();
                target = DesktopInputTarget.For(null, window!, button);
                await session.Input.ClickAsync(target);
                var combinations = 0;
                window!.PreviewKeyDown += (_, e) =>
                { if (e.Key == Key.F6 && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) combinations++; };
                await session.Input.KeyAsync(target, 0x75, 0x11, 0x10);
                Require(combinations == 1 && Released(), "边界失败后真实组合键仍只接收一次且局部释放");

                error = await Failure(() => session.Input.HoldPointerAsync(target, async held =>
                {
                    Require(adapter.IsDown(DesktopInputCode.LeftButton), "联合持有时真实左键仍按住");
                    await Failure(session.RestoreAsync);
                    Require(window.IsVisible && adapter.IsDown(DesktopInputCode.LeftButton),
                        "活动持有内拒绝会话恢复，真实目标窗口与场景恢复栈仍存活");
                    var sends = adapter.Downs;
                    await Failure(() => session.Input.KeyAsync(target, 0x75));
                    Require(adapter.Downs == sends, "指针持有期间的独立键盘动作零新增按下");
                    await held.MoveAsync(held.Start + new Vector(12, 0));
                    throw new IOException("联合指针场景中断");
                }));
                Require(error.ToString().Contains("联合指针场景中断") && Released() && !session.Input.HasPendingInput,
                    "联合指针中断在外层恢复前实际局部松开，窗口仍可继续接受键盘");

                adapter.FailDownAfterSend = new(0x10);
                error = await Failure(() => session.Input.KeyAsync(target, 0x75, 0x11, 0x10));
                adapter.FailDownAfterSend = null;
                Require(error.ToString().Contains("部分发送后故障") && Released() && combinations == 1,
                    "指针中断后部分修饰键实际发送再失败，全部局部释放且主键未重放");

                failDiagnostic = true; adapter.FailRelease = new(0x11);
                var destroyed = new WindowInteropHelper(window).Handle;
                error = await Failure(() => session.Input.HoldKeysAsync(target, [0x11, 0x10], () =>
                {
                    Require(adapter.IsDown(new(0x11)) && adapter.IsDown(new(0x10)), "目标销毁前真实 Ctrl 与 Shift 均按住");
                    window.Close(); throw new IOException("联合目标销毁场景主因");
                }));
                File.AppendAllText(log, "预期联合错误：" + error + "\n");
                Require(error.ToString().Contains("联合目标销毁场景主因") && error.ToString().Contains("指定释放故障")
                    && error.ToString().Contains("指定截图诊断故障") && !WindowsDesktop.IsWindow(destroyed)
                    && adapter.IsDown(new(0x11)) && !adapter.IsDown(new(0x10)) && !adapter.IsDown(DesktopInputCode.LeftButton)
                    && session.Input.HasPendingInput, "目标真实销毁后仍尝试全部释放，主因与诊断保留，恢复前实查仅 Ctrl 遗留");
                var downs = adapter.Downs; var moves = adapter.Moves;
                await Failure(() => session.Input.ClickAsync(target));
                await Failure(() => session.Input.KeyAsync(target, 0x75));
                Require(adapter.Downs == downs && adapter.Moves == moves, "遗留键盘责任同时拒绝新指针与键盘动作，零定位与按下");

                // 最后一个目标已关闭且不再发送新手势；显露桌面也登记回原现场。
                session.ShowDesktop();
                var restoredResources = 0;
                session.Defer(() => { adapter.Events.Add("资源甲"); restoredResources++; throw new IOException("场景资源甲恢复故障"); });
                session.Defer(() => { adapter.Events.Add("资源乙"); restoredResources++; throw new IOException("场景资源乙恢复故障"); });
                var eventStart = adapter.Events.Count;
                var restoreError = await Failure(session.RestoreAsync);
                File.AppendAllText(log, "预期聚合恢复错误：" + restoreError + "\n");
                Require(restoreError.ToString().Contains("指定释放故障") && restoreError.ToString().Contains("场景资源甲恢复故障")
                    && restoreError.ToString().Contains("场景资源乙恢复故障") && restoredResources == 2
                    && adapter.Events[eventStart] == "17↑" && SameCursor(originalCursor)
                    && adapter.IsDown(new(0x11)), "输入兜底先尝试，真实释放失败仍执行全部资源、桌面与鼠标恢复并聚合错误");
                failDiagnostic = false; adapter.FailRelease = null;
                var sendCount = adapter.Sends;
                await session.RestoreAsync();
                Require(Released() && !session.Input.HasPendingInput && adapter.Sends == sendCount + 1,
                    "下一次会话恢复仅重试未完成 Ctrl，实际松开且不重放其他输入");
                sendCount = adapter.Sends; moves = adapter.Moves;
                await session.RestoreAsync(); await Failure(() => session.Input.ClickAsync(target));
                Require(adapter.Sends == sendCount && adapter.Moves == moves && restoredResources == 2 && SameCursor(originalCursor),
                    "重复恢复幂等、成功资源不重跑、已结束会话无新增输入，鼠标返回原位");
                File.AppendAllText(log, "完整现场恢复完成；预期失败均在外层恢复之前观察局部状态。\n");
                exit = 0;
            }
            catch (Exception error) { File.AppendAllText(log, "失败：" + error + "\n"); }
            finally
            {
                moving?.Stop(); adapter.AfterMove = null; adapter.FailDownAfterSend = adapter.FailRelease = null; failDiagnostic = false;
                try { await session.RestoreAsync(); File.AppendAllText(log, "最终恢复完成。\n"); }
                catch (Exception error) { exit = 1; File.AppendAllText(log, "恢复失败：" + error + "\n"); }
                app.Shutdown();
            }
        };
        app.Run(); return exit;

        Button OpenTarget()
        {
            var button = new Button { Content = "真实准备与恢复目标", Height = 64, Margin = new Thickness(20) };
            var field = new TextBox { Text = "场景准备焦点" };
            var panel = new StackPanel(); panel.Children.Add(field); panel.Children.Add(button);
            var area = SystemParameters.WorkArea;
            window = new Window { Title = "Kage 联合恢复隔离检查", Width = 440, Height = 230, Content = panel, Topmost = true,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = area.Left + 50, Top = area.Top + 50 };
            window.Show(); window.Activate(); field.Focus(); return button;
        }
        bool Released() => !adapter.IsDown(DesktopInputCode.LeftButton) && !adapter.IsDown(new(0x11))
            && !adapter.IsDown(new(0x10)) && !adapter.IsDown(new(0x75));
        bool SameCursor(WindowsDesktop.POINT expected) => WindowsDesktop.GetCursorPos(out var cursor)
            && cursor.X == expected.X && cursor.Y == expected.Y;
        void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); File.AppendAllText(log, "通过：" + message + "\n"); }
    }

    private static async Task<Exception> Failure(Func<Task> action)
    { try { await action(); } catch (Exception error) { return error; } throw new InvalidOperationException("预期失败但手势成功。"); }

    private sealed class FaultInput : IDesktopInputAdapter
    {
        private readonly WindowsDesktopInputAdapter windows = new();
        internal Action? AfterMove;
        internal DesktopInputCode? FailDownAfterSend, FailRelease;
        internal int Downs, Moves, Sends;
        internal readonly List<string> Events = [];
        public bool IsDown(DesktopInputCode code) => windows.IsDown(code);
        public void Move(Point point)
        { Moves++; windows.Move(point); var action = AfterMove; AfterMove = null; action?.Invoke(); }
        public void Send(DesktopInputCode code, bool down)
        {
            Sends++; Events.Add(code.VirtualKey + (down ? "↓" : "↑"));
            if (!down && code == FailRelease) throw new IOException("指定释放故障");
            windows.Send(code, down);
            if (down) { Downs++; if (code == FailDownAfterSend) throw new IOException("指定部分发送后故障"); }
        }
        public Task PauseAsync(int milliseconds) => windows.PauseAsync(milliseconds);
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
}
