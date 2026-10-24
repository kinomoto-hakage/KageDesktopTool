using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace Kage.Desktop;

// 诊断专用：observe 原样转发；其他模式只用于证伪，不是产品修复。
internal sealed class MessageProbe : IDisposable
{
    private static MessageProbe? current;
    private readonly IntPtr backdrop, foreground;
    private readonly string mode;
    private readonly Subclass callback;
    private readonly List<string> rows = new();
    internal string Scenario = "setup";
    internal MessageProbe(IntPtr backdrop, IntPtr foreground, string mode)
    {
        this.backdrop = backdrop; this.foreground = foreground; this.mode = mode; callback = Handle;
        current = this;
        if (backdrop != IntPtr.Zero && !SetWindowSubclass(backdrop, callback, 7381, UIntPtr.Zero)) throw new IOException("背景诊断子类化失败");
        if (!SetWindowSubclass(foreground, callback, 7381, UIntPtr.Zero)) throw new IOException("前景诊断子类化失败");
    }
    internal void Mark(string phase, int repetition) => rows.Add(FormattableString.Invariant($"{BackdropFlicker.Clock.Elapsed.TotalMilliseconds:F3},{Scenario},input,{phase},{repetition},0,0,0,0,0,0,0"));
    internal static void Stage(IntPtr hwnd, string stage) => current?.Record(hwnd, 0, stage, IntPtr.Zero);
    internal static bool EarlySuppress(IntPtr hwnd, uint message, out IntPtr result)
    {
        result = IntPtr.Zero;
        if (Environment.GetEnvironmentVariable("KAGE_FLICKER_PROBE") != "early-suppress-native") return false;
        if (message == 0x14) { result = new IntPtr(1); return true; }
        if (message == 0xF) { ValidateRect(hwnd, IntPtr.Zero); return true; }
        return false;
    }
    private IntPtr Handle(IntPtr hwnd, uint message, IntPtr wp, IntPtr lp, UIntPtr id, UIntPtr data)
    {
        var selected = message is 0xF or 0x14 or 0x5 or 0x18 or 0x46 or 0x47 or 0x85 or 0x215 or 0x1F;
        if (selected) Record(hwnd, message, "enter", IntPtr.Zero);
        IntPtr result;
        if (hwnd == backdrop && mode == "suppress-erase" && message == 0x14) result = new IntPtr(1);
        else if (hwnd == backdrop && mode == "suppress-paint" && message == 0xF)
        { ValidateRect(hwnd, IntPtr.Zero); result = IntPtr.Zero; }
        else result = DefSubclassProc(hwnd, message, wp, lp);
        if (selected) Record(hwnd, message, "exit", result);
        return result;
    }
    private void Record(IntPtr hwnd, uint message, string phase, IntPtr result)
    {
        WindowsDesktop.GetWindowRect(hwnd, out var rect);
        var dc = GetDC(hwnd); uint pixel = uint.MaxValue;
        if (dc != IntPtr.Zero) { pixel = GetPixel(dc, 120, 20); ReleaseDC(hwnd, dc); }
        rows.Add(FormattableString.Invariant($"{BackdropFlicker.Clock.Elapsed.TotalMilliseconds:F3},{Scenario},{(hwnd == backdrop ? "background" : "foreground")},{phase},0x{message:X},{hwnd},{result},{rect.Left},{rect.Top},{rect.Right - rect.Left},{rect.Bottom - rect.Top},0x{pixel:X8}"));
    }
    internal void Save(string path) => File.WriteAllLines(path,
        new[] { "ms,scenario,window,phase,message,hwnd,result,x,y,width,height,dcColorRef" }.ConcatRows(rows));
    public void Dispose()
    {
        if (current == this) current = null;
        if (WindowsDesktop.IsWindow(backdrop)) RemoveWindowSubclass(backdrop, callback, 7381);
        if (WindowsDesktop.IsWindow(foreground)) RemoveWindowSubclass(foreground, callback, 7381);
        GC.KeepAlive(callback);
    }
    private delegate IntPtr Subclass(IntPtr hwnd, uint message, IntPtr wp, IntPtr lp, UIntPtr id, UIntPtr data);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(IntPtr hwnd, Subclass proc, uint id, UIntPtr data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(IntPtr hwnd, Subclass proc, uint id);
    [DllImport("comctl32.dll")] private static extern IntPtr DefSubclassProc(IntPtr hwnd, uint message, IntPtr wp, IntPtr lp);
    [DllImport("user32.dll")] private static extern bool ValidateRect(IntPtr hwnd, IntPtr rect);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);
}

internal static class ProbeRows
{
    internal static IEnumerable<string> ConcatRows(this string[] header, IEnumerable<string> rows)
    { foreach (var line in header) yield return line; foreach (var line in rows) yield return line; }
}
