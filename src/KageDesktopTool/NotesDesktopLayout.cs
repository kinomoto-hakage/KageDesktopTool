using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Kage.Workspace;

namespace Kage.Desktop;

internal sealed class NotesDesktopLayout : IDisposable
{
    private readonly Runtime runtime;
    private readonly NotesWindow panel;
    private readonly Window bookmark;
    private readonly DispatcherTimer hover = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly DispatcherTimer idle = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
    private IDesktopWorkspace Workspace => runtime.Workspace;
    private NotesLayoutInteraction? interaction;
    private UIElement? capture;
    private WindowsDesktop.POINT lastPointer;
    private bool bookmarkDragged;
    private bool keyboardOpened;
    private bool applying;
    private bool reflecting;
    private bool disposed;
    private long outsideSince;
    private string? layoutFeedback;
    internal string? SharingNotice { get; private set; }

    internal Button BookmarkButton { get; } = new() { Content = "便\n签", Padding = new Thickness(0), FontSize = 14 };
    internal bool InputBusy => interaction != null || applying;
    internal Window Bookmark => bookmark;

    internal NotesDesktopLayout(Runtime runtime, NotesWindow panel)
    {
        this.runtime = runtime;
        this.panel = panel;
        panel.EnableDesktopLayout(this);
        panel.IsVisibleChanged += OnVisibilityChanged;
        bookmark = new()
        {
            Title = "桌面便签书签", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
            UseLayoutRounding = true, Content = BookmarkButton
        };
        BookmarkButton.Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xE4, 0xBF));
        AutomationProperties.SetName(BookmarkButton, "打开桌面便签书签");
        AutomationProperties.SetHelpText(BookmarkButton, "Enter 打开便签，上下方向键移动书签，Shift 加方向键移动较远。");
        InputMethod.SetIsInputMethodEnabled(BookmarkButton, false);
        var side = new MenuItem { Header = "切换收纳侧" };
        side.Click += async (_, _) => await ChangeAsync(Workspace.SwitchNotesSideAsync);
        BookmarkButton.ContextMenu = new ContextMenu { Items = { side } };
        bookmark.IsVisibleChanged += OnVisibilityChanged;
        bookmark.Closing += (_, e) => e.Cancel = !disposed;
        bookmark.Deactivated += (_, _) => Sync();
        panel.Deactivated += (_, _) => { keyboardOpened = false; Sync(); };
        panel.MouseEnter += (_, _) => keyboardOpened = false;
        panel.PinButton.Click += async (_, _) =>
        {
            if (Workspace.Snapshot.NotesLayout is { Pinned: true }) await RequestStowAsync(focusBookmark: true);
            else await ChangeAsync(() => Workspace.SetNotesPinnedAsync(true), save: true);
        };
        panel.SideButton.Click += async (_, _) => await ChangeAsync(Workspace.SwitchNotesSideAsync);
        panel.PreviewMouseLeftButtonDown += (_, e) =>
        {
            var edges = HitEdges(e.GetPosition(panel));
            if (edges != ResizeEdges.None) e.Handled = BeginPointer(panel, NotesLayoutGesture.Resize, edges);
        };
        panel.QueryCursor += (_, e) =>
        {
            var edges = HitEdges(Mouse.GetPosition(panel));
            var cursor = edges switch
            {
                ResizeEdges.Left or ResizeEdges.Right => Cursors.SizeWE,
                ResizeEdges.Top or ResizeEdges.Bottom => Cursors.SizeNS,
                ResizeEdges.Left | ResizeEdges.Top or ResizeEdges.Right | ResizeEdges.Bottom => Cursors.SizeNWSE,
                ResizeEdges.Left | ResizeEdges.Bottom or ResizeEdges.Right | ResizeEdges.Top => Cursors.SizeNESW,
                _ => null
            };
            if (cursor != null && !e.Handled) { e.Cursor = cursor; e.Handled = true; }
        };
        panel.TitleBar.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!panel.PinButton.IsMouseOver && !panel.SideButton.IsMouseOver)
                e.Handled = BeginPointer(panel, NotesLayoutGesture.Move);
        };
        panel.ListDivider.PreviewMouseLeftButtonDown += (_, e) =>
        {
            panel.ListDivider.Focus();
            e.Handled = BeginPointer(panel, NotesLayoutGesture.Divider);
        };
        panel.ListDivider.AddHandler(Keyboard.PreviewKeyDownEvent, new KeyEventHandler(DividerKeyDown), handledEventsToo: true);
        panel.ListDivider.ValueChanged += async (_, e) =>
        {
            if (!reflecting && interaction == null) await SetListWidthAsync(e.NewValue);
        };
        BookmarkButton.PreviewMouseLeftButtonDown += (_, e) =>
        {
            hover.Stop();
            BookmarkButton.Focus();
            e.Handled = BeginPointer(bookmark, NotesLayoutGesture.Bookmark);
        };
        BookmarkButton.PreviewKeyDown += BookmarkKeyDown;
        BookmarkButton.Click += async (_, _) => await OpenAsync(activate: true);
        BookmarkButton.MouseEnter += (_, _) =>
        {
            if (Workspace.Snapshot.NotesLayout?.Panel == null) hover.Start();
        };
        BookmarkButton.MouseLeave += (_, _) => hover.Stop();
        hover.Tick += async (_, _) =>
        {
            hover.Stop();
            if (BookmarkButton.IsMouseOver && !InputBusy && BookmarkButton.ContextMenu?.IsOpen != true)
                await OpenAsync(activate: false, report: false);
        };
        RejectUnhandledDrops(panel);
        RejectUnhandledDrops(bookmark);
        TrackPointer(panel);
        TrackPointer(bookmark);
        idle.Tick += async (_, _) => await CheckIdleAsync();
        idle.Start();
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        // 先完成 WPF 的 Show，给 Shell 登记窗口视图的机会。
        if (args.NewValue is true) runtime.Dispatch(RefreshSharing);
    }

    internal void RefreshSharing()
    {
        if (disposed || runtime.Exiting || !panel.IsVisible && !bookmark.IsVisible) return;
        try
        {
            // Folder 由 Explorer 桌面承载。只固定便签和书签各自的视图，不固定整个应用。
            using var views = new WindowsTaskViews();
            Share(panel);
            Share(bookmark);
            SharingNotice = null;

            void Share(Window surface)
            {
                if (!surface.IsVisible) return;
                var hwnd = new WindowInteropHelper(surface).Handle;
                if (views.IsPinned(hwnd)) return;
                views.Pin(hwnd);
                if (!views.IsPinned(hwnd)) throw new InvalidOperationException("Windows 尚未确认跨桌面共享。");
            }
        }
        catch (Exception error) when (error is System.Runtime.InteropServices.COMException or InvalidCastException
            or NotImplementedException or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        {
            if (SharingNotice != null) return;
            SharingNotice = $"便签跨桌面共享暂不可用，将自动重试。Windows 错误 0x{error.HResult:X8}。";
            runtime.ReportStatus(SharingNotice);
        }
    }

    private static void RejectUnhandledDrops(Window surface)
    {
        // 让整块表面接住 OLE 拖放，临时便签在拖入空白处时也能保持展开。
        // 正文的 PreviewDragOver / PreviewDrop 优先处理图片，其余落点明确拒收。
        surface.AllowDrop = true;
        surface.DragOver += Reject;
        surface.Drop += Reject;

        static void Reject(object sender, DragEventArgs e)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
        }
    }

    internal async Task OpenAsync(bool activate, bool report = true)
    {
        if (!CanChange) return;
        if (Workspace.Snapshot.NotesLayout is { Pinned: true, Panel: null }) await runtime.RefreshDisplayEnvironmentAsync();
        await ChangeAsync(Workspace.ShowNotesAsync, report: report);
        if (activate && panel.IsVisible)
        {
            panel.Activate();
            if (!panel.IsKeyboardFocusWithin) panel.PinButton.Focus();
            keyboardOpened = !panel.IsMouseOver;
        }
    }

    internal async Task<bool> RequestStowAsync(bool report = true, bool focusBookmark = false)
    {
        var stowed = await ChangeAsync(
            Workspace.Snapshot.NotesLayout?.Pinned == true ? () => Workspace.SetNotesPinnedAsync(false) : Workspace.HideNotesAsync,
            save: true, report: report);
        if (stowed && focusBookmark && bookmark.IsVisible)
        {
            bookmark.Activate();
            BookmarkButton.Focus();
        }
        return stowed;
    }

    internal void Sync()
    {
        if (disposed || reflecting) return;
        panel.RefreshWriteAvailability();
        if (interaction != null || runtime.NotesPlacementPending
            || Workspace.Snapshot.NotesLayout is not { } state) return;
        reflecting = true;
        try
        {
            panel.ShowLayoutState(state);
            if (state.Panel is { } surface)
            {
                var handle = new WindowInteropHelper(panel).EnsureHandle();
                var desktopLayer = !panel.IsActive && !panel.ProtectPresentation;
                if (WindowsDesktop.PositionNotes(handle, surface.Bounds, desktopLayer))
                {
                    panel.ShowPanel(activate: false);
                    WindowsDesktop.PositionNotes(handle, surface.Bounds, desktopLayer);
                }
            }
            else if (panel.MayHideForPlacement || applying)
            {
                keyboardOpened = false;
                panel.HidePanel();
            }
            if (state.Bookmark is { } tab)
            {
                var handle = new WindowInteropHelper(bookmark).EnsureHandle();
                if (WindowsDesktop.PositionNotes(handle, tab.Bounds, desktopLayer: !bookmark.IsActive))
                {
                    if (!bookmark.IsVisible) bookmark.Show();
                    WindowsDesktop.PositionNotes(handle, tab.Bounds, desktopLayer: !bookmark.IsActive);
                }
            }
            else bookmark.Hide();
            var notice = state.Notice ?? layoutFeedback;
            BookmarkButton.Content = notice == null ? "便\n签" : "便\n签\n!";
            BookmarkButton.ToolTip = notice ?? "打开便签区";
            AutomationProperties.SetItemStatus(BookmarkButton, notice ?? (state.Panel == null ? "已收纳" : "已展开"));
        }
        finally { reflecting = false; }
    }

    internal void CancelGesture()
    {
        if (interaction == null) return;
        interaction.Cancel();
        EndPointer();
        Sync();
    }

    private bool CanChange => !disposed && !InputBusy && !runtime.NotesInputBlocked && !panel.ProtectPresentation;

    private async Task<bool> ChangeAsync(Func<Task<OperationResult>> action, bool save = false, bool report = true)
    {
        if (!CanChange) return false;
        applying = true;
        outsideSince = 0;
        try
        {
            return save ? await panel.BeforeLayoutChangeAsync(Apply) : await Apply();
        }
        finally { applying = false; Sync(); }

        async Task<bool> Apply()
        {
            var result = await action();
            ShowResult(result, report);
            return result.Succeeded;
        }
    }

    private void ShowResult(OperationResult result, bool report)
    {
        layoutFeedback = result.Succeeded ? null : result.Message;
        panel.ShowLayoutFeedback(layoutFeedback);
        if (report && !result.Succeeded) runtime.Complete("便签布局", result);
    }

    private async Task CheckIdleAsync()
    {
        if (interaction is { } current && (current.Closed || (WindowsDesktop.GetAsyncKeyState(0x1B) & 0x8000) != 0))
            CancelGesture();
        if (!CanChange || Workspace.Snapshot.NotesLayout is not { Pinned: false, Panel: not null }
            || panel.IsMouseOver || BookmarkButton.IsMouseOver || BookmarkButton.ContextMenu?.IsOpen == true
            || keyboardOpened && panel.IsKeyboardFocusWithin || !panel.MayAutoStow)
        {
            outsideSince = 0;
            return;
        }
        if (outsideSince == 0) outsideSince = Stopwatch.GetTimestamp();
        else if (Stopwatch.GetElapsedTime(outsideSince) >= TimeSpan.FromMilliseconds(600)) await RequestStowAsync(report: false);
    }

    private bool BeginPointer(UIElement owner, NotesLayoutGesture gesture, ResizeEdges edges = ResizeEdges.None)
    {
        if (!CanChange || runtime.NotesPlacementPending || !WindowsDesktop.GetCursorPos(out lastPointer)) return false;
        interaction = Workspace.BeginNotesLayout(gesture, edges);
        if (interaction == null) return false;
        bookmarkDragged = false;
        capture = owner;
        if (Mouse.Capture(owner, CaptureMode.Element)) return true;
        CancelGesture();
        return false;
    }

    private void TrackPointer(Window window)
    {
        window.PreviewMouseMove += (_, e) =>
        {
            if (interaction == null || !ReferenceEquals(capture, window)) return;
            if (e.LeftButton != MouseButtonState.Pressed) { CancelGesture(); return; }
            MovePointer();
            e.Handled = true;
        };
        window.PreviewMouseLeftButtonUp += async (_, e) =>
        {
            if (interaction is not { } completed || !ReferenceEquals(capture, window)) return;
            e.Handled = true;
            MovePointer();
            if (window == bookmark && !bookmarkDragged)
            {
                CancelGesture();
                await OpenAsync(activate: false);
                return;
            }
            EndPointer();
            await ChangeAsync(() => Workspace.CommitNotesLayoutAsync(completed));
        };
        window.LostMouseCapture += (_, _) =>
        {
            if (ReferenceEquals(capture, window) && !ReferenceEquals(Mouse.Captured, window)) CancelGesture();
        };
        window.PreviewKeyDown += (_, e) =>
        {
            if (interaction == null || e.Key != Key.Escape) return;
            e.Handled = true;
            CancelGesture();
        };
    }

    private void MovePointer()
    {
        if (interaction is not { } current || !WindowsDesktop.GetCursorPos(out var point)) return;
        var dx = point.X - lastPointer.X;
        var dy = point.Y - lastPointer.Y;
        if (dx == 0 && dy == 0) return;
        if (capture == bookmark && !bookmarkDragged)
        {
            if (Math.Abs(dy) < SystemParameters.MinimumVerticalDragDistance * current.Preview.Display.Scale) return;
            bookmarkDragged = true;
        }
        lastPointer = point;
        current.Update(dx, dy, point.X, point.Y);
        if (capture == bookmark)
            WindowsDesktop.PositionNotes(new WindowInteropHelper(bookmark).Handle, current.Preview.Bounds, desktopLayer: false);
        else if (Workspace.Snapshot.NotesLayout is { } state)
        {
            reflecting = true;
            try { panel.ShowLayoutState(state, current.Preview); }
            finally { reflecting = false; }
            WindowsDesktop.PositionNotes(new WindowInteropHelper(panel).Handle, current.Preview.Bounds, desktopLayer: false);
        }
    }

    private void EndPointer()
    {
        interaction = null;
        var owner = capture;
        capture = null;
        if (owner != null && ReferenceEquals(Mouse.Captured, owner)) Mouse.Capture(null);
    }

    private async void DividerKeyDown(object sender, KeyEventArgs e)
    {
        var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 24 : 4;
        var slider = panel.ListDivider;
        var width = e.Key switch
        {
            Key.Left => slider.Value - step,
            Key.Right => slider.Value + step,
            Key.Home => slider.Minimum,
            Key.End => slider.Maximum,
            _ => double.NaN
        };
        if (double.IsNaN(width)) return;
        e.Handled = true;
        await SetListWidthAsync(width);
    }

    private async Task SetListWidthAsync(double width)
    {
        if (!CanChange || Workspace.BeginNotesLayout(NotesLayoutGesture.Divider) is not { } edit) { Sync(); return; }
        edit.SetListWidth(width);
        await ChangeAsync(() => Workspace.CommitNotesLayoutAsync(edit));
    }

    private async void BookmarkKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Up or Key.Down) || !CanChange
            || Workspace.BeginNotesLayout(NotesLayoutGesture.Bookmark) is not { } edit) return;
        e.Handled = true;
        hover.Stop();
        var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 24 : 4;
        edit.Update(0, (int)Math.Round(step * edit.Preview.Display.Scale) * (e.Key == Key.Up ? -1 : 1));
        await ChangeAsync(() => Workspace.CommitNotesLayoutAsync(edit));
    }

    private ResizeEdges HitEdges(Point point)
    {
        if (point.X < 0 || point.Y < 0 || point.X >= panel.ActualWidth || point.Y >= panel.ActualHeight) return ResizeEdges.None;
        var right = panel.ActualWidth - point.X;
        var bottom = panel.ActualHeight - point.Y;
        var cornerX = point.X < 9 ? ResizeEdges.Left : right <= 9 ? ResizeEdges.Right : ResizeEdges.None;
        var cornerY = point.Y < 9 ? ResizeEdges.Top : bottom <= 9 ? ResizeEdges.Bottom : ResizeEdges.None;
        if (cornerX != ResizeEdges.None && cornerY != ResizeEdges.None) return cornerX | cornerY;
        return (point.X < 5 ? ResizeEdges.Left : right <= 5 ? ResizeEdges.Right : ResizeEdges.None)
            | (point.Y < 5 ? ResizeEdges.Top : bottom <= 5 ? ResizeEdges.Bottom : ResizeEdges.None);
    }

    public void Dispose()
    {
        disposed = true;
        panel.IsVisibleChanged -= OnVisibilityChanged;
        bookmark.IsVisibleChanged -= OnVisibilityChanged;
        hover.Stop();
        idle.Stop();
        CancelGesture();
        bookmark.Close();
    }
}
