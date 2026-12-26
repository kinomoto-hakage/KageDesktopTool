using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kage.Workspace;

namespace Kage.Desktop;

internal static class NotesImageChecks
{
    // Pillow 生成的 32×32 红／绿／蓝三帧夹具、静态 AVIF 和双尺寸 ICO。
    internal const string Gif = "R0lGODlhIAAgAIEAAP8AAAAAAAAAAAAAACH/C05FVFNDQVBFMi4wAwEBAAAh+QQAFgAAACwAAAAAIAAgAAAINQABCBxIsKDBgwgTKlzIsKHDhxAjSpxIsaLFixgzatzIsaPHjyBDihxJsqTJkyhTqlzJUmRAACH5BAEiAAEALAAAAAAgACAAgQD/AAAAAAAAAAAAAAg1AAEIHEiwoMGDCBMqXMiwocOHECNKnEixosWLGDNq3Mixo8ePIEOKHEmypMmTKFOqXMlSZEAAIfkEASQAAQAsAAAAACAAIACBAAD/AAAAAAAAAAAACDUAAQgcSLCgwYMIEypcyLChw4cQI0qcSLGixYsYM2rcyLGjx48gQ4ocSbKkyZMoU6pcyVJkQAA7";
    internal const string WebP = "UklGRrQAAABXRUJQVlA4WAoAAAACAAAAHwAAHwAAQU5JTQYAAAAAAAAAAgBBTk1GKAAAAAAAAAAAAB8AAB8AANwAAAJWUDhMDwAAAC8fwAcABxD9j/4HIqL/AQBBTk1GKAAAAAAAAAAAAB8AAB8AAFQBAABWUDhMDwAAAC8fwAcAB9D/iP4HIqL/AQBBTk1GKAAAAAAAAAAAAB8AAB8AAGgBAABWUDhMDwAAAC8fwAcABxDR//4HIqL/AQA=";
    private const string Avif = "AAAAIGZ0eXBhdmlmAAAAAGF2aWZtaWYxbWlhZk1BMUIAAADrbWV0YQAAAAAAAAAhaGRscgAAAAAAAAAAcGljdAAAAAAAAAAAAAAAAAAAAAAOcGl0bQAAAAAAAQAAAB5pbG9jAAAAAEQAAAEAAQAAAAEAAAETAAAAKgAAAChpaW5mAAAAAAABAAAAGmluZmUCAAAAAAEAAGF2MDFDb2xvcgAAAABqaXBycAAAAEtpcGNvAAAAFGlzcGUAAAAAAAAAIAAAACAAAAAQcGl4aQAAAAADCAgIAAAADGF2MUOBAAwAAAAAE2NvbHJuY2x4AAEADQAGgAAAABdpcG1hAAAAAAAAAAEAAQQBAoMEAAAAMm1kYXQSAAoJGBE/9ogIaDQgMhsUx4eGZQIIIJ5QAAAARdWbC673FksXnw5ij20=";
    private const string Ico = "AAABAAIAEBAAAAAAIABaAAAAJgAAACAgAAAAACAAbgAAAIAAAACJUE5HDQoaCgAAAA1JSERSAAAAEAAAABAIAgAAAJCRaDYAAAAhSURBVHicY/zPQBpgIlE9w6gGYgATUaqQwKgGYgDJoQQAQC4BH1Q8SwkAAAAASUVORK5CYIKJUE5HDQoaCgAAAA1JSERSAAAAIAAAACAIAgAAAPwY7aMAAAA1SURBVHic7dCxDQAwDMOwtP//3J6gKRt5gA3ovNl1l/fHQZIoSZQkShIliZJESaIkUZJoygejxAE/BhICGwAAAABJRU5ErkJggg==";
    private const string Apng = "iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAIAAABLbSncAAAACGFjVEwAAAACAAAAAh2D8lwAAAAaZmNUTAAAAAAAAAAIAAAACAAAAAAAAAAAAAEACgAA8k66YgAAABJJREFUeJxj/M+AHTDhEB+kEgDNQQEP6EHibwAAABpmY1RMAAAAAQAAAAgAAAAIAAAAAAAAAAAAAQAKAABpPVC2AAAAF2ZkQVQAAAACeJxjZPjPgBUwYRcerBIAzEIBD4VMhLYAAAAASUVORK5CYII=";

