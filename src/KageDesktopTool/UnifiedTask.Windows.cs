using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace Kage.Desktop;

internal sealed partial class UnifiedTask
{
    private readonly Dictionary<IntPtr, long> dialogActivity = new();
    private readonly HashSet<Window> modalWindows = [];
    private Window? lastPanel;
    private WinEventCallback? windowEvent;
    private IntPtr windowEvents, foregroundEvents;
    private IntPtr lastDialog;
    private IntPtr lastForeground, foregroundBeforeSwitcher;
    private Window? panelBeforeSwitcher;
    private bool switcherOpen;

    private static IntPtr HandleOf(Window? window) => window == null ? IntPtr.Zero : new WindowInteropHelper(window).Handle;

    private static bool IsShown(Window? window) => window is { IsVisible: true, WindowState: not WindowState.Minimized }
        && IsShown(HandleOf(window));

    private static bool IsShown(IntPtr window) => WindowsDesktop.IsWindowVisible(window) && !IsIconic(window)
        && IsUncloaked(window);

    private static bool IsUncloaked(IntPtr window) => DwmGetWindowAttribute(window, 14, out var cloak, sizeof(int)) == 0 && cloak == 0;
    internal bool IsOnCurrentDesktop(Window window) => IsUncloaked(HandleOf(window));
    internal bool OwnsTaskWindow(IntPtr hwnd) => hwnd == Handle || InOwnerChain(hwnd);

    private bool IsShownFolder(FolderHeader folder)
    {
        var host = folder.NativeHost;
        return runtime.FoldersVisibleForDisplay && folder.IsVisible && host.Attached
            && WindowsDesktop.IsWindowVisible(folder.Handle)
            && (host.Background == IntPtr.Zero || IsShown(host.Background));
    }

    private bool IsPanel(IntPtr hwnd) => hwnd == HandleOf(runtime.NotesPanel) || hwnd == HandleOf(runtime.NotesLayout?.Bookmark);

    internal void TrackPanel(Window window)
    {
        window.Activated += (_, _) => lastPanel = window;
        window.IsKeyboardFocusWithinChanged += (_, e) => { if (e.NewValue is true) lastPanel = window; };
        window.PreviewMouseDown += (_, _) => lastPanel = window;
        window.Closed += (_, _) => { if (ReferenceEquals(lastPanel, window)) lastPanel = null; };
    }

    internal void RecordPanelPointerUse(FolderHeader folder) => lastPanel = folder;

    private bool ActivatePanel(Window? panel)
    {
        if (panel is FolderHeader folder)
            return IsShownFolder(folder) && IsWindowEnabled(folder.Handle) && WindowsDesktop.FocusFolder(folder.Handle);
        return IsShown(panel) && IsWindowEnabled(HandleOf(panel)) && ActivateWindow(HandleOf(panel));
    }

    private bool ActivateWindow(IntPtr hwnd) => runtime.PreserveSelectionWhileActivating(hwnd, () => SetForegroundWindow(hwnd));

    internal bool ModalAllows(Window? allowed = null)
    {
        var modal = CurrentDialog(modalOnly: true);
        if (modal != IntPtr.Zero)
        {
            if (modal == HandleOf(allowed)) return true;
            ActivateWindow(modal);
            runtime.ReportTaskBlocked("请先处理当前工具对话框，再继续操作。");
            return false;
        }
        if (!HasRemoteModal()) return true;
        BlockRemoteModal();
        return false;
    }

    private void BlockRemoteModal() => runtime.ReportTaskBlocked("其他虚拟桌面上的工具对话框正在等待处理。请自行返回该桌面处理后重试。");

    private bool InOwnerChain(IntPtr hwnd)
    {
        for (var owner = GetWindow(hwnd, 4); owner != IntPtr.Zero; owner = GetWindow(owner, 4))
            if (owner == Handle) return true;
        return false;
    }

    private static bool IsNativeDialog(IntPtr hwnd)
    {
        var name = new StringBuilder(32);
        return GetClassName(hwnd, name, name.Capacity) != 0 && name.ToString() == "#32770";
    }

    private bool IsDialog(IntPtr hwnd) => hwnd != Handle && !IsPanel(hwnd) && InOwnerChain(hwnd)
        && (HwndSource.FromHwnd(hwnd)?.RootVisual is Window || IsNativeDialog(hwnd));

    private bool IsModal(IntPtr hwnd) => modalWindows.Any(window => HandleOf(window) == hwnd)
        || IsNativeDialog(hwnd) && GetWindow(hwnd, 4) is var owner && owner != IntPtr.Zero && !IsWindowEnabled(owner);

