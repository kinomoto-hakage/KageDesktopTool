using System;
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
                runtime.ShowSettings();
                foreach (var option in IconChoices.Options)
                {
                    await SelectAsync(runtime, session.Input, option.Key, evidence);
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
                await SelectAsync(runtime, session.Input, "c", evidence);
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

    internal static async Task SelectAsync(Runtime runtime, IDesktopCheckGestures input, string key, string evidence)
    {
        var (menu, rectangle) = await OpenMenuAsync(runtime, input);
        var choices = IconChoicesMenu(menu);
        await ClickReady(runtime, input, menu, choices);
        await WaitUntil(() => choices.DropDown.Visible, "图标方案子菜单未实际展开。");
        var option = choices.DropDownItems.Cast<Forms.ToolStripMenuItem>().Single(item => item.Text == IconChoices.Options.Single(option => option.Key == key).Name);
        await ClickReady(runtime, input, choices.DropDown, option);
        await WaitUntil(() => runtime.Workspace.Snapshot.IconChoice == key && !menu.Visible,
            "真实菜单点击后方案尚未保存或菜单未关闭。");
        Verify(runtime, key);
        await Task.Delay(250);
        using var capture = new System.Drawing.Bitmap((int)Math.Ceiling(rectangle.Width), (int)Math.Ceiling(rectangle.Height));
        using var graphics = System.Drawing.Graphics.FromImage(capture);
        graphics.CopyFromScreen((int)rectangle.Left, (int)rectangle.Top, 0, 0, capture.Size);
        capture.Save(Path.Combine(evidence, $"04-真实托盘-{key}.png"));
    }

    internal static async Task ClickEntryAsync(Runtime runtime, IDesktopCheckGestures input, Forms.ToolStripMenuItem item)
    {
        var (menu, _) = await OpenMenuAsync(runtime, input);
        await input.ClickAsync(ShellTarget(runtime, item.Text ?? "托盘命令", Center(menu, item), menu.Handle));
    }

    private static async Task<(Forms.ContextMenuStrip Menu, Rect Bounds)> OpenMenuAsync(Runtime runtime, IDesktopCheckGestures input)
    {
        var button = await FindTrayButtonAsync(runtime.Tray.Text, overflow => input.ClickAsync(
            ShellTarget(runtime, "展开通知区域", Center(overflow.Bounds), overflow.Root)));
        await input.RightClickAsync(ShellTarget(runtime, "实际通知区域 Kage 图标", Center(button.Bounds), button.Root));
        var menu = runtime.Tray.ContextMenuStrip!;
        await WaitUntil(() => menu.Visible && menu.IsHandleCreated && WindowsDesktop.IsWindowVisible(menu.Handle), "真实托盘菜单未出现。");
        return (menu, button.Bounds);
    }

    private static DesktopInputTarget ShellTarget(Runtime runtime, string description, Point point, IntPtr expected)
    {
        IntPtr Hit() => WindowAt(point);
        Point Verify()
        {
            if (!HitsWindow(point, expected)) throw new InvalidOperationException("实际通知区域目标已被遮挡：" + description);
            return point;
        }
        return new(runtime.Controller.Dispatcher, description, () => Task.FromResult(Verify()), Verify,
            observe: _ => new(point, Hit(), $"目标 HWND={expected}"));
    }

    private sealed record TrayButton(Rect Bounds, IntPtr Root);

    private static (string Name, TrayButton Button) ReadButton(AutomationElement element, IntPtr root)
    {
        var properties = element.Current;
        return (properties.Name, new(properties.IsOffscreen ? Rect.Empty : properties.BoundingRectangle, root));
    }

    private static async Task<TrayButton> FindTrayButtonAsync(string caption, Func<TrayButton, Task> openOverflow)
    {
        var overflowOpened = false;
        TrayButton? previous = null;
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var buttons = new[] { "Shell_TrayWnd", "TopLevelWindowForOverflowXamlIsland", "NotifyIconOverflowWindow" }
                .Select(name => FindWindow(name, null)).Where(WindowsDesktop.IsWindowVisible)
                .SelectMany(handle => AutomationElement.FromHandle(handle).FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)).Cast<AutomationElement>()
                    .Select(element => ReadButton(element, handle)))
                .Where(button => !button.Button.Bounds.IsEmpty && button.Button.Bounds.Width > 0
                    && HitsWindow(Center(button.Button.Bounds), button.Button.Root)).ToArray();
            var button = buttons.FirstOrDefault(button => button.Name.Contains(caption, StringComparison.Ordinal)).Button;
            if (button != null && button == previous) return button;
            previous = button;
            if (button == null && !overflowOpened)
            {
                var overflow = buttons.FirstOrDefault(button => button.Name is "显示隐藏的图标" or "Show hidden icons").Button;
                if (overflow != null)
                {
                    await openOverflow(overflow);
                    overflowOpened = true;
                }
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

    private static Point Center(Forms.ToolStrip menu, Forms.ToolStripItem item)
    {
        var point = menu.PointToScreen(new System.Drawing.Point(item.Bounds.Left + item.Bounds.Width / 2, item.Bounds.Top + item.Bounds.Height / 2));
        return new Point(point.X, point.Y);
    }

    private static async Task ClickReady(Runtime runtime, IDesktopCheckGestures input, Forms.ToolStrip menu, Forms.ToolStripItem item)
    {
        await WaitUntil(() =>
        {
            if (!menu.Visible || !menu.IsHandleCreated || !WindowsDesktop.IsWindowVisible(menu.Handle)) return false;
            return HitsWindow(Center(menu, item), menu.Handle);
        }, "托盘菜单项目的真实窗口命中尚未就绪。");
        await input.ClickAsync(ShellTarget(runtime, item.Text ?? "托盘命令", Center(menu, item), menu.Handle));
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