    internal static async Task VerifyAsync(DesktopCheckSession session, Runtime runtime, IDesktopWorkspace workspace, string notesFile,
        Action<string> log, Action<string> capture)
    {
        var panel = runtime.NotesPanel!;
        var id = workspace.Notes!.SelectedId;
        var oldClipboard = Clipboard.GetDataObject();
        session.Defer(() =>
        {
            if (oldClipboard == null) Clipboard.Clear();
            else Clipboard.SetDataObject(oldClipboard, copy: true);
            log("原剪贴板已恢复。");
        });
        var png = Encode(new PngBitmapEncoder(), 140, 640);
        var files = new (string Name, NoteImageFormat? Format, byte[] Bytes)[]
        {
            ("01.png", NoteImageFormat.Png, png),
            ("02.tiff", null, Encode(new TiffBitmapEncoder())),
            ("03.jpg", NoteImageFormat.Jpeg, Encode(new JpegBitmapEncoder())),
            ("04.bmp", NoteImageFormat.Bmp, Encode(new BmpBitmapEncoder())),
            ("05.gif", NoteImageFormat.Gif, Convert.FromBase64String(Gif)),
            ("06.webp", NoteImageFormat.WebP, Convert.FromBase64String(WebP)),
            ("07.ico", NoteImageFormat.Ico, Convert.FromBase64String(Ico)),
            ("08.avif", NoteImageFormat.Avif, Convert.FromBase64String(Avif))
        };
        var paths = files.Select(item => Save(item.Name, item.Bytes)).ToArray();
        var elapsed = Stopwatch.StartNew();
        await Task.Run(() => CheckLimits(log), CancellationToken.None);
        log($"像素和动画边界夹具总耗时 {elapsed.Elapsed.TotalSeconds:F2} 秒。");

        var body = panel.Body;
        await session.Input.ClickAsync(Target(body));
        await Key(0x31);
        await DesktopCheckSession.WaitAsync(() => workspace.Notes.Items[0].Body == "1", "保存图前文字");
        using (File.Open(notesFile, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            PutFiles(paths);
            await Key(0x56, 0x11);
            await DesktopCheckSession.WaitAsync(() => panel.ImageImportStatus.Contains("已插入 7/8"), $"七种格式和一项拒绝：{panel.ImageImportStatus}");
            Require(body.ContentSnapshot.Images.Select(item => item.Image.Info.Format).SequenceEqual(files.Where(item => item.Format != null).Select(item => item.Format!.Value)),
                "批次按输入顺序保留图片并跳过 TIFF");
            foreach (var path in paths) File.Delete(path);
            await DesktopCheckSession.WaitAsync(() => panel.SaveStatus.StartsWith("保存失败"), "原图到手后正文替换仍受真实文件占用保护");
            Require(!await panel.TryHideAsync() && workspace.Notes.Items[0].ImagePlacements == null, "失败保持编辑现场及上次完整版本");
        }
        await session.Input.ClickAsync(Target(panel.RetrySave));
        await DesktopCheckSession.WaitAsync(() => panel.SaveStatus == "已保存" && workspace.Notes.Items[0].ImagePlacements?.Count == 7, "释放占用后重试保存图文");
        foreach (var pair in workspace.Notes.Items[0].ImagePlacements!.Zip(files.Where(item => item.Format != null)))
            Require((await workspace.ReadNoteImageAsync(pair.First.Image)).SequenceEqual(pair.Second.Bytes), $"{pair.Second.Name} 已删除来源，保存字节与原图一致");
        await Key(0x32);
        await DesktopCheckSession.WaitAsync(() => workspace.Notes.Items[0].Body == "12", "保存图后文字");
        Require(workspace.Notes.Items[0].ImagePlacements!.All(item => item.Offset == 1), "文字可在完整批次前后输入");
        await Key(0x5A, 0x11);
        await Key(0x5A, 0x11);
        Require(body.Text == "1" && body.ContentSnapshot.Images.Count == 0, "一次撤销移除整个成功批次");
        await Key(0x59, 0x11);
        await Key(0x59, 0x11);
        Require(body.Text == "12" && body.ContentSnapshot.Images.Count == 7, "重做恢复整批完整图片");

        await Key(0x23, 0x11);
        var animations = FindPictures(body).Where(picture => picture.Asset.Info.Frames == 3).ToArray();
        Require(animations.Length == 2, "GIF、WebP 均有可交互的动画控件");
        await DesktopCheckSession.WaitAsync(() => animations.All(item => Preview(item) != null), "真实视口内 GIF 和 WebP 解码显示");
        var gif = animations[0];
        var playback = gif.Children.OfType<Button>().Single();
        await session.Input.ClickAsync(Target(playback));
        var paused = Preview(gif);
        await Task.Delay(460);
        Require(paused != null && ReferenceEquals(paused, Preview(gif)) && Equals(playback.Content, "播放"), "点击暂停时保持显示帧");
        await session.Input.ClickAsync(Target(playback));
        await DesktopCheckSession.WaitAsync(() => !ReferenceEquals(paused, Preview(gif)), "播放继续下一帧");
        capture("图片与动画.png");
        body.ScrollToHome();
        await DesktopCheckSession.WaitAsync(() => animations.All(item => Preview(item) == null), "滚出视口释放解码画布");
        body.ScrollToEnd();
        await DesktopCheckSession.WaitAsync(() => animations.All(item => Preview(item) != null), "重回视口恢复帧画面");
        Require(await panel.TryHideAsync() && animations.All(item => Preview(item) == null), "收回暂停动画");
        await runtime.OpenNotesPanelAsync(activate: true);
        await DesktopCheckSession.WaitAsync(() => panel.IsVisible && panel.IsKeyboardFocusWithin, "托盘共用入口召唤并保留键盘焦点");
        await DesktopCheckSession.WaitAsync(() => animations.All(item => Preview(item) != null), "重显继续动画");
        await DesktopCheckSession.WaitAsync(() => animations.All(item => Equals(item.Children.OfType<Button>().Single().Content, "播放")),
            "GIF 和 WebP 播完有次数限制的循环后停止");
        Require(animations.All(item => IsBlueFrame(Preview(item) as BitmapSource)), "动画完成后显示原始最后一帧");

        await session.Input.ClickAsync(Target(panel.AddNote));
        await DesktopCheckSession.WaitAsync(() => workspace.Notes.SelectedId != id, "新建独立容量样本");
        body = panel.Body;
        await session.Input.ClickAsync(Target(body));
        var exactText = new string('文', 99_998) + "\r\n👩‍💻";
        Clipboard.SetText(exactText);
        await Key(0x56, 0x11);
        await DesktopCheckSession.WaitAsync(() => workspace.Notes.Items[^1].Body == exactText, "10 万可见字符可保存，CRLF 与合字各算一个");
        Clipboard.SetText("超过限制");
        await Key(0x56, 0x11);
        Require(body.Text == exactText && panel.ImageImportStatus.Contains("10 万字"), "超过文字上限时整次粘贴拒绝");
        await CheckImeLimitAsync();
        var staticBitmap = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 17, 37, 213, 255 }, 4);
        Clipboard.SetImage(staticBitmap);
        await Key(0x56, 0x11);
        await DesktopCheckSession.WaitAsync(() => workspace.Notes.Items[^1].ImagePlacements?.Count == 1, "文字满后可粘贴真实剪贴板位图");
        var clipboardPng = await workspace.ReadNoteImageAsync(workspace.Notes.Items[^1].ImagePlacements![0].Image);
        using (var decoder = NoteImageDecoder.Open(clipboardPng, 1))
        {
            var pixel = new byte[4];
            decoder.Render(0, 1).CopyPixels(pixel, 4, 0);
            Require(pixel.SequenceEqual(new byte[] { 17, 37, 213, 255 }), "静态剪贴板 PNG 保留原像素");
        }

