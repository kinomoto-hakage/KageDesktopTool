using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace Kage.Desktop;

internal enum NativeFolderRefresh { Geometry, Retry, Recreate }

// 所有几何均为屏幕物理像素；宿主不读取工作区、样式事务或可视树。
internal sealed record NativeFolderDisplay(int X, int Y, int Width, int Height, double Scale,
    bool Visible, bool Frosted, int Strength, bool EffectsAllowed, bool TransparentInput = false);

internal sealed record NativeFolderBridge(Dispatcher Dispatcher, Func<IntPtr> Foreground,
    Action<IntPtr> SetOwner, Action<bool> SetVisible, Action RefreshOle, Func<uint, IntPtr, IntPtr, bool> Pointer, Action CaptureLost, Func<bool> Active);

// 借用前景 HWND，独占背景与 OLE；普通和毛玻璃挂接共享同一恢复协议。
internal sealed class NativeFolderHost(Guid folderId, NativeFolderBridge bridge) : IDisposable
{
    private IntPtr foreground;
    private IntPtr Foreground => foreground != IntPtr.Zero ? foreground : foreground = bridge.Foreground();
    private FrostedBackdrop? backdrop;
    private IntPtr host;
    private bool backdropFailed;
    private bool disposed;
    private bool retained;
    private bool releasing;
    private BackdropDropTarget? dropTarget;
    private bool oleInitialized;
    private bool dropRegistered;
    private bool popupZOrderPending;

    internal bool ForegroundValid => WindowsDesktop.IsWindow(Foreground);
    private IntPtr ForegroundParent => backdrop != null && !backdrop.HasMaterial ? backdrop.DesktopHost : host;
    internal bool Attached => !disposed && !retained && host != IntPtr.Zero
        && (backdrop?.HasMaterial == true
            ? WindowsDesktop.OwnedPopup(Foreground, backdrop.Handle)
                && WindowsDesktop.OwnedPopup(backdrop.Handle, WindowsDesktop.GetAncestor(backdrop.DesktopHost, 2))
            : WindowsDesktop.Attached(Foreground, ForegroundParent))
        && (backdrop == null || WindowsDesktop.IsWindow(backdrop.DesktopHost));
    internal IntPtr Host => Attached ? host : IntPtr.Zero;
    private bool BackdropAttached => Attached && backdrop != null && host == backdrop.Handle;
    internal bool FrostedAttached => BackdropAttached && backdrop!.HasMaterial;
    internal IntPtr ActualParent => ForegroundValid ? WindowsDesktop.GetAncestor(Foreground, 1) : IntPtr.Zero;
    internal IntPtr ActualOwner => ForegroundValid ? WindowsDesktop.GetWindow(Foreground, 4) : IntPtr.Zero;
    internal IntPtr Background => backdrop?.Handle ?? IntPtr.Zero;
    internal bool Retained => retained && backdrop != null;
    internal bool Finalized => disposed && backdrop == null && !releasing;

    internal bool OwnsInputWindow(IntPtr window) => Attached && window != IntPtr.Zero
        && (window == Foreground || WindowsDesktop.IsChild(Foreground, window)
            || BackdropAttached && window == backdrop!.Handle);

