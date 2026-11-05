using System;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using WinRT;

namespace Kage.Desktop;

// 独立背景由桌面拥有，清晰的 WPF 前景作为其 owned 窗口。
// GPU 计算实时模糊像素，经桥交给 WPF 与清晰前景一同呈现；原生窗口只接收透明输入。
internal sealed class FrostedBackdrop : IDisposable
{
    internal const string WindowClassName = "Kage.CompositionBackdrop";
    internal IntPtr Handle { get; private set; }
    internal IntPtr DesktopHost { get; }
    internal bool Frosted { get; }
    private Compositor? compositor;
    private DesktopWindowTarget? target;
    private SpriteVisual? visual;
    private DesktopBackdropSource? source;
    private CanvasRenderTarget? renderTarget;
    private bool geometryReady;
    private int generation;
    private readonly object publication = new();
    private PendingFrame? pendingFrame;
    private bool frameScheduled;
    private sealed record PendingFrame(int Generation, NativeBackdropFrame Pixels);
    private GaussianBlurEffect? blur;
    private Action<CanvasBitmap>? renderer;
    private volatile bool renderFailed;
    private int sampleX, sampleY, sampleWidth = 1, sampleHeight = 1;
    private readonly WindowProcedure procedure;
    private IntPtr previousProcedure;
    private NativeFolderBridge? bridge;
    private static IntPtr queueController;
    private static readonly WindowProcedure defaultProcedure = DefWindowProc;
    private static ushort registeredClass;

