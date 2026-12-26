using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using Kage.Workspace;

namespace Kage.Desktop;

// Explorer 窗口层次只在此适配器使用；找不到宿主时停止展示并保留实际目录入口。
internal static class WindowsDesktop
{
    internal static readonly int TaskbarCreated = (int)RegisterWindowMessage("TaskbarCreated");

    internal static uint ExplorerProcessId()
    {
        GetWindowThreadProcessId(GetShellWindow(), out var process);
        return process;
    }

    internal static void FocusDesktop() => SetForegroundWindow(FindWindow("Progman", null));

    internal static bool FocusFolder(IntPtr window)
    {
        // Explorer 子窗口的顶层前景和键盘焦点是两个 HWND。
        var root = GetAncestor(window, 2); // GA_ROOT
        if (root == IntPtr.Zero) return false;
        SetForegroundWindow(root);
        SetFocus(window);
        var focused = GetFocus();
        return focused == window || IsChild(window, focused);
    }

    // 通知区域位于主任务栏；不能使用可能处于其他 DPI 的设置窗口计算图标尺寸。
    internal static System.Drawing.Size TrayIconSize()
    {
        var dpi = GetDpiForWindow(FindWindow("Shell_TrayWnd", null));
        if (dpi == 0) dpi = GetDpiForSystem();
        return new System.Drawing.Size(GetSystemMetricsForDpi(49, dpi), GetSystemMetricsForDpi(50, dpi));
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string className, string? title);
    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);

    internal static bool Attached(IntPtr window, IntPtr host) => IsWindow(window) && IsWindow(host)
        && ((GetWindowLongPtr(window, -16).ToInt64() & 0x40000000L) != 0
            ? GetAncestor(window, 1) == host
            : GetAncestor(window, 1) == GetDesktopWindow() && GetWindow(window, 4) == host);

    // 非标准的外部 SetParent 可能留下 owner；安全释放同时核对两种依赖。
    internal static bool DependsOn(IntPtr window, IntPtr host) => IsWindow(window) && IsWindow(host)
        && (GetAncestor(window, 1) == host || GetWindow(window, 4) == host);

    internal static bool HasVisibleStyle(IntPtr window) => IsWindow(window)
        && (GetWindowLongPtr(window, -16).ToInt64() & 0x10000000L) != 0;

    internal static NativeFolderViewport RenderingViewport() => new(GetSystemMetrics(76), GetSystemMetrics(77),
        Math.Max(1, GetSystemMetrics(78)), Math.Max(1, GetSystemMetrics(79)));

    internal static void Detach(IntPtr window)
    {
        SetParent(window, IntPtr.Zero);
        if ((GetWindowLongPtr(window, -16).ToInt64() & 0x40000000L) == 0)
            SetWindowLongPtr(window, -8, IntPtr.Zero);
    }

    internal static IntPtr Attach(IntPtr window)
    {
        var host = Host();
        if (!IsWindow(window) || host == IntPtr.Zero) return IntPtr.Zero;
        if (Attached(window, host)) return host;
        // SetParent 不转换 WS_POPUP／WS_CHILD，须在挂接前显式调整。
        var style = GetWindowLongPtr(window, -16).ToInt64();
        if ((style & 0x40000000L) == 0) Detach(window);
        SetWindowLongPtr(window, -16, new IntPtr((style & ~0x80000000L) | 0x40000000L));
        SetParent(window, host);
        return Attached(window, host) ? host : IntPtr.Zero;
    }

    internal static bool Position(IntPtr window, IntPtr host, int x, int y, int width, int height)
    {
        if (!Attached(window, host)) return false;
        // owned 顶层前景使用屏幕坐标；普通 Explorer 子窗口使用父客户区坐标。
        if ((GetWindowLongPtr(window, -16).ToInt64() & 0x40000000L) == 0)
            return SetWindowPos(window, new IntPtr(1), x, y, width, height, 0x10 | 0x40);
        var point = new POINT { X = x, Y = y };
        return ScreenToClient(host, ref point)
            && SetWindowPos(window, IntPtr.Zero, point.X, point.Y, width, height, 0x10 | 0x40);
    }

    // 便签仍使用独立顶层 HWND，便于原生输入法及弹窗在 Explorer 重启后保留现场。
    internal static bool PositionNotes(IntPtr window, DisplayBounds bounds, bool desktopLayer)
    {
        const uint noActivate = 0x0010;
        const uint noOwnerZOrder = 0x0200;
        const uint noZOrder = 0x0004;
        if (!desktopLayer)
            return SetWindowPos(window, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, noActivate | noOwnerZOrder | noZOrder);
        var root = GetParent(Host());
        if (!IsDesktopRoot(root)) return false;
        // 透明输入面和毛玻璃前景是桌面拥有的顶层窗口。只贴在桌面根窗口前会被它们遮挡。
        var first = FirstFolderWindow();
        var previous = PreviousNonTopmost(first == IntPtr.Zero ? root : first);
        return SetWindowPos(window, previous, bounds.X, bounds.Y, bounds.Width, bounds.Height,
            noActivate | noOwnerZOrder | (previous == window ? noZOrder : 0));
    }

    // 顶层 Folder 的内容获焦时保留原有层次。显式布局和拖动仍走不激活窗口的定位路径。
    internal static void PreserveFolderOrder(IntPtr window, IntPtr parameter)
    {
        const uint noZOrder = 0x0004, noActivate = 0x0010;
        var position = Marshal.PtrToStructure<WindowPosition>(parameter);
        if ((position.Flags & (noActivate | noZOrder)) != 0 || position.After != IntPtr.Zero
            || (GetWindowLongPtr(window, -16).ToInt64() & 0x40000000L) != 0) return;
        position.Flags |= noZOrder;
        Marshal.StructureToPtr(position, parameter, false);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPosition
    {
        internal IntPtr Window, After;
        internal int X, Y, Width, Height;
        internal uint Flags;
    }

    internal static IntPtr FirstFolderWindow()
    {
        var first = IntPtr.Zero;
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var process);
            if (process != Environment.ProcessId || !IsWindowVisible(window)) return true;
            if (!IsClass(window, FrostedBackdrop.WindowClassName)
                && !IsClass(GetWindow(window, 4), FrostedBackdrop.WindowClassName)) return true;
            first = window;
            return false;
        }, IntPtr.Zero);
        return first;
    }

    internal static IntPtr PreviousNonTopmost(IntPtr window)
    {
        var previous = GetWindow(window, 3); // GW_HWNDPREV
        // 紧邻置顶窗口时使用普通层顶部，避免便签或拖动中的 Folder 被带入置顶层。
        return previous != IntPtr.Zero && (GetWindowLongPtr(previous, -20).ToInt64() & 8) != 0 ? IntPtr.Zero : previous;
    }

    // 文件拖放只向调用方返回实际目标，不泄露 Explorer 窗口类名或层次。
    internal static MoveTarget? ContentTargetAt(POINT point)
    {
        var window = WindowFromPoint(point);
        var inView = false;
        for (var current = window; current != IntPtr.Zero; current = GetParent(current))
        {
            var name = new StringBuilder(256);
            GetClassName(current, name, name.Capacity);
            if (name.ToString() == "SHELLDLL_DefView") { inView = true; break; }
        }
        if (!inView) return null;
        var element = AutomationElement.FromPoint(new Point(point.X, point.Y));
        string? directoryName = null;
        for (var current = element; current != null; current = TreeWalker.ControlViewWalker.GetParent(current))
        {
            if (current.Current.ControlType == ControlType.ListItem) { directoryName = current.Current.Name; break; }
            if (current.Current.ControlType == ControlType.List) break;
        }
        var host = Host();
        if (window == host || IsChild(host, window))
        {
            if (directoryName == null) return MoveTarget.Desktop;
            var desktopItem = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), directoryName);
            return Directory.Exists(desktopItem) ? MoveTarget.Directory(desktopItem) : null;
        }
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        dynamic windows = shell.Windows();
        try
        {
            for (var i = 0; i < (int)windows.Count; i++)
            {
                dynamic browser = windows.Item(i);
                if (browser == null) continue;
                try
                {
                    var handle = new IntPtr((long)browser.HWND);
                    if (window != handle && !IsChild(handle, window)) continue;
                    dynamic document = browser.Document;
                    dynamic folder = document.Folder;
                    dynamic self = folder.Self;
                    try
                    {
                        string actual = self.Path;
                        if (directoryName != null) actual = Path.Combine(actual, directoryName);
                        if (Path.IsPathFullyQualified(actual) && Directory.Exists(actual)) return MoveTarget.Directory(actual);
                        throw new IOException("资源管理器目标不是可用的实际目录；请选择明确的文件系统目录。");
                    }
                    finally { Marshal.FinalReleaseComObject(self); Marshal.FinalReleaseComObject(folder); Marshal.FinalReleaseComObject(document); }
                }
                finally { Marshal.FinalReleaseComObject(browser); }
            }
        }
        finally { Marshal.FinalReleaseComObject(windows); Marshal.FinalReleaseComObject(shell); }
        return null;
    }

    internal static DisplayArea[] Displays()
    {
        // 直接重新枚举，避免 Screen 的缓存仍指向已拔出的显示器或旧工作区。
        var areas = new List<DisplayArea>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr dc, ref RECT bounds, IntPtr data) =>
        {
            var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(monitor, ref info)) return true;
            var area = info.Work;
            var scale = GetDpiForMonitor(monitor, 0, out var x, out _) == 0 && x > 0 ? x / 96.0 : 1;
            if (area.Right > area.Left && area.Bottom > area.Top)
                areas.Add(new(area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top, scale)
                { DeviceName = info.DeviceName, MonitorBounds = new(info.Monitor.Left, info.Monitor.Top,
                    info.Monitor.Right - info.Monitor.Left, info.Monitor.Bottom - info.Monitor.Top) });
            return true;
        }, IntPtr.Zero);
        return areas.ToArray();
    }

    internal static IntPtr Host()
    {
        var found = IntPtr.Zero;
        EnumWindows((window, _) =>
        {
            var view = FindWindowEx(window, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (view == IntPtr.Zero) return true;
            found = view;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    // 空白识别只接收真正桌面的图标列表。文件夹窗口、壁纸窗口和未知层次均排除。
    internal static bool IsDesktopIconList(IntPtr window)
    {
        if (!IsClass(window, "SysListView32")) return false;
        var view = GetParent(window);
        if (!IsClass(view, "SHELLDLL_DefView")) return false;
        return IsDesktopRoot(GetParent(view));
    }

    internal static bool IsDesktopRoot(IntPtr root)
    {
        if (!IsClass(root, "Progman") && !IsClass(root, "WorkerW")) return false;
        GetWindowThreadProcessId(GetShellWindow(), out var shell);
        GetWindowThreadProcessId(root, out var process);
        return shell != 0 && shell == process;
    }

    internal static bool IsTaskSwitchSurface(IntPtr hwnd, bool includeTaskbar = true)
    {
        var root = GetAncestor(hwnd, 2);
        if (!IsClass(root, "XamlExplorerHostIslandWindow") && !IsClass(root, "MultitaskingViewFrame")
            && !IsClass(root, "TaskSwitcherWnd")
            && !(includeTaskbar && (IsClass(root, "Shell_TrayWnd") || IsClass(root, "Shell_SecondaryTrayWnd"))))
            return false;
        GetWindowThreadProcessId(root, out var owner);
        GetWindowThreadProcessId(GetShellWindow(), out var shell);
        return shell != 0 && owner == shell;
    }

    private static bool IsClass(IntPtr window, string expected)
    {
        var name = new StringBuilder(32);
        return GetClassName(window, name, name.Capacity) == expected.Length && name.ToString() == expected;
    }

    internal static bool AreDesktopPointsBlank(IntPtr list, IReadOnlyList<POINT> points)
    {
        if (!IsDesktopIconList(list)) return false;
        // 使用已核对的原生列表做 MSAA 命中，避免全局无障碍点查误取整屏透明窗口。
        // OBJID_CLIENT 返回列表自身。CHILDID_SELF 表示落在列表表面，图标返回子项。
        var accessibleId = typeof(Accessibility.IAccessible).GUID;
        if (AccessibleObjectFromWindow(list, 0xFFFFFFFC, in accessibleId, out var accessible) != 0 || accessible == null) return false;
        try
        {
            return accessible.get_accRole(0) is (int)System.Windows.Forms.AccessibleRole.List
                && points.All(point => WindowFromPoint(point) == list && accessible.accHitTest(point.X, point.Y) is 0);
        }
        finally { Marshal.ReleaseComObject(accessible); }
    }

    internal static IntPtr MonitorAt(POINT point) => MonitorFromPoint(point, 0);
    internal static (int DoubleX, int DoubleY, int DragX, int DragY) ClickMetrics(IntPtr monitor)
    {
        var dpi = GetDpiForMonitor(monitor, 0, out var x, out _) == 0 && x > 0 ? x : GetDpiForSystem();
        return (GetSystemMetricsForDpi(36, dpi), GetSystemMetricsForDpi(37, dpi),
            GetSystemMetricsForDpi(68, dpi), GetSystemMetricsForDpi(69, dpi));
    }

    [StructLayout(LayoutKind.Sequential)] internal struct POINT { internal int X, Y; }
    [StructLayout(LayoutKind.Sequential)] internal struct RECT { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFO
    {
        internal int Size;
        internal RECT Monitor, Work;
        internal uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string? DeviceName;
    }
    private delegate bool MonitorProc(IntPtr monitor, IntPtr dc, ref RECT bounds, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc callback, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(IntPtr hwnd);
    private delegate bool EnumProc(IntPtr hwnd, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, IntPtr parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? className, string? title);
    [DllImport("user32.dll")] internal static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32.dll")] internal static extern IntPtr GetParent(IntPtr child);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] private static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] internal static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr hwnd, out RECT rectangle);
    [DllImport("user32.dll")] internal static extern bool ScreenToClient(IntPtr hwnd, ref POINT point);
    [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] internal static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] internal static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll", SetLastError = true)] internal static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")] internal static extern IntPtr WindowFromPoint(POINT point);
    [DllImport("user32.dll")] internal static extern bool IsChild(IntPtr parent, IntPtr child);
    [DllImport("user32.dll")] internal static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wp, IntPtr lp);
    [DllImport("user32.dll")] internal static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extraInfo);
    [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] internal static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr SetFocus(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetFocus();
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT point, uint flags);
    [DllImport("user32.dll")] internal static extern uint GetDoubleClickTime();
    [DllImport("oleacc.dll")]
    private static extern int AccessibleObjectFromWindow(IntPtr hwnd, uint objectId, in Guid interfaceId,
        [MarshalAs(UnmanagedType.Interface)] out Accessibility.IAccessible? accessible);
}
