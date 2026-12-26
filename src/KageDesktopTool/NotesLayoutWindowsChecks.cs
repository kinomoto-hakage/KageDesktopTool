using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Interop;
using Kage.Workspace;

namespace Kage.Desktop;

internal static class NotesLayoutWindowsChecks
{
    internal static async Task VerifyAsync(DesktopCheckSession session, Runtime runtime, IDesktopWorkspace workspace,
        string notesFile, Action<bool, string> require, Action<string> capture)
    {
        var panel = runtime.NotesPanel!;
        var layout = runtime.NotesLayout!;
        var handle = new WindowInteropHelper(panel).Handle;
        var initial = Current();
        NotesSpacingChecks.Measure(workspace, layout, require);
        NotesSpacingChecks.Check(panel);
        require(ReadBounds(handle) == initial.Bounds && initial.Bounds is { Width: 1080, Height: 750 }, "真实 HWND 为 720×500 DIP");
        var titleGap = DesktopInputTarget.For(null, panel, panel.TitleBar, () => new Point(10, 22));
        await session.Input.HoldPointerAsync(titleGap, async hold =>
            await hold.MoveAsync(new Point(hold.Start.X - 42, hold.Start.Y - 24)));
        await Wait(() => Current().Bounds.X == initial.Bounds.X - 42 && Current().Bounds.Y == initial.Bounds.Y - 24,
            "标题栏空白拖动提交到物理坐标");
        require(ReadBounds(handle) == Current().Bounds, "移动后的 HWND 与便签布局一致");

        var moved = Current();
        var edgeTarget = DesktopInputTarget.For(null, panel, panel, () => new Point(panel.ActualWidth - 3, panel.ActualHeight * .45));
        await session.Input.HoldPointerAsync(edgeTarget, async hold =>
        {
            await hold.MoveAsync(new Point(hold.Start.X - 150, hold.Start.Y));
            await Wait(() => ReferenceEquals(Mouse.Captured, panel) && layout.InputBusy && ReadBounds(handle) != moved.Bounds,
                "缩放预览实际改变 HWND，且由便签窗口持有捕获");
            Mouse.Capture(null);
            await Wait(() => !layout.InputBusy && ReadBounds(handle) == moved.Bounds, "真实捕获丢失后丢弃外框预览");
        });
        require(Current() == moved, "取消后持久布局保持原值");

        await session.Input.HoldPointerAsync(edgeTarget, async hold =>
            await hold.MoveAsync(new Point(hold.Start.X - 360, hold.Start.Y)));
        await Wait(() => Current().Bounds.Width == 780, "右边收窄后止于动态最小值");
        require(Current().Bounds.X == moved.Bounds.X && Current().ListWidth == 226 && ReadBounds(handle).Width == 780,
            "右边缩放固定左边和 226 DIP 列表");

        var divider = panel.ListDivider;
        await session.Input.ClickAsync(Target(divider));
        await Wait(() => !layout.InputBusy && divider.IsKeyboardFocused, "分隔线取得键盘焦点");
        var provider = UIElementAutomationPeer.CreatePeerForElement(divider)?.GetPattern(PatternInterface.RangeValue) as IRangeValueProvider;
        require(provider is { Value: 226, Minimum: 160, Maximum: 226 }
            && AutomationProperties.GetName(divider) == "便签列表宽度", "无障碍分隔线公开名称、值和边界");
        var keys = new System.Collections.Generic.List<string>();
        panel.AddHandler(Keyboard.PreviewKeyDownEvent, new KeyEventHandler((_, e) =>
        {
            keys.Add($"{e.Key}/{Keyboard.Modifiers}");
        }), handledEventsToo: true);
        await session.Input.HoldKeysAsync(Target(divider), [0xA0, 0x25], async () =>
        {
            await DesktopCheckSession.WaitAsync(() => Current().ListWidth != 226, "移动后的列表宽尚未提交");
            require(Current().ListWidth == 202,
                $"Shift+左 调整 24 DIP；收到 {string.Join("、", keys)}，列表宽 {Current().ListWidth}，状态 {panel.SaveStatus}");
        });
        await session.Input.KeyAsync(Target(divider), 0x27);
        await Wait(() => Current().ListWidth == 206, "右 调整 4 DIP");
        NotesSpacingChecks.Check(panel);
        var beforeDrag = ReadBounds(handle);
        await session.Input.HoldPointerAsync(Target(divider), async hold =>
            await hold.MoveAsync(new Point(hold.Start.X - 30, hold.Start.Y)));
        await Wait(() => Current().ListWidth == 186 && !layout.InputBusy, "拖动分隔线收窄列表 20 DIP");
        require(ReadBounds(handle) == beforeDrag, "拖动分隔线后外框保持原位和原尺寸");
        NotesSpacingChecks.Check(panel);
        await session.Input.KeyAsync(Target(divider), 0x23);
        await Wait(() => Current().ListWidth == 226, "End 调整到上界");
        await session.Input.KeyAsync(Target(divider), 0x24);
        await Wait(() => Current().ListWidth == 160, "Home 调整到下界");
        require(ReadBounds(handle).Width == 780, "分隔线未改动外框");
        await session.Input.HoldPointerAsync(edgeTarget, async hold =>
            await hold.MoveAsync(new Point(hold.Start.X - 120, hold.Start.Y)));
        await Wait(() => ReadBounds(handle).Width == 705 && Current().Bounds.Width == 705, "真实 HWND 收至 470 DIP");
        var bottom = DesktopInputTarget.For(null, panel, panel,
            () => new Point(panel.ActualWidth * .76, panel.ActualHeight - 3));
        await session.Input.HoldPointerAsync(bottom, async hold =>
            await hold.MoveAsync(new Point(hold.Start.X, hold.Start.Y - 390)));
        await Wait(() => ReadBounds(handle).Height == 480 && Current().Bounds.Height == 480, "真实最小外框为 470×320 DIP");
        await session.Input.DoubleClickAsync(Target(panel.TitleDisplay), (int)WindowsDesktop.GetDoubleClickTime());
        await Wait(() => panel.TitleEditor.IsVisible, "长标题可在原位置编辑");
        var longTitle = string.Concat(Enumerable.Repeat("最小尺寸保留完整便签标题", 8));
        panel.TitleEditor.Text = longTitle;
        NotesSpacingChecks.Check(panel);
        await session.Input.KeyAsync(Target(panel.TitleEditor), 0x0D);
        await Wait(() => workspace.Notes!.Items[0].Title == longTitle && !panel.TitleEditor.IsVisible, "长标题完整入库");
        panel.Body.Text = string.Join("\r\n", Enumerable.Repeat("最小面板下正文独立换行和滚动。", 45));
        await Wait(() => workspace.Notes!.Items[0].Body.Contains("独立换行和滚动", StringComparison.Ordinal), "长文在最小面板保存");
        panel.Body.ScrollToEnd();
        await Wait(() => panel.Body.VerticalOffset > 0, "最小尺寸正文可滚动至末尾");
        NotesSpacingChecks.Check(panel);
        await session.Input.DoubleClickAsync(Target(panel.TitleDisplay), (int)WindowsDesktop.GetDoubleClickTime());
        await Wait(() => panel.TitleEditor.IsKeyboardFocusWithin && panel.TitleEditor.Text == longTitle,
            "最小尺寸双击已保存的长标题可重新编辑完整原文");
        await session.Input.KeyAsync(Target(panel.TitleEditor), 0x1B);
        await Wait(() => panel.TitleDisplay.IsVisible && workspace.Notes!.Items[0].Title == longTitle,
            "取消重命名后保留完整标题");
        NotesSpacingChecks.Check(panel);
        NotesSpacingChecks.Measure(workspace, layout, require);
        capture("01-最小外框.png");

        // 真正锁住索引，检验收纳在保存失败时仍保留编辑现场。
        using (File.Open(notesFile, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            panel.Body.Text += "收纳前尚未落盘的稿件";
            await session.Input.ClickAsync(Target(panel.PinButton));
            await Wait(() => panel.SaveStatus.StartsWith("保存失败", StringComparison.Ordinal), "收纳前写盘被真实占用拦截");
            NotesSpacingChecks.Check(panel);
            require(panel.IsVisible && !string.IsNullOrEmpty(panel.Body.Text) && workspace.Snapshot.NotesLayout!.Pinned,
                "收纳失败保留已固定面板和正文");
        }
        await session.Input.ClickAsync(Target(panel.RetrySave));
        await Wait(() => panel.SaveStatus == "已保存" && !panel.RetrySave.IsVisible, "最小尺寸可点击重试并保存正文");
        await session.Input.ClickAsync(Target(panel.PinButton));
        await Wait(() => !panel.IsVisible && layout.BookmarkButton.IsVisible, "保存重试后释放面板并展示书签");
        var tab = Window.GetWindow(layout.BookmarkButton)!;
        var tabHandle = new WindowInteropHelper(tab).Handle;
        require(ReadBounds(tabHandle) == workspace.Snapshot.NotesLayout!.Bookmark!.Bounds
            && ReadBounds(tabHandle) is { Width: 54, Height: 162 }, "书签真实尺寸 36×108 DIP");

        var cover = new Window { Title = "便签桌面层检查", Width = 220, Height = 120, ShowInTaskbar = false };
        session.Defer(cover.Close);
        cover.Show();
        cover.Activate();
        var coverHandle = new WindowInteropHelper(cover).Handle;
        await Wait(() => WindowsDesktop.GetForegroundWindow() == coverHandle, "独立普通窗口获得前景");
        var target = new DesktopInputTarget(tab.Dispatcher, "不激活的书签悬停",
            () => Task.FromResult(BookmarkPoint()), BookmarkPoint);
        await session.Input.HoverAsync(target);
        await Wait(() => panel.IsVisible, "书签真实悬停后召唤");
        require(WindowsDesktop.GetForegroundWindow() == coverHandle && !panel.IsKeyboardFocusWithin, "悬停召唤不抢键盘焦点");
        require((WindowsDesktop.GetWindowLongPtr(handle, -20).ToInt64() & 8) == 0, "便签未使用始终置顶");

        var summoned = Current();
        WindowsDesktop.PositionNotes(coverHandle, summoned.Bounds with { Width = 250, Height = 140 }, desktopLayer: false);
        await Wait(() => WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT
            { X = summoned.Bounds.X + 60, Y = summoned.Bounds.Y + 60 }) == coverHandle, "前景普通窗口覆盖便签面板");
        await session.Input.HoverAsync(DesktopInputTarget.For(null, cover, cover));
        await Wait(() => !panel.IsVisible, "离开时自动收回");
        var initialBookmark = ReadBounds(tabHandle);
        await session.Input.HoldPointerAsync(target, async hold =>
            await hold.MoveAsync(new Point(hold.Start.X, hold.Start.Y + 30)));
        await Wait(() => ReadBounds(tabHandle).Y == initialBookmark.Y + 30, "真实拖动书签沿屏幕侧边移动");
        require(ReadBounds(tabHandle).X == initialBookmark.X, "书签拖动保持所在侧");
        await session.Input.ClickAsync(target);
        await Wait(() => panel.IsVisible, "书签点击立即召唤同一 HWND");
        await session.Input.ClickAsync(Target(panel.Body));
        require(panel.Body.IsKeyboardFocusWithin, "点击正文后可编辑");
        var display = Current().Display;
        WindowsDesktop.PositionNotes(coverHandle, new(display.X + (display.Width - 250) / 2,
            display.Y + display.Height - 145, 250, 140), desktopLayer: false);
        await session.Input.HoverAsync(DesktopInputTarget.For(null, cover, cover));
        await Task.Delay(800);
        require(panel.IsVisible && panel.Body.IsKeyboardFocusWithin, "离开鼠标但正文仍在编辑时保持展开");
        var placed = Current();
        await session.Input.ClickAsync(Target(panel.PinButton));
        await Wait(() => workspace.Snapshot.NotesLayout!.Pinned && !layout.BookmarkButton.IsVisible, "固定后隐藏书签");
        require(Current().Bounds == placed.Bounds && new WindowInteropHelper(panel).Handle == handle, "固定保留当前召唤位置及 HWND");
        capture("02-固定后的便签.png");
        panel.SideButton.Focus();
        await session.Input.KeyAsync(Target(panel.SideButton), 0x09, 0x10);
        await Wait(() => panel.PinButton.IsKeyboardFocused, "Shift+Tab 可到达收纳按钮");
        await session.Input.KeyAsync(Target(panel.PinButton), 0x20);
        await Wait(() => !panel.IsVisible && layout.BookmarkButton.IsKeyboardFocused, "键盘收纳后焦点移到书签");
        var keyboardBookmark = ReadBounds(tabHandle);
        await session.Input.KeyAsync(DesktopInputTarget.For(null, tab, layout.BookmarkButton), 0x28);
        await Wait(() => ReadBounds(tabHandle).Y == keyboardBookmark.Y + 6, "书签方向键在 150% 下沿侧边移动 4 DIP");
        await session.Input.HoverAsync(DesktopInputTarget.For(null, cover, cover));
        await runtime.OpenNotesPanelAsync(activate: true);
        await Task.Delay(800);
        require(panel.IsVisible && panel.IsKeyboardFocusWithin && new WindowInteropHelper(panel).Handle == handle,
            "从托盘共用入口找回，光标在面板外时仍可使用键盘");

        NotesPlacement Current() => workspace.Snapshot.NotesLayout!.Panel!;
        DesktopInputTarget Target(FrameworkElement element) => DesktopInputTarget.For(null, panel, element);
        async Task Wait(Func<bool> condition, string message)
        {
            await DesktopCheckSession.WaitAsync(condition, message);
            require(true, message);
        }
        Point BookmarkPoint()
        {
            var bounds = ReadBounds(tabHandle);
            var point = new WindowsDesktop.POINT { X = bounds.X + bounds.Width / 2, Y = bounds.Y + bounds.Height / 2 };
            if (WindowsDesktop.WindowFromPoint(point) != tabHandle) throw new IOException("书签被其他窗口遮挡。");
            return new Point(point.X, point.Y);
        }
    }

    private static DisplayBounds ReadBounds(IntPtr handle)
    {
        if (!WindowsDesktop.GetWindowRect(handle, out var rect)) throw new IOException("无法读取受检便签窗口边界。");
        return new(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
    }
}