    internal void Display(NativeFolderDisplay display, NativeFolderRefresh refresh = NativeFolderRefresh.Geometry)
    {
        bridge.Dispatcher.VerifyAccess();
        if (disposed || releasing || !ForegroundValid) return;
        if (retained && (refresh == NativeFolderRefresh.Geometry || !ReleaseBackdrop())) return;
        if (refresh == NativeFolderRefresh.Recreate && backdrop != null) FallBack(display with { TransparentInput = false });
        if (retained || disposed) return;
        if (refresh != NativeFolderRefresh.Geometry) backdropFailed = false;
        var useMaterial = display.Frosted && display.EffectsAllowed;
        var useBackdrop = useMaterial || display.TransparentInput;
        if (!Attached || !useBackdrop && backdrop != null || useBackdrop && backdrop == null && !backdropFailed
            || backdrop != null && (backdrop.HasMaterial && !useMaterial || !backdrop.HasMaterial && useMaterial && !backdropFailed))
            // 普通回退定位失败会清空 host；其后 Geometry 只重试普通展示。
            // 外部实际脱离仍保有旧 host，可沿原 Attach 时机清除失败状态。
            Attach(useBackdrop, useBackdrop && backdropFailed && host == IntPtr.Zero && refresh == NativeFolderRefresh.Geometry,
                useMaterial, display.TransparentInput);
        if (retained || disposed) return;
        if (!display.Visible || Host == IntPtr.Zero)
        { bridge.SetVisible(false); backdrop?.Hide(); return; }
        bridge.SetVisible(true);
        if (backdrop?.HasMaterial == true)
        {
            if (!NativeFolderFailures.Reject(this, NativeFolderFailure.PositionBackground, backdrop.Handle)
                && !NativeFolderFailures.Reject(this, NativeFolderFailure.PositionForeground, Foreground)
                && backdrop.Position(display.X, display.Y, display.Width, display.Height, display.Scale, display.Strength, Foreground)
                && (!popupZOrderPending || WindowsDesktop.PlaceOwnedGroup(backdrop.Handle, Foreground)))
            { popupZOrderPending = false; return; }
            FallBack(display);
            if (retained || disposed) return;
            PositionFallback(display);
            return;
        }
        if (backdrop != null && (NativeFolderFailures.Reject(this, NativeFolderFailure.PositionBackground, backdrop.Handle)
            || !backdrop.Position(display.X, display.Y, display.Width, display.Height, display.Scale, display.Strength, Foreground)))
            FallBack(display);
        if (retained || disposed) return;
        if (NativeFolderFailures.Reject(this, NativeFolderFailure.PositionForeground, Foreground)
            || !WindowsDesktop.Position(Foreground, ForegroundParent, display.X, display.Y, display.Width, display.Height))
        {
            FallBack(display);
            if (retained || disposed) return;
            PositionFallback(display);
        }
    }

    private void PositionFallback(NativeFolderDisplay display)
    {
        if (!NativeFolderFailures.Reject(this, NativeFolderFailure.PositionFallback, Foreground)
            && WindowsDesktop.Position(Foreground, ForegroundParent, display.X, display.Y, display.Width, display.Height)) return;
        // 回退前景定位也失败时，普通透明输入层不能继续遮挡桌面。
        ReleaseBackdrop(); host = IntPtr.Zero; bridge.SetVisible(false);
    }

    private void Attach(bool useBackdrop, bool preserveFailure, bool useMaterial, bool transparentInput)
    {
        var previous = host;
        if (!ReleaseBackdrop() || disposed) return;
        host = AttachExplorer();
        backdropFailed = preserveFailure;
        if (useBackdrop && !backdropFailed && host != IntPtr.Zero)
        {
            if (!CreateBackdrop(useMaterial)) backdropFailed = true;
            if (retained || disposed) return;
        }
        // 材质来源失败不能令零 alpha 输入随之穿透；普通宿主不依赖捕获权限。
        if (useMaterial && transparentInput && backdrop == null && host != IntPtr.Zero) CreateBackdrop(false);
        if (host != IntPtr.Zero && previous != host) bridge.RefreshOle();
    }

    private bool CreateBackdrop(bool material)
    {
        backdrop = NativeFolderFailures.Reject(this, NativeFolderFailure.BeforeCreate) ? null : FrostedBackdrop.TryCreate(host, bridge, this, material);
        if (backdrop != null && AttachBackdrop()) { host = backdrop.Handle; return true; }
        if (ReleaseBackdrop() && !disposed) host = AttachExplorer();
        return false;
    }

