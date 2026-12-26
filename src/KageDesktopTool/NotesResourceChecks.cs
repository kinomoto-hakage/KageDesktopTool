using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Kage.Workspace;
using SkiaSharp;
using Forms = System.Windows.Forms;

namespace Kage.Desktop;

internal static class NotesResourceChecks
{
    internal static async Task VerifyAsync(DesktopCheckSession session, Runtime runtime, IDesktopWorkspace workspace,
        string notesFile, Action<string> log, Action<string> capture, bool migrate = false)
    {
        var panel = runtime.NotesPanel!;
        // 把隔离面板放在工作区右侧，给文件选择器和实际 Explorer 窗口留出空间。
        var initial = workspace.Snapshot.NotesLayout!.Panel!;
        var display = initial.Display;
        var x = display.X + display.Width - initial.Bounds.Width - (int)Math.Round(20 * display.Scale);
        var y = display.Y + (int)Math.Round(70 * display.Scale);
        var move = workspace.BeginNotesLayout(NotesLayoutGesture.Move)!;
        move.Update(x - initial.Bounds.X, y - initial.Bounds.Y, x + initial.Bounds.Width / 2, y + 10);
        Require((await workspace.CommitNotesLayoutAsync(move)).Succeeded, "工作区已保存隔离便签位置");
        runtime.NotesLayout!.Sync();
        panel.Activate();
        var clipboard = DesktopClipboardChecks.Capture();
        session.Defer(() =>
        {
            clipboard.Restore();
            log("已写回并实读核对原剪贴板。");
        });
        var original = Convert.FromBase64String(NotesImageChecks.Gif);
        var source = Path.Combine(session.DirectoryPath, "动画原文件.gif");
        File.WriteAllBytes(source, original);
        var first = workspace.Notes!.SelectedId;
        await Click(panel, panel.AddNote);
        await DesktopCheckSession.WaitAsync(() => workspace.Notes.SelectedId != first, "新建普通便签");
        var note = workspace.Notes.SelectedId;
        var editor = panel.Body;
        var files = new DataObject();
        files.SetData(DataFormats.FileDrop, new[] { source });
        Clipboard.SetDataObject(files, copy: true);
        await session.Input.KeyAsync(Target(panel, editor), 0x56, 0x11);
        await DesktopCheckSession.WaitAsync(() => workspace.Notes.Items[^1].ImagePlacements?.Count == 1, "真实粘贴并提交 GIF");
        var asset = workspace.Notes.Items[^1].ImagePlacements![0].Image;
        var area = Path.GetDirectoryName(notesFile)!;
        var assetFile = Directory.GetFiles(area).Single(file => file.EndsWith(asset.Digest, StringComparison.Ordinal));
        var saved = Path.Combine(session.DirectoryPath, "另存动画.gif");
        await NotesImageChecks.EnterImageDialogAsync(session, panel, saved, "另存图片", async () =>
            await PictureCommandAsync(await PictureAsync(editor), "另存为…"));
        await DesktopCheckSession.WaitAsync(() => File.Exists(saved), "真实文件选择器另存原格式");
        Require(File.ReadAllBytes(saved).SequenceEqual(original), "另存完全保留 GIF 字节");

        await PictureCommandAsync(await PictureAsync(editor), "移除图片");
        await DesktopCheckSession.WaitAsync(() => workspace.Notes.Items[^1].ImagePlacements == null, "移除一处图片并保存");
        Require(File.Exists(assetFile), "资源清理保留撤销所需的原图");
        await session.Input.KeyAsync(Target(panel, editor), 0x5A, 0x11);
        await DesktopCheckSession.WaitAsync(() => workspace.Notes.Items[^1].ImagePlacements?.Count == 1, "撤销移除恢复原引用");

        var activeRow = (ListBoxItem)panel.Index.Items[1];
        await Click(panel, activeRow);
        await session.Input.KeyAsync(Target(panel, activeRow), 0x2E);
        await DesktopCheckSession.WaitAsync(() => workspace.Notes.SelectedId == first
            && workspace.Notes.Recycled.SingleOrDefault()?.Id == note, "真实 Delete 回收当前便签并选中默认");
        var recycle = await OpenDialogAsync("回收站", "便签回收站");
        runtime.ShowSettings();
        Require(recycle.IsActive && runtime.Feedback.Entries.First().Summary.Contains("请先处理", StringComparison.Ordinal),
            "回收站待处理时优先返回原窗口");
        await Click(recycle, ButtonNamed(recycle, "恢复"));
        await DesktopCheckSession.WaitAsync(() => workspace.Notes.SelectedId == note && HasFeedback(recycle, "已恢复便签"), "通过回收站恢复");
        recycle.Close();
        Require(ReferenceEquals(panel.Body, editor) && editor.CanUndo, "同次运行恢复独立编辑器与撤销记录");

        File.Delete(assetFile);
        await Click(panel, (ListBoxItem)panel.Index.Items[0]);
        await DesktopCheckSession.WaitAsync(() => workspace.Notes.SelectedId == first, "切换后重查原图");
        await Click(panel, (ListBoxItem)panel.Index.Items[1]);
        await DesktopCheckSession.WaitAsync(() => workspace.Notes.SelectedId == note
            && Children<NotePicture>(editor).Any(picture => picture.Failed), "缺失图保留占位及上下文菜单");
        await NotesImageChecks.EnterImageDialogAsync(session, panel, source, "选择文件修复图片", async () =>
            await PictureCommandAsync(await PictureAsync(editor, allowFailed: true), "选择文件修复…"));
        await DesktopCheckSession.WaitAsync(() => workspace.Notes.Items[^1].ImagePlacements?.SingleOrDefault()?.Image.StorageId != Guid.Empty
            && workspace.Notes.Items[^1].ImagePlacements?.Count == 1, "重新选择文件修复单处图片");
        var repaired = workspace.Notes.Items[^1].ImagePlacements!.Single().Image;
        var repairedFile = Directory.GetFiles(area).Single(file => file.EndsWith(repaired.StorageId.ToString("N"), StringComparison.Ordinal));
        File.Delete(source);
        var fixedPicture = await PictureAsync(editor);
        await DesktopCheckSession.WaitAsync(() => fixedPicture.DisplayedFrame == 2
            && Children<Button>(fixedPicture).Any(button => Equals(button.Content, "播放")), "等待 GIF 最后一帧");
        await PictureCommandAsync(fixedPicture, "复制图片");
        await DesktopCheckSession.WaitAsync(() => panel.ImageImportStatus.StartsWith("已复制", StringComparison.Ordinal), "图片菜单提交系统剪贴板");

        await Click(panel, (ListBoxItem)panel.Index.Items[1]);
        await session.Input.KeyAsync(Target(panel, (ListBoxItem)panel.Index.Items[1]), 0x2E);
        await DesktopCheckSession.WaitAsync(() => workspace.Notes.Recycled.Count == 1, "已修复便签再次进入回收站");
        recycle = await OpenDialogAsync("回收站", "便签回收站");
        await Click(recycle, ButtonNamed(recycle, "永久删除…"));
        await ConfirmPurgeAsync(session, recycle);
        await DesktopCheckSession.WaitAsync(() => workspace.Notes.Recycled.Count == 0 && !File.Exists(repairedFile)
            && HasFeedback(recycle, "永久删除"), "确认并等待永久删除及专属资源清理");
        recycle.Close();
        if (migrate) await VerifyMigrationAsync();
        await ReceiveAsync("原图", $"{Convert.ToHexString(SHA256.HashData(original))};3;32x32");
        await ReceiveAsync("位图", "32x32;FF0000FF");

        var webp = Convert.FromBase64String(NotesImageChecks.WebP);
        var currentEditor = panel.Body;
        await Click(panel, currentEditor);
        Require(currentEditor.IsKeyboardFocusWithin, "WebP 粘贴前默认便签正文取得真实焦点");
        using (var payload = new MemoryStream(webp, writable: false))
        {
            var clipboardImage = new DataObject();
            clipboardImage.SetData("image/webp", payload, autoConvert: false);
            Clipboard.SetDataObject(clipboardImage, copy: true);
            await session.Input.KeyAsync(Target(panel, currentEditor), 0x56, 0x11);
            await DesktopCheckSession.WaitAsync(() => workspace.Notes.Items[0].ImagePlacements?.SingleOrDefault()?.Image.Info.Format == NoteImageFormat.WebP,
                "通过真实剪贴板在默认便签提交 WebP 动画");
        }
        Clipboard.Clear();
        var webpPicture = await PictureAsync(currentEditor);
        await DesktopCheckSession.WaitAsync(() => webpPicture.DisplayedFrame == 2
            && Children<Button>(webpPicture).Any(button => Equals(button.Content, "播放")), "等待 WebP 最后一帧");
        await PictureCommandAsync(webpPicture, "复制图片");
        await DesktopCheckSession.WaitAsync(() => Clipboard.ContainsData("image/webp")
            && panel.ImageImportStatus.StartsWith("已复制", StringComparison.Ordinal), "WebP 原图和静态画面已提交系统剪贴板");
        await ReceiveAsync("WebP原图", $"{Convert.ToHexString(SHA256.HashData(webp))};3;32x32");
        await ReceiveAsync("WebP位图", "32x32;FF0000FF");

        var divider = workspace.BeginNotesLayout(NotesLayoutGesture.Divider)!;
        divider.SetListWidth(NotesLayoutMetrics.ListMinimum);
        Require((await workspace.CommitNotesLayoutAsync(divider)).Succeeded, "收窄隔离便签列表");
        var resize = workspace.BeginNotesLayout(NotesLayoutGesture.Resize, ResizeEdges.Right | ResizeEdges.Bottom)!;
        resize.Update(-resize.Preview.Bounds.Width, -resize.Preview.Bounds.Height);
        Require((await workspace.CommitNotesLayoutAsync(resize)).Succeeded, "隔离便签调整至完整最小尺寸");
        runtime.NotesLayout.Sync();
        await DesktopCheckSession.WaitAsync(() => Children<Button>(panel).Any(button => button.Content is string label
            && label.StartsWith("便签占用 ", StringComparison.Ordinal) && !label.Contains("统计")), "最小尺寸容量状态可见");
        capture("最小尺寸便签资源状态.png");
        var details = await OpenDialogAsync("便签占用 ", "便签容量详情");
        var refresh = ButtonNamed(details, "刷新");
        await Click(details, refresh);
        await DesktopCheckSession.WaitAsync(() => refresh.IsEnabled, "容量详情手动刷新完成");
        DesktopCheckSession.CaptureWindow(Path.Combine(DesktopCheckSession.EvidenceFor("notes-resources"), "容量详情.png"), details,
            [ButtonNamed(details, "打开数据目录"), ButtonNamed(details, "打开资源目录"), refresh]);
        await VerifyDirectoryAsync("打开数据目录");
        await VerifyDirectoryAsync("打开资源目录");
        details.Close();
        log("通过：最小尺寸保存状态与容量入口共存，容量详情可刷新并打开实际数据目录。");

        DesktopInputTarget Target(Window window, FrameworkElement element) => DesktopInputTarget.For(null, window, element);
        Task Click(Window window, FrameworkElement element) => session.Input.ClickAsync(Target(window, element));

        async Task VerifyMigrationAsync()
        {
            var current = panel.Body;
            current.Text = string.Join("\r\n", Enumerable.Range(1, 48).Select(line => $"正文第 {line} 行"));
            await Click(panel, current);
            await session.Input.KeyAsync(Target(panel, current), 0x23, 0x11);
            await DesktopCheckSession.WaitAsync(() => current.IsKeyboardFocusWithin && current.VerticalOffset > 0,
                "迁移夹具的真实正文焦点及滚动");
            var previous = current.Text;
            await session.Input.KeyAsync(Target(panel, current), 0x31);
            await DesktopCheckSession.WaitAsync(() => current.Text != previous && current.CanUndo, "记录迁移前真实编辑与撤销");
            var draft = current.Text;
            var caret = current.CaretIndex;
            var offset = current.VerticalOffset;
            Require(draft != previous && offset > 0 && current.CanUndo, "迁移前记录真实编辑、光标、滚动和撤销历史");
            runtime.ShowSettings();
            var settings = Application.Current.Windows.OfType<SettingsWindow>().Single();
            settings.Topmost = true;
            await Click(settings, Children<ListBoxItem>(settings).Single(item => Equals(item.Content, "存储")));
            settings.RootInput.Text = Path.Combine(session.DirectoryPath, "新的存储根");
            await Click(settings, settings.MigrateButton);
            await DesktopCheckSession.WaitAsync(() => settings.PendingMigration != null, "存储设置提交整体迁移");
            var result = await settings.PendingMigration!;
            Require(result?.Succeeded == true && workspace.Snapshot.Root == settings.RootInput.Text, result?.Message ?? "存储迁移未完成");
            var newArea = await workspace.LocateNoteDataAsync();
            Require(newArea.Succeeded && !Directory.Exists(area) && workspace.Notes!.SelectedId == first
                && workspace.Notes.Items.Single().Body == draft, "新根已提交，旧便签副本清理，当前正文及身份一致");
            area = newArea.ActualPath!;
            settings.Close();
            panel.Activate();
            Require(ReferenceEquals(panel.Body, current) && current.CaretIndex == caret && Math.Abs(current.VerticalOffset - offset) < 1,
                "迁移保留原编辑器、光标及滚动");
            await session.Input.KeyAsync(Target(panel, current), 0x5A, 0x11);
            Require(current.Text == previous, "迁移后真实 Ctrl+Z 撤销");
            await session.Input.KeyAsync(Target(panel, current), 0x59, 0x11);
            Require(current.Text == draft, "迁移后真实 Ctrl+Y 重做");
            log("通过：从存储设置提交整体迁移并验证同次编辑现场。");
        }

        async Task<NotePicture> PictureAsync(NoteBodyEditor body, bool allowFailed = false)
        {
            NotePicture? current = null;
            await DesktopCheckSession.WaitAsync(() =>
            {
                current = Children<NotePicture>(body).FirstOrDefault(picture => allowFailed
                    ? picture.Failed : Children<Image>(picture).Any(image => image.Source != null));
                return current != null;
            }, "便签图片控件已加载到真实视口");
            return current!;
        }

        async Task PictureCommandAsync(NotePicture picture, string command)
        {
            await session.Input.RightClickAsync(Target(panel, picture));
            var menu = picture.ContextMenu!;
            await DesktopCheckSession.WaitAsync(() => menu.IsOpen, "图片右键菜单可见");
            var item = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, command));
            await session.Input.ClickAsync(new DesktopInputTarget(panel.Dispatcher, command,
                () => Task.FromResult(Hit()), Hit));

