using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Interop;
using Kage.Workspace;

namespace Kage.Desktop;

// 仅供检查入口使用：真实命中、物理像素和成对恢复共用同一套边界。
internal sealed class DesktopCheckSession : IDisposable
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);
    private readonly Stack<Func<Task>> restore = new();
    private bool desktopShown;
    internal string DirectoryPath { get; }
    internal IDesktopCheckGestures Input { get; }

    internal DesktopCheckSession(string name, IDesktopInputAdapter? inputAdapter = null, Action<string>? inputDiagnostic = null)
    {
        if (name.Length == 0 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
            throw new ArgumentException("隔离检查名称只能使用字母、数字和连字符。", nameof(name));
        DirectoryPath = Path.Combine(Path.GetTempPath(), "Kage-" + name + "-" + Guid.NewGuid().ToString("N"));
        if (!WindowsDesktop.GetCursorPos(out var cursor)) throw new InvalidOperationException("无法保存鼠标原位置。");
        Directory.CreateDirectory(DirectoryPath);
        var adapter = inputAdapter ?? new WindowsDesktopInputAdapter();
        Input = new DesktopCheckGestures(adapter, inputDiagnostic ?? (detail =>
        {
            var directory = EvidenceFor("desktop-input");
            var prefix = Path.Combine(directory, "gesture-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(prefix + ".txt", detail);
            SaveScreenshot(prefix + ".png");
        }));
        Defer(() => adapter.Move(new Point(cursor.X, cursor.Y)));
        Defer(() => { if (desktopShown) FileMoveChecks.DesktopVisibility(false); });
    }

    internal static string EvidenceFor(string feature)
    {
        var configured = Environment.GetEnvironmentVariable("KAGE_CHECK_EVIDENCE_DIRECTORY");
        if (configured != null && !Path.IsPathFullyQualified(configured)) throw new IOException("检查证据目录必须是绝对路径。");
        var directory = configured ?? Path.Combine(Environment.CurrentDirectory, ".scratch", feature, "verification");
        Directory.CreateDirectory(directory);
        return directory;
    }

    internal void Defer(Action action) => restore.Push(() => { action(); return Task.CompletedTask; });
    internal void Defer(Func<Task> action) => restore.Push(action);

    internal void ShowDesktop()
    {
        desktopShown = true;
        FileMoveChecks.DesktopVisibility(true);
    }

    internal async Task RestoreAsync()
    {
        var errors = new List<Exception>();
        // 输入责任优先于场景恢复，不依赖普通恢复栈的登记顺序。
        try { await Input.RestoreAsync(); }
        catch (DesktopGestureActiveException) { throw; }
        catch (Exception error) { errors.Add(error); }
        while (restore.TryPop(out var action))
        {
            try { await action(); }
            catch (Exception error) { errors.Add(error); }
        }
        if (errors.Count != 0) throw new AggregateException("检查恢复失败，已继续尝试其余恢复步骤。", errors);
    }

    internal static async Task WaitAsync(Func<bool> condition, string message, int attempts = 100, int delay = 100)
    {
        for (var i = 0; i < attempts && !condition(); i++) await Task.Delay(delay);
        if (!condition()) throw new InvalidOperationException(message);
    }

    internal static bool OwnsPoint(FolderHeader header, Point point) => header.OwnsInputWindow(
        WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)point.X, Y = (int)point.Y }));

    internal static async Task<Point> InputPointAsync(Runtime runtime, FolderHeader header, FrameworkElement element, Point offset)
    {
        var stable = 0; Point? previous = null; var point = new Point();
        for (var attempt = 0; attempt < 60 && stable < 3; attempt++)
        {
            await element.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
            element.UpdateLayout(); point = element.PointToScreen(offset);
            var ownEditor = element is System.Windows.Controls.TextBox && header.Contents.Renaming
                && header.Contents.IsAncestorOf(element);
            var ready = !runtime.Interacting && (!runtime.ContentInputActive || ownEditor) && OwnsPoint(header, point);
            stable = ready && previous == point ? stable + 1 : 0;
            previous = point; await Task.Delay(50);
        }
        if (stable < 3)
        {
            var hit = WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)point.X, Y = (int)point.Y });
            throw new InvalidOperationException($"真实输入目标未稳定，或仍有活动手势／窗口遮挡：Folder={header.Record.Id}；控件={element.GetType().Name}/{element.Name}；落点={point}；命中={hit}；根={GetAncestor(hit, 2)}；控件可见={element.IsVisible}；布局交互={runtime.Interacting}；内容输入={runtime.ContentInputActive}。");
        }
        return point;
    }

    internal static async Task CaptureAsync(string path, Func<IEnumerable<FolderHeader>> headers, Action expose)
    {
        bool Visible() => headers().Any() && headers().All(h =>
        {
            // 透明输入面即使仍能命中，也不能证明清晰前景已经呈现。
            // 清晰字形必须命中 WPF 前景，不能接受背景 HWND。
            // 最小宽度时名称可完全省略，仍检查可见操作按钮。
            foreach (var name in new FrameworkElement[] { h.NameDisplay, h.ExpandButton, h.MenuButton })
            {
                if (!name.IsVisible) continue;
                for (var y = 2.0; y < name.ActualHeight; y += 3)
                for (var x = 2.0; x < name.ActualWidth; x += 3)
                {
                    var point = name.PointToScreen(new Point(x, y));
                    var hit = WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)point.X, Y = (int)point.Y });
                    if (hit == h.Handle || WindowsDesktop.IsChild(h.Handle, hit)) return true;
                }
            }
            return false;
        });
        var stable = 0;
        for (var attempt = 0; attempt < 30 && stable < 3; attempt++)
        {
            await Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
            if (Visible()) stable++;
            else { stable = 0; expose(); }
            await Task.Delay(200);
        }
        if (stable < 3 || !Visible()) throw new InvalidOperationException("截图前 Folder 清晰前景的实际命中未稳定或被遮挡：" + path);
        SaveScreenshot(path);
    }

    internal static async Task<Point> InputPointAsync(Runtime? runtime, Window window, FrameworkElement element, Point offset)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var stable = 0; Point? previous = null; var point = new Point();
        for (var attempt = 0; attempt < 60 && stable < 3; attempt++)
        {
            await element.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
            element.BringIntoView(); element.UpdateLayout(); point = element.PointToScreen(offset);
            var hit = WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)point.X, Y = (int)point.Y });
            var ready = runtime?.Interacting != true && runtime?.ContentInputActive != true && GetAncestor(hit, 2) == handle;
            stable = ready && previous == point ? stable + 1 : 0;
            previous = point; await Task.Delay(50);
        }
        if (stable < 3)
        {
            var hit = WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)point.X, Y = (int)point.Y });
            var visualSource = PresentationSource.FromVisual(element) as HwndSource;
            var failure = new InvalidOperationException($"样式窗口真实输入目标未稳定或被遮挡：目标={handle}，落点={point}，命中={hit}，根={GetAncestor(hit, 2)}，控件源={visualSource?.Handle}，控件大小={element.ActualWidth}x{element.ActualHeight}，控件可见={element.IsVisible}，窗口可见={window.IsVisible}，布局交互={runtime?.Interacting}，内容输入={runtime?.ContentInputActive}。");
            try { SaveScreenshot(Path.Combine(EvidenceFor("desktop-input"), "window-input-failure.png")); }
            catch (Exception diagnostic) { throw new AggregateException("真实目标准备失败，截图诊断也失败。", failure, diagnostic); }
            throw failure;
        }
        return point;
    }

    // 已运行的正式实例有自己的桌面子窗口；只调整检查记录，避免暂停效果时被其遮挡。
    internal static FolderRecord[] PlaceRecords(IEnumerable<FolderRecord> records, DisplayArea area, Rect reserved, int spacing = 10)
    {
        var occupied = new List<Rect> { reserved };
        bool Collect(IntPtr window, IntPtr parameter)
        {
            var title = new StringBuilder(256); GetWindowText(window, title, title.Capacity);
            var owner = WindowsDesktop.GetParent(window);
            var ownerClass = new StringBuilder(256); GetClassName(owner, ownerClass, ownerClass.Capacity);
            // 稳定透明视口不占用整屏；跨进程放置读取其真实原生输入面的外框。
            var footprint = ownerClass.ToString() == FrostedBackdrop.WindowClassName ? owner : window;
            if (title.ToString().StartsWith("Kage · ", StringComparison.Ordinal) && WindowsDesktop.IsWindowVisible(window)
                && WindowsDesktop.GetWindowRect(footprint, out var bounds) && bounds.Right > bounds.Left && bounds.Bottom > bounds.Top)
                occupied.Add(new Rect(bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top));
            return true;
        }
        EnumWindows((window, parameter) => { Collect(window, parameter); EnumChildWindows(window, Collect, IntPtr.Zero); return true; }, IntPtr.Zero);
        var placed = new List<FolderRecord>();
        foreach (var record in records)
        {
            var origin = FolderGeometry.For(record with { X = 0, Y = 0 }, area.Scale);
            FolderRecord? chosen = null;
            for (var y = area.Y + 80; y + origin.Height <= area.Y + area.Height && chosen == null; y += 20)
                for (var x = area.X + 40; x + origin.Width <= area.X + area.Width; x += 20)
                {
                    var candidate = new Rect(x, y, origin.Width, origin.Height);
                    if (occupied.Any(r => r.IntersectsWith(candidate))) continue;
                    chosen = record with { X = x - origin.X, Y = y - origin.Y };
                    occupied.Add(new Rect(x - spacing, y - spacing, origin.Width + spacing * 2, origin.Height + spacing * 2));
                    break;
                }
            if (chosen == null) throw new InvalidOperationException("桌面没有足够空白区域放置组合夹具，请先折叠部分 Folder。");
            placed.Add(chosen);
        }
        return placed.ToArray();
    }

    internal static void SaveScreenshot(string path, System.Drawing.Rectangle? bounds = null)
    {
        var screen = bounds ?? System.Windows.Forms.SystemInformation.VirtualScreen;
        using var bitmap = new System.Drawing.Bitmap(screen.Width, screen.Height);
        using var graphics = System.Drawing.Graphics.FromImage(bitmap);
        CopyScreen(graphics, screen.Left, screen.Top, screen.Size); bitmap.Save(path);
    }

    internal static void CaptureWindow(string path, Window window, IEnumerable<FrameworkElement> targets)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero || WindowsDesktop.GetForegroundWindow() != handle)
            throw new IOException("截图目标不是实际前台窗口。");
        foreach (var target in targets.Where(item => item.IsVisible))
            for (var y = 4.0; y < target.ActualHeight - 4; y += 10)
                for (var x = 4.0; x < target.ActualWidth - 4; x += 10)
                {
                    var point = target.PointToScreen(new Point(x, y));
                    var hit = WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)point.X, Y = (int)point.Y });
                    if (GetAncestor(hit, 2) != handle) throw new IOException($"截图目标被遮挡：{target.GetType().Name} {point}。");
                }
        var start = window.PointToScreen(new Point(0, 0));
        var end = window.PointToScreen(new Point(window.ActualWidth, window.ActualHeight));
        SaveScreenshot(path, System.Drawing.Rectangle.FromLTRB((int)start.X, (int)start.Y, (int)end.X, (int)end.Y));
    }

    internal static System.Drawing.Color Pixel(Point point)
    {
        using var bitmap = new System.Drawing.Bitmap(1, 1);
        using var graphics = System.Drawing.Graphics.FromImage(bitmap);
        CopyScreen(graphics, (int)point.X, (int)point.Y, bitmap.Size); return bitmap.GetPixel(0, 0);
    }

    // 必须包含 layered 前景。Graphics.CopyFromScreen 拒绝 SRCCOPY 与
    // CAPTUREBLT 的组合值，因此在同一屏幕 DC 上直接调用 BitBlt。
    internal static void CopyScreen(System.Drawing.Graphics graphics, int x, int y, System.Drawing.Size size)
    {
        var screen = GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var destination = graphics.GetHdc();
            try
            {
                if (!BitBlt(destination, 0, 0, size.Width, size.Height, screen, x, y, 0x40CC0020))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "物理屏幕采样失败。");
            }
            finally { graphics.ReleaseHdc(destination); }
        }
        finally { ReleaseDC(IntPtr.Zero, screen); }
    }

    internal static bool FollowsBlueToGreen(IReadOnlyList<System.Drawing.Color> blue, IReadOnlyList<System.Drawing.Color> green) =>
        blue.Count != 0 && blue.Count == green.Count && blue.Zip(green, (b, g) => g.G > b.G + 15 && g.B < b.B - 15).All(v => v);

    public void Dispose()
    {
        try
        {
            // 输入的有界异步清理必须由仍存活的 UI await；不能在消息循环结束后同步等待它。
            if (Input.HasPendingInput)
                throw new InvalidOperationException("检查会话仍有未确认释放的输入。须在 UI 存活时 await RestoreAsync；Dispose 不重试或丢弃责任。");
            if (restore.Count != 0) RestoreAsync().GetAwaiter().GetResult();
        }
        finally
        {
            var full = Path.GetFullPath(DirectoryPath);
            var temporary = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(temporary, StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(full).StartsWith("Kage-", StringComparison.Ordinal))
                throw new IOException("拒绝清理隔离范围之外的目录。");
            Directory.Delete(full, true);
        }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern bool BitBlt(IntPtr destination, int dx, int dy, int width, int height, IntPtr source, int sx, int sy, uint operation);
    private delegate bool EnumProc(IntPtr window, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc callback, IntPtr parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int count);
}
