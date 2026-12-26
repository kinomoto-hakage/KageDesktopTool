using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Kage.Desktop;

// 所有便捷操作与持有操作共享这一个检查侧 seam。
internal interface IDesktopCheckGestures
{
    bool HasPendingInput { get; }
    Task HoverAsync(DesktopInputTarget target);
    Task ClickAsync(DesktopInputTarget target, params int[] modifiers);
    Task RightClickAsync(DesktopInputTarget target);
    Task DoubleClickAsync(DesktopInputTarget target, int maximumIntervalMilliseconds);
    Task HoldPointerAsync(DesktopInputTarget target, Func<DesktopPointerHold, Task> action);
    Task HoldRightButtonAsync(DesktopInputTarget target, Func<DesktopPointerHold, Task> action);
    Task KeyAsync(DesktopInputTarget target, int key, params int[] modifiers);
    Task HoldKeysAsync(DesktopInputTarget target, IReadOnlyList<int> keys, Func<Task> action);
    Task DragSliderAsync(Runtime runtime, Window window, Slider slider, int value);
    Task RestoreAsync();
}

internal readonly record struct DesktopInputCode(int VirtualKey, bool Pointer = false)
{
    internal static DesktopInputCode LeftButton => new(1, true);
    internal static DesktopInputCode RightButton => new(2, true);
}

// Windows 输入是外部边界；定向失败 adapter 只用于检查协议。
internal interface IDesktopInputAdapter
{
    bool IsDown(DesktopInputCode code);
    void Move(Point point);
    void Send(DesktopInputCode code, bool down);
    Task PauseAsync(int milliseconds);
}

internal readonly record struct DesktopInputObservation(Point Point, IntPtr HitWindow, string Identity);

