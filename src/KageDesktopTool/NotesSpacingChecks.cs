using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Kage.Workspace;

namespace Kage.Desktop;

internal static class NotesSpacingChecks
{
    // 独立排版同一套便签控件，不改变当前窗口、系统缩放或用户输入。
    internal static void Measure(IDesktopWorkspace workspace, NotesDesktopLayout layout, Action<bool, string> require)
    {
        var panel = new NotesWindow(workspace);
        try
        {
            panel.EnableDesktopLayout(layout);
            var root = (Border)panel.Content;
            panel.Content = null;
            root.UseLayoutRounding = true;
            foreach (var scale in new[] { 1, 1.25, 1.5, 2 })
            {
                VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
                foreach (var (width, height, list) in new[] { (720, 500, 226), (720, 500, 310), (470, 320, 160) })
                {
                    var placement = new NotesPlacement(new(0, 0, (int)(width * scale), (int)(height * scale)),
                        new(0, 0, 1920, 1080, scale), width, height, list);
                    panel.ShowLayoutState(new(true, NotesSide.Right, placement, null));
                    var size = new Size(width, height);
                    root.Measure(size);
                    root.Arrange(new Rect(size));
                    root.UpdateLayout();
                    Check(panel, root);
                    require(VisualTreeHelper.GetDpi(panel.TitleBar).DpiScaleX == scale
                        && Math.Abs(panel.Index.ActualWidth - list) * scale <= 1.01,
                        $"离屏便签区留白与对齐：{width}×{height}，列表 {list} DIP，{scale:P0}");
                }
            }
        }
        finally { panel.CloseForDisposal(); }
    }

    internal static void Check(NotesWindow panel, Border? frame = null)
    {
        frame ??= (Border)panel.Content;
        frame.UpdateLayout();
        var root = panel.TitleBar;
        var scale = VisualTreeHelper.GetDpi(root).DpiScaleX;
        Rect Bounds(FrameworkElement item) => item.TransformToVisual(root).TransformBounds(new Rect(item.RenderSize));
        void Gap(string label, double actual, double expected)
        {
            if (!double.IsFinite(actual) || Math.Abs(actual - expected) * scale > 1.01)
                throw new IOException($"{label}应为 {expected} DIP，实测 {actual:F2} DIP，缩放 {scale:P0}。");
        }
        void Reachable(FrameworkElement item, string label)
        {
            var point = item.TranslatePoint(new Point(item.ActualWidth / 2, item.ActualHeight / 2), frame);
            var hit = panel.Content == frame ? frame.InputHitTest(point) as DependencyObject : OffscreenHit(frame, point);
            var current = hit;
            while (current != null && current != item)
                current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);
            if (item.ActualWidth <= 0 || item.ActualHeight <= 0 || !item.IsEnabled || current != item)
                throw new IOException($"便签区操作被遮挡或没有可用空间：{label}，缩放 {scale:P0}，实际命中 {hit?.GetType().Name ?? "空"}。");
        }

        var caption = Bounds((FrameworkElement)panel.MoveSurface.Child);
        var side = Bounds(panel.SideButton);
        var pin = Bounds(panel.PinButton);
        Gap("标题栏左侧", caption.Left, 12);
        Gap("标题栏右侧", root.ActualWidth - pin.Right, 12);
        Gap("标题栏上方", pin.Top, 8);
        Gap("标题栏下方", root.ActualHeight - root.BorderThickness.Bottom - pin.Bottom, 8);
        Gap("标题栏按钮间距", pin.Left - side.Right, 8);
        Reachable(panel.SideButton, "切换收纳侧");
        Reachable(panel.PinButton, "固定或收纳");

        var buttons = StyleDialogChecks.Descendants<Button>(frame);
        var recycleButton = buttons.Single(button => Equals(button.Content, "回收站"));
        var capacityButton = buttons.Single(button => button.Content is string text && text.StartsWith("便签占用", StringComparison.Ordinal));
        var recycle = Bounds(recycleButton);
        var capacity = Bounds(capacityButton);
        var listLabel = StyleDialogChecks.Descendants<TextBlock>(frame).Single(block => block.Text == "便签列表");
        var add = Bounds(panel.AddNote);
        var index = Bounds(panel.Index);
        var divider = Bounds(panel.ListDivider);
        var bottom = Bounds((FrameworkElement)frame.Child).Bottom;
        Gap("分隔线拖动范围", divider.Width, 12);
        Reachable(panel.ListDivider, "分隔线");
        Reachable(panel.AddNote, "新建便签");
        Reachable(recycleButton, "回收站");
        Reachable(capacityButton, "容量详情");
        Gap("列表工具栏左侧", Bounds(listLabel).Left, 12);
        Gap("列表工具栏右侧", divider.Left - add.Right, 12);
        Gap("列表工具栏上方", add.Top - root.ActualHeight, 8);
        Gap("列表工具栏下方", index.Top - add.Bottom, 8);
        Gap("列表按钮间距", add.Left - recycle.Right, 8);
        Gap("容量入口左侧", capacity.Left, 12);
        Gap("容量入口右侧", divider.Left - capacity.Right, 12);
        Gap("容量入口上方", capacity.Top - index.Bottom, 8);
        Gap("容量入口下方", bottom - capacity.Bottom, 8);
        var selected = (ListBoxItem)panel.Index.SelectedItem;
        var row = Bounds(selected);
        var content = Bounds((FrameworkElement)selected.Content);
        Gap("选中条目左侧", content.Left, 12);
        Gap("选中条目右侧", row.Right - content.Right, 12);
        Gap("列表右侧", divider.Left - index.Right, 0);
        Gap("选中条目上方", content.Top - row.Top, 8);
        Gap("选中条目下方", row.Bottom - 1 - content.Bottom, 8);

