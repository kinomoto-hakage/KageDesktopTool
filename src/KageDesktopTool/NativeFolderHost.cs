using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kage.Workspace;

namespace Kage.Desktop;

internal enum NativeFolderRefresh { Geometry, Retry, Recreate }

// 所有几何均为屏幕物理像素；宿主不读取工作区、样式事务或可视树。
internal sealed record NativeFolderDisplay(int X, int Y, int Width, int Height, double Scale,
    bool Visible, bool Frosted, int Strength, bool EffectsAllowed, bool TransparentInput = false,
    NativeFolderBounds? OrdinaryViewport = null);

internal sealed record NativeFolderBounds(int X, int Y, int Width, int Height)
{
    // 同屏交互使用整个工作区；只有跨屏过渡才扩大到相交工作区的包络。
    // 不改变业务 Panel，也不把屏幕空洞判为业务可放置区域。
    internal static NativeFolderBounds ForPanel(NativeFolderDisplay panel, IReadOnlyList<DisplayArea> displays)
    {
        var touched = displays.Where(area => panel.X < (long)area.X + area.Width && (long)panel.X + panel.Width > area.X
            && panel.Y < (long)area.Y + area.Height && (long)panel.Y + panel.Height > area.Y).ToArray();
        if (touched.Length == 0) throw new InvalidOperationException("可见面板没有对应的实际工作区。");
        var left = Math.Min(panel.X, touched.Min(area => area.X));
        var top = Math.Min(panel.Y, touched.Min(area => area.Y));
        var right = Math.Max((long)panel.X + panel.Width, touched.Max(area => (long)area.X + area.Width));
        var bottom = Math.Max((long)panel.Y + panel.Height, touched.Max(area => (long)area.Y + area.Height));
        return new(left, top, checked((int)(right - left)), checked((int)(bottom - top)));
    }
}