internal sealed class DesktopInputTarget(Dispatcher dispatcher, string description, Func<Task<Point>> prepare, Func<Point> revalidate,
    Action? verifyKeyboard = null, Func<Point?, DesktopInputObservation>? observe = null, Func<string?>? pointerBlockReason = null)
{
    internal Dispatcher Dispatcher { get; } = dispatcher;
    internal string Description { get; } = description;
    internal Task<Point> PrepareAsync() => prepare();
    internal Point Revalidate() => revalidate();
    internal void VerifyKeyboard() => verifyKeyboard?.Invoke();
    internal Task WaitForPointerReadyAsync() => pointerBlockReason == null ? Task.CompletedTask
        : DesktopCheckSession.WaitAsync(() => pointerBlockReason() == null,
            "真实布局按下入口未就绪：" + pointerBlockReason());
    internal DesktopInputObservation Observe(Point? point) => observe?.Invoke(point)
        ?? new(point ?? new Point(double.NaN, double.NaN), IntPtr.Zero, "协议目标未提供原生现场；零句柄不代表真实 Windows 命中");

    internal static DesktopInputTarget For(Runtime? runtime, Window window, FrameworkElement element, Func<Point>? offset = null)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var source = PresentationSource.FromVisual(element);
        Point Offset() => offset?.Invoke() ?? new Point(element.ActualWidth / 2, element.ActualHeight / 2);
        return new(element.Dispatcher, $"窗口={handle}；控件={element.GetType().Name}/{element.Name}",
            () => DesktopCheckSession.InputPointAsync(runtime, window, element, Offset()), () =>
            {
                if (!window.IsVisible || !element.IsVisible || handle == IntPtr.Zero || new WindowInteropHelper(window).Handle != handle
                    || source == null || PresentationSource.FromVisual(element) != source)
                    throw new InvalidOperationException("真实输入目标已经失效。");
                element.UpdateLayout(); var point = element.PointToScreen(Offset());
                var hit = WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)point.X, Y = (int)point.Y });
                if (GetAncestor(hit, 2) != handle) throw new InvalidOperationException($"真实输入目标被遮挡：目标={handle}；命中={hit}；落点={point}。");
                VerifyControl(window, element, point);
                return point;
            }, () => VerifyKeyboardWindow(window, handle), point => ObserveWindow(window, element, handle, source, point));
    }

    internal static DesktopInputTarget For(Runtime runtime, FolderHeader header, FrameworkElement element, Func<Point>? offset = null)
    {
        var handle = new WindowInteropHelper(header).Handle;
        Point Offset() => offset?.Invoke() ?? new Point(element.ActualWidth / 2, element.ActualHeight / 2);
        var source = PresentationSource.FromVisual(element);
        var layoutTarget = element == header.HeaderInput || element == header.NameDisplay
            || header.ResizeHandles.Values.Contains(element) || element == header.HeaderDivider;
        return new(element.Dispatcher, $"Folder={header.Record.Id}；窗口={handle}；控件={element.GetType().Name}/{element.Name}",
            () => DesktopCheckSession.InputPointAsync(runtime, header, element, Offset()), () =>
            {
                if (!element.IsVisible || source == null || PresentationSource.FromVisual(element) != source)
                    throw new InvalidOperationException("Folder 输入目标已经失效。");
                element.UpdateLayout(); var point = element.PointToScreen(Offset());
                if (!DesktopCheckSession.OwnsPoint(header, point)) throw new InvalidOperationException($"Folder 输入目标被遮挡：落点={point}。");
                VerifyControl(header, element, point);
                return point;
            }, () => VerifyKeyboardWindow(header, handle), point =>
            {
                var observation = ObserveWindow(header, element, handle, source, point);
                return observation with { Identity = observation.Identity + "；布局入口=" + (runtime.LayoutInputBlockReason ?? "可开始") };
            }, layoutTarget ? () => runtime.LayoutInputBlockReason : null);
    }

    // 只读现场；不重新准备、命中等待、激活或访问已脱离视觉源的控件坐标。
    private static DesktopInputObservation ObserveWindow(Window window, FrameworkElement element, IntPtr originalHandle,
        PresentationSource? originalSource, Point? point)
    {
        if (point == null)
        {
            if (!WindowsDesktop.GetCursorPos(out var cursor)) throw new IOException("诊断无法读取当前鼠标位置。");
            point = new Point(cursor.X, cursor.Y);
        }
        var currentHandle = new WindowInteropHelper(window).Handle;
        var sourceMatches = originalSource != null && PresentationSource.FromVisual(element) == originalSource;
        var hit = WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)point.Value.X, Y = (int)point.Value.Y });
        var control = currentHandle != IntPtr.Zero && sourceMatches && window.IsVisible
            ? window.InputHitTest(window.PointFromScreen(point.Value)) as DependencyObject : null;
        var identity = $"目标HWND={originalHandle}；当前目标HWND={currentHandle}；目标存活={WindowsDesktop.IsWindow(originalHandle)}"
            + $"；目标源一致={sourceMatches}；控件={element.GetType().Name}/{element.Name}；命中根HWND={GetAncestor(hit, 2)}"
            + $"；目标窗口内落点控件={control?.GetType().Name ?? "空或目标已脱离"}/{(control as FrameworkElement)?.Name}；捕获HWND={GetCapture()}";
        return new(point.Value, hit, identity);
    }

    private static void VerifyKeyboardWindow(Window window, IntPtr handle)
    {
        // 焦点由场景准备；失效时只拒绝，绝不激活或改点其他窗口。
        if (handle == IntPtr.Zero || GetAncestor(GetForegroundWindow(), 2) != GetAncestor(handle, 2) || !window.IsKeyboardFocusWithin)
            throw new InvalidOperationException($"键盘目标已失去活动焦点：目标={handle}；前景={GetForegroundWindow()}。");
    }

    private static void VerifyControl(Window window, FrameworkElement element, Point point)
    {
        var hit = window.InputHitTest(window.PointFromScreen(point)) as DependencyObject;
        var current = hit;
        while (current != null && current != element)
            current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);
        if (current != element)
            throw new InvalidOperationException($"真实落点未命中目标控件：目标={element.GetType().Name}/{element.Name}；实际={hit?.GetType().Name ?? "空"}；落点={point}。");
    }

    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetCapture();
}

