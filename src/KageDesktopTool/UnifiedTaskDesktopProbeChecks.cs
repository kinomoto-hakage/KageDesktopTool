using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Kage.Desktop;

// 仅供隔离检查操作并还原虚拟桌面与 Shell 固定状态。
internal sealed class DesktopPinCandidate : IDisposable
{
    private readonly WindowsTaskViews views;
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
        views = new WindowsTaskViews();
        try { manager = WindowsVirtualDesktops.Connect(); }
        catch { views.Dispose(); throw; }
    }

    internal void Pin(IntPtr hwnd) => views.Pin(hwnd);
    internal void Unpin(IntPtr hwnd) => views.Unpin(hwnd);
    internal bool IsPinned(IntPtr hwnd) => views.IsPinned(hwnd);
    internal bool OnCurrent(IntPtr hwnd) => manager.IsWindowOnCurrentVirtualDesktop(hwnd);
    internal void MoveToDesktop(IntPtr hwnd, Guid desktop) => manager.MoveWindowToDesktop(hwnd, ref desktop);

    internal void SwitchFixtureDesktop(Guid desktop)
    {
        if (!DesktopIds().Contains(desktop)) throw new InvalidOperationException("拒绝切换到未核验的桌面");
        var service = new Guid("C5E0CDCA-7B6E-41B2-9FC4-D93975CC467B"); var iid = typeof(IDesktopManagerInternal).GUID;
        var desktops = (IDesktopManagerInternal)views.QueryService(service, iid);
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
        var desktops = (IDesktopManagerInternal)views.QueryService(service, iid);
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

    public void Dispose()
    {
        Marshal.ReleaseComObject(manager);
        views.Dispose();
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
