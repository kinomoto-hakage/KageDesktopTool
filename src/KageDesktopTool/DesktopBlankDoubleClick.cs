using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Kage.Desktop;

internal sealed class DesktopBlankDoubleClick(Runtime runtime)
{
    private Click? first;
    private ClickStart? down;
    private Task<bool>? pendingProbe;
    private IntPtr probeList;
    private bool checking;
    private long revision;

    private sealed record ClickStart(IntPtr List, IntPtr Monitor, WindowsDesktop.POINT Point, uint Time,
        (int DoubleX, int DoubleY, int DragX, int DragY) Metrics, string? BlockReason);
    private sealed record Click(ClickStart Down, WindowsDesktop.POINT Up, Task<bool> Blank);

    internal void Reset()
    {
        first = null;
        down = null;
        checking = false;
        revision++;
    }

    internal void Observe(WindowsMouseMessage message, WindowsDesktop.POINT point, uint time, IntPtr window)
    {
        if (message == WindowsMouseMessage.Move)
        {
            if (down != null && Moved(down, point)) Reset();
            return;
        }
        if (checking && !WindowsDesktop.IsWindow(probeList)) Reset();
        if (message is not (WindowsMouseMessage.LeftDown or WindowsMouseMessage.LeftUp)
            || checking || !runtime.AcceptsDesktopDoubleClick || HasOtherInput())
        {
            // 已收齐的手势可在下一次独立点击到来前完成；同时只保留一次识别。
            first = null;
            down = null;
            return;
        }
        if (message == WindowsMouseMessage.LeftDown)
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
        var previous = first;
        var probe = Probe(start.List, start.Point, point);
        if (previous == null || !previous.Blank.IsCompletedSuccessfully || !previous.Blank.Result)
        {
            first = probe == null ? null : new Click(start, point, probe);
            return;
        }
        first = null;
        if (probe == null) return;
        checking = true;
        var attempt = revision;
        runtime.Controller.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(async () =>
        {
            try
            {
                var blank = await probe;
                WindowsDesktop.POINT[] points = [previous.Down.Point, previous.Up, start.Point, point];
                if (blank && attempt == revision && runtime.AcceptsDesktopDoubleClick
                    && points.All(p => WindowsDesktop.WindowFromPoint(p) == start.List))
                    runtime.ToggleFolderVisibility(previous.Down.BlockReason ?? start.BlockReason);
            }
            finally { if (attempt == revision) checking = false; }
        }));
    }

    private Task<bool>? Probe(IntPtr list, WindowsDesktop.POINT downPoint, WindowsDesktop.POINT upPoint)
    {
        // 每次松开即开始确认该次点击。旧 Explorer 的慢查询不能堵住新列表。
        if (probeList == list && pendingProbe is { IsCompleted: false }) return null;
        probeList = list;
        return pendingProbe = Task.Run(() =>
        {
            try
            {
                WindowsDesktop.POINT[] points = downPoint.Equals(upPoint) ? [downPoint] : [downPoint, upPoint];
                return WindowsDesktop.AreDesktopPointsBlank(list, points);
            }
            catch (Exception) { return false; }
        });
    }

    private static bool HasOtherInput() => IsDown(0x10) || IsDown(0x11) || IsDown(0x12)
        || IsDown(0x02) || IsDown(0x04) || IsDown(0x05) || IsDown(0x06);
    private static bool IsDown(int key) => (WindowsDesktop.GetAsyncKeyState(key) & 0x8000) != 0;

    private static bool Moved(ClickStart start, WindowsDesktop.POINT point) =>
        Math.Abs((long)point.X - start.Point.X) >= Math.Max(1, Math.Abs(start.Metrics.DragX))
        || Math.Abs((long)point.Y - start.Point.Y) >= Math.Max(1, Math.Abs(start.Metrics.DragY))
        || WindowsDesktop.MonitorAt(point) != start.Monitor;
}