        var line = StyleDialogChecks.Descendants<Border>(panel.ListDivider).Single();
        var left = Bounds(line).Left + line.BorderThickness.Left;
        FrameworkElement titleControl = panel.TitleEditor.Visibility == Visibility.Visible ? panel.TitleEditor : panel.TitleDisplay;
        var title = Bounds(titleControl);
        Reachable(titleControl, "重命名");
        var image = Bounds(panel.ImportImagesButton);
        var editor = Bounds(panel.Body);
        Gap("便签标题左侧", title.Left - left, 12);
        Gap("便签标题右侧", root.ActualWidth - title.Right, 12);
        Gap("便签标题上方", title.Top - root.ActualHeight, 8);
        if (panel.TitleDisplay.Visibility == Visibility.Visible)
        {
            var heading = Bounds((FrameworkElement)panel.TitleDisplay.Content);
            Gap("标题文字左侧", heading.Left - left, 12);
            Gap("标题文字右侧", root.ActualWidth - heading.Right, 12);
            Gap("标题与图片工具栏", image.Top - title.Bottom, 8);
        }
        Gap("图片工具栏左侧", image.Left - left, 12);
        Gap("图片工具栏右侧", root.ActualWidth - Bounds((FrameworkElement)panel.ImportImagesButton.Parent).Right, 12);
        Reachable(panel.ImportImagesButton, "导入图片");
        Gap("图片工具栏下方", editor.Top - image.Bottom, 8);
        var viewport = Bounds(StyleDialogChecks.Descendants<ScrollContentPresenter>(panel.Body).Single());
        if (viewport.Width <= 0 || viewport.Height < 28) throw new IOException("正文视口不足一行。");
        var bar = StyleDialogChecks.Descendants<System.Windows.Controls.Primitives.ScrollBar>(panel.Body)
            .SingleOrDefault(item => item.Orientation == Orientation.Vertical && item.Visibility == Visibility.Visible);
        Gap("正文左侧", viewport.Left - left, 12);
        Gap("正文右侧", (bar == null ? root.ActualWidth : Bounds(bar).Left) - viewport.Right, 12);
        Gap("正文上方", viewport.Top - editor.Top, 8);
        Gap("正文下方", editor.Bottom - viewport.Bottom, 8);
        var status = Bounds(panel.StatusDisplay);
        var retry = Bounds(panel.RetrySave);
        var failed = panel.RetrySave.Visibility == Visibility.Visible;
        if (status.Width < 48) throw new IOException("底栏不足以显示保存结果。");
        Gap("保存状态左侧", status.Left - left, 12);
        Gap("保存状态右侧", root.ActualWidth - (failed ? retry : status).Right, 12);
        Gap("保存状态上方", status.Top - editor.Bottom - 1, 8);
        Gap("保存状态下方", bottom - status.Bottom, 8);
        if (failed)
        {
            Gap("保存状态与重试间距", retry.Left - status.Right, 8);
            Reachable(panel.RetrySave, "重试保存");
        }
    }

    // 离屏视觉树没有输入源。排除隐藏和不接收输入的分支，避免折叠的改名框仍以旧绘图遮住标题。
    private static DependencyObject? OffscreenHit(Border frame, Point point)
    {
        DependencyObject? hit = null;
        VisualTreeHelper.HitTest(frame,
            node => node is UIElement { Visibility: not Visibility.Visible } or UIElement { IsHitTestVisible: false }
                ? HitTestFilterBehavior.ContinueSkipSelfAndChildren : HitTestFilterBehavior.Continue,
            result =>
            {
                hit = result.VisualHit;
                return HitTestResultBehavior.Stop;
            }, new PointHitTestParameters(point));
        return hit;
    }
}