    private bool HasRemoteModal()
    {
        if (IsWindowEnabled(Handle)) return false;
        var found = false;
        EnumThreadWindows(GetCurrentThreadId(), (hwnd, _) =>
        {
            found = IsWindowEnabled(hwnd) && WindowsDesktop.IsWindowVisible(hwnd) && !IsIconic(hwnd)
                && IsDialog(hwnd) && IsModal(hwnd) && !IsShown(hwnd);
            return !found;
        }, IntPtr.Zero);
        return found;
    }

    private IntPtr CurrentDialog(bool modalOnly = false)
    {
        var foreground = WindowsDesktop.GetForegroundWindow();
        var best = IntPtr.Zero;
        var bestActivity = long.MinValue;
        EnumThreadWindows(GetCurrentThreadId(), (hwnd, _) =>
        {
            if (!IsWindowEnabled(hwnd) || !IsShown(hwnd) || !IsDialog(hwnd)
                || modalOnly && !IsModal(hwnd)) return true;
            // 按原生叠放次序查找，已被选择器禁用的所有者无需参与。
            if (modalOnly) { best = hwnd; return false; }
            var lastActive = hwnd == foreground ? long.MaxValue : dialogActivity.GetValueOrDefault(hwnd);
            if (lastActive <= bestActivity) return true;
            best = hwnd;
            bestActivity = lastActive;
            return true;
        }, IntPtr.Zero);
        return best;
    }

    private void StartWindowObservation()
    {
        lastForeground = WindowsDesktop.GetForegroundWindow();
        windowEvent = ObserveWindow;
        // 本进程 HWND 的可见性与位置可在原生模态消息循环内改变。
        windowEvents = SetWinEventHook(0x8001, 0x8018, IntPtr.Zero, windowEvent, (uint)Environment.ProcessId, 0, 0);
        foregroundEvents = SetWinEventHook(3, 3, IntPtr.Zero, windowEvent, 0, 0, 0);
        if (windowEvents == IntPtr.Zero || foregroundEvents == IntPtr.Zero)
            throw new InvalidOperationException("无法观察统一任务的窗口变化。");
    }

    private void ObserveTaskActivation(IntPtr hwnd)
    {
        var inSwitcher = WindowsDesktop.IsTaskSwitchSurface(hwnd, includeTaskbar: false);
        if (inSwitcher && !switcherOpen)
        {
            foregroundBeforeSwitcher = lastForeground;
            panelBeforeSwitcher = lastPanel;
        }
        else if (switcherOpen && !inSwitcher)
        {
            // Shell 可能直接激活上次使用的 owned popup。退出切换器并返回原 HWND 时保留现场。
            if (hwnd != Handle && hwnd != foregroundBeforeSwitcher && OwnsTaskWindow(hwnd))
                QueueActivation(hwnd, panelBeforeSwitcher);
            panelBeforeSwitcher = null;
        }
        switcherOpen = inSwitcher;
        lastForeground = hwnd;
    }

    private void StopWindowObservation()
    {
        if (windowEvents != IntPtr.Zero) UnhookWinEvent(windowEvents);
        if (foregroundEvents != IntPtr.Zero) UnhookWinEvent(foregroundEvents);
    }

    private void ObserveWindow(IntPtr hook, uint kind, IntPtr hwnd, int objectId, int childId, uint threadId, uint time)
    {
        if (disposed || hwnd == IntPtr.Zero || objectId != 0 || childId != 0) return;
        switch (kind)
        {
            case 3: // EVENT_SYSTEM_FOREGROUND
                ObserveTaskActivation(hwnd);
                if (threadId == GetCurrentThreadId() && IsDialog(hwnd)) dialogActivity[hwnd] = ++activity;
                var dialog = CurrentDialog();
                if (dialog == lastDialog) return;
                lastDialog = dialog;
                break;
            case 0x8001: // EVENT_OBJECT_DESTROY
                if (!dialogActivity.Remove(hwnd) && hwnd != lastDialog) return;
                break;
            case 0x8002: // EVENT_OBJECT_SHOW
            case 0x8003: // EVENT_OBJECT_HIDE
            case 0x8004: // EVENT_OBJECT_REORDER
            case 0x800A: // EVENT_OBJECT_STATECHANGE
            case 0x800B: // EVENT_OBJECT_LOCATIONCHANGE
            case 0x8017: // EVENT_OBJECT_CLOAKED
            case 0x8018: // EVENT_OBJECT_UNCLOAKED
                if (!IsPanel(hwnd) && !IsDialog(hwnd) && hwnd != Handle) return;
                break;
            default:
                return;
        }
        InvalidatePreview();
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(IntPtr hwnd);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int capacity);
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
    private delegate bool EnumWindowCallback(IntPtr hwnd, IntPtr parameter);
    [DllImport("user32.dll")]
    private static extern bool EnumThreadWindows(uint thread, EnumWindowCallback callback, IntPtr parameter);
    private delegate void WinEventCallback(IntPtr hook, uint kind, IntPtr hwnd, int objectId, int childId, uint threadId, uint time);
    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEventCallback callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);
}
