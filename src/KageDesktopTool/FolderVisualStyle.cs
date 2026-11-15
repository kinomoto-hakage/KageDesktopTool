using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Kage.Workspace;

namespace Kage.Desktop;

// Folder 的共用外观；不参与业务几何，不覆盖用户保存的颜色与透明度。
internal static class FolderVisualStyle
{
    internal const double CornerRadius = 7;
    internal static Brush Outline => SystemParameters.HighContrast ? SystemColors.WindowTextBrush : Frozen(Color.FromArgb(68, 167, 195, 180));
    internal static Brush Separator => SystemParameters.HighContrast ? SystemColors.WindowTextBrush : Frozen(Color.FromArgb(38, 182, 209, 196));
    internal static readonly Brush MutedForeground = Frozen(Color.FromRgb(196, 214, 207));
    internal static Brush NameBackground => SystemParameters.HighContrast ? SystemColors.HighlightBrush : Frozen(Color.FromRgb(42, 76, 105));

    internal static Brush ForegroundFor(FolderRecord folder)
    {
        if (SystemParameters.HighContrast) return SystemColors.WindowTextBrush;
        var color = (Color)ColorConverter.ConvertFromString(folder.Color);
        return .2126 * color.R + .7152 * color.G + .0722 * color.B >= 160 ? Brushes.Black : Brushes.White;
    }

    internal static void ApplyFont(Control control, NativeViewMetrics metrics, Brush foreground)
    {
        control.FontFamily = new FontFamily(metrics.FontFamily);
        control.FontSize = metrics.FontSize;
        control.FontWeight = metrics.Bold ? FontWeights.Bold : FontWeights.Normal;
        control.FontStyle = metrics.Italic ? FontStyles.Italic : FontStyles.Normal;
        control.Foreground = foreground;
        if (control is Button)
        {
            if (SystemParameters.HighContrast) control.ClearValue(Control.TemplateProperty);
            else control.Template = ActionTemplate;
        }
    }

    internal static void ApplyFont(TextBlock text, NativeViewMetrics metrics, Brush foreground)
    {
        text.FontFamily = new FontFamily(metrics.FontFamily); text.FontSize = metrics.FontSize;
        text.FontWeight = metrics.Bold ? FontWeights.Bold : FontWeights.Normal;
        text.FontStyle = metrics.Italic ? FontStyles.Italic : FontStyles.Normal;
        text.Foreground = foreground;
        text.Effect = SystemParameters.HighContrast ? null : foreground == Brushes.Black ? LightTextShadow : DarkTextShadow;
    }

    private static readonly DropShadowEffect DarkTextShadow = TextShadow(Colors.Black);
    private static readonly DropShadowEffect LightTextShadow = TextShadow(Colors.White);
    private static DropShadowEffect TextShadow(Color color)
    {
        var effect = new DropShadowEffect { Color = color, BlurRadius = 2, ShadowDepth = 0, Opacity = .7 };
        effect.Freeze(); return effect;
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static readonly ControlTemplate ActionTemplate = (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
          <Border x:Name="surface" Background="{TemplateBinding Background}" CornerRadius="3"
                  Padding="{TemplateBinding Padding}">
            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="surface" Property="Background" Value="#18D0E8DF"/></Trigger>
            <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="surface" Property="Background" Value="#28D0E8DF"/></Trigger>
            <Trigger Property="IsPressed" Value="True"><Setter TargetName="surface" Property="Background" Value="#38D0E8DF"/></Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.45"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """);

    internal static Button Action(string label, string toolTip) => new()
    {
        Content = label, ToolTip = toolTip, Template = ActionTemplate,
        FontSize = 12, Foreground = Brushes.White, Background = Brushes.Transparent,
        BorderThickness = new Thickness(0), Padding = new Thickness(6, 3, 6, 3),
        HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
    };
}
