using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using Kage.Workspace;
using Forms = System.Windows.Forms;

namespace Kage.Desktop;

// 真实鼠标经 Explorer 通知区域打开菜单，验证实际显示资源，而非注入菜单事件。
internal static class TraySessionChecks
{
    internal static int Run()
    {
        using var session = new DesktopCheckSession("tray");
        var fixture = session.DirectoryPath;
        var evidence = DesktopCheckSession.EvidenceFor("desktop-folder");
        var log = Path.Combine(evidence, "tray-session.txt");
        File.WriteAllText(log, $"04 真实托盘会话，{DateTimeOffset.Now:O}，进程={Environment.ProcessId}，夹具={fixture}\n");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null;
        session.Defer(() => runtime?.Dispose());
        var result = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                var store = new JsonWorkspaceStore(Path.Combine(fixture, "状态"));
                IDesktopWorkspace workspace = new DesktopWorkspace(store, new NoStartup());
                Check((await workspace.InitializeAsync(WindowsDesktop.Displays())).Succeeded, "初始化隔离工作区");
                Check((await workspace.SelectRootAsync(Path.Combine(fixture, "内容"))).Succeeded, "选择隔离根目录");
                runtime = new Runtime(workspace);
                runtime.Tray.Text = "Kage 托盘检查 " + Guid.NewGuid().ToString("N")[..8];
                Check(workspace.Snapshot.IconChoice == "d", "新工作区默认 D");
                var settingsEntry = runtime.Tray.ContextMenuStrip!.Items.OfType<Forms.ToolStripMenuItem>()
                    .Single(item => item.Text == "设置");
                await ClickEntryAsync(runtime, session.Input, settingsEntry);
                await WaitUntil(() => app.Windows.OfType<SettingsWindow>().Any(window => window.IsActive), "托盘设置未激活。");
                foreach (var option in IconChoices.Options)
                {
                    await SelectAsync(runtime, session.Input, option.Key);
                    Check(app.Windows.Cast<Window>().All(window => ReferenceEquals(window.Icon, Runtime.ApplicationIcon)), "真实托盘菜单切换并同步所有打开窗口：" + option.Name);
                }
                File.AppendAllText(log, $"实际任务栏资源：{runtime.Tray.Icon!.Size}；显示缩放：{string.Join(';', WindowsDesktop.Displays().Select(display => display.Scale))}\n");
                var committedIcon = runtime.Tray.Icon; var committedWindowIcon = Runtime.ApplicationIcon;
                using (File.Open(Path.Combine(fixture, "状态", "workspace.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var failure = await runtime.SelectIconAsync("a");
                    Check(!failure.Succeeded && workspace.Snapshot.IconChoice == "d" && store.Read().State.IconChoice == "d"
                        && ReferenceEquals(runtime.Tray.Icon, committedIcon) && ReferenceEquals(Runtime.ApplicationIcon, committedWindowIcon),
                        "真实文件锁定导致保存失败时，托盘、窗口、选中标记和持久偏好保持 D");
                    Verify(runtime, "d");
                }
                Check((await runtime.SelectIconAsync("b")).Succeeded, "解除文件锁定后可保存 B");
                runtime.Dispose();
                workspace = new DesktopWorkspace(store, new NoStartup());
                Check((await workspace.InitializeAsync(WindowsDesktop.Displays())).Succeeded, "重新读取磁盘状态");
                runtime = new Runtime(workspace);
                runtime.Tray.Text = "Kage 托盘检查 " + Guid.NewGuid().ToString("N")[..8];
                Verify(runtime, "b");
                Check(workspace.Snapshot.IconChoice == "b", "重建工作区及运行时恢复 B");
                await SelectAsync(runtime, session.Input, "c");
                Check(true, "恢复后真实菜单继续有效");
                result = 0;
            }
            catch (Exception e) { File.AppendAllText(log, "失败：" + e + "\n"); }
            finally
            {
                try { await session.RestoreAsync(); }
                catch (Exception error)
                {
                    result = 1;
                    File.AppendAllText(log, "托盘会话恢复失败：" + error + "\n");
                }
                finally { app.Shutdown(); }
            }
        };
        app.Run();
        return result;

        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
            File.AppendAllText(log, "通过：" + message + "\n");
        }
    }

    internal static async Task SelectAsync(Runtime runtime, IDesktopCheckGestures input, string key)
    {
        var menu = await OpenMenuAsync(runtime, input);
        var choices = IconChoicesMenu(menu);
        await ClickReady(runtime, input, menu, choices);
        await WaitUntil(() => choices.DropDown.Visible, "图标方案子菜单未实际展开。");
        var option = choices.DropDownItems.Cast<Forms.ToolStripMenuItem>().Single(item => item.Text == IconChoices.Options.Single(option => option.Key == key).Name);
        await ClickReady(runtime, input, choices.DropDown, option);
        await WaitUntil(() => runtime.Workspace.Snapshot.IconChoice == key && !menu.Visible,
            "真实菜单点击后方案尚未保存或菜单未关闭。");
        Verify(runtime, key);
        await Task.Delay(250);
    }

    internal static async Task ClickEntryAsync(Runtime runtime, IDesktopCheckGestures input, Forms.ToolStripMenuItem item)
    {
        var menu = await OpenMenuAsync(runtime, input);
        await ClickReady(runtime, input, menu, item);
    }

    private static async Task<Forms.ContextMenuStrip> OpenMenuAsync(Runtime runtime, IDesktopCheckGestures input)
    {
        var button = await FindTrayButtonAsync(runtime.Tray.Text, overflow => ClickOverflowAsync(runtime, input, overflow));
        await input.RightClickAsync(CheckedTarget(runtime, "实际通知区域 Kage 图标", button.CurrentCenter, button.Root));
        var menu = runtime.Tray.ContextMenuStrip!;
        await WaitUntil(() => menu.Visible && menu.IsHandleCreated && WindowsDesktop.IsWindowVisible(menu.Handle), "真实托盘菜单未出现。");
        return menu;
    }

    internal static async Task ObserveVisibleIconAsync(Runtime runtime, IDesktopCheckGestures input, Action<string, Rect> capture)
    {
        TrayButton? opened = null;
        try
        {
            var button = await FindTrayButtonAsync(runtime.Tray.Text, async overflow =>
            {
                if (OverflowVisible()) return;
                await ClickOverflowAsync(runtime, input, overflow);
                opened = overflow;
            });
            capture(button.Name, button.Bounds);
        }
        finally
        {
            if (opened != null && OverflowVisible())
            {
                await ClickOverflowAsync(runtime, input, opened);
                await WaitUntil(() => !OverflowVisible(), "检查打开的通知区域未关闭。");
            }
        }

        static bool OverflowVisible() => WindowsDesktop.IsWindowVisible(FindWindow("TopLevelWindowForOverflowXamlIsland", null))
            || WindowsDesktop.IsWindowVisible(FindWindow("NotifyIconOverflowWindow", null));
    }

    private static Task ClickOverflowAsync(Runtime runtime, IDesktopCheckGestures input, TrayButton overflow) =>
        input.ClickAsync(CheckedTarget(runtime, "通知区域溢出入口", overflow.CurrentCenter, overflow.Root));

    private static DesktopInputTarget CheckedTarget(Runtime runtime, string description, Func<Point> center, IntPtr expected)
    {
        Point Verify()
        {
            var point = center();
            if (!HitsWindow(point, expected)) throw new InvalidOperationException("实际通知区域目标已被遮挡：" + description);
            return point;
        }
        return new(runtime.Controller.Dispatcher, description, () => Task.FromResult(Verify()), Verify,
            observe: point =>
            {
                if (point == null && WindowsDesktop.GetCursorPos(out var cursor)) point = new Point(cursor.X, cursor.Y);
                return new(point ?? new Point(double.NaN, double.NaN), point is { } hitPoint ? WindowAt(hitPoint) : IntPtr.Zero,
                    $"目标 HWND={expected}；{description}");
            });
    }

    private sealed record TrayButton(AutomationElement Element, int[] Identity, string Name, Rect Bounds, IntPtr Root)
    {
        internal bool Matches(TrayButton? other) => other != null && Root == other.Root && Name == other.Name
            && Bounds == other.Bounds && Identity.SequenceEqual(other.Identity);

        internal Point CurrentCenter()
        {
            var properties = Element.Current;
            if (properties.IsOffscreen || properties.Name != Name || properties.BoundingRectangle != Bounds
                || !Element.GetRuntimeId().SequenceEqual(Identity))
                throw new InvalidOperationException("通知区域按钮身份或落点已变化：" + Name);
            var point = Center(Bounds);
            var buttonsAtPoint = ButtonsUnder(Root).Where(element => !element.Current.IsOffscreen
                && element.Current.BoundingRectangle.Contains(point)).ToArray();
            if (buttonsAtPoint.Length == 0 || buttonsAtPoint.Any(element => !element.GetRuntimeId().SequenceEqual(Identity)))
                throw new InvalidOperationException("通知区域同一窗口内的实际落点不再唯一命中：" + Name);
            return point;
        }
    }

    private static TrayButton ReadButton(AutomationElement element, IntPtr root)
    {
        var properties = element.Current;
        return new(element, element.GetRuntimeId(), properties.Name, properties.IsOffscreen ? Rect.Empty : properties.BoundingRectangle, root);
    }

    private static IEnumerable<AutomationElement> ButtonsUnder(IntPtr root) => AutomationElement.FromHandle(root)
        .FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button))
        .Cast<AutomationElement>();

    private static async Task<TrayButton> FindTrayButtonAsync(string caption, Func<TrayButton, Task> openOverflow)
    {
        // Explorer 可能把首次注册时的标题与当前提示文本拼成 UIA 名称。
        var combinedCaption = "Kage 桌面整理 " + caption;
        var overflowOpened = false;
        TrayButton? previous = null;
        var stable = 0;
        for (var attempt = 0; attempt < 100; attempt++)
        {
            TrayButton? current;
            try
            {
                var buttons = new[] { "Shell_TrayWnd", "TopLevelWindowForOverflowXamlIsland", "NotifyIconOverflowWindow" }
                    .Select(name => FindWindow(name, null)).Where(WindowsDesktop.IsWindowVisible)
                    .SelectMany(handle => ButtonsUnder(handle).Select(element => ReadButton(element, handle)))
                    .Where(button => !button.Bounds.IsEmpty && button.Bounds.Width > 0
                        && HitsWindow(Center(button.Bounds), button.Root)).ToArray();
                var matches = buttons.Where(button => button.Name == caption || button.Name == combinedCaption).Take(2).ToArray();
                if (matches.Length > 1) throw new InvalidOperationException("存在重复的通知区域按钮：" + caption);
                var button = matches.SingleOrDefault();
                current = button ?? (overflowOpened ? null
                    : buttons.FirstOrDefault(button => button.Name is "显示隐藏的图标" or "Show hidden icons"));
                stable = current?.Matches(previous) == true ? stable + 1 : 1;
                previous = current;
                if (button != null && stable >= 3)
                {
                    if (!HitsWindow(button.CurrentCenter(), button.Root)) throw new InvalidOperationException("通知区域图标已被遮挡：" + caption);
                    return button;
                }
            }
            catch (ElementNotAvailableException)
            {
                previous = null;
                stable = 0;
                await Task.Delay(80);
                continue;
            }
            if (current != null && stable >= 3)
            {
                await openOverflow(current);
                overflowOpened = true;
                stable = 0;
                previous = null;
            }
            await Task.Delay(80);
        }
        throw new InvalidOperationException("通知区域实际托盘按钮未在时限内就绪。");
    }

    private static Point Center(Rect rectangle) => new(rectangle.X + rectangle.Width / 2, rectangle.Y + rectangle.Height / 2);

    private static IntPtr WindowAt(Point point) => WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)point.X, Y = (int)point.Y });

    private static bool HitsWindow(Point point, IntPtr root)
    {
        var hit = WindowAt(point);
        return hit != IntPtr.Zero && (hit == root || WindowsDesktop.IsChild(root, hit));
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? title);

    internal static void Verify(Runtime runtime, string key)
    {
        var actual = runtime.Tray.Icon ?? throw new InvalidOperationException("托盘缺少图标。");
        if (actual.Size != WindowsDesktop.TrayIconSize()) throw new InvalidOperationException("托盘图标尺寸与实际任务栏 DPI 不符。");
        using var expected = new System.Drawing.Icon(Path.Combine(AppContext.BaseDirectory, "Assets", $"tray-{key}.ico"), actual.Size);
        using var actualPixels = actual.ToBitmap(); using var expectedPixels = expected.ToBitmap();
        if (!Enumerable.Range(0, actual.Width).All(x => Enumerable.Range(0, actual.Height).All(y => actualPixels.GetPixel(x, y) == expectedPixels.GetPixel(x, y))))
            throw new InvalidOperationException("真实 NotifyIcon 资源与已提交方案不符。");
        var choices = IconChoicesMenu(runtime.Tray.ContextMenuStrip!);
        if (choices.DropDownItems.Cast<Forms.ToolStripMenuItem>().Single(item => item.Checked).Text != IconChoices.Options.Single(option => option.Key == key).Name)
            throw new InvalidOperationException("菜单选中方案不符。");
    }

    private static Forms.ToolStripMenuItem IconChoicesMenu(Forms.ContextMenuStrip menu) =>
        menu.Items.OfType<Forms.ToolStripMenuItem>().SingleOrDefault(item => item.Text == "图标方案")
        ?? throw new InvalidOperationException("托盘菜单缺少图标方案入口。");

    private static Point ItemPoint(Forms.ToolStrip menu, Forms.ToolStripItem item, double fraction)
    {
        var point = menu.PointToScreen(new System.Drawing.Point(item.Bounds.Left + (int)(item.Bounds.Width * fraction),
            item.Bounds.Top + item.Bounds.Height / 2));
        return new Point(point.X, point.Y);
    }

    private static async Task ClickReady(Runtime runtime, IDesktopCheckGestures input, Forms.ToolStrip menu, Forms.ToolStripItem item)
    {
        var fraction = .5;
        try
        {
            await WaitUntil(() =>
            {
                if (!menu.Visible || !menu.IsHandleCreated || !WindowsDesktop.IsWindowVisible(menu.Handle)) return false;
                // 通知可能遮住菜单的一部分，只使用确实露出的同一菜单项。
                foreach (var x in new[] { .5, .2, .8 })
                {
                    if (!HitsWindow(ItemPoint(menu, item, x), menu.Handle)) continue;
                    fraction = x;
                    return true;
                }
                return false;
            }, "托盘菜单项目的真实窗口命中尚未就绪。");
        }
        catch (TimeoutException error)
        {
            var state = menu.IsHandleCreated
                ? $"可见={menu.Visible}，窗口={menu.Handle}，菜单项={item.Bounds}，中心命中={WindowAt(ItemPoint(menu, item, .5))}"
                : "菜单已关闭";
            throw new TimeoutException($"托盘菜单「{item.Text}」未能点击，{state}。", error);
        }
        var handle = menu.Handle;
        Point CurrentCenter()
        {
            if (!menu.Visible || !menu.IsHandleCreated || menu.Handle != handle || !item.Available || !menu.Items.Contains(item))
                throw new InvalidOperationException("托盘菜单项已退出当前菜单。");
            var point = ItemPoint(menu, item, fraction);
            if (menu.GetItemAt(menu.PointToClient(new System.Drawing.Point((int)point.X, (int)point.Y))) != item)
                throw new InvalidOperationException("托盘菜单内的实际落点已移出当前项。");
            return point;
        }
        await input.ClickAsync(CheckedTarget(runtime, item.Text ?? "托盘命令", CurrentCenter, handle));
    }

    private static async Task WaitUntil(Func<bool> condition, string message = "真实托盘交互未在时限内完成。")
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline) { if (condition()) return; await Task.Delay(100); }
        throw new TimeoutException(message);
    }

    private sealed class NoStartup : IStartupRegistration
    {
        public string LaunchCommand => "隔离托盘检查不注册自启";
        public string? ReadCommand() => null;
        public void WriteCommand(string? command) => throw new InvalidOperationException("托盘检查不得修改自启。");
    }
}
