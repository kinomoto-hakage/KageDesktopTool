using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace Kage.Desktop;

internal enum NativeFolderRefresh { Geometry, Retry, Recreate }

// 所有几何均为屏幕物理像素；宿主不读取工作区、样式事务或可视树。
internal sealed record NativeFolderDisplay(int X, int Y, int Width, int Height, double Scale,
    bool Visible, bool Frosted, int Strength, bool EffectsAllowed, bool CaptureTransparentInput = false, bool Moving = false);

internal sealed record NativeFolderBridge(Dispatcher Dispatcher, Func<IntPtr> Foreground,
    Action<bool> SetVisible, Action RefreshOle, Func<uint, IntPtr, IntPtr, bool> Pointer, Action CaptureLost, Func<bool> Active,
    Action<NativeBackdropFrame?> RenderBackdrop, Action<NativeFolderDisplay, NativeFolderViewport> PrepareDisplay);

internal sealed record NativeBackdropFrame(int Width, int Height, byte[] Pixels);
internal sealed record NativeFolderViewport(int X, int Y, int Width, int Height);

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

    internal bool ForegroundValid => WindowsDesktop.IsWindow(Foreground);
    internal bool Attached => !disposed && !retained && WindowsDesktop.Attached(Foreground, host)
        && (backdrop == null || WindowsDesktop.IsWindow(backdrop.DesktopHost));
    internal IntPtr Host => Attached ? host : IntPtr.Zero;
    internal bool FrostedAttached => Attached && backdrop is { Frosted: true } && host == backdrop.Handle;
    internal IntPtr ActualParent => ForegroundValid ? WindowsDesktop.GetParent(Foreground) : IntPtr.Zero;
    internal IntPtr Background => backdrop?.Handle ?? IntPtr.Zero;
    internal bool Retained => retained && backdrop != null;
    internal bool Finalized => disposed && backdrop == null && !releasing;
    internal bool ReceivingFiles => dropTarget?.ReceivingFiles == true || pendingDrops != 0;
    private int pendingDrops;

    internal bool MatchesVisibility(bool visible) => WindowsDesktop.HasVisibleStyle(Foreground) == visible
        && (backdrop == null || WindowsDesktop.HasVisibleStyle(backdrop.Handle) == visible)
        && (!visible || Attached);

    internal void Hide()
    {
        bridge.Dispatcher.VerifyAccess();
        if (ForegroundValid) bridge.SetVisible(false);
        backdrop?.Hide();
    }

    internal bool OwnsInputWindow(IntPtr window) => Attached && window != IntPtr.Zero
        && (window == Foreground || WindowsDesktop.IsChild(Foreground, window)
            || backdrop != null && window == backdrop.Handle);

    internal void Display(NativeFolderDisplay display, NativeFolderRefresh refresh = NativeFolderRefresh.Geometry)
    {
        bridge.Dispatcher.VerifyAccess();
        var active = GetForegroundWindow();
        try { DisplayCore(display, refresh); }
        finally
        {
            // 更换 owner 时 WPF 可能激活借用前景；样式草稿窗口等既有输入
            // 目标必须保留。仅撤销本次同步更新引起的前景接管。
            if (active != IntPtr.Zero && active != Foreground && WindowsDesktop.IsWindow(active)
                && GetForegroundWindow() == Foreground) SetForegroundWindow(active);
        }
    }

    private void DisplayCore(NativeFolderDisplay display, NativeFolderRefresh refresh)
    {
        if (disposed || releasing || !ForegroundValid) return;
        if (retained && (refresh == NativeFolderRefresh.Geometry || !ReleaseBackdrop())) return;
        if (retained || disposed) return;
        if (refresh != NativeFolderRefresh.Geometry) backdropFailed = false;
        var useBackdrop = display.Frosted && display.EffectsAllowed;
        var viewport = WindowsDesktop.RenderingViewport();
        bridge.PrepareDisplay(display, viewport);
        var needsWindow = useBackdrop || display.CaptureTransparentInput;
        if (!Attached || refresh == NativeFolderRefresh.Recreate && backdrop != null
            || backdrop != null && (!needsWindow || backdrop.Frosted != useBackdrop)
            || needsWindow && backdrop == null && !backdropFailed)
            // 普通回退定位失败会清空 host；其后 Geometry 只重试普通展示。
            // 外部实际脱离仍保有旧 host，可沿原 Attach 时机清除失败状态。
            Attach(needsWindow, useBackdrop, needsWindow && backdropFailed && host == IntPtr.Zero && refresh == NativeFolderRefresh.Geometry);
        if (retained || disposed) return;
        if (!display.Visible || Host == IntPtr.Zero)
        { Hide(); return; }
        if (backdrop != null && (NativeFolderFailures.Reject(this, NativeFolderFailure.PositionBackground, backdrop.Handle)
            || !backdrop.Position(display.X, display.Y, display.Width, display.Height, display.Scale, display.Strength)))
            FallBack(needsWindow);
        if (retained || disposed) return;
        bridge.SetVisible(true);
        if (NativeFolderFailures.Reject(this, NativeFolderFailure.PositionForeground, Foreground)
            || !WindowsDesktop.Position(Foreground, host, viewport.X, viewport.Y, viewport.Width, viewport.Height))
        {
            FallBack(needsWindow);
            if (retained || disposed) return;
            if (NativeFolderFailures.Reject(this, NativeFolderFailure.PositionFallback, Foreground)
                || !WindowsDesktop.Position(Foreground, host, viewport.X, viewport.Y, viewport.Width, viewport.Height))
            { host = IntPtr.Zero; Hide(); }
        }
        if (display.Moving && backdrop != null) RaiseWithinFolders();
    }

    private void RaiseWithinFolders()
    {
        IntPtr first = IntPtr.Zero;
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var process);
            if (process != Environment.ProcessId || !WindowsDesktop.IsWindowVisible(window)) return true;
            bool Background(IntPtr candidate)
            {
                var name = new System.Text.StringBuilder(128);
                GetClassName(candidate, name, name.Capacity);
                return name.ToString() == FrostedBackdrop.WindowClassName;
            }
            if (!Background(window) && !Background(GetWindow(window, 4))) return true;
            first = window; return false;
        }, IntPtr.Zero);
        if (first == IntPtr.Zero || first == Foreground) return;
        var previous = GetWindow(first, 3);
        // 不跟随 topmost 窗口进入置顶层级。
        if (previous != IntPtr.Zero && (WindowsDesktop.GetWindowLongPtr(previous, -20).ToInt64() & 8) != 0) previous = IntPtr.Zero;
        if (first == backdrop!.Handle)
        {
            WindowsDesktop.SetWindowPos(Foreground, previous, 0, 0, 0, 0, 0x213);
            return;
        }
        // 只提升到同进程 Folder 的最前端，保留前方普通应用和 topmost 窗口的层级。
        WindowsDesktop.SetWindowPos(backdrop.Handle, previous, 0, 0, 0, 0, 0x213);
        WindowsDesktop.SetWindowPos(Foreground, previous, 0, 0, 0, 0, 0x213);
    }

    private delegate bool EnumerateWindow(IntPtr window, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumerateWindow callback, IntPtr parameter);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int capacity);

    private void Attach(bool needsWindow, bool frosted, bool preserveFailure = false)
    {
        var previous = host;
        FrostedBackdrop? prepared = null;
        // 首次授权尚未完成时保留已有普通透明输入面，避免先降为 Explorer
        // 子窗口再升为 owned layered 前景，丢失 WPF 的实际呈现。
        if (needsWindow && frosted && backdrop is { Frosted: false } && !preserveFailure)
        {
            prepared = NativeFolderFailures.Reject(this, NativeFolderFailure.BeforeCreate) ? null
                : FrostedBackdrop.TryCreate(WindowsDesktop.Host(), bridge, this, true);
            if (prepared == null) return;
        }
        if (!ReleaseBackdrop(preferDetach: needsWindow) || disposed) { prepared?.Dispose(); return; }
        host = needsWindow ? WindowsDesktop.Host() : AttachExplorer();
        backdropFailed = preserveFailure;
        if (needsWindow && !backdropFailed && host != IntPtr.Zero)
        {
            backdrop = prepared ?? (NativeFolderFailures.Reject(this, NativeFolderFailure.BeforeCreate) ? null : FrostedBackdrop.TryCreate(host, bridge, this, frosted));
            if (backdrop != null && AttachBackdrop()) host = backdrop.Handle;
            else
            {
                backdropFailed = true;
                if (!ReleaseBackdrop()) return;
                host = AttachExplorer();
            }
        }
        if (host != IntPtr.Zero && previous != host) bridge.RefreshOle();
    }

    private bool AttachBackdrop()
    {
        var foreground = Foreground;
        if (NativeFolderFailures.Reject(this, NativeFolderFailure.AttachForeground, backdrop!.Handle)) return false;
        // Composition 专用窗口不提供 GDI 重定向表面；清晰前景独立参与 DWM
        // 合成，以 owner 保持层级和生命周期，不再依赖 layered 子窗口呈现。
        var extended = WindowsDesktop.GetWindowLongPtr(foreground, -20).ToInt64();
        WindowsDesktop.SetWindowLongPtr(foreground, -20, new IntPtr(extended | 0x08000000L));
        WindowsDesktop.SetParent(foreground, IntPtr.Zero);
        var style = WindowsDesktop.GetWindowLongPtr(foreground, -16).ToInt64();
        WindowsDesktop.SetWindowLongPtr(foreground, -16, new IntPtr((style & ~0x40000000L) | 0x80000000L));
        WindowsDesktop.SetWindowLongPtr(foreground, -8, backdrop.Handle);
        if (!WindowsDesktop.Attached(foreground, backdrop.Handle)) return false;
        if (NativeFolderFailures.Reject(this, NativeFolderFailure.OleInitialize, backdrop.Handle) || OleInitialize(IntPtr.Zero) < 0) return false;
        oleInitialized = true;
        dropTarget = new BackdropDropTarget(this);
        dropRegistered = !NativeFolderFailures.Reject(this, NativeFolderFailure.RegisterDrop, backdrop.Handle)
            && RegisterDragDrop(backdrop.Handle, dropTarget) >= 0;
        return dropRegistered;
    }

    private void FallBack(bool requestedBackdrop)
    {
        backdropFailed = requestedBackdrop;
        if (!ReleaseBackdrop() || disposed) return;
        host = AttachExplorer();
        bridge.RefreshOle();
    }

    private bool ReleaseBackdrop(bool preferDetach = false)
    {
        var released = backdrop;
        if (released == null) return !releasing;
        if (releasing) return false;
        releasing = true;
        try
        {
            // 只有实际 HWND 与父关系证明安全，才将唯一资源槽位交给终结路径。
            if (WindowsDesktop.DependsOn(Foreground, released.Handle))
            {
                // 健康的窗口切换只解除 owner，保留 WPF 的顶层呈现路径。
                // 出错时仍尝试原 Explorer 回退；两条逃生路径都失败才保留。
                if (preferDetach && !NativeFolderFailures.Reject(this, NativeFolderFailure.DetachForeground, released.Handle))
                    WindowsDesktop.Detach(Foreground);
                if (WindowsDesktop.DependsOn(Foreground, released.Handle)) host = AttachExplorer();
                if (WindowsDesktop.DependsOn(Foreground, released.Handle)
                    && !preferDetach && !NativeFolderFailures.Reject(this, NativeFolderFailure.DetachForeground, released.Handle))
                    WindowsDesktop.Detach(Foreground);
            }
            if (WindowsDesktop.DependsOn(Foreground, released.Handle))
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
            var releasedCapture = GetCapture();
            if (releasedCapture == released.Handle || releasedCapture == Foreground || WindowsDesktop.IsChild(Foreground, releasedCapture)) ReleaseCapture();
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
    private IntPtr AttachExplorer() => backdrop != null && WindowsDesktop.DependsOn(Foreground, backdrop.Handle)
        && NativeFolderFailures.Reject(this, NativeFolderFailure.AttachExplorer, backdrop.Handle)
        ? IntPtr.Zero : WindowsDesktop.Attach(Foreground);
    private bool AcceptDrop(BackdropDropTarget target) => ReferenceEquals(dropTarget, target)
        && Attached && backdrop != null && bridge.Active() && FileDrag.CanReceive;
    private void QueueDrop(BackdropDropTarget target, string[] paths)
    {
        pendingDrops++;
        bridge.Dispatcher.BeginInvoke(async () =>
        {
            try { if (AcceptDrop(target)) await FileDrag.ReceiveAsync(folderId, paths); }
            finally { pendingDrops--; }
        });
    }
    [DllImport("ole32.dll")] private static extern int RegisterDragDrop(IntPtr hwnd, IBackdropDropTarget target);
    [DllImport("ole32.dll")] private static extern int RevokeDragDrop(IntPtr hwnd);
    [DllImport("ole32.dll")] private static extern int OleInitialize(IntPtr reserved);
    [DllImport("ole32.dll")] private static extern void OleUninitialize();
    [DllImport("user32.dll")] private static extern IntPtr GetCapture();
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);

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
        internal bool ReceivingFiles => files && owner.AcceptDrop(this);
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