internal sealed class DesktopCheckGestures(IDesktopInputAdapter adapter, Action<string> diagnose) : IDesktopCheckGestures
{
    private readonly List<DesktopInputCode> pending = new();
    private bool active;
    private bool ended;
    private Dispatcher? dispatcher;
    private DesktopInputTarget? lastTarget;
    private DesktopInputObservation? lastVerified;
    public bool HasPendingInput => pending.Count != 0;

    public Task HoverAsync(DesktopInputTarget target) => RunAsync(target, [], _ => Task.CompletedTask);
    public Task ClickAsync(DesktopInputTarget target, params int[] modifiers) => RunAsync(target,
        modifiers.Select(key => new DesktopInputCode(key)).Append(DesktopInputCode.LeftButton).ToArray(), _ => Task.CompletedTask);
    public Task RightClickAsync(DesktopInputTarget target) => RunAsync(target, [DesktopInputCode.RightButton], _ => Task.CompletedTask);
    public Task DoubleClickAsync(DesktopInputTarget target, int maximumIntervalMilliseconds)
    {
        if (maximumIntervalMilliseconds <= 0) throw new ArgumentOutOfRangeException(nameof(maximumIntervalMilliseconds));
        return RunAsync(target, [DesktopInputCode.LeftButton], _ => Task.CompletedTask, maximumIntervalMilliseconds);
    }
    public Task HoldPointerAsync(DesktopInputTarget target, Func<DesktopPointerHold, Task> action) => RunAsync(target, [DesktopInputCode.LeftButton], action);
    public Task HoldRightButtonAsync(DesktopInputTarget target, Func<DesktopPointerHold, Task> action) => RunAsync(target, [DesktopInputCode.RightButton], action);
    public Task KeyAsync(DesktopInputTarget target, int key, params int[] modifiers) =>
        HoldKeysAsync(target, modifiers.Append(key).ToArray(), () => Task.CompletedTask);
    public Task HoldKeysAsync(DesktopInputTarget target, IReadOnlyList<int> keys, Func<Task> action) =>
        RunAsync(target, keys.Select(code => new DesktopInputCode(code)).ToArray(), _ => action());

    public async Task DragSliderAsync(Runtime runtime, Window window, Slider slider, int value)
    {
        slider.Dispatcher.VerifyAccess(); slider.UpdateLayout();
        var track = (Track)slider.Template.FindName("PART_Track", slider); var thumb = track.Thumb;
        var destination = DesktopInputTarget.For(runtime, window, track, () => new Point(
            thumb.ActualWidth / 2 + (track.ActualWidth - thumb.ActualWidth) * value / 100.0, track.ActualHeight / 2));
        // 终点也按当前布局检查，持有阶段只移动，不再次等待当前手势空闲。
        await HoldPointerAsync(DesktopInputTarget.For(runtime, window, thumb), async hold =>
        {
            var end = destination.Revalidate();
            var start = hold.Start;
            for (var step = 1; step <= 8; step++)
                await hold.MoveAsync(new Point(Math.Round(start.X + (end.X - start.X) * step / 8), Math.Round(end.Y)), 25);
        });
    }

