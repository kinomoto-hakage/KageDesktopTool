using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Kage.Desktop;

internal sealed class DesktopBlankDoubleClick(Runtime runtime)
{
    private Click? first;
    private ClickStart? down;
    private bool checking;
    private long revision;

    private sealed record ClickStart(IntPtr List, IntPtr Monitor, WindowsDesktop.POINT Point, uint Time,
        (int DoubleX, int DoubleY, int DragX, int DragY) Metrics, string? BlockReason);
    private sealed record Click(ClickStart Down, WindowsDesktop.POINT Up);

    internal void Reset()
    {
        first = null;
        down = null;
        revision++;
    }

    internal void Observe(int message, WindowsDesktop.POINT point, uint time, IntPtr window)
    {
        if (message == 0x200)
        {
            if (down != null && Moved(down, point)) Reset();
            return;
        }
        if (message is not (0x201 or 0x202) || checking || !runtime.AcceptsDesktopDoubleClick || HasOtherInput())
        {
            // 已收齐的手势可在下一次独立点击到来前完成；同时只保留一次识别。
            first = null;
            down = null;
            return;
        }
        if (message == 0x201)
        {
            var monitor = WindowsDesktop.MonitorAt(point);
            if (down != null || monitor == IntPtr.Zero || !WindowsDesktop.IsDesktopIconList(window)) { Reset(); return; }
            var metrics = WindowsDesktop.ClickMetrics(monitor);
            if (first != null && (first.Down.List != window || first.Down.Monitor != monitor
                || unchecked(time - first.Down.Time) > WindowsDesktop.GetDoubleClickTime()
                || Math.Abs((long)point.X - first.Down.Point.X) * 2 > metrics.DoubleX
                || Math.Abs((long)point.Y - first.Down.Point.Y) * 2 > metrics.DoubleY)) first = null;
            down = new ClickStart(window, monitor, point, time, metrics,
                runtime.FolderVisibilityBlockReason(!runtime.Workspace.Snapshot.FoldersVisible));
            return;
        }
        var start = down;
        down = null;
        if (start == null || window != start.List || Moved(start, point)) { Reset(); return; }
        var click = new Click(start, point);
        if (first == null) { first = click; return; }
        var previous = first;
        first = null;
        checking = true;
        var attempt = revision;
        runtime.Controller.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(async () =>
        {
            try
            {
                var list = start.List;
                WindowsDesktop.POINT[] points = [previous.Down.Point, previous.Up, start.Point, click.Up];
                var blank = await Task.Run(() => WindowsDesktop.AreDesktopPointsBlank(list, points.Distinct().ToArray()));
                if (blank && attempt == revision && runtime.AcceptsDesktopDoubleClick
                    && points.All(p => WindowsDesktop.WindowFromPoint(p) == list))
                    runtime.ToggleFolderVisibility(previous.Down.BlockReason ?? start.BlockReason);
            }
            catch (Exception) { /* Explorer 或无障碍接口不可用时视为无法确认。 */ }
            finally { checking = false; }
        }));
    }

    private static bool HasOtherInput() => IsDown(0x10) || IsDown(0x11) || IsDown(0x12)
        || IsDown(0x02) || IsDown(0x04) || IsDown(0x05) || IsDown(0x06);
    private static bool IsDown(int key) => (WindowsDesktop.GetAsyncKeyState(key) & 0x8000) != 0;

    private static bool Moved(ClickStart start, WindowsDesktop.POINT point) =>
        Math.Abs((long)point.X - start.Point.X) >= Math.Max(1, Math.Abs(start.Metrics.DragX))
        || Math.Abs((long)point.Y - start.Point.Y) >= Math.Max(1, Math.Abs(start.Metrics.DragY))
        || WindowsDesktop.MonitorAt(point) != start.Monitor;
}