    private bool AttachBackdrop()
    {
        var foreground = Foreground;
        if (NativeFolderFailures.Reject(this, NativeFolderFailure.AttachForeground, backdrop!.Handle)) return false;
        var style = WindowsDesktop.GetWindowLongPtr(foreground, -16).ToInt64();
        if (backdrop.HasMaterial)
        {
            // 材质前景只被背景拥有，不再是会随背景自动位移和裁切的 child。
            if ((style & 0x40000000L) != 0) WindowsDesktop.SetParent(foreground, IntPtr.Zero);
            if (WindowsDesktop.GetAncestor(foreground, 1) != WindowsDesktop.GetDesktopWindow()) return false;
            WindowsDesktop.SetWindowLongPtr(foreground, -16, new IntPtr((style & ~0x40000000L) | 0x80000000L));
            if (!SetOwner(backdrop.Handle) || !WindowsDesktop.OwnedPopup(foreground, backdrop.Handle)
                || !WindowsDesktop.SetWindowPos(foreground, IntPtr.Zero, 0, 0, 0, 0, 0x1 | 0x2 | 0x4 | 0x10 | 0x20 | 0x200)) return false;
            popupZOrderPending = true;
        }
        else
        {
            // 普通透明前景和输入窗口仍同属 Explorer，保留既有命中与绘制路径。
            WindowsDesktop.SetWindowLongPtr(foreground, -16, new IntPtr((style & ~0x80000000L) | 0x40000000L));
            WindowsDesktop.SetParent(foreground, backdrop.DesktopHost);
            if (!WindowsDesktop.Attached(foreground, backdrop.DesktopHost)) return false;
        }
        if (NativeFolderFailures.Reject(this, NativeFolderFailure.OleInitialize, backdrop.Handle) || OleInitialize(IntPtr.Zero) < 0) return false;
        oleInitialized = true;
        dropTarget = new BackdropDropTarget(this);
        dropRegistered = !NativeFolderFailures.Reject(this, NativeFolderFailure.RegisterDrop, backdrop.Handle)
            && RegisterDragDrop(backdrop.Handle, dropTarget) >= 0;
        return dropRegistered;
    }

    private void FallBack(NativeFolderDisplay display)
    {
        backdropFailed = display.Frosted;
        if (!ReleaseBackdrop() || disposed) return;
        host = AttachExplorer();
        if (display.TransparentInput && host != IntPtr.Zero && CreateBackdrop(false)
            && !backdrop!.Position(display.X, display.Y, display.Width, display.Height, display.Scale, display.Strength, Foreground))
        {
            if (!ReleaseBackdrop() || disposed) return;
            host = AttachExplorer();
        }
        bridge.RefreshOle();
    }

    private bool ReleaseBackdrop()
    {
        var released = backdrop;
        if (released == null) return !releasing;
        if (releasing) return false;
        releasing = true;
        try
        {
            // 只有实际 HWND、parent 和 owner 链证明安全，才将唯一资源槽位交给终结路径。
            if (WindowsDesktop.DestroyedWith(Foreground, released.Handle))
            {
                host = AttachExplorer();
                if (WindowsDesktop.DestroyedWith(Foreground, released.Handle)
                    && !NativeFolderFailures.Reject(this, NativeFolderFailure.DetachForeground, released.Handle))
                {
                    if ((WindowsDesktop.GetWindowLongPtr(Foreground, -16).ToInt64() & 0x40000000L) == 0) SetOwner(IntPtr.Zero);
                    else WindowsDesktop.SetParent(Foreground, IntPtr.Zero);
                }
            }
            if (WindowsDesktop.DestroyedWith(Foreground, released.Handle))
            {
                retained = true;
                bridge.SetVisible(false); released.Hide();
                bridge.CaptureLost();
                // 隐藏窗口不会自动归还捕获；先清本交互，再仅释放本Folder拥有的真实捕获。
                var capture = GetCapture();
                if (capture == released.Handle || capture == Foreground || WindowsDesktop.IsChild(Foreground, capture)) ReleaseCapture();
                return false;
            }
            retained = false;
            popupZOrderPending = false;
            backdrop = null;
            var revoke = dropRegistered; dropRegistered = false;
            var uninitialize = oleInitialized; oleInitialized = false;
            var registeredTarget = dropTarget; dropTarget = null;
            bridge.CaptureLost();
            if (revoke) RevokeDragDrop(released.Handle);
            if (uninitialize) OleUninitialize();
            released.Dispose();
            GC.KeepAlive(registeredTarget);
            return true;
        }
        finally { releasing = false; }
    }

    public void Dispose()
    {
        bridge.Dispatcher.VerifyAccess();
        disposed = true;
        if (ReleaseBackdrop()) host = IntPtr.Zero;
    }
    private IntPtr AttachExplorer()
    {
        if (!ForegroundValid) return IntPtr.Zero;
        if (backdrop != null && WindowsDesktop.DestroyedWith(Foreground, backdrop.Handle)
            && NativeFolderFailures.Reject(this, NativeFolderFailure.AttachExplorer, backdrop.Handle)) return IntPtr.Zero;
        if ((WindowsDesktop.GetWindowLongPtr(Foreground, -16).ToInt64() & 0x40000000L) == 0 && !SetOwner(IntPtr.Zero)) return IntPtr.Zero;
        if (backdrop != null && (WindowsDesktop.GetWindowLongPtr(Foreground, -16).ToInt64() & 0x40000000L) == 0
            && WindowsDesktop.DestroyedWith(Foreground, backdrop.Handle)) return IntPtr.Zero;
        return WindowsDesktop.Attach(Foreground);
    }