    // 后续键和公开持有入口均通过这里取得与释放配对责任。
    internal async Task RunAsync(DesktopInputTarget target, IReadOnlyList<DesktopInputCode> codes, Func<DesktopPointerHold, Task> action,
        int? doubleClickInterval = null)
    {
        target.Dispatcher.VerifyAccess();
        if (ended || active || pending.Count != 0) throw new InvalidOperationException("会话已结束、存在竞争手势或仍有待清理输入。");
        if (dispatcher != null && dispatcher != target.Dispatcher) throw new InvalidOperationException("同一会话只能使用一个目标 Dispatcher。");
        dispatcher = target.Dispatcher; lastTarget = target; lastVerified = null; active = true;
        var errors = new List<Exception>(); var phase = "准备"; DesktopPointerHold? hold = null;
        try
        {
            if (codes.Any(code => !code.Pointer)) target.VerifyKeyboard();
            if (codes.Any(adapter.IsDown)) throw new InvalidOperationException("相关输入已由外部按住，拒绝接管或松开。");
            if (codes.Any(code => code.Pointer)) await target.WaitForPointerReadyAsync();
            var point = await target.PrepareAsync();
            if (target.Revalidate() != point) throw new InvalidOperationException("准备后的真实输入落点已变化。");
            lastVerified = target.Observe(point);
            phase = "定位"; adapter.Move(point); await adapter.PauseAsync(80);
            if (codes.Any(code => code.Pointer)) await target.WaitForPointerReadyAsync();
            if (target.Revalidate() != point) throw new InvalidOperationException("实际发送前的真实输入落点已变化。");
            lastVerified = target.Observe(point);
            if (codes.Any(adapter.IsDown)) throw new InvalidOperationException("发送前相关输入被外部按住。");
            if (codes.Any(code => !code.Pointer)) target.VerifyKeyboard();
            phase = "按下";
            var firstPress = Stopwatch.GetTimestamp();
            foreach (var code in codes)
            {
                pending.Add(code); // 发送前登记：抛错与部分发送仍可能已生效。
                adapter.Send(code, true);
            }
            var pressDelay = doubleClickInterval is { } interval ? Math.Clamp(interval / 8, 1, 40) : 40;
            if (codes.Count != 0) await adapter.PauseAsync(pressDelay);
            if (doubleClickInterval is { } maximum)
            {
                phase = "双击局部释放";
                var button = DesktopInputCode.LeftButton;
                adapter.Send(button, false);
                for (var attempt = 0; attempt < 20 && adapter.IsDown(button); attempt++) await adapter.PauseAsync(5);
                if (adapter.IsDown(button)) throw new IOException("双击第一次松开尚未确认。");
                pending.Remove(button);
                await adapter.PauseAsync(pressDelay);
                phase = "双击第二次按下";
                if (target.Revalidate() != point) throw new InvalidOperationException("双击目标已变化，停止第二次按下。");
                lastVerified = target.Observe(point);
                if (adapter.IsDown(button)) throw new InvalidOperationException("双击间隔出现外部按住，停止发送且不接管其责任。");
                if (Stopwatch.GetElapsedTime(firstPress).TotalMilliseconds >= maximum)
                    throw new TimeoutException("目标核验超过系统双击间隔，停止发送第二次按下。");
                pending.Add(button);
                adapter.Send(button, true);
                await adapter.PauseAsync(pressDelay);
            }
            phase = "持有"; hold = new DesktopPointerHold(target.Dispatcher, adapter, point);
            await action(hold);
        }
        catch (Exception error)
        {
            errors.Add(error);
            Diagnose(phase, error, errors);
        }
        finally
        {
            hold?.End();
            await ReleaseAsync(errors);
            active = false;
        }
        Throw(errors);
    }

    public async Task RestoreAsync()
    {
        dispatcher?.VerifyAccess();
        if (active) throw new DesktopGestureActiveException();
        ended = true;
        var errors = new List<Exception>(); await ReleaseAsync(errors); Throw(errors);
    }

    private async Task ReleaseAsync(List<Exception> errors)
    {
        if (pending.Count == 0) return;
        foreach (var code in pending.ToArray().Reverse())
        {
            try
            {
                adapter.Send(code, false);
                for (var attempt = 0; attempt < 20 && adapter.IsDown(code); attempt++) await adapter.PauseAsync(10);
                if (adapter.IsDown(code)) throw new InvalidOperationException($"释放后仍检测到按住：{code}。");
                pending.Remove(code);
            }
            catch (Exception error)
            {
                errors.Add(error);
                Diagnose("释放", error, errors, $"输入={code}；");
            }
        }
        // 只提供消息处理机会；不猜测业务、菜单、焦点或材质完成。
        try { await adapter.PauseAsync(200); }
        catch (Exception error) { errors.Add(error); Diagnose("释放消息处理", error, errors); }
    }

