using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Kage.Workspace;

namespace Kage.Desktop;

internal sealed partial class NotesWindow
{
    private static readonly Brush HeaderPaper = Paper(0xF0E4BF);
    private static readonly Brush IndexPaper = Paper(0xFBF2D8);
    private static readonly Brush BodyPaper = Paper(0xFFFDF7);
    private static readonly Brush Outline = Paper(0xB6A478);
    private static readonly Brush Highlight = Paper(0xFFFDF6);
    private static readonly Brush Accent = Paper(0xA58D53);
    private static readonly Brush Ink = Paper(0x352B1C);
    private static readonly Brush MutedInk = Paper(0x60523A);
    private static readonly Brush Rule = Paper(0xE9DFC5);
    private static readonly Brush BodyRules = CreateBodyRules();
    private static readonly FontFamily BodyFont = CreateBodyFont();
    private static readonly ControlTemplate RowTemplate = CreateRowTemplate();
    private const double BodyFontSize = 14;
    private const double BodyLineHeight = 28;
    private readonly ColumnDefinition listColumn = new() { Width = new GridLength(226) };
    internal Border MoveSurface { get; } = new() { Background = Brushes.Transparent };
    internal Border TitleBar { get; } = new();
    internal NotesDivider ListDivider { get; } = new() { SmallChange = 4, LargeChange = 24, Focusable = true };
    private static readonly Thickness SectionInset = new(12, 8, 12, 8);
    internal Button PinButton { get; } = new() { MinHeight = 28, Padding = new Thickness(9, 0, 9, 0) };
    internal Button SideButton { get; } = new() { Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(9, 0, 9, 0) };
    private readonly DockPanel headingBar = new();
    private readonly Border dividerHost = new();

    internal void EnableDesktopLayout(NotesDesktopLayout layout)
    {
        DesktopLayout = layout;
        WindowStartupLocation = WindowStartupLocation.Manual;
        // 物理像素的尺寸与固定边由共享工作区计算，避免 WPF 在跨 DPI 时另行压缩。
        MinWidth = MinHeight = 0;
        headingBar.Children.Insert(0, SideButton);
        DockPanel.SetDock(SideButton, Dock.Right);
        headingBar.Children.Insert(0, PinButton);
        DockPanel.SetDock(PinButton, Dock.Right);
        AutomationProperties.SetHelpText(PinButton, "收纳后，焦点移到可用上下方向键移动的书签。");
        AutomationProperties.SetName(SideButton, "切换便签收纳侧");
        AutomationProperties.SetName(ListDivider, "便签列表宽度");
        AutomationProperties.SetHelpText(ListDivider, "左右方向键调整 4 DIP，Shift 加方向键调整 24 DIP，Home 和 End 到边界。");
        InputMethod.SetIsInputMethodEnabled(ListDivider, false);
        ListDivider.Cursor = Cursors.SizeWE;
        var track = new FrameworkElementFactory(typeof(Border), "DividerTrack");
        track.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        track.SetValue(Border.BorderBrushProperty, Rule);
        track.SetValue(Border.BorderThicknessProperty, new Thickness(1, 0, 0, 0));
        var template = new ControlTemplate(typeof(NotesDivider)) { VisualTree = track };
        foreach (var property in new[] { IsMouseOverProperty, IsKeyboardFocusedProperty })
        {
            var feedback = new Trigger { Property = property, Value = true };
            feedback.Setters.Add(new Setter(Border.BorderBrushProperty, Accent, "DividerTrack"));
            template.Triggers.Add(feedback);
        }
        ListDivider.Template = template;
        dividerHost.BorderThickness = new Thickness(0);
        dividerHost.Child = ListDivider;
        PinButton.TabIndex = 9;
        SideButton.TabIndex = 10;
        ListDivider.TabIndex = 11;
        TitleBar.Cursor = Cursors.SizeAll;
        PinButton.Cursor = SideButton.Cursor = Cursors.Arrow;
    }

    internal void ShowLayoutState(NotesLayoutSnapshot state, NotesPlacement? preview = null)
    {
        PinButton.Content = state.Pinned ? "收纳" : "固定";
        AutomationProperties.SetName(PinButton, state.Pinned ? "取消固定并收纳便签区" : "固定当前便签区");
        SideButton.Content = state.Side switch { NotesSide.Left => "收纳侧 · 左", NotesSide.Right => "收纳侧 · 右", _ => "收纳侧" };
        SideButton.ToolTip = state.Side switch { NotesSide.Left => "切换到右侧", NotesSide.Right => "切换到左侧", _ => "改用较远一侧收纳" };
        if ((preview ?? state.Panel) is not { } placement) return;
        listColumn.Width = new GridLength(placement.ListWidth);
        ListDivider.Minimum = NotesLayoutMetrics.ListMinimum;
        ListDivider.Maximum = NotesLayoutMetrics.MaximumListWidth(placement.Width);
        ListDivider.Value = placement.ListWidth;
    }

