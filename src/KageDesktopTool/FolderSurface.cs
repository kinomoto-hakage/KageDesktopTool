using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kage.Workspace;

namespace Kage.Desktop;

// 头部与正文分别填色，避免叠加着色改变用户设定的背景 alpha。
internal sealed class FolderSurface : Border
{
    private FolderRecord? record;
    private Brush headerBrush = Brushes.Transparent;
    private BitmapSource? material;
    private NativeFolderBounds? materialBounds;
    private int panelX, panelY;
    private double scale = 1;

    internal void PositionMaterial(int x, int y, double displayScale)
    { panelX = x; panelY = y; scale = displayScale; InvalidateVisual(); }

    internal void SetMaterial(BitmapSource? image, NativeFolderBounds? bounds)
    { material = image; materialBounds = bounds; InvalidateVisual(); }

    internal FolderSurface()
    {
        CornerRadius = new CornerRadius(FolderVisualStyle.CornerRadius);
    }

    // 裁剪随同本轮 Arrange 的 RenderSize 产生，而不是在延后的 SizeChanged 通知
    // 再独立改写 Visual.Clip；上下／左右锚定缩放时，位移和圆角必须属于同一布局提交。
    protected override Geometry GetLayoutClip(Size layoutSlotSize)
    {
        var rounded = new RectangleGeometry(new Rect(RenderSize),
            FolderVisualStyle.CornerRadius, FolderVisualStyle.CornerRadius);
        var layoutClip = base.GetLayoutClip(layoutSlotSize);
        return layoutClip == null ? rounded : Geometry.Combine(rounded, layoutClip, GeometryCombineMode.Intersect, null);
    }

    internal void Apply(FolderRecord folder)
    {
        record = folder;
        var color = (Color)ColorConverter.ConvertFromString(folder.Color);
        color.A = (byte)Math.Round(folder.Opacity * 255);
        Background = new SolidColorBrush(color);
        byte Lift(byte channel, byte tint) => (byte)Math.Round(channel * .9 + tint * .1);
        headerBrush = new SolidColorBrush(Color.FromArgb(color.A,
            Lift(color.R, 201), Lift(color.G, 227), Lift(color.B, 213)));
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (record == null || ActualWidth <= 0 || ActualHeight <= 0) return;
        var outer = new RectangleGeometry(new Rect(RenderSize), FolderVisualStyle.CornerRadius, FolderVisualStyle.CornerRadius);
        if (material != null && materialBounds is { } bounds)
        {
            // 模糊图像、着色、裁剪和清晰控件属于同一 WPF 场景。
            // 图像按真实工作区采样，不随面板尺寸拉伸；着色 alpha 不改变模糊强度。
            drawing.PushClip(outer);
            drawing.DrawImage(material, new Rect((bounds.X - panelX) / scale, (bounds.Y - panelY) / scale,
                bounds.Width / scale, bounds.Height / scale));
            drawing.Pop();
        }
        if (!record.Expanded)
        {
            drawing.DrawGeometry(headerBrush, null, outer);
            return;
        }
        var side = FolderGeometry.Side(record);
        var thickness = side ? Math.Min(record.SideHeaderWidth, ActualWidth) : Math.Min(record.HeaderHeight, ActualHeight);
        var head = record.HeaderPosition switch
        {
            HeaderPosition.Top => new Rect(0, 0, ActualWidth, thickness),
            HeaderPosition.Bottom => new Rect(0, ActualHeight - thickness, ActualWidth, thickness),
            HeaderPosition.Left => new Rect(0, 0, thickness, ActualHeight),
            _ => new Rect(ActualWidth - thickness, 0, thickness, ActualHeight)
        };
        var headGeometry = new RectangleGeometry(head);
        drawing.DrawGeometry(Background, null, Geometry.Combine(outer, headGeometry, GeometryCombineMode.Exclude, null));
        drawing.DrawGeometry(headerBrush, null, Geometry.Combine(outer, headGeometry, GeometryCombineMode.Intersect, null));
    }
}