    private void Diagnose(string phase, Exception error, List<Exception> errors, string extra = "")
    {
        var verified = lastVerified is { } previous
            ? $"已验证落点={previous.Point}；已验证命中HWND={previous.HitWindow}；已验证身份={previous.Identity}"
            : "已验证落点=未完成验证；已验证命中HWND=未完成验证";
        string current;
        try
        {
            var observation = lastTarget!.Observe(null);
            current = $"当前落点={observation.Point}；当前命中HWND={observation.HitWindow}；{observation.Identity}";
        }
        catch (Exception diagnostic)
        {
            errors.Add(diagnostic);
            current = $"现场采集失败={diagnostic}；当前命中未知，不能沿用已验证命中";
        }
        try { diagnose($"阶段={phase}；目标={lastTarget?.Description}；{verified}；现场={current}；{extra}待清理={string.Join(",", pending)}；错误={error}"); }
        catch (Exception diagnostic) { errors.Add(diagnostic); }
    }

    private static void Throw(List<Exception> errors)
    {
        if (errors.Count == 1) ExceptionDispatchInfo.Capture(errors[0]).Throw();
        if (errors.Count > 1) throw new AggregateException("输入操作与清理失败，保留全部原因。", errors);
    }
}

// 生命周期拒绝不能触发场景资源恢复；释放失败仍交给会话聚合并继续恢复。
internal sealed class DesktopGestureActiveException() : InvalidOperationException("不能在活动手势中恢复会话。");

internal sealed class DesktopPointerHold(Dispatcher dispatcher, IDesktopInputAdapter adapter, Point start)
{
    private bool ended;
    private bool moving;
    internal Point Start { get; } = start;
    internal async Task MoveAsync(Point point, int delay = 25)
    {
        dispatcher.VerifyAccess();
        if (ended) throw new InvalidOperationException("持有能力已结束。");
        if (moving) throw new InvalidOperationException("持有范围存在竞争移动。");
        moving = true;
        try { adapter.Move(point); await adapter.PauseAsync(delay); }
        finally { moving = false; }
    }
    internal void End() => ended = true;
}

internal sealed class WindowsDesktopInputAdapter : IDesktopInputAdapter
{
    public bool IsDown(DesktopInputCode code) => (WindowsDesktop.GetAsyncKeyState(code.VirtualKey) & 0x8000) != 0;
    public void Move(Point point)
    { if (!SetCursorPos((int)point.X, (int)point.Y)) throw new IOException("真实鼠标移动失败。"); }
    public void Send(DesktopInputCode code, bool down)
    {
        var input = new NativeInput { Type = code.Pointer ? 0u : 1u };
        if (code.Pointer) input.Data.Mouse.Flags = code == DesktopInputCode.RightButton
            ? down ? 8u : 16u : down ? 2u : 4u;
        else
        {
            input.Data.Keyboard.VirtualKey = (ushort)code.VirtualKey;
            // 导航键使用独立键区的扩展扫描方式，避免 Windows 按数字小键盘规则临时释放 Shift。
            var extended = code.VirtualKey is >= 0x21 and <= 0x28 or 0x2D or 0x2E;
            input.Data.Keyboard.Flags = (extended ? 1u : 0u) | (down ? 0u : 2u);
        }
        if (SendInput(1, [input], Marshal.SizeOf<NativeInput>()) != 1) throw new IOException($"Windows 未确认输入发送：{code}；按下={down}；错误={Marshal.GetLastWin32Error()}。");
    }
    public Task PauseAsync(int milliseconds) => Task.Delay(milliseconds);
    [StructLayout(LayoutKind.Sequential)] private struct NativeInput { internal uint Type; internal InputUnion Data; }
    [StructLayout(LayoutKind.Explicit)] private struct InputUnion
    { [FieldOffset(0)] internal MouseInput Mouse; [FieldOffset(0)] internal KeyboardInput Keyboard; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseInput { internal int X, Y; internal uint Data, Flags, Time; internal UIntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct KeyboardInput { internal ushort VirtualKey, Scan; internal uint Flags, Time; internal UIntPtr Extra; }
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, NativeInput[] inputs, int size);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
}
