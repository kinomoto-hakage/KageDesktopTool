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
        SizeChanged += (_, _) => Clip = new RectangleGeometry(new Rect(RenderSize),
            FolderVisualStyle.CornerRadius, FolderVisualStyle.CornerRadius);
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
        if (backdrop != null)
        {
            drawing.PushClip(outer);
            drawing.DrawImage(backdrop, new Rect(RenderSize));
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
