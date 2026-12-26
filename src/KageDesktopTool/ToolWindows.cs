using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace Kage.Desktop;

internal sealed partial class Runtime
{
    private bool CanOpenTool() => !Exiting && ModalAllows() && !checkingExit;

    private bool ToolAvailableHere(Window window)
    {
        var here = isOnCurrentDesktop(new WindowInteropHelper(window).Handle);
        if (here == true) return true;
        ReportTaskBlocked(here == false ? $"“{window.Title}”在其他虚拟桌面，请返回该桌面处理。"
            : $"无法确认“{window.Title}”所在的虚拟桌面，请稍后重试。");
        return false;
    }

    private bool ReturnToTool(Window window)
    {
        if (!ToolAvailableHere(window)) return false;
        ToolWindows.Activate(new WindowInteropHelper(window).Handle);
        taskBlockedStatus = null;
        return true;
    }

    // 托盘和热键仍能在原生模态消息循环期间收到命令，必须先处理最内层对话框。
    private bool ModalAllows(Window? allowed = null)
    {
        var modal = ToolWindows.CurrentModal();
        if (modal == IntPtr.Zero) return true;
        var here = isOnCurrentDesktop(modal);
        // 原生子对话框可能没有独立视图。只接受非共享工具窗口的归属作为依据。
        if (here == null && ToolWindows.NativeDialogOwner(modal) is { } owner
            && HwndSource.FromHwnd(owner)?.RootVisual is Window parent && parent != NotesPanel && parent != NotesLayout?.Bookmark)
            here = isOnCurrentDesktop(owner);
        if (here != true)
        {
            ReportTaskBlocked(here == false ? "其他虚拟桌面上的工具对话框正在等待处理。请返回该桌面处理后重试。"
                : "无法确认待处理对话框所在的虚拟桌面，请先处理对话框或稍后重试。");
            return false;
        }
        if (allowed != null && modal == new WindowInteropHelper(allowed).Handle) return true;
        ToolWindows.Activate(modal);
        ReportTaskBlocked("请先处理当前工具对话框，再继续操作。");
        return false;
    }
}

internal static class ToolWindows
{
    [ThreadStatic] private static Window? current;

    internal static bool? ShowModal(Window dialog)
    {
        var previous = current;
        current = dialog;
        try { return dialog.ShowDialog(); }
        finally { current = previous; }
    }

    internal static IntPtr CurrentModal()
    {
        // 文件、颜色选择器与消息框使用原生窗口，不在 WPF 的窗口集合内。
        var native = IntPtr.Zero;
        EnumThreadWindows(GetCurrentThreadId(), (hwnd, _) =>
        {
            if (!WindowsDesktop.IsWindowVisible(hwnd) || !IsWindowEnabled(hwnd)) return true;
            if (!IsNativeDialog(hwnd)) return true;
            native = hwnd;
            return false;
        }, IntPtr.Zero);
        if (native != IntPtr.Zero) return native;
        return current is { IsVisible: true } ? new WindowInteropHelper(current).Handle : IntPtr.Zero;
    }

    private static bool IsNativeDialog(IntPtr hwnd)
    {
        var name = new StringBuilder(32);
        return GetClassName(hwnd, name, name.Capacity) != 0 && name.ToString() == "#32770";
    }

    internal static IntPtr? NativeDialogOwner(IntPtr hwnd)
    {
        var owner = IsNativeDialog(hwnd) ? GetWindow(hwnd, 4) : IntPtr.Zero; // GW_OWNER
        return owner == IntPtr.Zero ? null : owner;
    }

    internal static bool? IsOnCurrentDesktop(IntPtr hwnd)
    {
        // Shell 隐藏的窗口不应被激活。未隐藏本身不能证明它属于当前桌面。
        if (DwmGetWindowAttribute(hwnd, 14, out var cloaked, sizeof(int)) == 0 && cloaked != 0) return false;
        try
        {
            var manager = WindowsVirtualDesktops.Connect();
            try { return manager.IsWindowOnCurrentVirtualDesktop(hwnd); }
            finally { Marshal.ReleaseComObject(manager); }
        }
        catch (Exception error) when (error is COMException or InvalidCastException
            or ArgumentException or NotImplementedException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static void Activate(IntPtr hwnd)
    {
        if (IsIconic(hwnd)) ShowWindow(hwnd, 9); // SW_RESTORE
        SetForegroundWindow(hwnd);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(IntPtr hwnd);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int capacity);
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
    private delegate bool EnumWindowCallback(IntPtr hwnd, IntPtr parameter);
    [DllImport("user32.dll")]
    private static extern bool EnumThreadWindows(uint thread, EnumWindowCallback callback, IntPtr parameter);
}
