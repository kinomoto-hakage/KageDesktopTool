using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Kage.Workspace;

namespace Kage.Desktop;

// 使用实际 Folder 的尺寸、表面和名称排版，在示意背景上预览材质。
internal sealed class StyleFolderPreview : Border
{
    private readonly Grid folder = new();
    private readonly Canvas layout = new();
    private readonly FolderSurface surface = new();
    private readonly HeaderName title = new();
    private readonly Border blurredBackground = new();
    private readonly BlurEffect blur = new();
    private readonly RectangleGeometry materialClip = new();

    internal StyleFolderPreview()
    {
        var landscape = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, .8) };
        landscape.GradientStops.Add(new(Color.FromRgb(56, 69, 102), 0));
        landscape.GradientStops.Add(new(Color.FromRgb(56, 69, 102), .39));
        landscape.GradientStops.Add(new(Color.FromRgb(55, 103, 102), .4));
        landscape.GradientStops.Add(new(Color.FromRgb(55, 103, 102), .63));
        landscape.GradientStops.Add(new(Color.FromRgb(104, 83, 99), .64));
        landscape.GradientStops.Add(new(Color.FromRgb(104, 83, 99), 1));
        landscape.Freeze();
        Background = landscape;
        CornerRadius = new CornerRadius(9);
        Padding = new Thickness(20, 12, 20, 12);
        ClipToBounds = true;
        IsHitTestVisible = false;

        materialClip.RadiusX = materialClip.RadiusY = FolderVisualStyle.CornerRadius;
        var material = new Border { Clip = materialClip, Child = blurredBackground };
        blurredBackground.Background = landscape;
        blurredBackground.Effect = blur;
        folder.Children.Add(material);
        folder.Children.Add(surface);
        folder.Children.Add(layout);
        layout.Children.Add(title);
        Child = new Viewbox { Child = folder, StretchDirection = StretchDirection.DownOnly };
    }

    internal void Update(FolderSnapshot state, bool frostedVisible)
    {
        var record = state.Folder;
        var size = FolderGeometry.For(record, state.DisplayScale);
        folder.Width = size.DipWidth;
        folder.Height = size.DipHeight;
        materialClip.Rect = new Rect(0, 0, folder.Width, folder.Height);
        blurredBackground.Visibility = frostedVisible && record is { Frosted: true, FrostedStrength: > 0 }
            ? Visibility.Visible : Visibility.Collapsed;
        blur.Radius = FrostedBackdrop.BlurAmount(record.FrostedStrength) / 1.5;
        surface.Apply(record, state.DisplayScale);
        var side = FolderGeometry.Side(record);
        var width = side ? record.SideHeaderWidth : folder.Width;
        var height = side ? folder.Height : record.HeaderHeight;
        const double inset = 12;
        title.Width = Math.Max(0, width - 2 * inset);
        title.Height = Math.Max(0, height - (side ? 2 * inset : 0));
        Canvas.SetLeft(title, inset + (record.HeaderPosition == HeaderPosition.Right ? folder.Width - width : 0));
        Canvas.SetTop(title, (side ? inset : 0) + (record.HeaderPosition == HeaderPosition.Bottom ? folder.Height - height : 0));
        title.Set(record.Name, record.NameOrientation, side, NativeViewMetrics.ForScale(state.DisplayScale), FolderVisualStyle.ForegroundFor(record));
    }
}
