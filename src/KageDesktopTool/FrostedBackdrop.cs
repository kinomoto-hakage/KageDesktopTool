using System;
using System.Runtime.InteropServices;

namespace Kage.Desktop;

// DefView 内的自有输入 child 从不绘制，也不承载前景；实时材质进入同一个 WPF 场景。
// 普通透明输入不取得捕获来源，材质失败也不通过额外 alpha 改变透明命中。
internal sealed class FrostedBackdrop : IDisposable
{
    internal IntPtr Handle { get; private set; }
    internal IntPtr DesktopHost { get; }
    internal bool HasMaterial => material != null;
    private DesktopMaterialScene? material;
    private readonly WindowProcedure procedure;
    private IntPtr previousProcedure;
    private NativeFolderBridge? bridge;

    internal static FrostedBackdrop? TryCreate(IntPtr desktopHost, NativeFolderBridge bridge, NativeFolderHost host, bool material = true)
    {
        if (material && !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return null;
        try { return new FrostedBackdrop(desktopHost, bridge, host, material); }
        catch (Exception) { return null; }
    }

    private FrostedBackdrop(IntPtr desktopHost, NativeFolderBridge bridge, NativeFolderHost host, bool useMaterial)
    {
        DesktopHost = desktopHost; this.bridge = bridge; procedure = WindowMessage;
        try
        {
            var root = WindowsDesktop.GetAncestor(desktopHost, 2);
            if (!WindowsDesktop.DesktopOwned(bridge.Foreground(), root))
                throw new InvalidOperationException("前景尚未由实际桌面 root 拥有。");
            // NOREDIRECTIONBITMAP + TRANSPARENT 允许真正后方持续更新；该 child 只接收原生输入。
            Handle = CreateWindowEx(0x082000A0u, "STATIC", "", 0x40000000u,
                0, 0, 1, 1, desktopHost, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (Handle == IntPtr.Zero) throw new InvalidOperationException("无法建立透明输入窗口。");
            previousProcedure = WindowsDesktop.SetWindowLongPtr(Handle, -4, Marshal.GetFunctionPointerForDelegate(procedure));
            if (NativeFolderFailures.Reject(host, NativeFolderFailure.AfterWindow, Handle))
                throw new InvalidOperationException("检查定向拒绝：已取得透明输入窗口。");
            if (useMaterial)
            {
                material = new DesktopMaterialScene(root, bridge);
                if (NativeFolderFailures.Reject(host, NativeFolderFailure.AfterSource, Handle))
                    throw new InvalidOperationException("检查定向拒绝：已取得共享真实背景来源。");
            }
        }
        catch { Dispose(); throw; }
    }

    internal bool Position(int x, int y, int width, int height, double scale, int strength, IntPtr foreground,
        NativeFolderBounds viewport)
    {
        if (!WindowsDesktop.Attached(Handle, DesktopHost)
            || !WindowsDesktop.DesktopOwned(foreground, WindowsDesktop.GetAncestor(DesktopHost, 2))) return false;
        if (material != null && !material.Position(viewport, scale, strength)) return false;
        var diameter = Math.Max(1, (int)Math.Round(FolderVisualStyle.CornerRadius * 2 * scale));
        var region = CreateRoundRectRgn(0, 0, width + 1, height + 1, diameter, diameter);
        if (region == IntPtr.Zero) return false;
        var location = new WindowsDesktop.POINT { X = x, Y = y };
        // child 与顶层 owned 前景不属于同一 Z 序链；只能在真实 DefView 内定位到 TOP。
        if (!WindowsDesktop.ScreenToClient(DesktopHost, ref location)
            || !WindowsDesktop.SetWindowPos(Handle, IntPtr.Zero, location.X, location.Y, width, height, 0x10 | 0x40 | 0x100))
        { DeleteObject(region); return false; }
        if (SetWindowRgn(Handle, region, false) == 0) { DeleteObject(region); return false; }
        return true;
    }

    internal void Hide() { if (Handle != IntPtr.Zero) ShowWindow(Handle, 0); }

    private IntPtr WindowMessage(IntPtr hwnd, uint message, IntPtr wp, IntPtr lp)
    {
        // STATIC 默认过程不得擦底或绘制标题；首次显示前就接管这些消息。
        if (message == 0x14) return new IntPtr(1);
        if (message == 0xF)
        { BeginPaint(hwnd, out var paint); EndPaint(hwnd, in paint); return IntPtr.Zero; }
        if (message == 0x21) return new IntPtr(3);
        if (message == 0x84) return new IntPtr(1);
        if (message is 0x215 or 0x1F) bridge?.CaptureLost();
        if (bridge != null && WindowsDesktop.IsWindow(bridge.Foreground())
            && (message is >= 0x200 and <= 0x20E || message == 0x7B))
        {
            if (bridge.Pointer(message, wp, hwnd)) SendMessage(bridge.Foreground(), message, wp, lp);
            return IntPtr.Zero;
        }
        return CallWindowProc(previousProcedure, hwnd, message, wp, lp);
    }

    public void Dispose()
    {
        bridge = null;
        material?.Dispose(); material = null;
        if (Handle != IntPtr.Zero) { DestroyWindow(Handle); Handle = IntPtr.Zero; }
        GC.KeepAlive(procedure);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Paint
    {
        internal IntPtr Device;
        internal int Erase;
        internal WindowsDesktop.RECT Bounds;
        internal int Restore, Update;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] internal byte[] Reserved;
    }
    private delegate IntPtr WindowProcedure(IntPtr hwnd, uint message, IntPtr wp, IntPtr lp);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowEx(uint extendedStyle, string className,
        string title, uint style, int x, int y, int width, int height, IntPtr owner, IntPtr menu, IntPtr instance, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern IntPtr BeginPaint(IntPtr hwnd, out Paint paint);
    [DllImport("user32.dll")] private static extern bool EndPaint(IntPtr hwnd, in Paint paint);
    [DllImport("user32.dll")] private static extern IntPtr CallWindowProc(IntPtr previous, IntPtr hwnd, uint message, IntPtr wp, IntPtr lp);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd, uint message, IntPtr wp, IntPtr lp);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr value);
}
