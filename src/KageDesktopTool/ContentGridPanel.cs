using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Kage.Workspace;

namespace Kage.Desktop;

// 固定格子参与排列；全文只增加内容末端，不能推开后续项目。
internal sealed class ContentGridPanel : WrapPanel
{
    internal static readonly DependencyProperty ViewProperty = DependencyProperty.Register(nameof(View), typeof(ContentView), typeof(ContentGridPanel),
        new FrameworkPropertyMetadata(ContentView.Grid, FrameworkPropertyMetadataOptions.AffectsMeasure));
    internal static readonly DependencyProperty IconSizeProperty = DependencyProperty.Register(nameof(IconSize), typeof(int), typeof(ContentGridPanel),
        new FrameworkPropertyMetadata(48, FrameworkPropertyMetadataOptions.AffectsMeasure));
    internal static readonly DependencyProperty RowSpacingProperty = DependencyProperty.Register(nameof(RowSpacing), typeof(double), typeof(ContentGridPanel),
        new FrameworkPropertyMetadata(8.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    internal ContentView View => (ContentView)GetValue(ViewProperty);
    internal int IconSize => (int)GetValue(IconSizeProperty);
    internal double RowSpacing => (double)GetValue(RowSpacingProperty);
    private int columns = 1;
    private double cellWidth, cellHeight;
    internal static double RowGap(ContentView view, double scale) => view == ContentView.Tile ? Math.Round(8 * scale) / scale : 0;
    private double Gap => View == ContentView.Tile ? RowSpacing : 0;
    internal static readonly DependencyProperty NameOverflowProperty = DependencyProperty.RegisterAttached(
        "NameOverflow", typeof(double), typeof(ContentGridPanel), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    protected override Size MeasureOverride(Size constraint)
    {
        if (View != ContentView.Grid)
        {
            var width = double.IsFinite(constraint.Width) ? Math.Max(0, constraint.Width) : 320;
            var minimum = IconSize switch { 16 => 176, 32 => 208, 48 => 240, _ => 320 };
            columns = View == ContentView.Tile ? Math.Max(1, (int)Math.Floor((width + Gap) / (minimum + Gap))) : 1;
            cellWidth = Math.Max(0, (width - (columns - 1) * Gap) / columns);
            cellHeight = 0;
            foreach (UIElement child in InternalChildren)
            {
                child.Measure(new Size(cellWidth, double.PositiveInfinity));
                cellHeight = Math.Max(cellHeight, child.DesiredSize.Height);
            }
            var rows = (InternalChildren.Count + columns - 1) / columns;
            var extent = rows == 0 ? 0 : rows * cellHeight + (rows - 1) * Gap;
            for (var i = 0; i < InternalChildren.Count; i++)
                extent = Math.Max(extent, i / columns * (cellHeight + Gap) + cellHeight
                    + (double)InternalChildren[i].GetValue(NameOverflowProperty));
            return new Size(width, extent);
        }
        var size = base.MeasureOverride(constraint);
        double x = 0, y = 0, rowHeight = 0, bottom = size.Height;
        foreach (UIElement child in InternalChildren)
        {
            if (x > 0 && x + child.DesiredSize.Width > constraint.Width)
            { y += rowHeight; x = 0; rowHeight = 0; }
            bottom = Math.Max(bottom, y + child.DesiredSize.Height + (double)child.GetValue(NameOverflowProperty));
            x += child.DesiredSize.Width;
            rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
        }
        return new Size(size.Width, bottom);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (View == ContentView.Grid) return base.ArrangeOverride(finalSize);
        for (var i = 0; i < InternalChildren.Count; i++)
            InternalChildren[i].Arrange(new Rect(i % columns * (cellWidth + Gap), i / columns * (cellHeight + Gap), cellWidth, cellHeight));
        InvalidateVisual();
        return finalSize;
    }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        if (View != ContentView.Tile) return;
        var pixel = 1 / VisualTreeHelper.GetDpi(this).DpiScaleY;
        var rows = (InternalChildren.Count + columns - 1) / columns;
        for (var row = 1; row < rows; row++)
            drawing.DrawRectangle(FolderVisualStyle.Separator, null,
                new Rect(0, Math.Round((row * (cellHeight + Gap) - Gap / 2) / pixel) * pixel, ActualWidth, pixel));
    }
}