        var shortFile = Save("可保留.png", Encode(new PngBitmapEncoder()));
        var slowFile = Save("后续大图.png", await Task.Run(CreateLargeImportImage));
        PutFiles([shortFile, .. Enumerable.Repeat(slowFile, 90)]);
        await Key(0x56, 0x11);
        await DesktopCheckSession.WaitAsync(() => panel.CancelImageImport.IsVisible && panel.ImageImportStatus.StartsWith("图片导入 ")
            && !panel.ImageImportStatus.StartsWith("图片导入 0/"), "批次可见进度越过首项", attempts: 200, delay: 15);
        log("取消前实测进度 " + panel.ImageImportStatus);
        Require(!await panel.TryHideAsync(), "处理期间保护收回");
        await session.Input.ClickAsync(Target((ListBoxItem)panel.Index.Items[0]));
        Require(workspace.Notes.SelectedId != id && panel.CancelImageImport.IsVisible, "处理期间保护目标便签不被切换");
        await runtime.ExitAsync();
        Require(!runtime.Exiting, "处理期间保护退出");
        await session.Input.ClickAsync(Target(panel.CancelImageImport));
        await DesktopCheckSession.WaitAsync(() => panel.ImageImportStatus.StartsWith("已取消剩余项"), "真实点击取消剩余导入");
        Require(body.ContentSnapshot.Images.Count is >= 2 and < 92, "取消保留已完成图片并舍弃剩余项");
        using (var process = Process.GetCurrentProcess())
            log($"取消批次后工作集 {process.WorkingSet64 / 1048576d:F1} MiB，进程峰值 {process.PeakWorkingSet64 / 1048576d:F1} MiB。");
        Require(await panel.TryLeaveAsync(), "取消后可完成保存和离开");
        Require(workspace.Notes.Items.First().ImagePlacements!.Count == 7, "后续便签编辑保留原有图片集合");
        var second = workspace.Notes.SelectedId;
        await session.Input.ClickAsync(Target(panel.AddNote));
        await DesktopCheckSession.WaitAsync(() => workspace.Notes.SelectedId != second, "新建文件选择和 OLE 样本");
        body = panel.Body;
        await CheckFileDialogAsync(session, panel, shortFile);
        await DesktopCheckSession.WaitAsync(() => workspace.Notes.Items[^1].ImagePlacements?.Count == 1, "真实 Windows 文件选择器导入独立原图");
        log("通过：真实 Windows 文件选择器导入独立原图。");
        await CheckDropAsync(session, panel, Save("拖入.gif", Convert.FromBase64String(Gif)));
        await DesktopCheckSession.WaitAsync(() => workspace.Notes.Items[^1].ImagePlacements?.Count == 2, "真实 OLE 拖入 GIF 到正文后保存");
        log("通过：真实 OLE 拖入 GIF 到正文后保存。");
        var clipboardAnimation = Convert.FromBase64String(WebP);
        using (var clipboardStream = new MemoryStream(clipboardAnimation))
        {
            var data = new DataObject();
            data.SetData("image/webp", clipboardStream);
            Clipboard.SetDataObject(data, copy: true);
            await Key(0x56, 0x11);
            await DesktopCheckSession.WaitAsync(() => workspace.Notes.Items[^1].ImagePlacements?.Count == 3, "剪贴板 WebP 原格式数据按动画导入");
            Clipboard.Clear();
            var animation = workspace.Notes.Items[^1].ImagePlacements!.Single(item => item.Image.Info.Format == NoteImageFormat.WebP);
            Require(animation.Image.Info.Frames == 3 && (await workspace.ReadNoteImageAsync(animation.Image)).SequenceEqual(clipboardAnimation),
                "剪贴板变化及来源移除后原动画仍完整");
        }
        using (var tiffStream = new MemoryStream(Encode(new TiffBitmapEncoder())))
        {
            var data = new DataObject();
            data.SetData("image/tiff", tiffStream);
            data.SetData(DataFormats.Bitmap, staticBitmap);
            Clipboard.SetDataObject(data, copy: true);
            await Key(0x56, 0x11);
            await DesktopCheckSession.WaitAsync(() => panel.ImageImportStatus.Contains("已插入 0/1"), "剪贴板带 TIFF 原始数据时拒绝静态预览替代");
            Require(body.ContentSnapshot.Images.Count == 3, "不支持的剪贴板原图保持原正文");
        }
        await session.Input.ClickAsync(Target((ListBoxItem)panel.Index.Items[0]));
        await DesktopCheckSession.WaitAsync(() => workspace.Notes.SelectedId == id, "重启前选回含七种格式的便签");

