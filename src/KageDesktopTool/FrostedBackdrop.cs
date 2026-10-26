using System;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using WinRT;

namespace Kage.Desktop;

// 材质模式使用桌面拥有的背景和其拥有的清晰 WPF popup；普通透明输入层与 WPF 同属 Explorer。
// 只有材质模式获取实时 GPU 帧，普通输入层不绘制后方画面或改变着色 alpha。
internal sealed class FrostedBackdrop : IDisposable
{
    internal IntPtr Handle { get; private set; }
    internal IntPtr DesktopHost { get; }
    internal bool HasMaterial { get; }
    private Compositor? compositor;
    private DesktopWindowTarget? target;
    private SpriteVisual? visual;
    private DesktopBackdropSource? source;
    private CanvasSwapChain? swapChain;
    private GaussianBlurEffect? blur;
    private Action<CanvasBitmap>? renderer;
    private volatile bool renderFailed;
    private int sampleX, sampleY, sampleWidth = 1, sampleHeight = 1;
    private readonly WindowProcedure procedure;
    private IntPtr previousProcedure;
    private NativeFolderBridge? bridge;
    private static IntPtr queueController;

    internal static FrostedBackdrop? TryCreate(IntPtr desktopHost, NativeFolderBridge bridge, NativeFolderHost host, bool material = true)
    {
        if (material && !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return null;
        try { return new FrostedBackdrop(desktopHost, bridge, host, material); }
        catch (Exception) { return null; }
    }

    private FrostedBackdrop(IntPtr desktopHost, NativeFolderBridge bridge, NativeFolderHost host, bool material)
    {
        DesktopHost = desktopHost;
        HasMaterial = material;
        this.bridge = bridge;
        procedure = WindowMessage;
        try
        {
            var owner = GetAncestor(desktopHost, 2);
            if (owner == IntPtr.Zero) throw new InvalidOperationException("桌面宿主不可用。");
            // 普通透明宿主没有重定向画面：后方直接实时可见，User32 仍统一命中。
            // 不创建额外 layered alpha，不申请捕获权限或保存背景副本。
            // 普通 child 采用透明绘制顺序，避免旧下层像素停留；命中仍须通过真实输入单独核对。
            Handle = CreateWindowEx(0x08000080u | (material ? 0u : 0x00200020u), "STATIC", "",
                material ? 0x80000000u : 0x40000000u,
                0, 0, 1, 1, material ? owner : desktopHost, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (Handle == IntPtr.Zero) throw new InvalidOperationException("无法建立背景窗口。");
            previousProcedure = WindowsDesktop.SetWindowLongPtr(Handle, -4, Marshal.GetFunctionPointerForDelegate(procedure));
            if (!material)
            {
                if (NativeFolderFailures.Reject(host, NativeFolderFailure.AfterWindow, Handle))
                    throw new InvalidOperationException("检查定向拒绝：已取得普通透明输入窗口。");
                return;
            }
            compositor = CreateCompositor();
            compositor.As<ICompositorDesktopInterop>().CreateDesktopWindowTarget(Handle, false, out var pointer);
            try { target = MarshalInterface<DesktopWindowTarget>.FromAbi(pointer); }
            finally { Marshal.Release(pointer); }
            visual = compositor.CreateSpriteVisual();
            var enabled = 1;
            Marshal.ThrowExceptionForHR(DwmSetWindowAttribute(Handle, 17, ref enabled, 4));
            if (NativeFolderFailures.Reject(host, NativeFolderFailure.AfterWindow, Handle))
                throw new InvalidOperationException("检查定向拒绝：已取得背景窗口与 Composition target。");
            source = DesktopBackdropSource.Acquire(owner);
            if (NativeFolderFailures.Reject(host, NativeFolderFailure.AfterSource, Handle))
                throw new InvalidOperationException("检查定向拒绝：已取得共享背景来源引用。");
            swapChain = new CanvasSwapChain(source.Canvas, 1, 1, 96);
            var iid = new Guid("790a45f7-0d42-4876-983a-0a55cfe6f4aa");
            swapChain.As<ICanvasResourceWrapperNative>().GetNativeResource(IntPtr.Zero, 96, in iid, out var chainPointer);
            try
            {
                compositor.As<ICompositorInterop>().CreateCompositionSurfaceForSwapChain(chainPointer, out var surfacePointer);
                try
                {
                    var surface = MarshalInterface<ICompositionSurface>.FromAbi(surfacePointer);
                    visual.Brush = compositor.CreateSurfaceBrush(surface);
                }
                finally { Marshal.Release(surfacePointer); }
            }
            finally { Marshal.Release(chainPointer); }
            blur = new GaussianBlurEffect { BorderMode = EffectBorderMode.Hard };
            renderer = Draw;
            source.Register(renderer);
            target.Root = visual;
        }
        catch { Dispose(); throw; }
    }

    private static Compositor CreateCompositor()
    {
        try { return new Compositor(); }
        catch (UnauthorizedAccessException) when (queueController == IntPtr.Zero)
        {
            var options = new QueueOptions { Size = Marshal.SizeOf<QueueOptions>(), ThreadType = 2, ApartmentType = 2 };
            Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(options, out queueController));
            Application.Current.Exit += (_, _) =>
            {
                if (queueController != IntPtr.Zero) { Marshal.Release(queueController); queueController = IntPtr.Zero; }
            };
            return new Compositor();
        }
    }

    internal bool Position(int x, int y, int width, int height, double scale, int strength, IntPtr foreground)
    {
        if (!WindowsDesktop.IsWindow(Handle)) return false;
        if (HasMaterial)
        {
            if (visual == null || source == null || renderFailed || source.Failed
                || !WindowsDesktop.GetWindowRect(source.Root, out var rootBounds)) return false;
            try
            {
                lock (source.Sync)
                {
                    if (swapChain == null || blur == null || renderer == null) return false;
                    if (sampleWidth != width || sampleHeight != height) swapChain.ResizeBuffers(width, height, 96);
                    sampleWidth = width; sampleHeight = height;
                    sampleX = x - rootBounds.Left; sampleY = y - rootBounds.Top;
                    // 本机 150% 的多频条纹实测，以 32 为原固定效果的观感基准；
                    // 0 保持清晰，增强端 96。百分比不是物理像素半径。
                    var blurScale = (float)Math.Min(scale / 1.5, 250d / 96);
                    blur.BlurAmount = (strength <= 50 ? 32f * strength / 50 : 32f + 64f * (strength - 50) / 50) * blurScale;
                    source.RenderCurrent(renderer);
                    if (renderFailed) return false;
                }
            }
            catch (Exception) { renderFailed = true; return false; }
        }
        if (visual != null) visual.Size = new Vector2(width, height);
        var diameter = Math.Max(1, (int)Math.Round(FolderVisualStyle.CornerRadius * 2 * scale));
        var region = CreateRoundRectRgn(0, 0, width + 1, height + 1, diameter, diameter);
        if (region == IntPtr.Zero) return false;
        // 在新的窗口矩形上应用裁剪；不请求旧位置的默认擦底或旧像素拷贝。
        // 成功时窗口取得 HRGN 所有权；失败时由本适配器释放。
        var location = new WindowsDesktop.POINT { X = x, Y = y };
        var behind = new IntPtr(1);
        if (!HasMaterial)
        {
            // 普通输入层与 WPF 是 Explorer 下的兄弟窗口：有色像素仍先命中 WPF，
            // 只有其完全透明留白落到下方输入层；不能将整个前景盖在输入 popup 之下。
            if (!WindowsDesktop.Attached(Handle, DesktopHost) || !WindowsDesktop.Attached(foreground, DesktopHost)
                || !WindowsDesktop.ScreenToClient(DesktopHost, ref location))
            { DeleteObject(region); return false; }
            behind = foreground;
        }
        var positioned = HasMaterial
            ? WindowsDesktop.PositionOwnedPair(Handle, foreground, x, y, width, height)
            : WindowsDesktop.SetWindowPos(Handle, behind, location.X, location.Y, width, height, 0x10 | 0x40 | 0x100);
        if (!positioned)
        { DeleteObject(region); return false; }
        if (SetWindowRgn(Handle, region, false) == 0) { DeleteObject(region); return false; }
        return true;
    }

    private void Draw(CanvasBitmap bitmap)
    {
        if (renderFailed || swapChain == null || blur == null) return;
        try
        {
            blur.Source = bitmap;
            using (var drawing = swapChain.CreateDrawingSession(default))
                drawing.DrawImage(blur, new Vector2(-sampleX, -sampleY));
            swapChain.Present(0);
            blur.Source = null;
        }
        catch (Exception) { renderFailed = true; }
    }

    internal void Hide() { if (Handle != IntPtr.Zero) ShowWindow(Handle, 0); }

    private IntPtr WindowMessage(IntPtr hwnd, uint message, IntPtr wp, IntPtr lp)
    {
        // 材质只由 Composition 绘制，普通宿主没有画面。首次显示前接管擦底和绘制，
        // STATIC 默认过程会在几何变化时填充系统画刷并写出窗口标题。
        if (message == 0x14) return new IntPtr(1);
        if (message == 0xF)
        {
            BeginPaint(hwnd, out var paint);
            EndPaint(hwnd, in paint);
            return IntPtr.Zero;
        }
        if (message == 0x21) return new IntPtr(3);
        if (message == 0x84) return new IntPtr(1);
        if (message is 0x215 or 0x1F) bridge?.CaptureLost();
        // layered 前景在 alpha=0 的空白处让原生背景命中。将实际输入送回同一
        // WPF 输入入口，不能用额外颜色 alpha 换取命中，否则改变完全透明语义。
        if (bridge != null && WindowsDesktop.IsWindow(bridge.Foreground()) && (message is >= 0x200 and <= 0x20E || message == 0x7B))
        {
            if (bridge.Pointer(message, wp, hwnd))
                SendMessage(bridge.Foreground(), message, wp, lp);
            return IntPtr.Zero;
        }
        return CallWindowProc(previousProcedure, hwnd, message, wp, lp);
    }

    public void Dispose()
    {
        bridge = null;
        if (source != null)
        {
            source.Release(renderer);
            blur?.Dispose(); blur = null;
            swapChain?.Dispose(); swapChain = null;
            source = null; renderer = null;
        }
        if (target != null) { target.Root = null; target.Dispose(); target = null; }
        visual?.Brush?.Dispose();
        visual?.Dispose(); visual = null;
        compositor?.Dispose(); compositor = null;
        if (Handle != IntPtr.Zero) { DestroyWindow(Handle); Handle = IntPtr.Zero; }
        GC.KeepAlive(procedure);
    }

    [ComImport, Guid("5F10688D-EA55-4D55-A3B0-4DDB55C0C20A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICanvasResourceWrapperNative
    { void GetNativeResource(IntPtr device, float dpi, in Guid iid, out IntPtr resource); }
    [ComImport, Guid("25297D5C-3AD4-4C9C-B5CF-E36A38512330"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICompositorInterop
    { void CreateCompositionSurfaceForHandle(IntPtr handle, out IntPtr surface); void CreateCompositionSurfaceForSwapChain(IntPtr chain, out IntPtr surface); void CreateGraphicsDevice(IntPtr device, out IntPtr graphics); }

    [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICompositorDesktopInterop
    {
        void CreateDesktopWindowTarget(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool topmost, out IntPtr target);
        void EnsureOnThread(int threadId);
    }
    [StructLayout(LayoutKind.Sequential)] private struct QueueOptions { internal int Size, ThreadType, ApartmentType; }
    [StructLayout(LayoutKind.Sequential)] private struct Paint
    {
        internal IntPtr Device;
        internal int Erase;
        internal WindowsDesktop.RECT Bounds;
        internal int Restore, Update;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] internal byte[] Reserved;
    }
    private delegate IntPtr WindowProcedure(IntPtr hwnd, uint message, IntPtr wp, IntPtr lp);
    [DllImport("coremessaging.dll")] private static extern int CreateDispatcherQueueController(QueueOptions options, out IntPtr controller);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowEx(uint extendedStyle, string className,
        string title, uint style, int x, int y, int width, int height, IntPtr owner, IntPtr menu, IntPtr instance, IntPtr parameter);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern IntPtr BeginPaint(IntPtr hwnd, out Paint paint);
    [DllImport("user32.dll")] private static extern bool EndPaint(IntPtr hwnd, in Paint paint);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CallWindowProc(IntPtr procedure, IntPtr hwnd, uint message, IntPtr wp, IntPtr lp);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr hwnd, uint message, IntPtr wp, IntPtr lp);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
