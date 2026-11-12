using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Kage.Desktop;

// 仅供 02 的隔离原生候选；内部接口没有 Windows 兼容性承诺，不接入日常运行。
// 方法次序参考 Microsoft TypeAgent 的 WindowsVirtualDesktopService；公开接口仅负责查询。
internal sealed class DesktopPinCandidate : IDisposable
{
    private readonly object shell;
    private readonly IApplicationViewCollection views;
    private readonly IVirtualDesktopPinnedApps pinned;
    private readonly IVirtualDesktopManager manager;

    internal static async Task<DesktopPinCandidate> WaitReadyAsync(Action<int, Exception> waiting)
    {
        var attempt = 0;
        while (true)
        {
            attempt++;
            try { return new DesktopPinCandidate(); }
            catch (Exception error) when (attempt < 40 && (error.HResult is unchecked((int)0x80004001)
                or unchecked((int)0x800706BA) or unchecked((int)0x80010108)))
            {
                waiting(attempt, error);
                await Task.Delay(250);
            }
        }
    }

    internal DesktopPinCandidate()
    {
        shell = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("C2F03A33-21F5-47FA-B4BB-156362A2F239"))!)!;
        var acquired = new List<object> { shell };
        try
        {
            var provider = (IShellServiceProvider)shell;
            var viewService = typeof(IApplicationViewCollection).GUID;
            var viewInterface = viewService;
            views = (IApplicationViewCollection)provider.QueryService(ref viewService, ref viewInterface);
            acquired.Add(views);
            var pinService = new Guid("B5A399E7-1C87-46B8-88E9-FC5747B171BD");
            var pinInterface = typeof(IVirtualDesktopPinnedApps).GUID;
            pinned = (IVirtualDesktopPinnedApps)provider.QueryService(ref pinService, ref pinInterface);
            acquired.Add(pinned);
            manager = (IVirtualDesktopManager)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A"))!)!;
        }
        catch
        {
            foreach (var resource in acquired.AsEnumerable().Reverse()) Marshal.ReleaseComObject(resource);
            throw;
        }
    }

    internal void Pin(IntPtr hwnd) => WithView(hwnd, view => { pinned.PinView(view); return true; });
    internal void Unpin(IntPtr hwnd) => WithView(hwnd, view => { pinned.UnpinView(view); return true; });
    internal bool IsPinned(IntPtr hwnd) => WithView(hwnd, pinned.IsViewPinned);
    internal bool OnCurrent(IntPtr hwnd) => manager.IsWindowOnCurrentVirtualDesktop(hwnd);
    internal void MoveToDesktop(IntPtr hwnd, Guid desktop) => manager.MoveWindowToDesktop(hwnd, ref desktop);

    internal void SwitchFixtureDesktop(Guid desktop)
    {
        if (!DesktopIds().Contains(desktop)) throw new InvalidOperationException("拒绝切换到未核验的桌面");
        var service = new Guid("C5E0CDCA-7B6E-41B2-9FC4-D93975CC467B"); var iid = typeof(IDesktopManagerInternal).GUID;
        var desktops = (IDesktopManagerInternal)((IShellServiceProvider)shell).QueryService(ref service, ref iid);
        object? target = null;
        try { target = desktops.FindDesktop(ref desktop); desktops.SwitchDesktop(target); }
        finally { if (target != null) Marshal.ReleaseComObject(target); Marshal.ReleaseComObject(desktops); }
    }

    internal Guid CurrentDesktop()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops");
        if (key?.GetValue("CurrentVirtualDesktop") is not byte[] bytes || bytes.Length != 16)
            throw new InvalidOperationException("无法只读取得当前虚拟桌面身份");
        var current = new Guid(bytes);
        if (!DesktopIds().Contains(current)) throw new InvalidOperationException("当前桌面身份不在真实桌面集合中");
        return current;
    }

    internal void RemoveFixtureDesktop(Guid created, Guid original, Guid[] before)
    {
        if (before.Contains(created) || !before.Contains(original)
            || !DesktopIds().Order().SequenceEqual(before.Append(created).Order()))
            throw new InvalidOperationException("夹具桌面恢复边界已变化，保留现场");
        var service = new Guid("C5E0CDCA-7B6E-41B2-9FC4-D93975CC467B");
        var iid = typeof(IDesktopManagerInternal).GUID;
        var desktops = (IDesktopManagerInternal)((IShellServiceProvider)shell).QueryService(ref service, ref iid);
        object? target = null, fallback = null;
        try
        {
            target = desktops.FindDesktop(ref created);
            fallback = desktops.FindDesktop(ref original);
            desktops.RemoveDesktop(target, fallback);
        }
        finally
        {
            if (fallback != null) Marshal.ReleaseComObject(fallback);
            if (target != null) Marshal.ReleaseComObject(target);
            Marshal.ReleaseComObject(desktops);
        }
    }

    internal Guid[] DesktopIds()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops");
        if (key?.GetValue("VirtualDesktopIDs") is not byte[] bytes || bytes.Length == 0 || bytes.Length % 16 != 0)
            throw new InvalidOperationException("无法只读取得虚拟桌面身份集合");
        return Enumerable.Range(0, bytes.Length / 16).Select(i => new Guid(bytes.AsSpan(i * 16, 16))).ToArray();
    }

    private bool WithView(IntPtr hwnd, Func<object, bool> action)
    {
        views.GetViewForHwnd(hwnd, out var view);
        try { return action(view); }
        finally { Marshal.ReleaseComObject(view); }
    }

    public void Dispose()
    {
        Marshal.ReleaseComObject(manager);
        Marshal.ReleaseComObject(pinned);
        Marshal.ReleaseComObject(views);
        Marshal.ReleaseComObject(shell);
    }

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

    [ComImport, Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVirtualDesktopManager
    {
        [return: MarshalAs(UnmanagedType.Bool)] bool IsWindowOnCurrentVirtualDesktop(IntPtr hwnd);
        Guid GetWindowDesktopId(IntPtr hwnd);
        void MoveWindowToDesktop(IntPtr hwnd, ref Guid desktopId);
    }

    // 只使用 FindDesktop／RemoveDesktop 的已核对槽位，不用未核对版本的桌面切换方法。
    [ComImport, Guid("53F5CA0B-158F-4124-900C-057158060B27"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopManagerInternal
    {
        int GetCount();
        void MoveViewToDesktop(IntPtr view, IntPtr desktop);
        bool CanViewMoveDesktops(IntPtr view);
        IntPtr GetCurrentDesktop();
        IntPtr GetDesktops();
        [PreserveSig] int GetAdjacentDesktop(IntPtr from, int direction, out IntPtr desktop);
        void SwitchDesktop([MarshalAs(UnmanagedType.IUnknown)] object desktop);
        void SwitchDesktopAndMoveForegroundView(IntPtr desktop);
        IntPtr CreateDesktop();
        void MoveDesktop(IntPtr desktop, int index);
        void RemoveDesktop([MarshalAs(UnmanagedType.IUnknown)] object desktop, [MarshalAs(UnmanagedType.IUnknown)] object fallback);
        [return: MarshalAs(UnmanagedType.IUnknown)] object FindDesktop(ref Guid id);
    }
}
