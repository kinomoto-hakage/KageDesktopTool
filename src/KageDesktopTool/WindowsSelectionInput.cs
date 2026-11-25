using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Kage.Desktop;

internal enum WindowsMouseMessage
{
    Move = 0x200, LeftDown = 0x201, LeftUp = 0x202,
    RightDown = 0x204, MiddleDown = 0x207, ExtraDown = 0x20B
}

// 选择和桌面手势共用系统鼠标监听，原始输入继续送往目标窗口。
internal sealed class WindowsSelectionInput : IDisposable
{
    private readonly Runtime runtime;
    private readonly SelectionCoordinator selection;
    private readonly MouseHook mouseCallback;
    private readonly MouseHook keyboardCallback;
    private readonly ForegroundHook foregroundCallback;
    private readonly DesktopBlankDoubleClick desktopGesture;
    private IntPtr mouseHook;
    private IntPtr keyboardHook;
    private IntPtr foregroundHook;
    private bool disposed;
    private bool taskSwitcherActive;
    private (IntPtr Window, uint From, uint Through) visibilityForeground;

    internal WindowsSelectionInput(Runtime runtime, SelectionCoordinator selection)
    {
        this.runtime = runtime;
        this.selection = selection;
        desktopGesture = new DesktopBlankDoubleClick(runtime);
        mouseCallback = Mouse;
        keyboardCallback = Keyboard;
        foregroundCallback = Foreground;
        mouseHook = SetWindowsHookEx(14, mouseCallback, GetModuleHandle(null), 0);
        foregroundHook = SetWinEventHook(3, 3, IntPtr.Zero, foregroundCallback, 0, 0, 0);
        if (mouseHook != IntPtr.Zero && foregroundHook != IntPtr.Zero)
        {
            keyboardHook = SetWindowsHookEx(13, keyboardCallback, GetModuleHandle(null), 0);
            if (keyboardHook == IntPtr.Zero) runtime.ReportStatus("无法观察桌面显隐的组合键，仍可通过托盘切换。");
            return;
        }
        var error = Marshal.GetLastWin32Error();
        Dispose();
        throw new Win32Exception(error, "无法监听桌面点击或前台切换。");
    }

    private bool InFolder(IntPtr window)
        => FolderAt(window) != null;

    private FolderHeader? FolderAt(IntPtr window)
    {
        foreach (var header in runtime.Headers.Values)
            if (header.OwnsInputWindow(window)) return header;
        return null;
    }

    private bool OnDesktop(IntPtr window)
    {
        if (InFolder(window)) return true;
        var root = GetAncestor(window, 2);
        foreach (var header in runtime.Headers.Values)
            if (header.Host != IntPtr.Zero && root == GetAncestor(header.Host, 2)) return true;
        return false;
    }

    private IntPtr Mouse(int code, IntPtr message, IntPtr data)
    {
        var kind = (WindowsMouseMessage)message.ToInt32();
        var press = kind is WindowsMouseMessage.LeftDown or WindowsMouseMessage.RightDown or WindowsMouseMessage.MiddleDown or WindowsMouseMessage.ExtraDown;
        if (code >= 0 && !disposed && (keyboardHook != IntPtr.Zero || press))
        {
            var input = Marshal.PtrToStructure<MouseInput>(data);
            var window = press || kind == WindowsMouseMessage.LeftUp
                ? WindowsDesktop.WindowFromPoint(input.Point) : IntPtr.Zero;
            if (keyboardHook != IntPtr.Zero) desktopGesture.Observe(kind, input.Point, input.Time, window);
            if (press)
            {
                if (FolderAt(window) is { } folder) runtime.TaskEntry?.RecordPanelPointerUse(folder);
                else if (!selection.OwnsCommandWindow(window)
                    && (runtime.TaskEntry == null || !WindowsDesktop.IsTaskSwitchSurface(window))) QueueClear();
            }
        }
        return CallNextHookEx(mouseHook, code, message, data);
    }

    private IntPtr Keyboard(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0 && !disposed && message.ToInt32() is (0x100 or 0x104)
            && Marshal.ReadInt32(data) is 0x10 or 0x11 or 0x12 or >= 0xA0 and <= 0xA5)
            ResetDesktopGesture();
        return CallNextHookEx(keyboardHook, code, message, data);
    }

    internal void ResetDesktopGesture() => desktopGesture.Reset();
    internal void PreserveVisibilitySelection(IntPtr window, uint began, uint ended) =>
        visibilityForeground = (window, began, ended);

    private void Foreground(IntPtr hook, uint type, IntPtr window, int objectId, int childId, uint thread, uint time)
    {
        if (disposed || window == IntPtr.Zero) return;
        var fromTaskSwitcher = taskSwitcherActive;
        taskSwitcherActive = runtime.TaskEntry != null && WindowsDesktop.IsTaskSwitchSurface(window);
        if (taskSwitcherActive || window == runtime.TaskEntry?.Handle
            || fromTaskSwitcher && runtime.TaskEntry?.OwnsTaskWindow(window) == true
            || OnDesktop(window) || selection.OwnsCommandWindow(window)) return;
        if (!WindowsDesktop.IsDesktopRoot(window)) ResetDesktopGesture();
        var (target, from, through) = visibilityForeground;
        if (window == target && unchecked(time - from) <= unchecked(through - from)) return;
        QueueClear(window);
    }

    private void QueueClear(IntPtr foreground = default)
    {
        var revision = selection.Revision;
        runtime.Controller.Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() =>
        {
            // 旧通知不能清除其后新建的选择；关闭后排队的通知不能影响新 Runtime。
            if (disposed || runtime.Exiting || selection.Revision != revision) return;
            if (foreground != IntPtr.Zero && (WindowsDesktop.GetForegroundWindow() != foreground
                || OnDesktop(foreground) || selection.OwnsCommandWindow(foreground))) return;
            selection.Clear();
        }));
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        ResetDesktopGesture();
        if (mouseHook != IntPtr.Zero) UnhookWindowsHookEx(mouseHook);
        if (keyboardHook != IntPtr.Zero) UnhookWindowsHookEx(keyboardHook);
        if (foregroundHook != IntPtr.Zero) UnhookWinEvent(foregroundHook);
        mouseHook = keyboardHook = foregroundHook = IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        internal WindowsDesktop.POINT Point;
        internal uint Data, Flags, Time;
        internal UIntPtr Extra;
    }
    private delegate IntPtr MouseHook(int code, IntPtr message, IntPtr data);
    private delegate void ForegroundHook(IntPtr hook, uint type, IntPtr window, int objectId, int childId, uint thread, uint time);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int type, MouseHook callback, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, ForegroundHook callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
}
