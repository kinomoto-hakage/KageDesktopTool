using System.Globalization;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Kage.Workspace;

namespace Kage.Desktop;

// 按用户可见字符排版；省略时保留完整 ToolTip，不旋转字形或拆开组合字符。
internal sealed class HeaderName : FrameworkElement
{
    private string text = "";
    private NameOrientation orientation;
    private bool alignTop;
    private NativeViewMetrics? metrics;
    private Brush foreground = Brushes.White;
    private readonly ToolTip fullName = new() { Placement = PlacementMode.Bottom };
    internal HeaderName()
    {
        ToolTip = fullName;
        GotKeyboardFocus += (_, _) => { fullName.PlacementTarget = this; fullName.IsOpen = true; };
        LostKeyboardFocus += (_, _) => fullName.IsOpen = false;
    }
    internal void Set(string value, NameOrientation direction, bool side, NativeViewMetrics font, Brush brush)
    {
        metrics = font; foreground = brush;
        text = value; orientation = direction; alignTop = side; fullName.Content = value;
        InvalidateVisual();
    }

    private FormattedText Format(string value) => new(value, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface(new FontFamily(metrics?.FontFamily ?? SystemFonts.IconFontFamily.Source), metrics?.Italic == true ? FontStyles.Italic : FontStyles.Normal,
            FontWeights.Normal, FontStretches.Normal), metrics?.FontSize ?? SystemFonts.IconFontSize, foreground, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    internal bool Fits(double width, double height)
    {
        if (orientation == NameOrientation.Horizontal)
        {
            var line = Format(text);
            return line.WidthIncludingTrailingWhitespace <= width && line.Height <= height;
        }
        var iterator = StringInfo.GetTextElementEnumerator(text);
        var count = 0;
        while (iterator.MoveNext())
        {
            if (Format(iterator.GetTextElement()).Width > width) return false;
            count++;
        }
        return count * Format("国").Height <= height;
    }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        drawing.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var elements = new List<string>();
        var iterator = StringInfo.GetTextElementEnumerator(text);
        while (iterator.MoveNext()) elements.Add(iterator.GetTextElement());
        drawing.PushClip(new RectangleGeometry(new Rect(RenderSize)));
        if (orientation == NameOrientation.Horizontal)
        {
            var value = text;
            while (elements.Count > 0 && Format(value).Width > ActualWidth)
            { elements.RemoveAt(elements.Count - 1); value = string.Concat(elements) + "…"; }
            var line = Format(value);
            Draw(line, new Point(0, alignTop ? 0 : System.Math.Max(0, (ActualHeight - line.Height) / 2)));
        }
        else
        {
            var lineHeight = Format("国").Height;
            var capacity = (int)(ActualHeight / lineHeight);
            for (var i = 0; i < System.Math.Min(capacity, elements.Count); i++)
            {
                var glyph = Format(i == capacity - 1 && elements.Count > capacity ? "…" : elements[i]);
                Draw(glyph, new Point(System.Math.Max(0, (ActualWidth - glyph.Width) / 2), i * lineHeight));
            }
        }
        drawing.Pop();
        void Draw(FormattedText value, Point point)
        {
            if (!SystemParameters.HighContrast)
            {
                value.SetForegroundBrush(foreground == Brushes.Black ? Brushes.White : Brushes.Black);
                drawing.PushOpacity(.6);
                drawing.DrawText(value, point + new Vector(.6, .6));
                drawing.Pop();
                value.SetForegroundBrush(foreground);
            }
            drawing.DrawText(value, point);
        }
    }
}