internal sealed record NativeFolderBridge(Dispatcher Dispatcher, Func<IntPtr> Foreground,
    Action<bool> SetVisible, Func<bool> IsVisible, Action<NativeFolderDisplay, NativeFolderBounds> SetGeometry,
    Action RefreshOle, Func<uint, IntPtr, IntPtr, bool> Pointer, Action CaptureLost, Func<bool> Active,
    Action<BitmapSource?, NativeFolderBounds?> SetMaterial);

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
    private HwndSource? foregroundSource;

    internal bool ForegroundValid => WindowsDesktop.IsWindow(Foreground);
    internal bool Attached => !disposed && !retained && host != IntPtr.Zero && WindowsDesktop.DesktopOwned(Foreground, host)
        && (backdrop == null || WindowsDesktop.Attached(backdrop.Handle, backdrop.DesktopHost)
            && WindowsDesktop.GetAncestor(backdrop.DesktopHost, 2) == host);
    internal IntPtr Host => Attached ? backdrop?.Handle ?? host : IntPtr.Zero;
    private bool BackdropAttached => Attached && backdrop != null;
    internal bool FrostedAttached => BackdropAttached && backdrop!.HasMaterial;
    internal IntPtr ActualParent => ForegroundValid ? WindowsDesktop.GetParent(Foreground) : IntPtr.Zero;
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
        PrepareForeground(display);
        // WPF 逻辑状态尚未显示时，先定位隐藏的原生包络，再首次显示。
        // 原生或祖先被外部隐藏不等于 WPF Hide，仍沿原 show=true 路径恢复。
        var showAfterPosition = !bridge.IsVisible();
        if (!showAfterPosition) bridge.SetVisible(true);
        if (backdrop != null && (NativeFolderFailures.Reject(this, NativeFolderFailure.PositionBackground, backdrop.Handle)
            || !backdrop.Position(display.X, display.Y, display.Width, display.Height, display.Scale, display.Strength, Foreground, ForegroundBounds(display))))
            FallBack(display);
        if (retained || disposed) return;
        if (NativeFolderFailures.Reject(this, NativeFolderFailure.PositionForeground, Foreground)
            || !PositionForeground(display, !showAfterPosition))
        {
            FallBack(display);
            if (retained || disposed) return;
            if (NativeFolderFailures.Reject(this, NativeFolderFailure.PositionFallback, Foreground)
                || !PositionForeground(display, !showAfterPosition))
            {
                // 回退可能已经建立普通透明输入层。前景无法定位时也必须结束该层，
                // 否则不可见的 Folder 仍会遮挡桌面输入；安全脱离失败仍由 retained 保护。
                ReleaseBackdrop();
                host = IntPtr.Zero;
                bridge.SetVisible(false);
            }
        }
        if (showAfterPosition && Host != IntPtr.Zero) bridge.SetVisible(true);
    }

    private NativeFolderBounds ForegroundBounds(NativeFolderDisplay display) =>
        display.OrdinaryViewport ?? NativeFolderBounds.ForPanel(display, WindowsDesktop.Displays());

    private void PrepareForeground(NativeFolderDisplay display) => bridge.SetGeometry(display, ForegroundBounds(display));

    private bool PositionForeground(NativeFolderDisplay display, bool show = true)
    {
        var bounds = ForegroundBounds(display);
        // 显示实际路径可能已因创建／定位失败回退，不能沿用最初的材质意图。
        bridge.SetGeometry(display, bounds);
        if (WindowsDesktop.DesktopOwned(Foreground, host)
            && WindowsDesktop.GetWindowRect(Foreground, out var actual)
            && actual.Left == bounds.X && actual.Top == bounds.Y
            && actual.Right - actual.Left == bounds.Width && actual.Bottom - actual.Top == bounds.Height
            && (!show || WindowsDesktop.IsWindowVisible(Foreground))) return true;
        return WindowsDesktop.PositionDesktopOwned(Foreground, host, bounds.X, bounds.Y, bounds.Width, bounds.Height, show);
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
        backdrop = NativeFolderFailures.Reject(this, NativeFolderFailure.BeforeCreate) ? null
            : FrostedBackdrop.TryCreate(WindowsDesktop.Host(), bridge, this, material);
        if (backdrop != null && AttachBackdrop()) return true;
        if (ReleaseBackdrop() && !disposed) host = AttachExplorer();
        return false;
    }

    private bool AttachBackdrop()
    {
        if (NativeFolderFailures.Reject(this, NativeFolderFailure.AttachForeground, backdrop!.Handle)) return false;
        if (!WindowsDesktop.DesktopOwned(Foreground, host)) return false;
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
            && !backdrop!.Position(display.X, display.Y, display.Width, display.Height, display.Scale, display.Strength, Foreground, ForegroundBounds(display)))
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
            // 只有实际 HWND 与父关系证明安全，才将唯一资源槽位交给终结路径。
            if (WindowsDesktop.Attached(Foreground, released.Handle))
            {
                host = AttachExplorer();
                if (WindowsDesktop.Attached(Foreground, released.Handle)
                    && !NativeFolderFailures.Reject(this, NativeFolderFailure.DetachForeground, released.Handle))
                    WindowsDesktop.SetParent(Foreground, IntPtr.Zero);
            }
            if (WindowsDesktop.Attached(Foreground, released.Handle))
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
        foregroundSource?.RemoveHook(ForegroundMessage); foregroundSource = null;
    }
    private IntPtr AttachExplorer()
    {
        if (backdrop != null && WindowsDesktop.Attached(Foreground, backdrop.Handle)
            && NativeFolderFailures.Reject(this, NativeFolderFailure.AttachExplorer, backdrop.Handle)) return IntPtr.Zero;
        var root = WindowsDesktop.OwnByDesktop(Foreground);
        if (root != IntPtr.Zero && foregroundSource == null)
        {
            foregroundSource = HwndSource.FromHwnd(Foreground);
            foregroundSource?.AddHook(ForegroundMessage);
        }
        return root;
    }

    // 激活与真实键盘焦点不应将桌面 Folder 提到普通应用上方。
    // 只调整本 HWND 的既有定位请求，不递归定位，不吞掉 WPF 消息处理。
    private IntPtr ForegroundMessage(IntPtr window, int message, IntPtr wp, IntPtr lp, ref bool handled)
    {
        if (message == 0x46 && lp != IntPtr.Zero && !disposed && WindowsDesktop.DesktopOwned(window, host))
        {
            var position = Marshal.PtrToStructure<WindowPosition>(lp);
            position.After = new IntPtr(1); position.Flags &= ~4u;
            Marshal.StructureToPtr(position, lp, false);
        }
        return IntPtr.Zero;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPosition { internal IntPtr Window, After; internal int X, Y, Width, Height; internal uint Flags; }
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
