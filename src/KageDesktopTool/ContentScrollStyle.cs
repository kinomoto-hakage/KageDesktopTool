using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Globalization;

namespace Kage.Desktop;

internal static class ContentScrollStyle
{
    internal static void Apply(ListBox items)
    {
        // 保留系统标准操作宽度；仅滑块绘制收窄为6 DIP。
        items.Resources[typeof(ScrollBar)] = (Style)XamlReader.Parse("""
            <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                   xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ScrollBar">
              <Setter Property="Width" Value="{{WIDTH}}"/>
              <Setter Property="MinWidth" Value="{{WIDTH}}"/>
              <Setter Property="Margin" Value="0,2,2,2"/>
              <Setter Property="Template">
                <Setter.Value>
                  <ControlTemplate TargetType="ScrollBar">
                    <Border Background="#0AFFFFFF" CornerRadius="6" Margin="0">
                      <Track x:Name="PART_Track" Orientation="Vertical" IsDirectionReversed="True"
                             Minimum="{TemplateBinding Minimum}" Maximum="{TemplateBinding Maximum}"
                             Value="{TemplateBinding Value}" ViewportSize="{TemplateBinding ViewportSize}">
                        <Track.DecreaseRepeatButton>
                          <RepeatButton Command="ScrollBar.PageUpCommand" Focusable="False">
                            <RepeatButton.Template><ControlTemplate TargetType="RepeatButton"><Border Background="Transparent"/></ControlTemplate></RepeatButton.Template>
                          </RepeatButton>
                        </Track.DecreaseRepeatButton>
                        <Track.Thumb>
                          <Thumb MinHeight="24" Background="{DynamicResource {x:Static SystemColors.ControlDarkBrushKey}}">
                            <Thumb.Template>
                              <ControlTemplate TargetType="Thumb">
                              <Grid Background="Transparent"><Border x:Name="grip" Width="6" Background="{TemplateBinding Background}" CornerRadius="3"/></Grid>
                              <ControlTemplate.Triggers>
                                <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="grip" Property="Background" Value="{DynamicResource {x:Static SystemColors.HighlightBrushKey}}"/></Trigger>
                                <Trigger Property="IsDragging" Value="True"><Setter TargetName="grip" Property="Background" Value="{DynamicResource {x:Static SystemColors.HighlightBrushKey}}"/></Trigger>
                              </ControlTemplate.Triggers>
                            </ControlTemplate>
                            </Thumb.Template>
                          </Thumb>
                        </Track.Thumb>
                        <Track.IncreaseRepeatButton>
                          <RepeatButton Command="ScrollBar.PageDownCommand" Focusable="False">
                            <RepeatButton.Template><ControlTemplate TargetType="RepeatButton"><Border Background="Transparent"/></ControlTemplate></RepeatButton.Template>
                          </RepeatButton>
                        </Track.IncreaseRepeatButton>
                      </Track>
                    </Border>
                  </ControlTemplate>
                </Setter.Value>
              </Setter>
            </Style>
            """.Replace("{{WIDTH}}", SystemParameters.VerticalScrollBarWidth.ToString(CultureInfo.InvariantCulture)));
    }
}