            Point Hit()
            {
                var point = item.PointToScreen(new Point(item.ActualWidth / 2, item.ActualHeight / 2));
                if (!menu.IsOpen || PresentationSource.FromVisual(item) is not HwndSource source
                    || WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)point.X, Y = (int)point.Y }) != source.Handle)
                    throw new IOException("图片菜单项未命中。");
                return point;
            }
        }

        async Task<Window> OpenDialogAsync(string buttonLabel, string title)
        {
            var button = ButtonStartingWith(panel, buttonLabel);
            var click = Click(panel, button);
            Window? opened = null;
            await DesktopCheckSession.WaitAsync(() =>
            {
                opened = Application.Current.Windows.OfType<Window>().SingleOrDefault(window => window.Title == title && window.IsVisible);
                return opened != null;
            }, title + "已打开");
            await click;
            return opened!;
        }

        async Task ReceiveAsync(string kind, string expected)
        {
            var report = Path.Combine(DesktopCheckSession.EvidenceFor("notes-resources"), $"剪贴板-{kind}.txt");
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add("--notes-clipboard-receiver-check");
            start.ArgumentList.Add(kind);
            start.ArgumentList.Add(report);
            using var child = Process.Start(start) ?? throw new IOException("无法启动剪贴板接收进程。");
            log($"接收进程 {kind}；PID={child.Id}；启动={child.StartTime:O}；EXE={start.FileName}");
            await child.WaitForExitAsync();
            log($"接收进程 {kind}；退出码={child.ExitCode}");
            Require(child.ExitCode == 0 && File.Exists(report) && File.ReadAllText(report) == expected,
                $"独立{kind}接收进程通过系统剪贴板读取预期载荷。");
        }

        async Task VerifyDirectoryAsync(string button)
        {
            var before = new HashSet<IntPtr>();
            // Explorer 可能将预建的隐藏窗口用于新目录。只把已显示的窗口视为已有浏览窗口。
            EnumWindows((handle, _) =>
            {
                if (WindowsDesktop.IsWindowVisible(handle)) before.Add(handle);
                return true;
            }, IntPtr.Zero);
            session.Defer(CloseOpenedDirectory);
            await Click(details, ButtonNamed(details, button));
            await DesktopCheckSession.WaitAsync(() => FileMoveChecks.ExplorerWindow(area) != IntPtr.Zero, button + "打开隔离便签实际路径");
            var opened = FileMoveChecks.ExplorerWindow(area);
            Require(!before.Contains(opened), button + $"打开预期 Explorer 路径，HWND={opened}");
            await CloseOpenedDirectory();
            details.Activate();

            async Task CloseOpenedDirectory()
            {
                var window = FileMoveChecks.ExplorerWindow(area);
                if (window == IntPtr.Zero) return;
                if (before.Contains(window) || !PostMessage(window, 0x10, IntPtr.Zero, IntPtr.Zero))
                    throw new IOException("无法安全关闭检查打开的 Explorer 窗口。");
                await DesktopCheckSession.WaitAsync(() => !WindowsDesktop.IsWindowVisible(window), "确认隔离 Explorer 窗口已关闭");
            }
        }

        void Require(bool condition, string description)
        {
            if (!condition) throw new InvalidOperationException(description);
            log("通过：" + description);
        }
    }

    internal static int ReceiveClipboard(string kind, string report)
    {
        try
        {
            switch (kind)
            {
                case "原图":
                    using (var bytes = Clipboard.GetDataObject()?.GetData("image/gif", false) as Stream
                        ?? throw new IOException("接收方未得到 GIF 数据流。"))
                    using (var gif = System.Drawing.Image.FromStream(bytes, validateImageData: true, useEmbeddedColorManagement: false))
                    {
                        var count = gif.GetFrameCount(FrameDimension.Time);
                        using var frame = new System.Drawing.Bitmap(gif);
                        if (frame.GetPixel(0, 0).ToArgb() != unchecked((int)0xFFFF0000)) throw new IOException("GIF 首帧颜色不符。");
                        bytes.Position = 0;
                        File.WriteAllText(report, $"{Convert.ToHexString(SHA256.HashData(bytes))};{count};{gif.Width}x{gif.Height}");
                    }
                    break;
                case "WebP原图":
                    using (var stream = Clipboard.GetDataObject()?.GetData("image/webp", false) as Stream
                        ?? throw new IOException("接收方未得到 WebP 数据流。"))
                    using (var data = new MemoryStream())
                    {
                        stream.CopyTo(data);
                        var encoded = data.ToArray();
                        using var bytes = SKData.CreateCopy(encoded);
                        using var codec = SKCodec.Create(bytes) ?? throw new IOException("接收方无法打开 WebP 动画。");
                        File.WriteAllText(report, $"{Convert.ToHexString(SHA256.HashData(encoded))};{codec.FrameCount};{codec.Info.Width}x{codec.Info.Height}");
                    }
                    break;
                case "位图":
                case "WebP位图":
                    using (var image = Forms.Clipboard.GetImage() ?? throw new IOException("只读取标准位图的接收方未得到图像。"))
                    using (var bitmap = new System.Drawing.Bitmap(image))
                        File.WriteAllText(report, $"{bitmap.Width}x{bitmap.Height};{bitmap.GetPixel(0, 0).ToArgb():X8}");
                    break;
                default:
                    throw new ArgumentException("未知的剪贴板接收模式。");
            }
            return 0;
        }
        catch (Exception error)
        {
            File.WriteAllText(report, error.ToString());
            return 1;
        }
    }

    private static async Task ConfirmPurgeAsync(DesktopCheckSession session, Window owner)
    {
        var handle = new WindowInteropHelper(owner).Handle;
        IntPtr prompt = IntPtr.Zero, yes = IntPtr.Zero;
        await DesktopCheckSession.WaitAsync(() =>
        {
            prompt = WindowsDesktop.GetForegroundWindow();
            if (prompt == IntPtr.Zero || GetWindow(prompt, 4) != handle) return false;
            yes = GetDlgItem(prompt, 6);
            return yes != IntPtr.Zero;
        }, "永久删除的二次确认出现");
        await session.Input.ClickAsync(new DesktopInputTarget(owner.Dispatcher, "确认永久删除", () => Task.FromResult(Hit()), Hit));

        Point Hit()
        {
            if (WindowsDesktop.GetForegroundWindow() != prompt || GetWindow(prompt, 4) != handle
                || !WindowsDesktop.GetWindowRect(yes, out var rect)) throw new IOException("确认窗口失去前台或归属。");
            return new((rect.Left + rect.Right) / 2, (rect.Top + rect.Bottom) / 2);
        }
    }

    internal static Button ButtonNamed(Window window, string name) => Children<Button>(window).Single(button => Equals(button.Content, name));
    internal static Button ButtonStartingWith(Window window, string prefix) => Children<Button>(window)
        .Single(button => button.Content is string label && label.StartsWith(prefix, StringComparison.Ordinal));
    private static bool HasFeedback(Window window, string text) => Children<TextBlock>(window).Any(label => label.Text.Contains(text, StringComparison.Ordinal));

    private static IEnumerable<T> Children<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match) yield return match;
            foreach (var descendant in Children<T>(child)) yield return descendant;
        }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] private static extern IntPtr GetDlgItem(IntPtr dialog, int id);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr parameter);
    private delegate bool EnumWindowsCallback(IntPtr window, IntPtr parameter);
}
