using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using Kage.Workspace;

namespace Kage.Desktop;

internal sealed record NoteImageInput(string Name, Func<CancellationToken, Task<byte[]>> Read)
{
    private static readonly string[] EncodedClipboardFormats =
        ["image/gif", "GIF", "Graphics Interchange Format", "image/webp", "WebP", "image/avif", "AVIF", "image/png", "PNG", "image/jpeg", "JFIF", "JPEG", "image/bmp", "image/x-icon", "image/vnd.microsoft.icon"];
    private static readonly string[] UnsupportedClipboardFormats =
        ["image/tiff", "TIFF", "image/heic", "image/heif", "image/heic-sequence", "image/heif-sequence", "HEIC", "HEIF", "image/apng"];
    private static readonly SemaphoreSlim OleImageReads = new(1, 1);

    internal static bool HasImages(IDataObject data) => data.GetDataPresent(DataFormats.FileDrop, true)
        || EncodedClipboardFormats.Any(format => data.GetDataPresent(format, false))
        || UnsupportedClipboardFormats.Any(format => data.GetDataPresent(format, false)) || data.GetDataPresent(DataFormats.Bitmap, true);

    internal static IReadOnlyList<NoteImageInput> FromData(IDataObject data)
    {
        if (data.GetData(DataFormats.FileDrop, true) is string[] { Length: > 0 } files) return FromFiles(files);
        return HasImages(data) ? [new("剪贴板图片", cancellation => ReadOleImageAsync(data, cancellation))] : [];
    }

    private static async Task<byte[]> ReadOleImageAsync(IDataObject data, CancellationToken cancellation)
    {
        await OleImageReads.WaitAsync(cancellation).ConfigureAwait(false);
        var result = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        // OLE 数据对象可能按需生成流。专用 STA 在批次进入忙碌状态后读取，避免阻塞窗口。
        var reader = new Thread(() =>
        {
            try { result.TrySetResult(ReadOleImage(data, cancellation)); }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { result.TrySetCanceled(cancellation); }
            catch (Exception error) { result.TrySetException(error); }
            finally { OleImageReads.Release(); }
        }) { IsBackground = true };
        try
        {
            reader.SetApartmentState(ApartmentState.STA);
            reader.Start();
        }
        catch { OleImageReads.Release(); throw; }
        return await result.Task.WaitAsync(cancellation).ConfigureAwait(false);
    }

    private static byte[] ReadOleImage(IDataObject data, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        foreach (var format in EncodedClipboardFormats)
        {
            if (!data.GetDataPresent(format, false)) continue;
            var value = data.GetData(format, false);
            if (value is byte[] bytes)
            {
                NoteContentLimits.CheckImageLength(bytes.Length);
                return (byte[])bytes.Clone();
            }
            if (value is Stream stream)
            {
                if (stream.CanSeek) stream.Position = 0;
                return ReadLimited(stream, cancellation);
            }
        }
        if (UnsupportedClipboardFormats.Any(format => data.GetDataPresent(format, false)))
            throw new InvalidDataException("剪贴板中的原图格式不受支持，未改用静态预览。");
        if (data.GetData(DataFormats.Bitmap, true) is not BitmapSource bitmap)
            throw new InvalidDataException("剪贴板没有可读取的原图或位图数据。");
        new NoteImageInfo(NoteImageFormat.Png, bitmap.PixelWidth, bitmap.PixelHeight, 1).CheckLimits();
        return EncodeClipboardBitmap(bitmap);
    }

    internal static IReadOnlyList<NoteImageInput> FromFiles(IEnumerable<string> files) => files.Select(path => new NoteImageInput(
        Path.GetFileName(path), cancellation =>
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Task.FromResult(ReadLimited(stream, cancellation));
        })).ToArray();

    private static byte[] ReadLimited(Stream stream, CancellationToken cancellation)
    {
        if (stream.CanSeek)
        {
            var length = stream.Length - stream.Position;
            NoteContentLimits.CheckImageLength(length);
            var file = new byte[(int)length];
            for (var offset = 0; offset < file.Length; offset += 64 * 1024)
            {
                cancellation.ThrowIfCancellationRequested();
                stream.ReadExactly(file.AsSpan(offset, Math.Min(64 * 1024, file.Length - offset)));
            }
            return file;
        }
        using var buffer = new MemoryStream();
        var block = new byte[64 * 1024];
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            var count = stream.Read(block, 0, block.Length);
            if (count == 0) break;
            NoteContentLimits.CheckImageLength(buffer.Length + count);
            buffer.Write(block, 0, count);
        }
        NoteContentLimits.CheckImageLength(buffer.Length);
        return buffer.ToArray();
    }

    private static byte[] EncodeClipboardBitmap(BitmapSource bitmap)
    {
        using var output = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(output);
        NoteContentLimits.CheckImageLength(output.Length);
        return output.ToArray();
    }
}
