using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace Kage.Desktop;

// Folder 的共用外观；不参与业务几何，不覆盖用户保存的颜色与透明度。
internal static class FolderVisualStyle
{
    internal const double CornerRadius = 7;
    internal static readonly Brush Outline = Frozen(Color.FromArgb(68, 167, 195, 180));
    internal static readonly Brush Separator = Frozen(Color.FromArgb(38, 182, 209, 196));
    internal static readonly Brush MutedForeground = Frozen(Color.FromRgb(196, 214, 207));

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
