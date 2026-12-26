using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;
using Kage.Workspace;

namespace Kage.Desktop;

internal sealed partial class NotesWindow
{
    private readonly Button openRecycleBin = new() { Content = "回收站", Padding = new(3, 0, 3, 0), Margin = new(0, 0, 8, 0) };
    private readonly Button capacityButton = new() { Content = "便签占用 · 正在统计…", Height = 28, Margin = SectionInset, TabIndex = 8 };
    private readonly DispatcherTimer capacityTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(350) };
    private NoteCapacity? capacity;
    private string? capacityError;
    private string? cleanupError;
    private bool capacityReading;
    private bool cleanupPending;
    private bool capacityWarned;
    private Action? updateCapacityDetails;

    private void ConfigureNoteResources()
    {
        openRecycleBin.Click += async (_, _) =>
        {
            if (await TryLeaveAsync()) ShowRecycleBin();
            else RefocusFailedTitle();
        };
        capacityButton.Click += (_, _) => { if (!leaving) ShowCapacity(); };
        capacityTimer.Tick += async (_, _) => await RefreshCapacityAsync();
        AutomationProperties.SetLiveSetting(capacityButton, AutomationLiveSetting.Polite);
    }

    private Task RecycleAsync(Guid id) => NavigateAsync(() => workspace.RecycleNoteAsync(id), focusIndex: true);

    private void ShowRecycleBin()
    {
        var dialog = ResourceDialog("便签回收站", width: 500, height: 380);
        // 窗口 owner 与便签共享 Shell 视图，导致回收站也被固定。保留 ShowDialog 的模态约束。
        dialog.Owner = null;
        dialog.WindowStartupLocation = WindowStartupLocation.Manual;
        dialog.Left = Left + (ActualWidth - dialog.Width) / 2;
        dialog.Top = Top + (ActualHeight - dialog.Height) / 2;
        dialog.ShowInTaskbar = true;
        var panel = new DockPanel { Margin = new(14) };
        var commands = new WrapPanel { Margin = new(0, 0, 0, 8) };
        DockPanel.SetDock(commands, Dock.Top);
        panel.Children.Add(commands);
        var resultText = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 0) };
        AutomationProperties.SetLiveSetting(resultText, AutomationLiveSetting.Polite);
        DockPanel.SetDock(resultText, Dock.Bottom);
        panel.Children.Add(resultText);
        var list = new ListBox();
        AutomationProperties.SetName(list, "回收站便签列表");
        panel.Children.Add(list);
        dialog.Content = panel;
        dialog.ContentRendered += (_, _) => list.Focus();
        var restore = ResourceButton("恢复");
        var purge = ResourceButton("永久删除…");
        var clear = ResourceButton("清空回收站…");
        var retryCleanup = ResourceButton("重试清理");
        commands.Children.Add(restore);
        commands.Children.Add(purge);
        commands.Children.Add(clear);
        commands.Children.Add(retryCleanup);
        var working = false;
        list.SelectionChanged += (_, _) => UpdateCommands();
        restore.Click += async (_, _) =>
        {
            if (list.SelectedItem is not ListBoxItem { Tag: DesktopNote item } || working) return;
            working = true;
            UpdateCommands();
            try
            {
                await NavigateAsync(() => workspace.RestoreNoteAsync(item.Id));
                resultText.Text = navigationError ?? "已恢复便签。";
                Populate();
            }
            finally { working = false; UpdateCommands(); }
        };
        purge.Click += async (_, _) =>
        {
            if (list.SelectedItem is ListBoxItem { Tag: DesktopNote item })
                await PurgeAsync([item.Id], $"永久删除「{item.Title}」？");
        };
        clear.Click += async (_, _) => await PurgeAsync(workspace.Notes!.Recycled.Select(item => item.Id).ToArray(), "永久删除回收站中的所有便签？");
        retryCleanup.Click += async (_, _) =>
        {
            if (working) return;
            working = true;
            UpdateCommands();
            try
            {
                await FinishAsync(async () =>
                {
                    await CleanResourcesAsync();
                    resultText.Text = cleanupError ?? "已清理可安全释放的图片。";
                    return true;
                });
            }
            finally { working = false; UpdateCommands(); }
        };
        dialog.Closing += (_, e) => e.Cancel = working;
        Populate();
        InNoteDialog(() => ToolWindows.ShowModal(dialog));

        void Populate()
        {
            list.Items.Clear();
            foreach (var item in workspace.Notes!.Recycled)
            {
                var entry = new NoteRow(item.Id) { Tag = item };
                entry.Update(item.Title, item.Body);
                list.Items.Add(entry);
            }
            if (list.HasItems) list.SelectedIndex = 0;
            else if (resultText.Text.Length == 0) resultText.Text = "回收站为空。";
            UpdateCommands();
        }

        void UpdateCommands()
        {
            restore.IsEnabled = purge.IsEnabled = !working && list.SelectedItem != null;
            clear.IsEnabled = !working && list.HasItems;
            retryCleanup.Visibility = cleanupError == null ? Visibility.Collapsed : Visibility.Visible;
            retryCleanup.IsEnabled = !working;
        }

        async Task PurgeAsync(Guid[] ids, string question)
        {
            if (working || ids.Length == 0 || MessageBox.Show(dialog, question, "确认永久删除",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            working = true;
            UpdateCommands();
            try
            {
                OperationResult? result = null;
                await FinishAsync(async () =>
                {
                    result = await workspace.PurgeNotesAsync(ids);
                    if (!result.Succeeded) return false;
                    foreach (var id in ids)
                    {
                        if (editors.Remove(id, out var editor)) bodyHost.Children.Remove(editor.Box);
                    }
                    await CleanResourcesAsync();
                    return true;
                });
                resultText.Text = result == null ? "请先解决便签保存问题。"
                    : !result.Succeeded ? result.Message : cleanupError == null ? "已永久删除便签。"
                    : "永久删除已生效。" + Environment.NewLine + cleanupError;
                Populate();
            }
            finally { working = false; UpdateCommands(); }
        }
    }

    private async Task CleanResourcesAsync()
    {
        var result = await workspace.CleanNoteResourcesAsync(SessionImages());
        cleanupError = result.Succeeded ? null : result.Message;
        QueueCapacityRefresh();
    }

    private void QueueCapacityRefresh(bool cleanup = false)
    {
        if (closing) return;
        cleanupPending |= cleanup;
        capacityTimer.Start();
    }

    private NoteImage[] SessionImages() => editors.Values.SelectMany(editor => editor.Box.ProtectedImages).Distinct().ToArray();

    private async Task RefreshCapacityAsync()
    {
        capacityTimer.Stop();
        if (closing) return;
        if (leaving || Importing || capacityReading || !edits.Wait(0)) { QueueCapacityRefresh(); return; }
        capacityReading = true;
        var clean = cleanupPending;
        cleanupPending = false;
        UpdateCapacityDisplay();
        try
        {
            var session = SessionImages();
            if (clean)
            {
                var result = await workspace.CleanNoteResourcesAsync(session);
                cleanupError = result.Succeeded ? null : result.Message;
            }
            capacity = await workspace.ReadNoteCapacityAsync(session);
            capacityError = null;
        }
        catch (IOException error) { capacityError = error.Message; }
        finally
        {
            capacityReading = false;
            edits.Release();
            if (!closing) UpdateCapacityDisplay();
        }
        if (!closing && !capacityWarned && capacity is { Total: >= 1L << 30 })
        {
            capacityWarned = true;
            UpdateCapacityDisplay();
            UIElementAutomationPeer.FromElement(capacityButton)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    private void UpdateCapacityDisplay()
    {
        var value = capacity is { } usage ? FormatBytes(usage.Total) : "待统计";
        var suffix = capacityReading ? " · 统计中" : capacityError != null ? " · 未更新"
            : cleanupError != null ? " · 待清理" : capacityWarned && capacity is { Total: >= 1L << 30 } ? " · ≥ 1 GiB" : "";
        capacityButton.Content = $"便签占用 {value}{suffix}";
        capacityButton.ToolTip = capacityError ?? cleanupError ?? (capacityWarned
            ? "本次运行的便签占用已达到 1 GiB，可继续保存。" : "打开便签容量详情");
        updateCapacityDetails?.Invoke();
    }

    private void ShowCapacity()
    {
        if (updateCapacityDetails != null) return;
        var dialog = ResourceDialog("便签容量详情", width: 560, height: 500);
        var panel = new DockPanel { Margin = new(14) };
        var top = new StackPanel();
        DockPanel.SetDock(top, Dock.Top);
        panel.Children.Add(top);
        var commands = new WrapPanel { Margin = new(0, 0, 0, 8) };
        var open = ResourceButton("打开数据目录");
        var refresh = ResourceButton("刷新");
        var clean = ResourceButton("重试清理");
        commands.Children.Add(open);
        commands.Children.Add(refresh);
        commands.Children.Add(clean);
        top.Children.Add(commands);
        var total = new TextBlock { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        var messages = new TextBlock { Margin = new(0, 2, 0, 8), TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetLiveSetting(messages, AutomationLiveSetting.Polite);
        top.Children.Add(total);
        top.Children.Add(messages);
        var content = new StackPanel();
        panel.Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        dialog.Content = panel;
        refresh.Click += (_, _) => QueueCapacityRefresh();
        clean.Click += (_, _) => QueueCapacityRefresh(cleanup: true);
        open.Click += async (_, _) => await OpenNoteDirectoryAsync(dialog);
        var bars = new List<(string Name, TextBlock Label, ProgressBar Bar, Func<NoteCapacity, long> Bytes)>();
        AddBar("正常便签", usage => usage.Active);
        AddBar("回收站", usage => usage.Recycled);
        AddBar("会话历史", usage => usage.History);
        AddBar("其他数据", usage => usage.Other);

        void AddBar(string name, Func<NoteCapacity, long> bytes)
        {
            var label = new TextBlock { Text = name };
            var bar = new ProgressBar { Height = 7, Margin = new(0, 2, 0, 6), Maximum = 1 };
            AutomationProperties.SetName(bar, name + "占比");
            content.Children.Add(label);
            content.Children.Add(bar);
            bars.Add((name, label, bar, bytes));
        }
        content.Children.Add(new TextBlock { Text = "每条便签正文的内容限额", FontWeight = FontWeights.SemiBold, Margin = new(0, 10, 0, 4) });
        content.Children.Add(new TextBlock { Text = "重复放置的图片按每处计算。上方实际占用中的共享文件只计一次。", TextWrapping = TextWrapping.Wrap });
        foreach (var note in workspace.Notes!.Items)
        {
            var currentContent = editors.TryGetValue(note.Id, out var editor) ? editor.Accepted : new(note.Body, note.ImagePlacements ?? []);
            var bytes = currentContent.Images.Sum(entry => (long)entry.Image.Size);
            var unknown = currentContent.Images.Any(entry => entry.Image.Size == 0);
            var imagesLimit = FormatBytes(NoteContentLimits.TotalImageBytes);
            var use = unknown ? $"已知 {FormatBytes(bytes)} / {imagesLimit}，有图片大小未知"
                : $"{FormatBytes(bytes)} / {imagesLimit}（{bytes * 100.0 / NoteContentLimits.TotalImageBytes:0.##}%）";
            var name = new TextBlock { Text = note.Title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = note.Title };
            var size = new TextBlock
            {
                Text = $"图片 {use}\n字数 {NoteContentLimits.CountCharacters(currentContent.Text):N0} / {NoteContentLimits.Characters:N0} · 图片数 {currentContent.Images.Count} / {NoteContentLimits.ImageCount}",
                TextWrapping = TextWrapping.Wrap
            };
            var location = ResourceButton("打开资源目录");
            AutomationProperties.SetName(location, $"打开「{note.Title}」的资源目录");
            location.Click += async (_, _) => await OpenNoteDirectoryAsync(dialog);
            var row = new DockPanel { Margin = new(0, 8, 0, 4) };
            DockPanel.SetDock(location, Dock.Right);
            row.Children.Add(location);
            row.Children.Add(new StackPanel { Children = { name, size } });
            content.Children.Add(row);
        }
        updateCapacityDetails = Update;
        Update();
        QueueCapacityRefresh();
        try { InNoteDialog(() => ToolWindows.ShowModal(dialog)); }
        finally { updateCapacityDetails = null; }

        void Update()
        {
            total.Text = capacity is { } usage ? $"总实际占用 {FormatBytes(usage.Total)}" : "总实际占用待统计";
            messages.Text = string.Join(Environment.NewLine, new[]
            {
                capacityReading ? "正在统计…" : null,
                capacityError == null ? null : "统计未更新：" + capacityError,
                cleanupError,
                capacityWarned ? "本次运行的便签占用已达到 1 GiB，可继续保存。" : null
            }.Where(message => message != null));
            refresh.IsEnabled = !capacityReading;
            clean.IsEnabled = !capacityReading && cleanupError != null;
            foreach (var (name, label, bar, bytes) in bars)
            {
                label.Text = name + (capacity is { } value ? " · " + FormatBytes(bytes(value)) : " · 待统计");
                bar.Value = capacity is { Total: > 0 } measured ? (double)bytes(measured) / measured.Total : 0;
            }
        }
    }

    private async Task OpenNoteDirectoryAsync(Window owner)
    {
        var result = await workspace.LocateNoteDataAsync();
        try
        {
            if (!result.Succeeded) throw new IOException(result.Message);
            using var launched = Process.Start(new ProcessStartInfo(result.ActualPath!) { UseShellExecute = true, Verb = "opennewwindow" });
        }
        catch (Exception error) when (error is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            if (owner.IsVisible) MessageBox.Show(owner, error.Message, "打开便签目录失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private Window ResourceDialog(string title, int width, int height) => new()
    {
        Owner = this, Title = title, Width = width, Height = height, MinWidth = 390, MinHeight = 290,
        WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = BodyPaper, Foreground = Ink
    };

    private static Button ResourceButton(string label) => new()
    {
        Content = label, Padding = new(7, 3, 7, 3), Margin = new(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center
    };

    private static string FormatBytes(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.##} GiB"
        : bytes >= 1L << 20 ? $"{bytes / (double)(1L << 20):0.##} MiB"
        : bytes >= 1L << 10 ? $"{bytes / 1024.0:0.##} KiB" : $"{bytes} B";
}