        DesktopInputTarget Target(FrameworkElement element) => DesktopInputTarget.For(null, panel, element);
        Task Key(int key, params int[] modifiers) => session.Input.KeyAsync(Target(body), key, modifiers);
        async Task CheckImeLimitAsync()
        {
            var language = InputLanguageManager.Current;
            var priorLanguage = language.CurrentInputLanguage;
            var method = InputMethod.Current;
            var priorState = method.ImeState;
            var priorMode = method.ImeConversionMode;
            var restored = false;
            session.Defer(() => { if (!restored) language.CurrentInputLanguage = priorLanguage; });
            session.Defer(() => { if (!restored) method.ImeState = priorState; });
            session.Defer(() => { if (!restored) method.ImeConversionMode = priorMode; });
            try
            {
                language.CurrentInputLanguage = language.AvailableInputLanguages.OfType<CultureInfo>().Single(item => item.Name == "zh-CN");
                method.ImeState = InputMethodState.On;
                method.ImeConversionMode = ImeConversionModeValues.Native;
                await Key(0x4E);
                await Key(0x49);
                await Task.Delay(650);
                Require(workspace.Notes.Items[^1].Body == exactText && panel.SaveStatus == "待保存", "超限前输入法组合期间不写入正文");
                await Key(0x20);
                await DesktopCheckSession.WaitAsync(() => body.Text == exactText && panel.ImageImportStatus.Contains("10 万字")
                    && panel.SaveStatus == "已保存", "选词提交后整次拒绝超限中文输入");
                Require(body.CanUndo, "超限输入未清除之前的有效撤销");
            }
            finally
            {
                try { method.ImeConversionMode = priorMode; }
                finally
                {
                    try { method.ImeState = priorState; }
                    finally { language.CurrentInputLanguage = priorLanguage; }
                }
                restored = true;
                log("原输入法及转换模式已恢复。");
            }
        }
        string Save(string name, byte[] bytes)
        {
            var path = Path.Combine(session.DirectoryPath, name);
            File.WriteAllBytes(path, bytes);
            return path;
        }
        void Require(bool result, string detail)
        {
            if (!result) throw new InvalidOperationException(detail);
            log("通过：" + detail);
        }
    }

    private static void CheckLimits(Action<string> log)
    {
        Require(NoteImageDecoder.Validate(Encode(new PngBitmapEncoder(), 32768, 1), default).Width == 32768, "边长 32768 可导入");
        ExpectReject(() => NoteImageDecoder.Validate(Encode(new PngBitmapEncoder(), 32769, 1), default), "32768");
        Require(NoteImageDecoder.Validate(Encode(new PngBitmapEncoder(), 8000, 5000), default).Height == 5000, "4000 万完整画布像素可导入");
        ExpectReject(() => NoteImageDecoder.Validate(Encode(new PngBitmapEncoder(), 8000, 5001), default), "4000 万");
        Require(NoteImageDecoder.Validate(RepeatGif(1000, 1000), default).Frames == 1000, "1000 帧 × 100 万完整画布像素可导入");
        ExpectReject(() => NoteImageDecoder.Validate(RepeatGif(1001, 99), default), "1000 帧");
        ExpectReject(() => NoteImageDecoder.Validate(RepeatGif(1000, 1001), default), "10 亿");
        ExpectReject(() => NoteImageDecoder.Validate(Convert.FromBase64String(Apng), default), "多图或序列");
        using var icoSmall = NoteImageDecoder.Open(Convert.FromBase64String(Ico), 16);
        using var icoLarge = NoteImageDecoder.Open(Convert.FromBase64String(Ico), 28);
        Require(icoSmall.Info.Width == 16 && icoLarge.Info.Width == 32, "ICO 按实际目标像素选择尺寸");

        void Require(bool condition, string detail)
        {
            if (!condition) throw new InvalidOperationException(detail);
            log("通过：" + detail);
        }
        void ExpectReject(Action inspect, string reason)
        {
            try { inspect(); }
            catch (InvalidDataException error) when (error.Message.Contains(reason)) { log("通过：超限明确拒绝。" + error.Message); return; }
            throw new InvalidOperationException("超限图被接受或拒绝原因不符。" + reason);
        }
    }

    private static async Task CheckFileDialogAsync(DesktopCheckSession session, NotesWindow panel, string path)
        => await EnterImageDialogAsync(session, panel, path, "导入便签图片",
            () => session.Input.ClickAsync(DesktopInputTarget.For(null, panel, panel.ImportImagesButton)));

    internal static async Task EnterImageDialogAsync(DesktopCheckSession session, NotesWindow panel, string path, string title, Func<Task> openDialog)
    {
        var owner = new WindowInteropHelper(panel).Handle;
        Clipboard.SetText(path);
        var click = openDialog();
        IntPtr handle = IntPtr.Zero;
        IntPtr foreground = IntPtr.Zero;
        IntPtr foregroundOwner = IntPtr.Zero;
        try
        {
            await DesktopCheckSession.WaitAsync(() =>
            {
                if (click.IsFaulted || click.IsCanceled) return true;
                foreground = WindowsDesktop.GetForegroundWindow();
                foregroundOwner = GetWindow(foreground, 4);
                if (!IsExpectedDialog(foreground)) return false;
                handle = foreground;
                return HasVisibleEdit(handle);
            }, "系统文件选择器已完成加载且显示文件名编辑控件");
            await click;
            if (!WindowsDesktop.GetWindowRect(handle, out var bounds)) throw new IOException("无法读取文件选择器边界。");
            var point = new Point((bounds.Left + bounds.Right) / 2, (bounds.Top + bounds.Bottom) / 2);
            var target = new DesktopInputTarget(panel.Dispatcher, "便签图片文件选择器", () => Task.FromResult(DialogPoint()),
                DialogPoint, () => _ = DialogPoint());
            await session.Input.KeyAsync(target, 0x4E, 0x12);
            await session.Input.KeyAsync(target, 0x41, 0x11);
            await session.Input.KeyAsync(target, 0x56, 0x11);
            await session.Input.KeyAsync(target, 0x0D);
            await DesktopCheckSession.WaitAsync(() => !WindowsDesktop.IsWindowVisible(handle), "文件选择器接受文件后关闭");

            Point DialogPoint()
            {
                if (!IsExpectedDialog(handle) || WindowsDesktop.GetForegroundWindow() != handle
                    || GetAncestor(WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)point.X, Y = (int)point.Y }), 2) != handle)
                    throw new IOException("文件选择器已失去当前项目的窗口归属或前台焦点。");
                return point;
            }
        }
        catch (Exception error)
        {
            try
            {
                var evidence = DesktopCheckSession.EvidenceFor("notes-images");
                DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, $"文件选择器中断-{Guid.NewGuid():N}.png"));
            }
            catch (Exception captureError) { throw new AggregateException("文件选择器检查及失败截图均未完成。", error, captureError); }
            throw new InvalidOperationException($"文件选择器检查中断。前台={foreground}；前台所有者={foregroundOwner}；目标便签={owner}；打开操作={click.Status}。", error);
        }
        finally
        {
            if (IsExpectedDialog(handle)) PostMessage(handle, 0x10, IntPtr.Zero, IntPtr.Zero);
        }

        bool IsExpectedDialog(IntPtr candidate)
        {
            if (candidate == IntPtr.Zero || candidate == owner || GetWindow(candidate, 4) != owner) return false;
            var windowClass = new StringBuilder(64);
            GetClassName(candidate, windowClass, windowClass.Capacity);
            if (windowClass.ToString() != "#32770") return false;
            var caption = new StringBuilder(128);
            GetWindowText(candidate, caption, caption.Capacity);
            return caption.ToString() == title;
        }
    }

    private static bool HasVisibleEdit(IntPtr dialog)
    {
        var ready = false;
        EnumChildWindows(dialog, (child, _) =>
        {
            var name = new StringBuilder(64);
            GetClassName(child, name, name.Capacity);
            ready = WindowsDesktop.IsWindowVisible(child) && name.ToString() == "Edit";
            return !ready;
        }, IntPtr.Zero);
        return ready;
    }

    internal static async Task VerifyOverlayDropsAsync(DesktopCheckSession session, Runtime runtime, FolderHeader folder,
        Action<bool, string> require)
    {
        var workspace = runtime.Workspace;
        var before = workspace.Snapshot.Folders.Single(item => item.Folder.Id == folder.FolderId);
        require(folder.TryGetVisibleBounds(out var rect), "读取隔离 Folder 的实际外框");
        await runtime.OpenNotesPanelAsync(activate: false);
        var panel = runtime.NotesPanel!;
        var move = workspace.BeginNotesLayout(NotesLayoutGesture.Move)!;
        var bounds = move.Preview.Bounds;
        var right = rect.Right - (rect.Right - rect.Left) / 4;
        var middle = (rect.Top + rect.Bottom) / 2;
        move.Update(right - bounds.Width - bounds.X, middle - bounds.Height / 2 - bounds.Y, right, middle);
        require((await workspace.CommitNotesLayoutAsync(move)).Succeeded, "将便签正文移到隔离 Folder 上方");
        runtime.Render();
        panel.UpdateLayout();
        var body = panel.Body;
        var overlap = Rect.Intersect(new Rect(body.PointToScreen(new Point(20, 20)),
            body.PointToScreen(new Point(body.ActualWidth - 28, body.ActualHeight - 20))),
            new Rect(new Point(rect.Left + 8, rect.Top + 8), new Point(rect.Right - 8, rect.Bottom - 8)));
        require(!overlap.IsEmpty && overlap.Width > 20 && overlap.Height > 20, "正文有真实重叠区");
        var covered = new Point(overlap.Left + overlap.Width / 2, overlap.Top + overlap.Height / 2);
        var exposed = new Point(rect.Right - (rect.Right - rect.Left) / 8, middle);
        WindowsDesktop.POINT ScreenPoint(Point point) => new() { X = (int)point.X, Y = (int)point.Y };
        Point ExposedPoint() => folder.OwnsInputWindow(WindowsDesktop.WindowFromPoint(ScreenPoint(exposed)))
            ? exposed : throw new IOException("隔离 Folder 的露出区被遮挡。");
        await session.Input.ClickAsync(new DesktopInputTarget(panel.Dispatcher, "露出的 Folder 展示部分",
            () => Task.FromResult(ExposedPoint()), ExposedPoint));
        require(WindowsDesktop.WindowFromPoint(ScreenPoint(covered)) == new WindowInteropHelper(panel).Handle,
            "点击露出区后，重叠区仍命中便签正文");
        runtime.Render();
        require(WindowsDesktop.WindowFromPoint(ScreenPoint(covered)) == new WindowInteropHelper(panel).Handle,
            "重新展示 Folder 后，重叠区仍命中便签正文");
        var path = Path.Combine(session.DirectoryPath, "便签拒收.txt");
        var gif = Path.Combine(session.DirectoryPath, "便签接收.gif");
        var moved = Path.Combine(before.ActualPath, Path.GetFileName(path));
        File.WriteAllText(path, "保留来源");
        var bytes = Convert.FromBase64String(Gif);
        File.WriteAllBytes(gif, bytes);
        await CheckDropAsync(session, panel, path, covered);
        await DesktopCheckSession.WaitAsync(() => panel.ImageImportStatus.Contains("已插入 0/1"), "非图片未插入正文");
        await CheckDropAsync(session, panel, gif, covered);
        await DesktopCheckSession.WaitAsync(() => workspace.Notes!.Items.Single().ImagePlacements?.Count == 1, "重叠区正文已保存图片副本");
        var image = workspace.Notes!.Items.Single().ImagePlacements!.Single().Image;
        require(File.ReadAllBytes(gif).SequenceEqual(bytes) && (await workspace.ReadNoteImageAsync(image)).SequenceEqual(bytes),
            "便签保存原图副本并保留来源文件");
        require(File.ReadAllText(path) == "保留来源" && !File.Exists(moved)
            && !File.Exists(Path.Combine(before.ActualPath, Path.GetFileName(gif)))
            && workspace.Snapshot.Folders.Single(item => item.Folder.Id == folder.FolderId).FileCount == before.FileCount,
            "重叠区拒收与导入均未移入下方 Folder，计数不变");
        await CheckDropAsync(session, panel, path, exposed, folder);
        await DesktopCheckSession.WaitAsync(() => !runtime.Moving && File.Exists(moved)
            && workspace.Snapshot.Folders.Single(item => item.Folder.Id == folder.FolderId).FileCount == before.FileCount + 1,
            "相同文件在露出区可移入并更新计数");
        require(!File.Exists(path) && File.ReadAllText(moved) == "保留来源", "露出区实际移动且字节一致");
    }

    private static async Task CheckDropAsync(DesktopCheckSession session, NotesWindow panel, string path,
        Point? dropPoint = null, FolderHeader? folder = null)
    {
        var source = new Button { Content = "隔离 OLE 来源" };
        using var owner = new DropFixture(panel, source);
        var reachedOle = false;
        var completed = false;
        var acceptedCopy = false;
        var effect = DragDropEffects.None;
        var body = panel.Body;
        DragEventHandler over = (_, args) => acceptedCopy = args.Effects == DragDropEffects.Copy;
        body.AddHandler(DragDrop.PreviewDragOverEvent, over, handledEventsToo: true);
        source.PreviewMouseMove += (_, args) =>
        {
            if (args.LeftButton != MouseButtonState.Pressed || reachedOle) return;
            reachedOle = true;
            var data = new DataObject();
            data.SetData(DataFormats.FileDrop, new[] { path });
            effect = DragDrop.DoDragDrop(source, data, DragDropEffects.Copy | DragDropEffects.Move);
            completed = true;
        };
        try
        {
            await session.Input.HoldPointerAsync(DesktopInputTarget.For(null, owner.Window, source), async hold =>
            {
                await hold.MoveAsync(new Point(hold.Start.X + 18, hold.Start.Y + 8));
                await DesktopCheckSession.WaitAsync(() => reachedOle, "按住真实鼠标进入 OLE 拖放");
                var destination = dropPoint ?? body.PointToScreen(new Point(60, 30));
                var hit = WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)destination.X, Y = (int)destination.Y });
                var target = new WindowInteropHelper(panel).Handle;
                if (!panel.IsVisible || !(folder?.OwnsInputWindow(hit) ?? (GetAncestor(hit, 2) == target)))
                    throw new IOException($"OLE 投递目标被遮挡：目标 HWND={target}；命中 HWND={hit}；落点={destination}。");
                await hold.MoveAsync(destination);
                if (folder == null) await DesktopCheckSession.WaitAsync(() => acceptedCopy, "真实 OLE 正文目标收到拖入并允许复制");
                else await DesktopCheckSession.WaitAsync(() => folder.ReceivingFiles || folder.NativeHost.ReceivingFiles, "露出区接收 OLE 拖入");
            });
            await DesktopCheckSession.WaitAsync(() => completed && (folder != null || effect == DragDropEffects.Copy), "OLE 目标完成投递");
        }
        finally { body.RemoveHandler(DragDrop.PreviewDragOverEvent, over); }
    }

    private sealed class DropFixture : IDisposable
    {
        internal Window Window { get; }

        internal DropFixture(NotesWindow owner, Button source)
        {
            Window = new Window { Owner = owner, Width = 155, Height = 75, Left = Math.Max(0, owner.Left - 170), Top = owner.Top,
                WindowStyle = WindowStyle.ToolWindow, ShowInTaskbar = false, Content = source };
            Window.Show();
        }

        public void Dispose() => Window.Close();
    }

    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint command);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, ChildWindowCallback callback, IntPtr parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int length);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder title, int length);
    private delegate bool ChildWindowCallback(IntPtr window, IntPtr parameter);

    internal static byte[] CreateLargeImportImage() => Encode(new PngBitmapEncoder(), 8000, 5000);

    private static byte[] Encode(BitmapEncoder encoder, int width = 32, int height = 32)
    {
        var pixels = new byte[width * height];
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null, pixels, width);
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static byte[] RepeatGif(int frames, ushort width)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("GIF89a"u8);
        writer.Write(width);
        writer.Write((ushort)1000);
        writer.Write(new byte[] { 0x80, 0, 0, 255, 0, 0, 0, 255, 0 });
        for (var index = 0; index < frames; index++)
        {
            // 每帧一个像素，但限额按完整画布计算。
            writer.Write(new byte[] { 0x21, 0xf9, 4, 4, 10, 0, 0, 0, 0x2c, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2,
                (byte)(index % 2 == 0 ? 0x44 : 0x4c), 1, 0 });
        }
        writer.Write((byte)0x3b);
        return stream.ToArray();
    }

    private static void PutFiles(string[] paths)
    {
        var data = new DataObject();
        data.SetData(DataFormats.FileDrop, paths);
        Clipboard.SetDataObject(data, copy: true);
    }

    private static IEnumerable<NotePicture> FindPictures(DependencyObject root)
    {
        if (root is NotePicture picture) yield return picture;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            foreach (var child in FindPictures(VisualTreeHelper.GetChild(root, index))) yield return child;
    }

    private static ImageSource? Preview(NotePicture picture) => ((Grid)picture.Children[0]).Children.OfType<Image>().Single().Source;

    private static bool IsBlueFrame(BitmapSource? source) => HasPrimaryColor(source, channel: 0);

    internal static async Task VerifyRestartPlaybackAsync(NotesWindow panel)
    {
        // 初次布局时图片锚点可能尚未获得实际高度，滚动前先等待长图撑开正文视口。
        await DesktopCheckSession.WaitAsync(() => panel.Body.ExtentHeight > panel.Body.ViewportHeight
            && FindPictures(panel.Body).Count(item => item.Asset.Info.Frames == 3) == 2, "重启后图片完成布局");
        panel.Body.ScrollToEnd();
        var firstFrames = new HashSet<NoteImageFormat>();
        await DesktopCheckSession.WaitAsync(() =>
        {
            foreach (var item in FindPictures(panel.Body).Where(item => item.Asset.Info.Frames == 3))
                if (HasPrimaryColor(Preview(item) as BitmapSource, channel: 2)) firstFrames.Add(item.Asset.Info.Format);
            return firstFrames.SetEquals([NoteImageFormat.Gif, NoteImageFormat.WebP]);
        }, "重启后重新显示 GIF 和 WebP 的首帧", attempts: 150, delay: 10);
    }

    private static bool HasPrimaryColor(BitmapSource? source, int channel)
    {
        if (source == null || source.Format != PixelFormats.Pbgra32) return false;
        var pixel = new byte[4];
        source.CopyPixels(new Int32Rect(source.PixelWidth / 2, source.PixelHeight / 2, 1, 1), pixel, 4, 0);
        return pixel[channel] > 240 && pixel[(channel + 1) % 3] < 15 && pixel[(channel + 2) % 3] < 15;
    }
}
