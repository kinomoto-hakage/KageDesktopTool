using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kage.Workspace;

namespace Kage.Desktop;

internal sealed record FolderRenderStamp(long Sequence, long Qpc, double Width, double Height, bool Expanded,
    int PanelX, int PanelY, double Scale, NativeFolderBounds? MaterialBounds);

// 头部与正文分别填色，避免叠加着色改变用户设定的背景 alpha。
internal sealed class FolderSurface : Border
{
    private FolderRecord? record;
    private Brush headerBrush = Brushes.Transparent;
    private BitmapSource? material;
    private NativeFolderBounds? materialBounds;
    private int panelX, panelY;
    private double scale = 1;
    internal bool ObserveDrawing { get; set; }
    internal FolderRenderStamp? LastRenderStamp { get; private set; }
    private long renderSequence;

    internal void PositionMaterial(int x, int y, double displayScale)
    { panelX = x; panelY = y; scale = displayScale; InvalidateVisual(); }

    internal void SetMaterial(BitmapSource? image, NativeFolderBounds? bounds)
    { material = image; materialBounds = bounds; InvalidateVisual(); }

    internal FolderSurface()
    {
        CornerRadius = new CornerRadius(FolderVisualStyle.CornerRadius);
    }

    // 圆角取自本轮 Arrange 的 RenderSize；与面板自身 Drawing 一起遵循当前尺寸，
    // 不再通过独立的 SizeChanged 回调写入 Visual.Clip。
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
            DrawOutline(drawing);
            StampRender();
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
        DrawOutline(drawing);
        StampRender();
    }

    private void StampRender()
    {
        // 只标识 OnRender 托管函数体末尾；不是 DrawingContext 关闭、DWM 提交或呈现时刻。
        if (ObserveDrawing) LastRenderStamp = new(++renderSequence, Stopwatch.GetTimestamp(), RenderSize.Width,
            RenderSize.Height, record!.Expanded, panelX, panelY, scale, materialBounds);
    }

    private void DrawOutline(DrawingContext drawing)
    {
        // 描边与材质、着色使用同一轮 RenderSize，不再等待另一个 Border 的 Arrange。
        // 笔画中心内缩半个 DIP，使 1 DIP 轮廓仍完全位于原面板范围内。
        const double inset = .5;
        var bounds = new Rect(inset, inset, Math.Max(0, RenderSize.Width - 1), Math.Max(0, RenderSize.Height - 1));
        var radius = Math.Max(0, FolderVisualStyle.CornerRadius - inset);
        drawing.DrawRoundedRectangle(null, new Pen(FolderVisualStyle.Outline, 1), bounds, radius, radius);
    }
}
