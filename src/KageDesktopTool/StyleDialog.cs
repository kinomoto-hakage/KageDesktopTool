using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using Kage.Workspace;
using Forms = System.Windows.Forms;

namespace Kage.Desktop;

internal sealed class StyleDialog : Window
{
    private static readonly (string Name, string Hex)[] Palette =
    [
        ("珊瑚红", "#A55B63"), ("琥珀黄", "#C89B4B"), ("暖沙黄", "#B69A67"), ("可可棕", "#59514C"),
        ("青瓷绿", "#367F79"), ("松叶绿", "#607C4A"), ("晴空蓝", "#4679AB"), ("靛青蓝", "#4B5973"),
        ("藤萝紫", "#785C96"), ("岩石灰", "#666666"), ("雾银灰", "#959BA3"), ("石墨灰", "#3D434B")
    ];
    private const string StrengthHint = "单击滑块或按 Tab 将焦点移到滑块后：方向键调整 1%，Page Up／Down 调整 10%，Home 调至 0%，End 调至 100%。";

    internal AppearanceInteraction Interaction { get; }
    internal TabControl Categories { get; } = new();
    internal TabItem ColorTab { get; } = new() { Header = "背景颜色" };
    internal TabItem MaterialTab { get; } = new() { Header = "背景材质" };
    internal TabItem LayoutTab { get; } = new() { Header = "头部布局" };
    internal Expander CustomColor { get; } = new() { Header = "自定义颜色" };
    internal Button ColorPicker { get; } = new() { Content = "打开调色盘…", Padding = new Thickness(10, 5, 10, 5) };
    internal TextBox Hex { get; }
    internal TextBox[] Rgb { get; }
    internal Slider Transparency { get; }
    internal TextBlock Error { get; } = Notice();
    internal Button ApplyButton { get; }
    internal ComboBox PositionChoice { get; }
    internal ComboBox NameChoice { get; }
    internal Slider SideWidth { get; }
    internal CheckBox Frosted { get; }
    internal Slider FrostedStrength { get; }
    internal TextBlock StrengthValue { get; } = new();
    internal Button ResetStrengthButton { get; }
    internal TextBlock FrostedStatus { get; } = Notice();
    private readonly Runtime runtime;
    private readonly Grid content = new();
    private readonly StyleFolderPreview preview = new() { Height = 180 };
    private readonly Dictionary<string, RadioButton> colors = new(StringComparer.OrdinalIgnoreCase);
    private readonly TextBlock currentColor = new() { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
    private readonly TextBlock colorError = Notice();
    private readonly TextBlock opacityLabel = new();
    private readonly TextBlock thicknessLabel = new();
    private readonly TextBlock thicknessValue = new();
    private bool invalidHex;
    private bool invalidRgb;
    private bool syncing;
    private bool saving;
    internal bool Saving => saving;
    internal bool HasDraft => Interaction.HasChanges || invalidHex || invalidRgb;
    private string layoutNotice = "";
    private string saveError = "";

    internal StyleDialog(Runtime runtime, AppearanceInteraction interaction, string name)
    {
        this.runtime = runtime;
        Interaction = interaction;
        Title = $"Folder 样式 · {name}";
        Width = 820;
        Height = 660;
        ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = Runtime.ApplicationIcon;
        UseLayoutRounding = true;
        SetResourceReference(BackgroundProperty, SystemColors.WindowBrushKey);
        SetResourceReference(ForegroundProperty, SystemColors.WindowTextBrushKey);
        LimitSize(WorkAreaAt(Forms.Cursor.Position));
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(FitCurrentWorkArea);
        SourceInitialized += (_, _) =>
        {
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(HandleWindowMessage);
            SystemParameters.StaticPropertyChanged += WorkAreaChanged;
        };
        SizeChanged += (_, _) =>
        {
            // 优先给分类、滚动设置及固定操作区留出空间。
            preview.Height = Math.Min(ActualHeight / 3, Math.Clamp(115 + (ActualHeight - 475) * 65 / 185, 115, 180));
        };

        content.Margin = new Thickness(16, 12, 16, 12);
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition());
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var previewPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        previewPanel.Children.Add(new TextBlock { Text = "实时预览", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        previewPanel.Children.Add(preview);
        content.Children.Add(previewPanel);
        Categories.Items.Add(ColorTab);
        Categories.Items.Add(MaterialTab);
        Categories.Items.Add(LayoutTab);
        Grid.SetRow(Categories, 1);
        content.Children.Add(Categories);
        Content = content;

        var colorSettings = Settings(ColorTab);
        colorSettings.Children.Add(currentColor);
        var palette = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var (label, hex) in Palette)
        {
            var chip = new Border { Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
                Width = 20, Height = 20, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 6, 0) };
            var caption = new StackPanel { Orientation = Orientation.Horizontal };
            caption.Children.Add(chip);
            caption.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            var button = Named(new RadioButton { Content = caption, Template = ColorTemplate, ToolTip = hex,
                MinWidth = 111, Margin = new Thickness(0, 0, 7, 7) }, $"{label} {hex}");
            button.Checked += (_, _) => { if (!syncing) SelectColor(hex); };
            button.Click += (_, _) => { if (invalidHex || invalidRgb) SelectColor(hex); };
            colors.Add(hex, button);
            palette.Children.Add(button);
        }
        colorSettings.Children.Add(palette);
        colorSettings.Children.Add(CustomColor);
        var customSettings = new StackPanel { Margin = new Thickness(0, 7, 0, 0) };
        CustomColor.Content = customSettings;
        ColorPicker.HorizontalAlignment = HorizontalAlignment.Left;
        ColorPicker.Click += (_, _) => ChooseColor();
        customSettings.Children.Add(ColorPicker);
        var input = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        Hex = Field(input, "HEX", "HEX 六位 RGB 色值", 100);
        Rgb = [Field(input, "R", "红色分量 R", 45), Field(input, "G", "绿色分量 G", 45), Field(input, "B", "蓝色分量 B", 45)];
        customSettings.Children.Add(input);
        customSettings.Children.Add(colorError);
        Hex.TextChanged += (_, _) =>
        {
            if (syncing) return;
            var result = Interaction.SetHex(Hex.Text);
            invalidHex = !result.Succeeded;
            invalidRgb = false;
            if (result.Succeeded) SyncColor(Hex);
            UpdatePreview();
        };
        foreach (var field in Rgb)
        {
            field.TextChanged += (_, _) =>
            {
                if (syncing) return;
                var result = Interaction.SetRgb(Rgb[0].Text, Rgb[1].Text, Rgb[2].Text);
                invalidHex = false;
                invalidRgb = !result.Succeeded;
                if (result.Succeeded) SyncColor(field);
                UpdatePreview();
            };
            field.LostKeyboardFocus += (_, _) => { if (!invalidRgb && !invalidHex) SyncColor(); };
        }
        Hex.LostKeyboardFocus += (_, _) => { if (!invalidHex && !invalidRgb) SyncColor(); };
        Categories.SelectionChanged += (_, e) => { if (e.Source == Categories) RefreshNotices(); };
        CustomColor.Expanded += (_, _) => RefreshNotices();
        CustomColor.Collapsed += (_, _) => RefreshNotices();

        var material = Settings(MaterialTab);
        material.Children.Add(Label("背景透明度"));
        Transparency = Named(new Slider { Minimum = 0, Maximum = 100, Value = (1 - interaction.Opacity) * 100,
            SmallChange = 1, LargeChange = 10 }, "背景透明度");
        AutomationProperties.SetHelpText(Transparency, "0% 为不透明，100% 为完全透明。");
        Transparency.ValueChanged += (_, _) => { Interaction.SetOpacity(1 - Transparency.Value / 100); UpdatePreview(); };
        material.Children.Add(SliderRow(Transparency, opacityLabel));
        material.Children.Add(new TextBlock { Text = "0% 不透明 · 100% 完全透明", Margin = new Thickness(0, 0, 0, 16) });
        Frosted = new CheckBox { Content = "启用毛玻璃", IsChecked = interaction.Frosted, Margin = new Thickness(0, 0, 0, 12) };
        material.Children.Add(Frosted);
        material.Children.Add(Label("模糊强度"));
        FrostedStrength = Named(new Slider { Minimum = 0, Maximum = 100, Value = interaction.FrostedStrength,
            TickFrequency = 1, IsSnapToTickEnabled = true, SmallChange = 1, LargeChange = 10, IsEnabled = interaction.Frosted }, "模糊强度");
        AutomationProperties.SetHelpText(FrostedStrength, StrengthHint);
        FrostedStrength.ToolTip = new TextBlock { Text = StrengthHint, TextWrapping = TextWrapping.Wrap, MaxWidth = 330 };
        var focusHint = new TextBlock { Text = StrengthHint, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        FrostedStrength.IsKeyboardFocusWithinChanged += (_, _) =>
            focusHint.Visibility = FrostedStrength.IsKeyboardFocusWithin ? Visibility.Visible : Visibility.Collapsed;
        ResetStrengthButton = new Button { Content = "恢复默认", Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(8, 0, 0, 0), IsEnabled = interaction.Frosted };
        material.Children.Add(SliderRow(FrostedStrength, StrengthValue, ResetStrengthButton));
        material.Children.Add(focusHint);
        material.Children.Add(FrostedStatus);
        Frosted.Checked += (_, _) => ToggleFrosted(true);
        Frosted.Unchecked += (_, _) => ToggleFrosted(false);
        ResetStrengthButton.Click += (_, _) => FrostedStrength.Value = 50;
        FrostedStrength.ValueChanged += (_, _) =>
        {
            Interaction.SetFrostedStrength((int)Math.Round(FrostedStrength.Value));
            UpdatePreview();
        };

        var layout = Settings(LayoutTab);
        layout.Children.Add(Label("头部位置"));
        PositionChoice = Named(new ComboBox { ItemsSource = new[] { "上方（向下展开）", "下方（向上展开）", "左侧（向右展开）", "右侧（向左展开）" },
            Margin = new Thickness(0, 0, 0, 12) }, "头部位置");
        layout.Children.Add(PositionChoice);
        layout.Children.Add(Label("名称方向"));
        NameChoice = Named(new ComboBox { ItemsSource = new[] { "横排", "竖排（字符正向）" }, Margin = new Thickness(0, 0, 0, 12) }, "名称方向");
        layout.Children.Add(NameChoice);
        thicknessLabel.Margin = new Thickness(0, 0, 0, 6);
        layout.Children.Add(thicknessLabel);
        SideWidth = new Slider { TickFrequency = 1, IsSnapToTickEnabled = true };
        layout.Children.Add(SliderRow(SideWidth, thicknessValue));
        PositionChoice.SelectionChanged += (_, _) =>
        {
            if (!syncing) SyncLayout(Interaction.SetHeaderPosition((HeaderPosition)PositionChoice.SelectedIndex));
        };
        NameChoice.SelectionChanged += (_, _) =>
        {
            if (!syncing) SyncLayout(Interaction.SetNameOrientation((NameOrientation)NameChoice.SelectedIndex));
        };
        SideWidth.ValueChanged += (_, _) =>
        {
            if (!syncing) SyncLayout(FolderGeometry.Side(Interaction.Draft) ? Interaction.SetSideHeaderWidth(SideWidth.Value)
                : Interaction.SetHeaderHeight(SideWidth.Value));
        };

        var footer = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        footer.Children.Add(new ScrollViewer { Content = Error, MaxHeight = 70, Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "取消", IsCancel = true, MinWidth = 80, Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 0, 8, 0) };
        cancel.Click += (_, _) => Close();
        ApplyButton = new Button { Content = "应用", IsDefault = true, MinWidth = 80, Padding = new Thickness(8, 6, 8, 6) };
        ApplyButton.Click += async (_, _) => await ApplyAsync();
        actions.Children.Add(cancel);
        actions.Children.Add(ApplyButton);
        footer.Children.Add(actions);
        Grid.SetRow(footer, 2);
        content.Children.Add(footer);

        Closing += (_, e) => { if (saving && !runtime.Exiting) e.Cancel = true; };
        Closed += (_, _) =>
        {
            SystemParameters.StaticPropertyChanged -= WorkAreaChanged;
            if (!Interaction.Closed) runtime.Workspace.CancelAppearance(Interaction);
            runtime.EndAppearance(this);
        };
        Loaded += (_, _) => { FitCurrentWorkArea(); (Categories.SelectedItem as TabItem)?.Focus(); };
        SyncColor();
        SyncLayout(new OperationResult(Outcome.Success, ""));
    }

    internal async Task ApplyAsync()
    {
        if (saving || Interaction.Error.Length != 0 || runtime.Exiting) return;
        saving = true;
        content.IsEnabled = false;
        try
        {
            var result = await runtime.Workspace.ApplyAppearanceAsync(Interaction);
            runtime.Complete("Folder 样式", result);
            if (runtime.Exiting) return;
            if (result.Succeeded)
            {
                saving = false;
                Close();
            }
            else
            {
                saveError = result.Message;
                RefreshNotices();
            }
        }
        finally { saving = false; content.IsEnabled = true; }
        if (IsVisible) ApplyButton.Focus();
    }

    internal void SelectColor(string value)
    {
        if (Interaction.SetHex(value).Succeeded)
        {
            invalidHex = false;
            invalidRgb = false;
            SyncColor();
        }
        UpdatePreview();
    }

    private void ChooseColor()
    {
        Activate();
        using var picker = new Forms.ColorDialog { FullOpen = true, AnyColor = true,
            Color = System.Drawing.Color.FromArgb(Interaction.Red, Interaction.Green, Interaction.Blue) };
        try
        {
            if (picker.ShowDialog(new DialogOwner(new WindowInteropHelper(this).Handle)) == Forms.DialogResult.OK)
                SelectColor($"#{picker.Color.R:X2}{picker.Color.G:X2}{picker.Color.B:X2}");
        }
        finally
        {
            if (IsVisible && ColorPicker.IsVisible)
            {
                Activate();
                ColorPicker.Focus();
            }
        }
    }

    private sealed class DialogOwner(IntPtr handle) : Forms.IWin32Window
    {
        public IntPtr Handle => handle;
    }

    private void FitCurrentWorkArea()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero || WindowState != WindowState.Normal || !WindowsDesktop.GetWindowRect(handle, out var rect)) return;
        var area = WorkAreaAt(new System.Drawing.Point(rect.Left + (rect.Right - rect.Left) / 2, rect.Top + (rect.Bottom - rect.Top) / 2));
        LimitSize(area);
        if (area == null) return;
        UpdateLayout();
        if (!WindowsDesktop.GetWindowRect(handle, out rect)) return;
        var x = Math.Clamp(rect.Left, area.X, area.X + Math.Max(0, area.Width - (rect.Right - rect.Left)));
        var y = Math.Clamp(rect.Top, area.Y, area.Y + Math.Max(0, area.Height - (rect.Bottom - rect.Top)));
        if (x != rect.Left || y != rect.Top) WindowsDesktop.SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, 0x01 | 0x04 | 0x10);
    }

    private IntPtr HandleWindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // WM_EXITSIZEMOVE 也覆盖移动至 DPI 相同的另一工作区。
        if (message == 0x0232) Dispatcher.BeginInvoke(FitCurrentWorkArea);
        return IntPtr.Zero;
    }

    private void WorkAreaChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.WorkArea)) Dispatcher.BeginInvoke(FitCurrentWorkArea);
    }

    private static DisplayArea? WorkAreaAt(System.Drawing.Point point)
    {
        var areas = WindowsDesktop.Displays();
        return areas.Length == 0 ? null : areas.MinBy(display =>
        {
            var bounds = display.MonitorBounds ?? new(display.X, display.Y, display.Width, display.Height);
            var dx = Math.Clamp((double)point.X, bounds.X, bounds.X + (double)bounds.Width - 1) - point.X;
            var dy = Math.Clamp((double)point.Y, bounds.Y, bounds.Y + (double)bounds.Height - 1) - point.Y;
            return dx * dx + dy * dy;
        });
    }

    private void LimitSize(DisplayArea? area)
    {
        var width = Math.Floor(area != null ? area.Width / area.Scale : SystemParameters.WorkArea.Width);
        var height = Math.Floor(area != null ? area.Height / area.Scale : SystemParameters.WorkArea.Height);
        MaxWidth = width;
        MaxHeight = height;
        MinWidth = Math.Min(320, width);
        MinHeight = Math.Min(355, height);
        Width = Math.Min(Width, width);
        Height = Math.Min(Height, height);
    }

    private void SyncColor(TextBox? editing = null)
    {
        syncing = true;
        try
        {
            if (editing != Hex) Hex.Text = Interaction.Color;
            var channels = new[] { Interaction.Red, Interaction.Green, Interaction.Blue };
            for (var i = 0; i < channels.Length; i++)
                if (editing != Rgb[i]) Rgb[i].Text = channels[i].ToString(CultureInfo.InvariantCulture);
            var color = Interaction.Color;
            var paletteIndex = Array.FindIndex(Palette, entry => string.Equals(entry.Hex, color, StringComparison.OrdinalIgnoreCase));
            var label = paletteIndex >= 0 ? Palette[paletteIndex].Name : "自定义";
            SetNotice(currentColor, $"当前颜色  {label}  {color}");
            foreach (var (hex, button) in colors) button.IsChecked = string.Equals(hex, color, StringComparison.OrdinalIgnoreCase);
        }
        finally { syncing = false; }
    }

    internal void UpdatePreview()
    {
        saveError = "";
        RefreshNotices();
        opacityLabel.Text = $"{Transparency.Value:0}%";
        thicknessValue.Text = $"{SideWidth.Value:0.#} DIP";
        StrengthValue.Text = Interaction.FrostedStrength + "%";
        runtime.PreviewAppearance(Interaction);
        RefreshFrostedStatus();
    }

    internal void RefreshFrostedStatus()
    {
        if (Interaction.Closed) return;
        runtime.Headers.TryGetValue(Interaction.FolderId, out var header);
        var state = Interaction.TryGetPreview();
        preview.Visibility = state == null ? Visibility.Hidden : Visibility.Visible;
        if (state == null) return;
        var status = state.Folder.Frosted ? header?.FrostedUnavailableReason ?? runtime.FrostedEnvironment.Reason : "";
        SetNotice(FrostedStatus, status);
        preview.Update(state, header?.FrostedVisible == true);
    }

    private void RefreshNotices()
    {
        if (ApplyButton == null) return;
        var inputError = Interaction.Error;
        var inline = Categories.SelectedItem == ColorTab && CustomColor.IsExpanded;
        SetNotice(colorError, inline ? inputError : "");
        SetNotice(Error, string.Join("\n", new[] { saveError, inline ? "" : inputError, layoutNotice }
            .Where(message => message.Length != 0)));
        ApplyButton.IsEnabled = inputError.Length == 0;
        AutomationProperties.SetItemStatus(Hex, invalidHex ? inputError : "");
        foreach (var field in Rgb) AutomationProperties.SetItemStatus(field, invalidRgb ? inputError : "");
    }

    private void ToggleFrosted(bool enabled)
    {
        Interaction.SetFrosted(enabled);
        FrostedStrength.IsEnabled = ResetStrengthButton.IsEnabled = enabled;
        UpdatePreview();
    }

    private void SyncLayout(OperationResult result)
    {
        layoutNotice = result.Succeeded ? "" : result.Message;
        syncing = true;
        try
        {
            PositionChoice.SelectedIndex = (int)Interaction.Draft.HeaderPosition;
            NameChoice.SelectedIndex = (int)Interaction.Draft.NameOrientation;
            var side = FolderGeometry.Side(Interaction.Draft);
            thicknessLabel.Text = side ? "头部宽度（64–360 DIP）" : "头部高度（42–82 DIP）";
            AutomationProperties.SetName(SideWidth, thicknessLabel.Text);
            SideWidth.Minimum = side ? 64 : 42;
            SideWidth.Maximum = side ? 360 : 82;
            SideWidth.SmallChange = side ? 4 : 1;
            SideWidth.LargeChange = side ? 16 : 10;
            SideWidth.Value = side ? Interaction.Draft.SideHeaderWidth : Interaction.Draft.HeaderHeight;
        }
        finally { syncing = false; }
        UpdatePreview();
    }

    private static StackPanel Settings(TabItem tab)
    {
        var panel = new StackPanel { Margin = new Thickness(12, 10, 10, 10) };
        tab.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        return panel;
    }

    private static TextBlock Label(string text) => new() { Text = text, Margin = new Thickness(0, 0, 0, 6) };

    private static TextBlock Notice()
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 7), Visibility = Visibility.Collapsed };
        AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
        return text;
    }

    private static void SetNotice(TextBlock text, string value)
    {
        if (text.Text == value) return;
        text.Text = value;
        text.Visibility = value.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            UIElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private static T Named<T>(T control, string name) where T : FrameworkElement
    {
        AutomationProperties.SetName(control, name);
        return control;
    }

    private static Grid SliderRow(Slider slider, TextBlock value, Button? button = null)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(slider);
        value.VerticalAlignment = VerticalAlignment.Center;
        value.Margin = new Thickness(8, 0, 0, 0);
        value.MinWidth = 41;
        Grid.SetColumn(value, 1);
        row.Children.Add(value);
        if (button != null)
        {
            Grid.SetColumn(button, 2);
            row.Children.Add(button);
        }
        return row;
    }

    private static TextBox Field(WrapPanel row, string label, string accessibleName, double width)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 7, 4), Width = width };
        panel.Children.Add(Label(label));
        var box = Named(new TextBox { Padding = new Thickness(5, 4, 5, 4) }, accessibleName);
        panel.Children.Add(box);
        row.Children.Add(panel);
        return box;
    }

    private static readonly ControlTemplate ColorTemplate = (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="RadioButton">
          <Border x:Name="frame" CornerRadius="5" BorderThickness="2" Padding="6"
                  BorderBrush="{DynamicResource {x:Static SystemColors.ControlDarkBrushKey}}"
                  Background="{DynamicResource {x:Static SystemColors.WindowBrushKey}}">
            <StackPanel Orientation="Horizontal">
              <ContentPresenter VerticalAlignment="Center"/>
              <TextBlock x:Name="check" Text="✓" Width="13" Margin="4,0,0,0" Visibility="Hidden"
                         VerticalAlignment="Center" FontWeight="Bold"/>
            </StackPanel>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True">
              <Setter TargetName="frame" Property="Background" Value="{DynamicResource {x:Static SystemColors.ControlBrushKey}}"/>
            </Trigger>
            <Trigger Property="IsChecked" Value="True">
              <Setter TargetName="frame" Property="BorderBrush" Value="{DynamicResource {x:Static SystemColors.HighlightBrushKey}}"/>
              <Setter TargetName="check" Property="Visibility" Value="Visible"/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """);
}