    private void ConfigureWindow()
    {
        Title = "便签";
        Width = 720;
        Height = 500;
        MinWidth = 520;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        UseLayoutRounding = true;
        Background = BodyPaper;
        Foreground = Ink;
        AutomationProperties.SetName(this, "桌面便签区");
    }

    private void ConfigureControls()
    {
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition());
        layout.ColumnDefinitions.Add(listColumn);
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NotesLayoutMetrics.DividerWidth) });
        layout.ColumnDefinitions.Add(new ColumnDefinition());
        MoveSurface.Child = new TextBlock { Text = "便签", FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        headingBar.Children.Add(MoveSurface);
        TitleBar.Background = HeaderPaper;
        TitleBar.BorderBrush = Outline;
        TitleBar.BorderThickness = new Thickness(0, 0, 0, 1);
        TitleBar.Padding = SectionInset;
        TitleBar.Child = headingBar;
        Grid.SetColumnSpan(TitleBar, 3);
        layout.Children.Add(TitleBar);

        var indexPane = new DockPanel { Background = IndexPaper };
        var indexBar = new DockPanel { Margin = SectionInset };
        DockPanel.SetDock(AddNote, Dock.Right);
        indexBar.Children.Add(AddNote);
        DockPanel.SetDock(openRecycleBin, Dock.Right);
        indexBar.Children.Add(openRecycleBin);
        indexBar.Children.Add(new TextBlock { Text = "便签列表", VerticalAlignment = VerticalAlignment.Center, Foreground = MutedInk });
        DockPanel.SetDock(indexBar, Dock.Top);
        indexPane.Children.Add(indexBar);
        DockPanel.SetDock(capacityButton, Dock.Bottom);
        indexPane.Children.Add(capacityButton);
        Index.Background = IndexPaper;
        // 系统 ListBox 模板会在滚动视口外再留一圈空白。
        var viewport = new FrameworkElementFactory(typeof(ScrollViewer));
        viewport.SetValue(ScrollViewer.CanContentScrollProperty, true);
        viewport.SetValue(FocusableProperty, false);
        viewport.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        viewport.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        viewport.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        Index.Template = new ControlTemplate(typeof(ListBox)) { VisualTree = viewport };
        Index.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        KeyboardNavigation.SetTabNavigation(Index, KeyboardNavigationMode.Once);
        indexPane.Children.Add(Index);
        Place(indexPane, 1, 0);

        dividerHost.Background = Brushes.Transparent;
        dividerHost.BorderBrush = Rule;
        dividerHost.BorderThickness = new Thickness(1, 0, 0, 0);
        // 可见线占 1 DIP，其余拖动热区覆盖右栏的留白，不再占用正文的排版宽度。
        var main = new DockPanel { Background = BodyPaper, Margin = new Thickness(1, 0, 0, 0) };
        Grid.SetColumnSpan(main, 2);
        Place(main, 1, 1);
        Place(dividerHost, 1, 1);
        heading.FontSize = 17;
        heading.FontWeight = FontWeights.SemiBold;
        title.Content = heading;
        title.Padding = new Thickness(0);
        var titleRow = new Grid { MinHeight = 38 };
        titleRow.Children.Add(title);
        titleRow.Children.Add(rename);
        titleFeedback.Foreground = Paper(0x8B3B29);
        var titleArea = new StackPanel { Margin = SectionInset, Children = { titleRow, titleFeedback } };
        DockPanel.SetDock(titleArea, Dock.Top);
        main.Children.Add(titleArea);
        AddImageControls(titleArea);
        var footer = new DockPanel { Background = BodyPaper, Margin = SectionInset };
        retry.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(retry, Dock.Right);
        footer.Children.Add(retry);
        status.Foreground = MutedInk;
        status.LineHeight = 28;
        status.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        footer.Children.Add(status);
        var statusRow = new Border { BorderBrush = Rule, BorderThickness = new Thickness(0, 1, 0, 0), Child = footer };
        DockPanel.SetDock(statusRow, Dock.Bottom);
        main.Children.Add(statusRow);
        var focus = new Border { BorderThickness = new Thickness(1), IsHitTestVisible = false };
        Panel.SetZIndex(focus, 1);
        bodyHost.Children.Add(focus);
        bodyHost.IsKeyboardFocusWithinChanged += (_, _) => focus.BorderBrush = bodyHost.IsKeyboardFocusWithin ? Accent : null;
        main.Children.Add(bodyHost);
        Content = new Border { BorderBrush = Outline, BorderThickness = new Thickness(1), Child = layout };

        AddNote.TabIndex = 0;
        openRecycleBin.TabIndex = 1;
        Index.TabIndex = 1;
        title.TabIndex = rename.TabIndex = 2;
        retry.TabIndex = 4;
        AutomationProperties.SetName(AddNote, "新建便签");
        AutomationProperties.SetName(Index, "便签列表");
        AutomationProperties.SetName(rename, "便签标题");
        AutomationProperties.SetName(retry, "重试保存便签");
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);

        void Place(UIElement element, int row, int column)
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            layout.Children.Add(element);
        }
    }

    private NoteBodyEditor CreateBody(NoteBodyContent content)
    {
        var box = new NoteBodyEditor(CreatePicture)
        {
            AcceptsReturn = true, AcceptsTab = false, IsDocumentEnabled = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Background = BodyRules.Clone(), Foreground = Ink, CaretBrush = Ink, BorderThickness = new Thickness(0),
            Padding = SectionInset, FontFamily = BodyFont, FontSize = BodyFontSize, TabIndex = 3,
            UndoLimit = -1, IsUndoEnabled = false
        };
        box.Load(content);
        box.IsUndoEnabled = true;
        AutomationProperties.SetName(box, "便签正文");
        var offset = new TranslateTransform();
        box.Background.Transform = offset;
        box.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
            offset.Y = -(e.VerticalOffset % BodyLineHeight)));
        return box;
    }

    private static Brush CreateBodyRules()
    {
        var brush = new DrawingBrush(new DrawingGroup
        {
            Children =
            {
                new GeometryDrawing(BodyPaper, null, new RectangleGeometry(new Rect(0, 0, 1, BodyLineHeight))),
                new GeometryDrawing(Paper(0xF0E9D7), null, new RectangleGeometry(new Rect(0, 6, 1, 0.66)))
            }
        })
        {
            TileMode = TileMode.Tile, Stretch = Stretch.Fill, ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, 1, BodyLineHeight), ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, 1, BodyLineHeight)
        };
        brush.Freeze();
        return brush;
    }

    // WPF 的纯文本编辑器按字体度量布行，度量使用 2 em，字形仍使用系统字体。
    private static FontFamily CreateBodyFont()
    {
        var family = new FontFamily { LineSpacing = BodyLineHeight / BodyFontSize, Baseline = 1.3 };
        family.FamilyMaps.Add(new FontFamilyMap { Target = "Microsoft YaHei UI, Segoe UI, Global User Interface" });
        return family;
    }

    private static ControlTemplate CreateRowTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.Name = "Row";
        border.SetValue(Border.BackgroundProperty, IndexPaper);
        border.SetValue(Border.BorderBrushProperty, Rule);
        border.SetValue(Border.BorderThicknessProperty, new Thickness(0, 0, 0, 1));
        // 选中标记和键盘焦点描边与内容叠放，避免改变条目的对齐线。
        var layers = new FrameworkElementFactory(typeof(Grid));
        var accent = new FrameworkElementFactory(typeof(Border));
        accent.Name = "Accent";
        accent.SetValue(Border.BorderThicknessProperty, new Thickness(3, 0, 0, 0));
        accent.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ContentControl.ContentProperty));
        var outline = new FrameworkElementFactory(typeof(Border), "Focus");
        outline.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        layers.AppendChild(accent);
        layers.AppendChild(content);
        layers.AppendChild(outline);
        border.AppendChild(layers);
        var template = new ControlTemplate(typeof(ListBoxItem)) { VisualTree = border };
        var selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(Border.BackgroundProperty, Highlight, "Row"));
        selected.Setters.Add(new Setter(Border.BorderBrushProperty, Accent, "Accent"));
        template.Triggers.Add(selected);
        var focus = new Trigger { Property = IsKeyboardFocusWithinProperty, Value = true };
        focus.Setters.Add(new Setter(Border.BorderBrushProperty, Accent, "Row"));
        focus.Setters.Add(new Setter(Border.BorderBrushProperty, Accent, "Focus"));
        template.Triggers.Add(focus);
        return template;
    }

    private static Brush Paper(int color)
    {
        var brush = new SolidColorBrush(Color.FromRgb((byte)(color >> 16), (byte)(color >> 8), (byte)color));
        brush.Freeze();
        return brush;
    }

    private sealed class NoteRow : ListBoxItem
    {
        private readonly TextBlock name = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock summary = new()
        {
            FontSize = 12, LineHeight = 16, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
            Height = 32, ClipToBounds = true, Foreground = MutedInk, Margin = new Thickness(0, 3, 0, 0)
        };
        internal Guid Id { get; }

        internal NoteRow(Guid id)
        {
            Id = id;
            Template = RowTemplate;
            Content = new StackPanel { Margin = SectionInset, Children = { name, summary } };
        }

        internal void Update(string title, string body)
        {
            name.Text = title;
            name.ToolTip = title;
            // 第三行起无需参与列表布局。
            var firstBreak = body.IndexOf('\n');
            var nextBreak = firstBreak < 0 ? -1 : body.IndexOf('\n', firstBreak + 1);
            summary.Text = nextBreak < 0 ? body : body[..nextBreak].TrimEnd('\r');
            AutomationProperties.SetName(this, title);
        }
    }

    internal sealed class NotesDivider : RangeBase
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new DividerPeer(this);

        private sealed class DividerPeer(NotesDivider owner) : RangeBaseAutomationPeer(owner)
        {
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
            protected override string GetClassNameCore() => nameof(NotesDivider);
        }
    }
}