    private static string RegisterBackgroundClass()
    {
        const string name = WindowClassName;
        if (registeredClass != 0) return name;
        var definition = new WindowClass
        {
            Procedure = Marshal.GetFunctionPointerForDelegate(defaultProcedure),
            Instance = GetModuleHandle(null), Name = name
        };
        registeredClass = RegisterClass(ref definition);
        if (registeredClass == 0)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "无法注册背景窗口类。");
        return name;
    }

    internal static FrostedBackdrop? TryCreate(IntPtr desktopHost, NativeFolderBridge bridge, NativeFolderHost host, bool frosted = true)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return null;
        try { return new FrostedBackdrop(desktopHost, bridge, host, frosted); }
        catch (Exception) { return null; }
    }

    private FrostedBackdrop(IntPtr desktopHost, NativeFolderBridge bridge, NativeFolderHost host, bool frosted)
    {
        DesktopHost = desktopHost;
        Frosted = frosted;
        this.bridge = bridge;
        procedure = WindowMessage;
        try
        {
            var owner = GetAncestor(desktopHost, 2);
            if (owner == IntPtr.Zero) throw new InvalidOperationException("桌面宿主不可用。");
            compositor = CreateCompositor();
            // WS_EX_NOREDIRECTIONBITMAP：像素只来自 Composition，不保留 GDI 底图。
            Handle = CreateWindowEx(0x08200080, RegisterBackgroundClass(), "", 0x80000000,
                0, 0, 1, 1, owner, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (Handle == IntPtr.Zero) throw new InvalidOperationException("无法建立背景窗口。");
            previousProcedure = WindowsDesktop.SetWindowLongPtr(Handle, -4, Marshal.GetFunctionPointerForDelegate(procedure));
            var enabled = 1;
            Marshal.ThrowExceptionForHR(DwmSetWindowAttribute(Handle, 17, ref enabled, 4));
            compositor.As<ICompositorDesktopInterop>().CreateDesktopWindowTarget(Handle, false, out var pointer);
            try { target = MarshalInterface<DesktopWindowTarget>.FromAbi(pointer); }
            finally { Marshal.Release(pointer); }
            if (NativeFolderFailures.Reject(host, NativeFolderFailure.AfterWindow, Handle))
                throw new InvalidOperationException("检查定向拒绝：已取得背景窗口与 Composition target。");
            visual = compositor.CreateSpriteVisual();
            target.Root = visual;
            // 普通样式只需要透明原生输入面，不捕获桌面，也不绘制任何颜色。
            if (!frosted) return;
            source = DesktopBackdropSource.Acquire(owner);
            if (NativeFolderFailures.Reject(host, NativeFolderFailure.AfterSource, Handle))
                throw new InvalidOperationException("检查定向拒绝：已取得共享背景来源引用。");
            renderTarget = new CanvasRenderTarget(source.Canvas, 1, 1, 96);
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

    internal bool Position(int x, int y, int width, int height, double scale, int strength)
    {
        if (!WindowsDesktop.IsWindow(Handle) || visual == null || renderFailed) return false;
        try
        {
            if (Frosted)
            {
                if (source == null || source.Failed || !WindowsDesktop.GetWindowRect(source.Root, out var rootBounds)) return false;
                lock (source.Sync)
                {
                    if (renderTarget == null || blur == null || renderer == null) return false;
                    if (sampleWidth != width || sampleHeight != height)
                    {
                        renderTarget.Dispose();
                        renderTarget = new CanvasRenderTarget(source.Canvas, width, height, 96);
                    }
                    generation++; geometryReady = true;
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
        }
        catch (Exception) { renderFailed = true; return false; }
        visual.Size = new Vector2(width, height);
        var diameter = Math.Max(1, (int)Math.Round(FolderVisualStyle.CornerRadius * 2 * scale));
        var region = CreateRoundRectRgn(0, 0, width + 1, height + 1, diameter, diameter);
        if (region == IntPtr.Zero) return false;
        // 成功时窗口取得 HRGN 所有权；失败时由本适配器释放。
        if (SetWindowRgn(Handle, region, true) == 0) { DeleteObject(region); return false; }
        return WindowsDesktop.SetWindowPos(Handle, new IntPtr(1), x, y, width, height, 0x10 | 0x40);
    }

    private void Draw(CanvasBitmap bitmap)
    {
        if (renderFailed || !geometryReady || renderTarget == null || blur == null) return;
        try
        {
            blur.Source = bitmap;
            using (var drawing = renderTarget.CreateDrawingSession())
            {
                drawing.Clear(default(Windows.UI.Color));
                drawing.DrawImage(blur, new Vector2(-sampleX, -sampleY));
            }
            blur.Source = null;
            Publish(new PendingFrame(generation, new NativeBackdropFrame(sampleWidth, sampleHeight, renderTarget.GetPixelBytes())));
        }
        catch (Exception) { renderFailed = true; }
    }

    private void Publish(PendingFrame frame)
    {
        var destination = bridge;
        if (destination == null) return;
        if (destination.Dispatcher.CheckAccess())
        {
            lock (publication) pendingFrame = null;
            if (destination.Active()) destination.RenderBackdrop(frame.Pixels);
            return;
        }
        lock (publication)
        {
            pendingFrame = frame;
            if (frameScheduled) return;
            frameScheduled = true;
        }
        destination.Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
        {
            PendingFrame? latest;
            lock (publication) { latest = pendingFrame; pendingFrame = null; frameScheduled = false; }
            // 几何变化或释放后，旧裁剪帧不能覆盖新视口；队列只保留最新实时帧。
            if (bridge != null && Handle != IntPtr.Zero && latest != null && latest.Generation == generation && bridge.Active())
                bridge.RenderBackdrop(latest.Pixels);
        }));
    }

    internal void Hide() { if (Handle != IntPtr.Zero) ShowWindow(Handle, 0); }

    private IntPtr WindowMessage(IntPtr hwnd, uint message, IntPtr wp, IntPtr lp)
    {
        // 此窗口只负责透明输入；材质像素与前景共同呈现。不能另行绘制 GDI 底图。
        if (message == 0x14) return new IntPtr(1);
        if (message == 0xF) { ValidateRect(hwnd, IntPtr.Zero); return IntPtr.Zero; }
        if (message == 0x21) return new IntPtr(3);
        if (message == 0x84) return new IntPtr(1);
        if (message is 0x215 or 0x1F) bridge?.CaptureLost();
        // layered 前景在 alpha=0 的空白处让原生背景命中。将实际输入送回同一
        // WPF 输入入口，不能用额外颜色 alpha 换取命中，否则改变完全透明语义。
            var destination = bridge;
            if (destination != null && WindowsDesktop.IsWindow(destination.Foreground()) && (message is >= 0x200 and <= 0x20E || message == 0x7B))
        {
                var point = new WindowsDesktop.POINT { X = (short)(lp.ToInt64() & 0xffff), Y = (short)((lp.ToInt64() >> 16) & 0xffff) };
                // 回调会同步更新 Folder 几何，先保存原消息对应的屏幕位置。
                var mappedMove = message == 0x200 && ClientToScreen(hwnd, ref point);
                if (destination.Pointer(message, wp, hwnd))
                {
                    var foreground = destination.Foreground();
                    if (!destination.Active() || !WindowsDesktop.IsWindow(foreground)) return IntPtr.Zero;
                    if (message == 0x200)
                    {
                        // 输入面随 Folder 移动，前景则是固定整屏视口；原始客户区坐标不能跨 HWND 原样使用。
                        if (!mappedMove || !WindowsDesktop.ScreenToClient(foreground, ref point)) return IntPtr.Zero;
                        lp = new IntPtr(unchecked((point.Y << 16) | (point.X & 0xffff)));
                    }
                    SendMessage(foreground, message, wp, lp);
                }
            return IntPtr.Zero;
        }
        return CallWindowProc(previousProcedure, hwnd, message, wp, lp);
    }

    public void Dispose()
    {
        var destination = bridge;
        bridge = null;
        lock (publication) pendingFrame = null;
        destination?.RenderBackdrop(null);
        if (source != null)
        {
            source.Release(renderer);
            blur?.Dispose(); blur = null;
            renderTarget?.Dispose(); renderTarget = null;
            source = null; renderer = null;
        }
        if (target != null) { target.Root = null; target.Dispose(); target = null; }
        visual?.Brush?.Dispose();
        visual?.Dispose(); visual = null;
        compositor?.Dispose(); compositor = null;
        if (Handle != IntPtr.Zero) { DestroyWindow(Handle); Handle = IntPtr.Zero; }
        GC.KeepAlive(procedure);
    }

    [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICompositorDesktopInterop
    {
        void CreateDesktopWindowTarget(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool topmost, out IntPtr target);
        void EnsureOnThread(int threadId);
    }
    [StructLayout(LayoutKind.Sequential)] private struct QueueOptions { internal int Size, ThreadType, ApartmentType; }
    private delegate IntPtr WindowProcedure(IntPtr hwnd, uint message, IntPtr wp, IntPtr lp);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        internal uint Style;
        internal IntPtr Procedure;
        internal int ClassExtra, WindowExtra;
        internal IntPtr Instance, Icon, Cursor, Background;
        internal string? Menu;
        internal string Name;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClass(ref WindowClass definition);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? module);
    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")] private static extern IntPtr DefWindowProc(IntPtr hwnd, uint message, IntPtr wp, IntPtr lp);
    [DllImport("coremessaging.dll")] private static extern int CreateDispatcherQueueController(QueueOptions options, out IntPtr controller);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowEx(uint extendedStyle, string className,
        string title, uint style, int x, int y, int width, int height, IntPtr owner, IntPtr menu, IntPtr instance, IntPtr parameter);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern bool ValidateRect(IntPtr hwnd, IntPtr rect);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CallWindowProc(IntPtr procedure, IntPtr hwnd, uint message, IntPtr wp, IntPtr lp);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr hwnd, uint message, IntPtr wp, IntPtr lp);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hwnd, ref WindowsDesktop.POINT point);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