    private bool SetOwner(IntPtr owner)
    {
        try { bridge.SetOwner(owner); return true; }
        catch (InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }
    private bool AcceptDrop(BackdropDropTarget target) => ReferenceEquals(dropTarget, target)
        && BackdropAttached && bridge.Active() && FileDrag.CanReceive;
    private void QueueDrop(BackdropDropTarget target, string[] paths) => bridge.Dispatcher.BeginInvoke(async () =>
    { if (AcceptDrop(target)) await FileDrag.ReceiveAsync(folderId, paths); });
    [DllImport("ole32.dll")] private static extern int RegisterDragDrop(IntPtr hwnd, IBackdropDropTarget target);
    [DllImport("ole32.dll")] private static extern int RevokeDragDrop(IntPtr hwnd);
    [DllImport("ole32.dll")] private static extern int OleInitialize(IntPtr reserved);
    [DllImport("ole32.dll")] private static extern void OleUninitialize();
    [DllImport("user32.dll")] private static extern IntPtr GetCapture();
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();

    [ComVisible(true), Guid("00000122-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IBackdropDropTarget
    {
        [PreserveSig] int DragEnter([MarshalAs(UnmanagedType.Interface)] System.Runtime.InteropServices.ComTypes.IDataObject data, uint keys, long point, ref uint effect);
        [PreserveSig] int DragOver(uint keys, long point, ref uint effect);
        [PreserveSig] int DragLeave();
        [PreserveSig] int Drop([MarshalAs(UnmanagedType.Interface)] System.Runtime.InteropServices.ComTypes.IDataObject data, uint keys, long point, ref uint effect);
    }

    // 只接收真实 OLE 的 FileDrop，移动仍由原 FileDrag/Workspace 路径执行。
    // WPF 有色像素继续由 WPF 自己接收，空白像素由此背景 HWND 接收。
    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class BackdropDropTarget(NativeFolderHost owner) : IBackdropDropTarget
    {
        private bool files;
        private static System.Runtime.InteropServices.ComTypes.FORMATETC Format => new()
        { cfFormat = 15, dwAspect = System.Runtime.InteropServices.ComTypes.DVASPECT.DVASPECT_CONTENT,
            lindex = -1, tymed = System.Runtime.InteropServices.ComTypes.TYMED.TYMED_HGLOBAL };

        public int DragEnter(System.Runtime.InteropServices.ComTypes.IDataObject data, uint keys, long point, ref uint effect)
        { var format = Format; files = data.QueryGetData(ref format) == 0; return DragOver(keys, point, ref effect); }
        public int DragOver(uint keys, long point, ref uint effect)
        { effect = files && owner.AcceptDrop(this) ? effect & 2 : 0; return 0; }
        public int DragLeave() { files = false; return 0; }
        public int Drop(System.Runtime.InteropServices.ComTypes.IDataObject data, uint keys, long point, ref uint effect)
        {
            effect = 0;
            try
            {
                if (!owner.AcceptDrop(this)) return 0;
                var format = Format;
                data.GetData(ref format, out var medium);
                try
                {
                    var count = DragQueryFile(medium.unionmember, uint.MaxValue, null, 0);
                    var paths = new string[count];
                    for (uint i = 0; i < count; i++)
                    {
                        var text = new System.Text.StringBuilder((int)DragQueryFile(medium.unionmember, i, null, 0) + 1);
                        DragQueryFile(medium.unionmember, i, text, (uint)text.Capacity); paths[i] = text.ToString();
                    }
                    owner.QueueDrop(this, paths);
                }
                finally { ReleaseStgMedium(ref medium); }
            }
            catch (COMException) { }
            finally { files = false; }
            return 0;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern uint DragQueryFile(IntPtr drop, uint index, System.Text.StringBuilder? path, uint length);
        [DllImport("ole32.dll")] private static extern void ReleaseStgMedium(ref System.Runtime.InteropServices.ComTypes.STGMEDIUM medium);
    }
}
