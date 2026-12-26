using System;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Kage.Workspace;

namespace Kage.Desktop;

// 一个窗口同时承载头部和展示部分，几何预览不触发内容读取。
internal sealed class FolderHeader : Window, IFolderDisplayTarget
{
    internal Guid FolderId { get; }
    internal IntPtr Handle => new WindowInteropHelper(this).Handle;
    internal IntPtr Host => NativeHost.Host;
    internal NativeFolderHost NativeHost { get; }
    internal IFolderDisplay Display { get; }
    internal bool DisplayCurrent => !closed && ReferenceEquals(runtime, Runtime.Current)
        && runtime.Owns(this) && NativeHost.ForegroundValid;
    internal FolderSurface Surface { get; }
    internal FolderContents Contents { get; }
    internal Grid HeaderInput => header;
    internal Thumb HeaderDivider { get; }
    internal Thumb ResizeGrip => resizeEdges[Record.Expanded && Record.HeaderPosition == HeaderPosition.Right
        ? ResizeEdges.Left | ResizeEdges.Bottom : Record.Expanded && Record.HeaderPosition == HeaderPosition.Bottom
        ? ResizeEdges.Right | ResizeEdges.Top : ResizeEdges.Right | ResizeEdges.Bottom];
    internal IReadOnlyDictionary<ResizeEdges, Thumb> ResizeHandles => resizeEdges;
    private readonly Dictionary<ResizeEdges, Thumb> resizeEdges = new();
    private Border placementWarning = null!;
    private ResizeEdges resizingEdges;
    internal FolderRecord Record { get; private set; }
    internal bool FrostedVisible => NativeHost.FrostedAttached;
    internal bool OwnsInputWindow(IntPtr window) => NativeHost.OwnsInputWindow(window);
    internal bool MenuOpen => ContextMenu?.IsOpen == true || Contents.ViewMenuOpen;
    internal bool ReceivingFiles { get; set; }
    internal string FrostedUnavailableReason => !Record.Frosted ? ""
        : runtime.FrostedEnvironment.Reason.Length != 0 ? runtime.FrostedEnvironment.Reason
        : !FrostedVisible ? "当前环境无法显示毛玻璃" : "";
    private readonly Runtime runtime = Runtime.Current;
    private readonly Grid layout;
    private readonly Canvas viewportCanvas;
    private readonly Grid header;
    private readonly HeaderName title;
    internal HeaderName NameDisplay => title;
    internal Button ExpandButton => expand;
    internal Button MenuButton => more;
    internal TextBlock CountDisplay => count;
    private readonly TextBlock count;
    private readonly Button expand;
    private readonly Button more;
    private LayoutInteraction? interaction;
    private bool closed;
    private double displayScale = 1;
    private bool positioning;
    private Point? resizePoint;
    private Thumb? nativeThumb;
    private bool nativeHeaderDrag;
    private Button? nativeButton;
    private bool nativeRightItem;
    private double nativeScrollOffset;
    private Point nativeScrollPoint;
    private bool nativeNameHover;
    private bool releasingInput;

