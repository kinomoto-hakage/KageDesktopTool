using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace Kage.Desktop;

internal sealed partial class UnifiedTask
{
    private readonly Dictionary<IntPtr, long> dialogActivity = new();
    private WinEventCallback? windowEvent;
    private IntPtr windowEvents, foregroundEvents;
    private IntPtr lastDialog;

    private static IntPtr HandleOf(Window? window) => window == null ? IntPtr.Zero : new WindowInteropHelper(window).Handle;

    private static bool IsShown(Window? window) => window is { IsVisible: true, WindowState: not WindowState.Minimized }
        && IsShown(HandleOf(window));

    private static bool IsShown(IntPtr window) => WindowsDesktop.IsWindowVisible(window) && !IsIconic(window)
        && DwmGetWindowAttribute(window, 14, out var cloak, sizeof(int)) == 0 && cloak == 0;

    private bool IsShownFolder(FolderHeader folder)
    {
        var host = folder.NativeHost;
        return runtime.FoldersVisibleForDisplay && folder.IsVisible && host.Attached
            && WindowsDesktop.IsWindowVisible(folder.Handle)
            && (host.Background == IntPtr.Zero || IsShown(host.Background));
    }

    private bool IsPanel(IntPtr hwnd) => hwnd == HandleOf(runtime.NotesPanel) || hwnd == HandleOf(runtime.NotesLayout?.Bookmark);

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

    private IntPtr CurrentDialog()
    {
        var foreground = WindowsDesktop.GetForegroundWindow();
        var best = IntPtr.Zero;
        var bestActivity = long.MinValue;
        EnumThreadWindows(GetCurrentThreadId(), (hwnd, _) =>
        {
            if (!IsWindowEnabled(hwnd) || !IsShown(hwnd) || !IsDialog(hwnd)) return true;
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
        windowEvent = ObserveWindow;
        // 本进程 HWND 的可见性与位置可在原生模态消息循环内改变。
        windowEvents = SetWinEventHook(0x8001, 0x8018, IntPtr.Zero, windowEvent, (uint)Environment.ProcessId, 0, 0);
        foregroundEvents = SetWinEventHook(3, 3, IntPtr.Zero, windowEvent, 0, 0, 0);
        if (windowEvents == IntPtr.Zero || foregroundEvents == IntPtr.Zero)
            throw new InvalidOperationException("无法观察统一任务的窗口变化。");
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
