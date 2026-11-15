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
    private double scale = 1;
    private Brush headerBrush = Brushes.Transparent;
    private WriteableBitmap? backdrop;

    internal void SetBackdrop(NativeBackdropFrame? frame)
    {
        if (frame == null) backdrop = null;
        else
        {
            if (backdrop == null || backdrop.PixelWidth != frame.Width || backdrop.PixelHeight != frame.Height)
                backdrop = new WriteableBitmap(frame.Width, frame.Height, 96, 96, PixelFormats.Pbgra32, null);
            backdrop.WritePixels(new Int32Rect(0, 0, frame.Width, frame.Height), frame.Pixels, frame.Width * 4, 0);
        }
        InvalidateVisual();
    }

    internal FolderSurface()
    {
        CornerRadius = new CornerRadius(FolderVisualStyle.CornerRadius);
        // 占位和八向缩放命中保持完整矩形；材质在OnRender内单独按圆角裁剪。
        SizeChanged += (_, _) => Clip = new RectangleGeometry(new Rect(RenderSize));
    }

    internal void Apply(FolderRecord folder, double displayScale = 1)
    {
        record = folder;
        scale = displayScale;
        var color = (Color)ColorConverter.ConvertFromString(folder.Color);
        color.A = (byte)Math.Round(folder.Opacity * 255);
        Background = SystemParameters.HighContrast ? SystemColors.WindowBrush : new SolidColorBrush(color);
        byte Lift(byte channel) => (byte)Math.Round(channel * .94 + 255 * .06);
        headerBrush = SystemParameters.HighContrast ? SystemColors.WindowBrush : new SolidColorBrush(Color.FromArgb(color.A,
            Lift(color.R), Lift(color.G), Lift(color.B)));
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (record == null || ActualWidth <= 0 || ActualHeight <= 0) return;
        var outer = new RectangleGeometry(new Rect(RenderSize), FolderVisualStyle.CornerRadius, FolderVisualStyle.CornerRadius);
        if (backdrop != null)
        {
            drawing.PushClip(outer);
            drawing.DrawImage(backdrop, new Rect(RenderSize));
            drawing.Pop();
        }
        if (!record.Expanded)
        {
            drawing.DrawGeometry(headerBrush, null, outer);
            DrawOutline();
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
        var pixel = 1 / scale;
        // 分隔线与外轮廓均在外框内，保持一个物理像素。
        var boundary = record.HeaderPosition is HeaderPosition.Bottom or HeaderPosition.Right
            ? (side ? ActualWidth : ActualHeight) - thickness : thickness;
        boundary = Math.Round(boundary * scale) / scale;
        drawing.DrawRectangle(FolderVisualStyle.Separator, null, side
            ? new Rect(boundary, 0, pixel, ActualHeight)
            : new Rect(0, boundary, ActualWidth, pixel));
        DrawOutline();

        void DrawOutline()
        {
            var width = 1 / scale;
            drawing.DrawRoundedRectangle(null, new Pen(FolderVisualStyle.Outline, width),
                new Rect(width / 2, width / 2, Math.Max(0, ActualWidth - width), Math.Max(0, ActualHeight - width)),
                FolderVisualStyle.CornerRadius - width / 2, FolderVisualStyle.CornerRadius - width / 2);
        }
    }
}