    internal FolderHeader(FolderSnapshot folder)
    {
        FolderId = folder.Folder.Id;
        Surface = new FolderSurface();
        NativeHost = new NativeFolderHost(FolderId, new NativeFolderBridge(Dispatcher, () => Handle,
            visible => { if (!closed) { if (visible) Show(); else Hide(); } },
            () => { AllowDrop = false; AllowDrop = true; },
            (message, wp, hwnd) => ForwardNativePointer(message, wp, hwnd), BackdropCaptureLost,
            () => !closed && runtime.Owns(this) && ReferenceEquals(runtime, Runtime.Current),
            frame => { if (!closed) Surface.SetBackdrop(frame); }, PrepareDisplay));
        Record = folder.Folder;
        Title = "Kage · " + Record.Name;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        SourceInitialized += (_, _) => HwndSource.FromHwnd(Handle).AddHook(ObserveCapture);
        Icon = Runtime.ApplicationIcon;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        layout = new Grid();
        // 只裁内容绘制，后加入的透明缩放角区仍覆盖整个占位外框。
        layout.SizeChanged += (_, _) => layout.Clip = new RectangleGeometry(new Rect(layout.RenderSize),
            FolderVisualStyle.CornerRadius, FolderVisualStyle.CornerRadius);
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Record.HeaderHeight) });
        layout.RowDefinitions.Add(new RowDefinition());
        header = new Grid { Margin = new Thickness(14, 0, 12, 0), Background = Brushes.Transparent };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        title = new HeaderName { Cursor = Cursors.SizeAll, Focusable = true };
        header.SizeChanged += (_, _) => UpdateHeaderCapacity();
        count = new TextBlock { Foreground = Brushes.WhiteSmoke, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0) };
        expand = FolderVisualStyle.Action("▾", "展开／折叠");
        expand.Foreground = FolderVisualStyle.MutedForeground;
        more = FolderVisualStyle.Action("⋯", "Folder 菜单");
        more.Foreground = FolderVisualStyle.MutedForeground;
        more.Click += (_, _) =>
        {
            if (ContextMenu == null) return;
            ContextMenu.PlacementTarget = more;
            ContextMenu.Placement = PlacementMode.Bottom;
            ContextMenu.IsOpen = true;
        };
        expand.Click += async (_, _) => await ToggleAsync();
        Grid.SetColumn(count, 1);
        Grid.SetColumn(expand, 2);
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        Grid.SetColumn(more, 3);
        header.Children.Add(title);
        header.Children.Add(count);
        header.Children.Add(expand);
        header.Children.Add(more);
        header.MouseLeftButtonDown += (_, e) =>
        {
            if (FindParent<Button>(e.OriginalSource as DependencyObject) != null) return;
            BeginHeaderDrag(PointToScreen(e.GetPosition(this)));
            if (interaction != null) header.CaptureMouse();
            e.Handled = true;
        };
        header.MouseMove += (_, e) =>
        {
            if (interaction == null) return;
            if (e.LeftButton != MouseButtonState.Pressed) { _ = EndInteractionAsync(); return; }
            DragHeaderTo(PointToScreen(e.GetPosition(this)));
        };
        header.MouseLeftButtonUp += async (_, _) => await EndInteractionAsync();
        header.LostMouseCapture += (_, e) => { if (e.OriginalSource == header && interaction != null) runtime.CancelLayoutPreview(); };
        layout.Children.Add(header);
        Contents = new FolderContents(FolderId);
        FileDrag.Receive(this);
        Grid.SetRow(Contents, 1);
        layout.Children.Add(Contents);
        HeaderDivider = new Thumb { Height = 8, Cursor = Cursors.SizeNS, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(8, 0, 8, -4), ToolTip = "拖动调整头部高度" };
        var divider = new FrameworkElementFactory(typeof(Border));
        divider.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var line = new FrameworkElementFactory(typeof(Border));
        line.SetValue(Border.HeightProperty, 1.0);
        line.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        line.SetValue(Border.VerticalAlignmentProperty, VerticalAlignment.Center);
        divider.AppendChild(line);
        HeaderDivider.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = divider };
        layout.Children.Add(HeaderDivider);

        ConfigureResize(HeaderDivider, true);
        // 装饰描边叠在几何上，避免下／右头部的锚点受边框占用尺寸影响。
        var surfaceLayout = new Grid(); surfaceLayout.Children.Add(layout);

        placementWarning = new Border { CornerRadius = new CornerRadius(FolderVisualStyle.CornerRadius), BorderBrush = Brushes.OrangeRed, BorderThickness = new Thickness(2), IsHitTestVisible = false,
            Visibility = Visibility.Collapsed };
        surfaceLayout.Children.Add(placementWarning);
        foreach (var edges in new[] { ResizeEdges.Left, ResizeEdges.Top, ResizeEdges.Right, ResizeEdges.Bottom,
            ResizeEdges.Left | ResizeEdges.Top, ResizeEdges.Right | ResizeEdges.Top,
            ResizeEdges.Left | ResizeEdges.Bottom, ResizeEdges.Right | ResizeEdges.Bottom })
        {
            var horizontal = (edges & (ResizeEdges.Left | ResizeEdges.Right)) != 0;
            var vertical = (edges & (ResizeEdges.Top | ResizeEdges.Bottom)) != 0;
            var corner = horizontal && vertical;
            var handle = new Thumb { Width = horizontal ? corner ? 12 : 6 : double.NaN,
                Height = vertical ? corner ? 12 : 6 : double.NaN,
                HorizontalAlignment = horizontal ? (edges & ResizeEdges.Left) != 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right : HorizontalAlignment.Stretch,
                VerticalAlignment = vertical ? (edges & ResizeEdges.Top) != 0 ? VerticalAlignment.Top : VerticalAlignment.Bottom : VerticalAlignment.Stretch,
                Margin = corner ? new Thickness(0) : horizontal ? new Thickness(0, 12, 0, 12) : new Thickness(12, 0, 12, 0),
                Cursor = corner ? edges is (ResizeEdges.Left | ResizeEdges.Top) or (ResizeEdges.Right | ResizeEdges.Bottom)
                    ? Cursors.SizeNWSE : Cursors.SizeNESW : horizontal ? Cursors.SizeWE : Cursors.SizeNS,
                Tag = edges };
            var transparent = new FrameworkElementFactory(typeof(Border));
            transparent.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            handle.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = transparent };
            resizeEdges.Add(edges, handle); surfaceLayout.Children.Add(handle);
            ConfigureResize(handle, false);
        }
        Surface.Child = surfaceLayout;
        viewportCanvas = new Canvas { ClipToBounds = true };
        viewportCanvas.Children.Add(Surface);
        Content = viewportCanvas;
        PreviewMouseMove += (_, e) =>
        {
            if (!nativeNameHover || Mouse.Captured != title) return;
            WindowsDesktop.GetCursorPos(out var cursor);
            if (!CoveredByNotes(cursor) && InputHitTest(PointFromScreen(new Point(cursor.X, cursor.Y))) == title) return;
            nativeNameHover = false; Mouse.Capture(null);
        };
        PreviewMouseDown += (_, e) =>
        {
            if (!nativeNameHover || Mouse.Captured != title) return;
            WindowsDesktop.GetCursorPos(out var cursor);
            if (!CoveredByNotes(cursor) && InputHitTest(PointFromScreen(new Point(cursor.X, cursor.Y))) == title) return;
            // 光标移动与按下可紧邻到达；按实际落点释放旧 hover，不能将这次
            // 内容点击当作名称点击。继续同一个正式输入入口，不重发 routed event。
            nativeNameHover = false; Mouse.Capture(null); e.Handled = true;
            if (!CoveredByNotes(cursor) && e.ChangedButton is (MouseButton.Left or MouseButton.Right))
                BackdropInput(e.ChangedButton == MouseButton.Right ? 0x204u : 0x201u, IntPtr.Zero, NativeHost.Host != IntPtr.Zero ? NativeHost.Host : Handle);
        };
        PreviewMouseDown += (_, e) =>
        {
            var hit = e.OriginalSource as DependencyObject;
            var selection = runtime.Selection;
            if (FindParent<FolderContents>(hit) == Contents
                && (FindParent<ScrollBar>(hit) != null || FindParent<ListBoxItem>(hit) != null
                    || e.ChangedButton == MouseButton.Left && Keyboard.Modifiers != ModifierKeys.None))
                selection.Claim(Contents);
            else selection.Clear();
        };
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            var hit = e.OriginalSource as DependencyObject;
            if (!NativeLayoutHit(hit)) return;
            // 可见材质不改变布局手势的捕获协议；真实按下仍进入原生布局入口。
            BackdropInput(0x201, IntPtr.Zero, Handle);
            e.Handled = true;
        };
        var menu = new ContextMenu();
        menu.Closed += (_, _) =>
        {
            // 省略号入口的锚点只用于本次打开，右键仍按标准鼠标位置弹出。
            menu.ClearValue(ContextMenu.PlacementTargetProperty);
            menu.ClearValue(ContextMenu.PlacementProperty);
        };
        Menu(menu, "展开／折叠", async () => await ToggleAsync());
        Menu(menu, "打开内容文件夹", () =>
        {
            foreach (var item in runtime.Workspace.Snapshot.Folders)
                if (item.Folder.Id == FolderId) { Runtime.Open(item.ActualPath); break; }
        });
        Menu(menu, "重命名…", () => runtime.ShowFolderAction(FolderId, true));
        Menu(menu, "删除…", () => runtime.ShowFolderAction(FolderId, false));
        Menu(menu, "样式…", () => runtime.ShowAppearance(FolderId));
        Menu(menu, "设置", () => runtime.ShowSettings());
        ContextMenu = menu;
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (!closed && !positioning) Display?.ReprojectDpi();
        });
        Closed += async (_, _) =>
        {
            closed = true;
            runtime.RetainForFinalization(NativeHost);
            Contents.Dispose();
            runtime.CancelLayoutPreview();
            await Task.CompletedTask;
        };
        Display = new FolderDisplay(runtime.Workspace, FolderId, () => runtime.CurrentAppearance,
            this, Dispatcher.VerifyAccess, () => runtime.CurrentLayoutForDisplay, () => DisplayCurrent);
    }

    // Closed 发生于原生销毁栈内；Close 返回后再同步确认实际前景与父关系。
    public new void Close()
    {
        base.Close();
        runtime.RetainForFinalization(NativeHost);
    }

    private static void Menu(ContextMenu menu, string label, Action invoke)
    {
        var item = new MenuItem { Header = label };
        item.Click += (_, _) => invoke();
        menu.Items.Add(item);
    }

    internal static T? FindParent<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element != null)
        {
            if (element is T found) return found;
            element = VisualTreeHelper.GetParent(element);
        }
        return null;
    }

    internal async Task ToggleAsync()
    {
        runtime.CancelLayoutPreview();
        if (runtime.ChangingFolder || runtime.Migrating) return;
        var result = await runtime.Workspace.ToggleFolderAsync(FolderId);
        runtime.Render();
        runtime.Complete("展开／折叠 Folder", result);
    }

    // 会话轨迹检查与真实鼠标事件使用同一个入口。
    internal void BeginHeaderDrag(Point point)
    {
        if (closed || !runtime.Owns(this) || !NativeHost.Attached) return;
        interaction = runtime.BeginInteraction(FolderId);
        interaction?.BeginDrag((int)Math.Round(point.X), (int)Math.Round(point.Y));
    }

    internal void DragHeaderTo(Point point)
    {
        if (interaction == null) return;
        interaction.DragTo((int)Math.Round(point.X), (int)Math.Round(point.Y));
        runtime.Preview(interaction);
    }

    internal async Task EndInteractionAsync()
    {
        var completed = interaction;
        if (completed == null) return;
        if (resizePoint != null && resizingEdges != ResizeEdges.None && Record.Expanded)
        {
            // 连续预览已确定最后合法宽度；现在才按该宽度下实际提示与工具栏扣除净视口。
            Surface.UpdateLayout();
            var viewer = ContentPointerInput.Descendant<ScrollViewer>(Contents.Items);
            if (viewer != null)
            {
                var offset = viewer.VerticalOffset;
                var metrics = NativeViewMetrics.ForScale(displayScale);
                var row = (int)Math.Round(metrics.ContentRowHeight(Record.View, Record.IconSize, displayScale) * displayScale);
                var gap = (int)Math.Round(ContentGridPanel.RowGap(Record.View, displayScale) * displayScale);
                var fixedHeight = FolderGeometry.For(Record, displayScale).Height - (int)Math.Round(viewer.ViewportHeight * displayScale);
                if (completed.SnapRows(new(row, gap, fixedHeight)))
                {
                    runtime.Preview(completed);
                    Surface.UpdateLayout();
                    viewer.ScrollToVerticalOffset(Math.Min(offset, viewer.ScrollableHeight));
                }
            }
        }
        interaction = null;
        resizePoint = null;
        completed.EndDrag();
        header.ReleaseMouseCapture();
        if (runtime.OwnsInteraction(this, completed)) await runtime.CommitInteractionAsync(completed);
    }

    internal void CancelInteraction()
    {
        interaction?.EndDrag();
        interaction = null;
        resizePoint = null;
        nativeThumb = null; nativeHeaderDrag = false; nativeButton = null; NativeRelease();
        header.ReleaseMouseCapture();
        if (Mouse.Captured != null && IsAncestorOf(Mouse.Captured as DependencyObject)) Mouse.Capture(null);
    }

    private void ConfigureResize(Thumb thumb, bool headerOnly)
    {
        thumb.DragStarted += (_, _) =>
        {
            BeginResize(thumb);
        };
        thumb.DragDelta += (_, _) =>
        {
            ResizeFromCursor(headerOnly);
        };
        thumb.DragCompleted += async (_, e) =>
        { if (e.Canceled) runtime.CancelLayoutPreview(); else await EndInteractionAsync(); };
    }

    private void BeginResize(Thumb thumb)
    {
        if (closed || !runtime.Owns(this) || !NativeHost.Attached) return;
        interaction = runtime.BeginInteraction(FolderId);
        resizingEdges = thumb.Tag is ResizeEdges edges ? edges : ResizeEdges.None;
        WindowsDesktop.GetCursorPos(out var cursor);
        resizePoint = new Point(cursor.X, cursor.Y);
    }

    private void ResizeFromCursor(bool headerOnly)
    {
            if (interaction == null || resizePoint is not { } previous) return;
            WindowsDesktop.GetCursorPos(out var cursor);
            resizePoint = new Point(cursor.X, cursor.Y);
            // HWND 宿主与目标屏可能有不同 DPI；输入按真实物理像素换算为目标 DIP。
            var dx = (cursor.X - previous.X) / displayScale;
            var dy = (cursor.Y - previous.Y) / displayScale;
            if (headerOnly) interaction.ResizeHeaderBy(Record.HeaderPosition switch
            { HeaderPosition.Top => dy, HeaderPosition.Bottom => -dy, HeaderPosition.Left => dx, _ => -dx });
            else interaction.ResizeEdgesBy(resizingEdges, dx, dy);
            runtime.Preview(interaction);
    }

    private bool CoveredByNotes(WindowsDesktop.POINT cursor)
        => runtime.CoveredByNotes(cursor.X, cursor.Y);

    // 只拦截新按下、双击与滚轮。已捕获的拖动、缩放仍须收到移动和松开。
    private static bool StartsPointerAction(uint message)
        => message is 0x201 or 0x203 or 0x204 or 0x206 or 0x20A or 0x20E;

    // 背景 alpha=0 像素得到真实原生消息时，以同一可视树命中和业务入口
    // 处理初次按下。之后仍使用既有 WPF 鼠标捕获，不产生人工 routed event。
    internal void BackdropInput(uint message, IntPtr wp, IntPtr nativeHandle)
    {
        if (closed || !runtime.Owns(this) || !NativeHost.Attached) return;
        WindowsDesktop.GetCursorPos(out var cursor);
        if (StartsPointerAction(message) && CoveredByNotes(cursor)) return;
        var screen = new Point(cursor.X, cursor.Y);
        var hit = InputHitTest(PointFromScreen(screen)) as DependencyObject;
        if (message == 0x200)
        {
            var cursorThumb = nativeThumb ?? FindParent<Thumb>(hit);
            var direction = cursorThumb?.Cursor;
            var id = direction == Cursors.SizeNWSE ? 32642 : direction == Cursors.SizeNESW ? 32643
                : direction == Cursors.SizeWE ? 32644 : direction == Cursors.SizeNS ? 32645 : 32512;
            SetNativeCursor(LoadNativeCursor(IntPtr.Zero, new IntPtr(id)));
        }
        if (message is 0x201 or 0x203)
        {
            nativeThumb = FindParent<Thumb>(hit);
            nativeButton = FindParent<Button>(hit);
            if (nativeThumb != null && FindParent<ScrollBar>(nativeThumb) != null)
            {
                runtime.Selection.Claim(Contents);
                nativeScrollOffset = ContentPointerInput.Descendant<ScrollViewer>(Contents.Items)?.VerticalOffset ?? 0;
                nativeScrollPoint = screen; NativeCapture(Handle); return;
            }
            if (nativeThumb != null)
            {
                runtime.Selection.Clear(); BeginResize(nativeThumb);
                if (interaction != null) NativeCapture(Handle); else nativeThumb = null;
                return;
            }
            if (nativeButton != null) { NativeCapture(nativeHandle); return; }
            if (FindParent<FolderContents>(hit) == Contents && FindParent<ScrollBar>(hit) == null)
            {
                if (FindParent<Grid>(hit) == Contents.Viewport || Contents.Viewport.IsAncestorOf(hit))
                    Contents.PointerInput.PointerDown(hit, Contents.Viewport.PointFromScreen(screen), message == 0x203 ? 2 : 1);
                else runtime.Selection.Clear();
                return;
            }
            runtime.Selection.Clear();
            if (header.IsAncestorOf(hit) || hit == header)
            {
                BeginHeaderDrag(screen);
                if (interaction != null) { nativeHeaderDrag = true; NativeCapture(Handle); }
            }
        }
        else if (message == 0x200 && nativeHeaderDrag) DragHeaderTo(screen);
        else if (message == 0x200 && nativeThumb != null)
        {
            var bar = FindParent<ScrollBar>(nativeThumb);
            if (bar != null)
            {
                var viewer = ContentPointerInput.Descendant<ScrollViewer>(Contents.Items);
                if (viewer != null) viewer.ScrollToVerticalOffset(nativeScrollOffset + (screen.Y - nativeScrollPoint.Y) / displayScale
                    * viewer.ScrollableHeight / Math.Max(1, bar.ActualHeight - nativeThumb.ActualHeight));
            }
            else ResizeFromCursor(nativeThumb == HeaderDivider);
        }
        else if (message == 0x202)
        {
            if (nativeHeaderDrag) { nativeHeaderDrag = false; NativeRelease(); _ = EndInteractionAsync(); }
            if (nativeThumb != null) { nativeThumb = null; NativeRelease(); _ = EndInteractionAsync(); }
            if (nativeButton != null)
            {
                var pressed = nativeButton; nativeButton = null; NativeRelease();
                if (!CoveredByNotes(cursor) && FindParent<Button>(hit) == pressed)
                {
                    var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(pressed);
                    (peer?.GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)
                        as System.Windows.Automation.Provider.IInvokeProvider)?.Invoke();
                }
            }
        }
        else if (message == 0x204)
        {
            nativeRightItem = Contents.PointerInput.PointerRightDown(hit);
            NativeCapture(nativeHandle);
        }
        else if (message == 0x205)
        {
            var item = nativeRightItem; nativeRightItem = false;
            NativeRelease();
            if (CoveredByNotes(cursor)) return;
            if (item) _ = Contents.PointerInput.PointerRightUpAsync(screen);
            else if (ContextMenu != null) { runtime.Selection.Clear(); ContextMenu.PlacementTarget = this; ContextMenu.IsOpen = true; }
        }
        else if (message == 0x20A && FindParent<FolderContents>(hit) == Contents)
        {
            var viewer = ContentPointerInput.Descendant<ScrollViewer>(Contents.Items);
            if (viewer != null) viewer.ScrollToVerticalOffset(viewer.VerticalOffset - (short)(wp.ToInt64() >> 16) / 120.0
                * SystemParameters.WheelScrollLines * 16);
        }
        else if (message == 0x200 && hit == title && Mouse.Captured == null && Mouse.LeftButton == MouseButtonState.Released)
        {
            // 透明名称留白无法产生 WPF MouseOver；在真实悬停期间交给名称元素
            // 接收后续真实消息，离开其边界立即释放，仍由标准 ToolTip 显示全文。
            nativeNameHover = title.CaptureMouse();
        }
    }

    private bool ForwardNativePointer(uint message, IntPtr wp, IntPtr hwnd)
    {
        BackdropInput(message, wp, hwnd);
        return message == 0x200 && Mouse.Captured == title;
    }

    internal void BackdropCaptureLost()
    {
        if (releasingInput) return;
        var resizing = nativeThumb != null || nativeHeaderDrag;
        nativeThumb = null; nativeHeaderDrag = false; nativeButton = null; nativeRightItem = false;
        // DestroyWindow／ReleaseCapture 会同步重入 WindowProc。先清理原生状态，
        // 再退出当前系统消息栈结束布局，避免释放背景时递归 Render 或重复提交。
        if (!resizing) return;
        QueueCaptureCompletion();
    }

    private IntPtr ObserveCapture(IntPtr hwnd, int message, IntPtr wp, IntPtr lp, ref bool handled)
    {
        if (message == 0x46 && runtime.NotesLayout != null) // WM_WINDOWPOSCHANGING
            WindowsDesktop.PreserveFolderOrder(hwnd, lp);
        if (StartsPointerAction((uint)message)
            && WindowsDesktop.GetCursorPos(out var cursorPoint) && CoveredByNotes(cursorPoint))
        {
            if (nativeNameHover && Mouse.Captured == title) { nativeNameHover = false; Mouse.Capture(null); }
            handled = true;
            return IntPtr.Zero;
        }
        if (message == 0x21)
        {
            WindowsDesktop.GetCursorPos(out var cursor);
            var hit = InputHitTest(PointFromScreen(new Point(cursor.X, cursor.Y))) as DependencyObject;
            if (FindParent<FolderContents>(hit) != Contents || FindParent<ScrollBar>(hit) != null)
            {
                // 头部和布局操作不抢前台；内容选择沿用 WPF 激活以接收真实键盘导航。
                handled = true;
                return new IntPtr(3); // WM_MOUSEACTIVATE / MA_NOACTIVATE
            }
        }
        if (message is 0x201 or 0x203 && !closed && runtime.Owns(this) && NativeHost.Attached)
        {
            WindowsDesktop.GetCursorPos(out var cursor);
            var hit = InputHitTest(PointFromScreen(new Point(cursor.X, cursor.Y))) as DependencyObject;
            if (NativeLayoutHit(hit))
            {
                // 非活动视口在 Esc 后可能尚未重新建立 WPF 鼠标流；真实首按直接进入同一布局路径。
                BackdropInput((uint)message, wp, hwnd); handled = true; return IntPtr.Zero;
            }
        }
        if ((nativeThumb != null || nativeHeaderDrag) && message is >= 0x200 and <= 0x20E)
        {
            BackdropInput((uint)message, wp, hwnd);
            handled = true;
            return IntPtr.Zero;
        }
        // 材质和前景共同呈现后，真实捕获也可能属于 WPF HWND。只观察系统
        // 捕获通知，不合成输入，也不释放已转移给其他窗口的捕获。
        if (!releasingInput && (message == 0x1F || message == 0x215 && !OwnsInputWindow(lp)))
        {
            if (nativeThumb != null || nativeHeaderDrag) BackdropCaptureLost();
            else QueueCaptureCompletion();
        }
        return IntPtr.Zero;
    }

    private bool NativeLayoutHit(DependencyObject? hit) => hit != null &&
        (FindParent<Thumb>(hit) != null || FindParent<Button>(hit) == null && (hit == header || header.IsAncestorOf(hit)));

    private void QueueCaptureCompletion()
    {
        if (closed || interaction == null) return;
        var cancelled = interaction;
        interaction = null; resizePoint = null;
        cancelled.EndDrag();
        Dispatcher.BeginInvoke(() =>
        { if (runtime.OwnsInteraction(this, cancelled)) runtime.CancelLayoutPreview(); });
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "LoadCursorW")] private static extern IntPtr LoadNativeCursor(IntPtr instance, IntPtr cursor);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetCursor")] private static extern IntPtr SetNativeCursor(IntPtr cursor);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetCapture")] private static extern IntPtr NativeCapture(IntPtr hwnd);
    private void NativeRelease()
    {
        if (!NativeHost.OwnsInputWindow(CurrentCapture())) return;
        releasingInput = true;
        try { ReleaseNativeCapture(); }
        finally { releasingInput = false; }
    }
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetCapture")] private static extern IntPtr CurrentCapture();
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "ReleaseCapture")] private static extern bool ReleaseNativeCapture();

    void IFolderDisplayTarget.Apply(FolderDisplayApplication application)
    {
        if (closed) return;
        var folder = application.State;
        Surface.Apply(folder.Folder, folder.DisplayScale);
        placementWarning.Visibility = runtime.CurrentLayoutForDisplay is { PlacementValid: false }
            && interaction != null ? Visibility.Visible : Visibility.Collapsed;
        var refresh = application.Purpose switch
        {
            FolderDisplayPurpose.EnvironmentRetry => NativeFolderRefresh.Retry,
            FolderDisplayPurpose.EnvironmentRecreate => NativeFolderRefresh.Recreate,
            _ => NativeFolderRefresh.Geometry
        };
        ApplyGeometry(folder, refresh, application.UpdateContentsOnScale);
        if (!application.RefreshContents) return;
        Title = "Kage · " + folder.Folder.Name;
        count.Text = folder.FileCount?.ToString() ?? "?";
        UpdateHeaderCapacity();
        Surface.ToolTip = folder.Notice ?? folder.ActualPath;
        Contents.Update(folder, displayScale);
    }

    internal void ApplySessionVisibility(FolderSnapshot folder, bool visible)
    {
        if (!visible) NativeHost.Hide();
        // 主动隐藏后不再捕获桌面背景；先隐藏头身，再沿原生宿主路径释放毛玻璃资源。
        if (visible || NativeHost.FrostedAttached)
            ApplyGeometry(folder, NativeFolderRefresh.Retry, updateContentsOnScale: false, sessionVisibility: visible);
    }

    private void ApplyGeometry(FolderSnapshot folder, NativeFolderRefresh refresh, bool updateContentsOnScale, bool? sessionVisibility = null)
    {
        if (closed) return;
        var scaleChanged = displayScale != folder.DisplayScale;
        displayScale = folder.DisplayScale;
        Record = folder.Folder;
        var sourceScale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        // Explorer 子窗口可能沿用宿主 DPI。显式补偿 WPF 渲染尺寸和命中变换。
        var compensation = displayScale / sourceScale;
        Surface.LayoutTransform = compensation == 1 ? Transform.Identity : new ScaleTransform(compensation, compensation);
        var bounds = FolderGeometry.For(Record, displayScale);
        ConfigureDirection();
        var metrics = NativeViewMetrics.ForScale(displayScale);
        var foreground = FolderVisualStyle.ForegroundFor(Record);
        title.Set(Record.Name, Record.NameOrientation, FolderGeometry.Side(Record), metrics, foreground);
        foreach (var control in new Control[] { expand, more })
        {
            FolderVisualStyle.ApplyFont(control, metrics, foreground);
            // 文字可省略，符号入口必须留在固定厚度之内。
            control.FontSize = Math.Min(metrics.FontSize, Math.Max(8,
                FolderGeometry.Side(Record) ? Record.SideHeaderWidth - 36 : Record.HeaderHeight - 18));
        }
        FolderVisualStyle.ApplyFont(count, metrics, foreground);
        UpdateHeaderCapacity();
        Contents.Visibility = Record.Expanded ? Visibility.Visible : Visibility.Collapsed;
        HeaderDivider.Visibility = Record.Expanded ? Visibility.Visible : Visibility.Collapsed;
        expand.Content = Record.HeaderPosition switch
        { HeaderPosition.Top => Record.Expanded ? "▴" : "▾", HeaderPosition.Bottom => Record.Expanded ? "▾" : "▴",
            HeaderPosition.Left => Record.Expanded ? "◂" : "▸", _ => Record.Expanded ? "▸" : "◂" };
        if (Handle == IntPtr.Zero) return;
        positioning = true;
        try
        {
            var sessionVisible = sessionVisibility ?? runtime.FoldersVisibleForDisplay;
            NativeHost.Display(new NativeFolderDisplay(bounds.X, bounds.Y, bounds.Width, bounds.Height,
                displayScale, folder.Visible && sessionVisible,
                Record.Frosted, Record.FrostedStrength, runtime.SupportsFrosted && sessionVisible,
                CaptureTransparentInput: true, Moving: interaction != null && resizePoint == null), refresh);
        }
        finally { positioning = false; }
        // 预览复用已有内容和图标，只补偿窗口变换；完整刷新再读取目标 DPI 图标。
        if (scaleChanged && updateContentsOnScale) Contents.Update(folder, displayScale);
    }

    private HeaderPosition? arrangedDirection;
    private void PrepareDisplay(NativeFolderDisplay display, NativeFolderViewport viewport)
    {
        if (closed || !display.Visible) return;
        var sourceScale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        Surface.Width = display.Width / display.Scale;
        Surface.Height = display.Height / display.Scale;
        Canvas.SetLeft(Surface, (display.X - viewport.X) / sourceScale);
        Canvas.SetTop(Surface, (display.Y - viewport.Y) / sourceScale);
        // HWND 保持稳定视口，只有可见 Surface 的布局变化进入同一 WPF 帧。
        // 全透明留白不绘制，也不会成为 Folder 的占位或命中范围。
        if (!IsVisible)
        {
            Width = viewport.Width / sourceScale; Height = viewport.Height / sourceScale;
            Left = viewport.X / sourceScale; Top = viewport.Y / sourceScale;
        }
        Surface.UpdateLayout();
    }

    internal WindowsDesktop.RECT VisibleBounds
    {
        get
        {
            Surface.UpdateLayout();
            var first = Surface.PointToScreen(new Point());
            var last = Surface.PointToScreen(new Point(Surface.ActualWidth, Surface.ActualHeight));
            return new WindowsDesktop.RECT { Left = (int)Math.Round(first.X), Top = (int)Math.Round(first.Y),
                Right = (int)Math.Round(last.X), Bottom = (int)Math.Round(last.Y) };
        }
    }

    internal bool TryGetVisibleBounds(out WindowsDesktop.RECT bounds)
    {
        bounds = default;
        if (closed || PresentationSource.FromVisual(Surface) == null) return false;
        bounds = VisibleBounds;
        return bounds.Right > bounds.Left && bounds.Bottom > bounds.Top;
    }

    private void ConfigureDirection()
    {
        var side = FolderGeometry.Side(Record);
        var reverse = Record.HeaderPosition is HeaderPosition.Bottom or HeaderPosition.Right;
        layout.RowDefinitions.Clear(); layout.ColumnDefinitions.Clear();
        if (side)
        {
            layout.RowDefinitions.Add(new RowDefinition());
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(reverse && Record.Expanded ? Record.HeaderWidth : Record.SideHeaderWidth) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Record.Expanded ? reverse ? Record.SideHeaderWidth : Record.HeaderWidth : 0) });
        }
        else
        {
            layout.ColumnDefinitions.Add(new ColumnDefinition());
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(reverse && Record.Expanded ? Record.BodyHeight : Record.HeaderHeight) });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Record.Expanded ? reverse ? Record.HeaderHeight : Record.BodyHeight : 0) });
        }
        var headIndex = reverse && Record.Expanded ? 1 : 0;
        foreach (var element in new FrameworkElement[] { header, HeaderDivider })
        { Grid.SetRow(element, side ? 0 : headIndex); Grid.SetColumn(element, side ? headIndex : 0); }
        Grid.SetRow(Contents, side ? 0 : 1 - headIndex); Grid.SetColumn(Contents, side ? 1 - headIndex : 0);
        if (arrangedDirection == Record.HeaderPosition) return;
        arrangedDirection = Record.HeaderPosition;
        header.RowDefinitions.Clear(); header.ColumnDefinitions.Clear();
        header.Margin = side ? new Thickness(12) : new Thickness(13, 6, 12, 6);
        if (side)
        {
            header.ColumnDefinitions.Add(new ColumnDefinition());
            header.RowDefinitions.Add(new RowDefinition());
            header.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });
            header.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
            header.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
        }
        else
        {
            header.RowDefinitions.Add(new RowDefinition());
            header.ColumnDefinitions.Add(new ColumnDefinition());
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        }
        Grid.SetRow(title, 0); Grid.SetColumn(title, 0);
        Grid.SetRow(count, side ? 1 : 0); Grid.SetColumn(count, side ? 0 : 1);
        Grid.SetRow(expand, side ? 2 : 0); Grid.SetColumn(expand, side ? 0 : 2);
        Grid.SetRow(more, side ? 3 : 0); Grid.SetColumn(more, side ? 0 : 3);
        count.Margin = side ? new Thickness(0) : new Thickness(10, 0, 8, 0);
        count.HorizontalAlignment = side ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        HeaderDivider.Width = side ? 8 : double.NaN; HeaderDivider.Height = side ? double.NaN : 8;
        HeaderDivider.Cursor = side ? Cursors.SizeWE : Cursors.SizeNS;
        HeaderDivider.ToolTip = side ? "拖动调整侧栏宽度" : "拖动调整头部高度";
        HeaderDivider.HorizontalAlignment = side ? reverse ? HorizontalAlignment.Left : HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        HeaderDivider.VerticalAlignment = side ? VerticalAlignment.Stretch : reverse ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        HeaderDivider.Margin = side ? reverse ? new Thickness(-4, 12, 0, 12) : new Thickness(0, 12, -4, 12)
            : reverse ? new Thickness(12, -4, 12, 0) : new Thickness(12, 0, 12, -4);
        var divider = new FrameworkElementFactory(typeof(Border)); divider.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var line = new FrameworkElementFactory(typeof(Border));
        line.SetValue(side ? Border.WidthProperty : Border.HeightProperty, 1.0);
        line.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        line.SetValue(side ? Border.HorizontalAlignmentProperty : Border.VerticalAlignmentProperty,
            side ? (object)HorizontalAlignment.Center : VerticalAlignment.Center);
        divider.AppendChild(line); HeaderDivider.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = divider };
    }
    private void UpdateHeaderCapacity()
    {
        var side = FolderGeometry.Side(Record);
        var length = side ? header.ActualHeight : header.ActualWidth;
        var metrics = NativeViewMetrics.ForScale(displayScale);
        expand.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        more.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var expandExtent = side ? Math.Max(32, expand.DesiredSize.Height) : Math.Max(32, expand.DesiredSize.Width);
        var menuExtent = side ? Math.Max(28, more.DesiredSize.Height) : Math.Max(28, more.DesiredSize.Width);
        var showExpand = length >= 80;
        count.Visibility = Visibility.Visible;
        count.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var countExtent = side ? Math.Max(24, metrics.LineHeight(displayScale)) : count.DesiredSize.Width;
        var commands = (showExpand ? expandExtent : 0) + menuExtent;
        var showCount = title.Fits(side ? header.ActualWidth : Math.Max(0, length - commands - countExtent),
            side ? Math.Max(0, length - commands - countExtent) : header.ActualHeight);
        count.Visibility = showCount ? Visibility.Visible : Visibility.Collapsed;
        count.Opacity = SystemParameters.HighContrast ? 1 : .75;
        expand.Visibility = showExpand ? Visibility.Visible : Visibility.Collapsed;
        if (side && header.RowDefinitions.Count == 4)
        {
            header.RowDefinitions[1].Height = new GridLength(showCount ? countExtent : 0);
            header.RowDefinitions[2].Height = new GridLength(showExpand ? expandExtent : 0);
            header.RowDefinitions[3].Height = new GridLength(menuExtent);
        }
        else if (!side && header.ColumnDefinitions.Count == 4)
        {
            header.ColumnDefinitions[2].Width = new GridLength(showExpand ? expandExtent : 0);
            header.ColumnDefinitions[3].Width = new GridLength(menuExtent);
        }
    }
}
