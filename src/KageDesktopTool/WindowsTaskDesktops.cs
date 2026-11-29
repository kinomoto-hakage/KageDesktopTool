using System;
using System.Runtime.InteropServices;

namespace Kage.Desktop;

internal sealed class WindowsTaskViews : IDisposable
{
    private readonly object shell;
    private readonly IApplicationViewCollection views;
    private readonly IVirtualDesktopPinnedApps pinned;

    internal WindowsTaskViews()
    {
        shell = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("C2F03A33-21F5-47FA-B4BB-156362A2F239"))!)!;
        try
        {
            var viewService = typeof(IApplicationViewCollection).GUID;
            views = (IApplicationViewCollection)QueryService(viewService, viewService);
            try
            {
                pinned = (IVirtualDesktopPinnedApps)QueryService(new Guid("B5A399E7-1C87-46B8-88E9-FC5747B171BD"),
                    typeof(IVirtualDesktopPinnedApps).GUID);
            }
            catch { Marshal.ReleaseComObject(views); throw; }
        }
        catch { Marshal.ReleaseComObject(shell); throw; }
    }

    internal object QueryService(Guid service, Guid iid) => ((IShellServiceProvider)shell).QueryService(ref service, ref iid);
    internal bool IsPinned(IntPtr hwnd) => WithView(hwnd, pinned.IsViewPinned);
    internal void Pin(IntPtr hwnd) => WithView(hwnd, view => { pinned.PinView(view); return true; });
    internal void Unpin(IntPtr hwnd) => WithView(hwnd, view => { pinned.UnpinView(view); return true; });

    private bool WithView(IntPtr hwnd, Func<object, bool> action)
    {
        views.GetViewForHwnd(hwnd, out var view);
        if (view == null) throw new COMException("Shell 尚未登记统一任务。", unchecked((int)0x8002802B));
        try { return action(view); }
        finally { Marshal.ReleaseComObject(view); }
    }

    public void Dispose()
    {
        Marshal.ReleaseComObject(pinned);
        Marshal.ReleaseComObject(views);
        Marshal.ReleaseComObject(shell);
    }

    // 沿用先行检查验证过的 Shell 接口，用于固定单个 HWND。接口失效时保留托盘并重试。
    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellServiceProvider
    {
        [return: MarshalAs(UnmanagedType.IUnknown)] object QueryService(ref Guid service, ref Guid iid);
    }

    [ComImport, Guid("1841C6D7-4F9D-42C0-AF41-8747538F10E5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationViewCollection
    {
        void GetViews(out IntPtr array);
        void GetViewsByZOrder(out IntPtr array);
        void GetViewsByAppUserModelId([MarshalAs(UnmanagedType.LPWStr)] string id, out IntPtr array);
        void GetViewForHwnd(IntPtr hwnd, [MarshalAs(UnmanagedType.IUnknown)] out object view);
    }

    [ComImport, Guid("4CE81583-1E4C-4632-A621-07A53543148F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVirtualDesktopPinnedApps
    {
        [return: MarshalAs(UnmanagedType.Bool)] bool IsAppIdPinned([MarshalAs(UnmanagedType.LPWStr)] string id);
        void PinAppId([MarshalAs(UnmanagedType.LPWStr)] string id);
        void UnpinAppId([MarshalAs(UnmanagedType.LPWStr)] string id);
        [return: MarshalAs(UnmanagedType.Bool)] bool IsViewPinned([MarshalAs(UnmanagedType.IUnknown)] object view);
        void PinView([MarshalAs(UnmanagedType.IUnknown)] object view);
        void UnpinView([MarshalAs(UnmanagedType.IUnknown)] object view);
    }
}

[ComImport, Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IVirtualDesktopManager
{
    [return: MarshalAs(UnmanagedType.Bool)] bool IsWindowOnCurrentVirtualDesktop(IntPtr hwnd);
    Guid GetWindowDesktopId(IntPtr hwnd);
    void MoveWindowToDesktop(IntPtr hwnd, ref Guid desktopId);
}

internal static class WindowsVirtualDesktops
{
    internal static IVirtualDesktopManager Connect() => (IVirtualDesktopManager)Activator.CreateInstance(
        Type.GetTypeFromCLSID(new Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A"))!)!;
}
