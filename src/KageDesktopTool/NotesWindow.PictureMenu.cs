using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kage.Workspace;
using Microsoft.Win32;

namespace Kage.Desktop;

internal sealed partial class NotesWindow
{
    private void ConfigurePictureMenu(NoteBodyEditor box, InlineUIContainer inline, NotePicture picture)
    {
        var copy = new MenuItem { Header = "复制图片" };
        var save = new MenuItem { Header = "另存为…" };
        var retryPicture = new MenuItem { Header = "重试读取" };
        var repair = new MenuItem { Header = "选择文件修复…" };
        var remove = new MenuItem { Header = "移除图片" };
        var menu = new ContextMenu { Items = { copy, save, retryPicture, repair, remove } };
        ProtectMenu(menu);
        picture.ContextMenu = menu;
        menu.Opened += (_, _) =>
        {
            var canEdit = CanModify();
            copy.IsEnabled = save.IsEnabled = !picture.Failed && !closing;
            retryPicture.Visibility = repair.Visibility = picture.Failed ? Visibility.Visible : Visibility.Collapsed;
            retryPicture.IsEnabled = repair.IsEnabled = remove.IsEnabled = canEdit;
        };
        picture.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Apps && !(e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)) return;
            e.Handled = true;
            menu.PlacementTarget = picture;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        };
        retryPicture.Click += (_, _) => picture.Retry();
        remove.Click += (_, _) =>
        {
            if (!CanModify()) return;
            box.InsertPictures(inline.ElementStart, inline.ElementEnd, []);
            box.Focus();
            SetInputFeedback("已移除这一处图片，可撤销。");
        };
        repair.Click += async (_, _) =>
        {
            if (!CanModify()) return;
            var dialog = new OpenFileDialog { Title = "选择文件修复图片", Filter = NoteImageFileFilter };
            if (InNoteDialog(() => dialog.ShowDialog(this)) == true && CanModify())
                await ImportAsync(NoteImageInput.FromFiles([dialog.FileName]), inline.ElementStart, inline.ElementEnd, repair: true);
        };
        copy.Click += async (_, _) => await CopyNotePictureAsync(picture);
        save.Click += async (_, _) => await ExportNotePictureAsync(picture.Asset);

        bool CanModify() => CanImport && ReferenceEquals(box, Body) && box.ContainsPicture(inline);
    }

    private async Task ExportNotePictureAsync(NoteImage asset)
    {
        var (extension, _) = ImageClipboardFormat(asset.Info.Format);
        var dialog = new SaveFileDialog
        {
            Title = "另存图片", FileName = "便签图片" + extension, DefaultExt = extension,
            Filter = $"原格式 (*{extension})|*{extension}", AddExtension = true, OverwritePrompt = true
        };
        if (InNoteDialog(() => dialog.ShowDialog(this)) != true) return;
        var result = await workspace.ExportNoteImageAsync(asset, dialog.FileName);
        if (!closing) SetInputFeedback(result.Succeeded ? result.Message : "另存失败：" + result.Message);
    }

    private async Task CopyNotePictureAsync(NotePicture picture)
    {
        var asset = picture.Asset;
        var frame = picture.DisplayedFrame;
        try
        {
            var original = await workspace.ReadNoteImageAsync(asset);
            var bitmap = await Task.Run(() =>
            {
                if (asset.Info.Format == NoteImageFormat.Avif) return NoteAvif.Render(original, asset.Info);
                using var decoder = NoteImageDecoder.Open(original, asset.Info.Width);
                return decoder.Render(frame);
            });
            if (closing) return;
            var (_, format) = ImageClipboardFormat(asset.Info.Format);
            using var encoded = new MemoryStream(original, writable: false);
            using var dib = await Task.Run(() => EncodeClipboardDib(bitmap));
            if (closing) return;
            var payload = new DataObject();
            payload.SetData(format, encoded, autoConvert: false);
            payload.SetImage(bitmap);
            payload.SetData(DataFormats.Dib, dib, autoConvert: false);
            Clipboard.SetDataObject(payload, copy: true);
            SetInputFeedback("已复制原图及静态画面，粘贴结果取决于接收应用。");
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ExternalException or InvalidOperationException
            or ArgumentException or NotSupportedException or OutOfMemoryException)
        {
            if (!closing) SetInputFeedback("复制图片失败：" + error.Message);
        }
    }

    private static MemoryStream EncodeClipboardDib(BitmapSource bitmap)
    {
        using var file = new MemoryStream();
        var encoder = new BmpBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(bitmap, PixelFormats.Bgr24, null, 0)));
        encoder.Save(file);
        const int fileHeaderSize = 14;
        return new MemoryStream(file.GetBuffer(), fileHeaderSize, checked((int)file.Length - fileHeaderSize), writable: false);
    }

    private static (string Extension, string Format) ImageClipboardFormat(NoteImageFormat format) => format switch
    {
        NoteImageFormat.Png => (".png", "image/png"),
        NoteImageFormat.Jpeg => (".jpg", "image/jpeg"),
        NoteImageFormat.Bmp => (".bmp", "image/bmp"),
        NoteImageFormat.Gif => (".gif", "image/gif"),
        NoteImageFormat.WebP => (".webp", "image/webp"),
        NoteImageFormat.Ico => (".ico", "image/x-icon"),
        NoteImageFormat.Avif => (".avif", "image/avif"),
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };
}
