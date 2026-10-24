using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Kage.Desktop;

// 浏览器和系统剪贴板属于平台边界；失败仅在对应链接旁反馈。
internal interface IAboutLinks
{
    void Open(string url);
    void Copy(string url);
}

internal sealed class WindowsAboutLinks : IAboutLinks
{
    public void Open(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    public void Copy(string url) => Clipboard.SetText(url);
}

internal sealed class AboutSection : StackPanel
{
    internal AboutSection(ReleaseHistory history, IAboutLinks? links = null)
    {
        links ??= new WindowsAboutLinks();
        Children.Add(new TextBlock { Text = "Kage 桌面工具", FontSize = 18, FontWeight = FontWeights.SemiBold });
        Children.Add(Paragraph("当前运行版本：" + history.RunningVersion + " · " + history.BuildLabel));
        Children.Add(Link("GitHub 仓库", ReleaseHistory.RepositoryUrl, links));
        Children.Add(Paragraph("关闭设置后继续在后台运行。请从托盘“退出”结束程序，内容文件夹会保留。"));
        Children.Add(new TextBlock { Text = "升级日志", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 8) });
        if (history.Notice != null) Children.Add(Paragraph(history.Notice));
        if (history.ReadError != null) Children.Add(Paragraph(history.ReadError));
        if (history.Unpublished != null) AddEntry(history.Unpublished, history, links);
        foreach (var entry in history.Releases) AddEntry(entry, history, links);
        Children.Add(Paragraph("仅收录已有可靠来源的版本记录。离线内容随安装包保留，不自动获取后续版本。"));
    }

    private void AddEntry(ReleaseEntry entry, ReleaseHistory history, IAboutLinks links)
    {
        var body = new StackPanel { Margin = new Thickness(6, 8, 0, 4) };
        if (!string.IsNullOrWhiteSpace(entry.Summary)) body.Children.Add(Paragraph(entry.Summary));
        AddCategory("新增", entry.Added);
        AddCategory("改进", entry.Improved);
        AddCategory("修复", entry.Fixed);
        AddCategory("已知问题", entry.KnownIssues);
        if (entry.ReleaseUrl != null) body.Children.Add(Link("查看该版本发布说明", entry.ReleaseUrl, links));
        if (entry.DetailsUrl != null) body.Children.Add(Link("详细记录", entry.DetailsUrl, links));
        var header = entry.Version + (entry.PublishedOn == null ? "" : " · " + entry.PublishedOn)
            + (entry.Version == history.CurrentVersion ? " · 当前版本" : "");
        Children.Add(new Expander { Header = new TextBlock { Text = header, TextWrapping = TextWrapping.Wrap }, Content = body,
            Tag = entry.Version, IsExpanded = entry.Version == history.DefaultExpanded, Margin = new Thickness(0, 4, 0, 12) });

        void AddCategory(string title, string[] lines)
        {
            if (lines.Length == 0) return;
            body.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 2) });
            body.Children.Add(Paragraph("• " + string.Join("\n\n• ", lines)));
        }
    }

    private static TextBox Paragraph(string text) => new()
    {
        Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0),
        Background = Brushes.Transparent, Padding = new Thickness(0), Margin = new Thickness(0, 4, 0, 10),
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
    };

    private static FrameworkElement Link(string title, string url, IAboutLinks links)
    {
        var row = new StackPanel { Margin = new Thickness(0, 2, 0, 10) };
        var actions = new WrapPanel();
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        row.Children.Add(actions);
        row.Children.Add(status);
        Add(title, () => { links.Open(url); status.Text = "已交给默认浏览器打开。"; }, "无法打开浏览器，请复制链接后手动访问");
        Add("复制链接", () => { links.Copy(url); status.Text = "链接已复制。"; }, "无法复制链接，请稍后重试");
        return row;

        void Add(string label, Action action, string failure)
        {
            var button = new Button { Content = label, ToolTip = url, Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 8, 4), HorizontalAlignment = HorizontalAlignment.Left };
            button.Click += (_, _) =>
            {
                try { action(); }
                catch (Exception error) when (error is not OutOfMemoryException) { status.Text = failure; }
            };
            actions.Children.Add(button);
        }
    }
}
