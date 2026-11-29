using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Kage.Desktop;

internal sealed class DesktopClipboardChecks
{
    private const int MaxBackupSize = 256 * 1024 * 1024;
    private readonly (string Format, object Value)[] formats;

    private DesktopClipboardChecks((string Format, object Value)[] formats) => this.formats = formats;

    internal static DesktopClipboardChecks Capture()
    {
        var current = Clipboard.GetDataObject();
        return new((current?.GetFormats(autoConvert: false) ?? []).Select(format =>
            (format, Freeze(current!.GetData(format, autoConvert: false), format))).ToArray());
    }

    internal void Restore()
    {
        if (formats.Length == 0) Clipboard.Clear();
        else
        {
            var copy = new DataObject();
            var streams = new List<MemoryStream>();
            try
            {
                foreach (var (format, value) in formats)
                {
                    var payload = value;
                    if (value is Encoded encoded)
                    {
                        var stream = new MemoryStream(encoded.Bytes, writable: false);
                        streams.Add(stream);
                        payload = stream;
                    }
                    copy.SetData(format, payload, autoConvert: false);
                }
                Clipboard.SetDataObject(copy, copy: true);
            }
            finally { foreach (var stream in streams) stream.Dispose(); }
        }
        var restored = Clipboard.GetDataObject();
        var names = (restored?.GetFormats(autoConvert: false) ?? []).ToHashSet(StringComparer.Ordinal);
        if (!names.SetEquals(formats.Select(entry => entry.Format))
            || formats.Any(entry => !Same(entry.Value, Freeze(restored!.GetData(entry.Format, autoConvert: false), entry.Format))))
            throw new IOException("剪贴板写回后未能重读到完整的原载荷。");
    }

    private static object Freeze(object? value, string format)
    {
        switch (value)
        {
            case string text:
                return text;
            case string[] paths:
                return paths.ToArray();
            case byte[] bytes when bytes.Length <= MaxBackupSize:
                return bytes.ToArray();
            case Stream stream:
                if (stream.CanSeek) stream.Position = 0;
                using (var copy = new MemoryStream())
                {
                    var block = new byte[64 * 1024];
                    int count;
                    while ((count = stream.Read(block, 0, block.Length)) > 0)
                    {
                        if (copy.Length + count > MaxBackupSize) throw Unsupported(format);
                        copy.Write(block, 0, count);
                    }
                    return new Encoded(copy.ToArray());
                }
            case BitmapSource bitmap when (long)bitmap.PixelWidth * bitmap.PixelHeight * 4 <= MaxBackupSize:
                var snapshot = new WriteableBitmap(new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0));
                snapshot.Freeze();
                return snapshot;
            default:
                throw Unsupported(format);
        }
    }

    private static IOException Unsupported(string format) => new($"无法完整保留原剪贴板格式 {format}，检查已停止。");

    private static bool Same(object before, object after) => (before, after) switch
    {
        (string first, string second) => first == second,
        (string[] first, string[] second) => first.SequenceEqual(second),
        (byte[] first, byte[] second) => first.AsSpan().SequenceEqual(second),
        (Encoded first, Encoded second) => first.Bytes.AsSpan().SequenceEqual(second.Bytes),
        (byte[] first, Encoded second) => first.AsSpan().SequenceEqual(second.Bytes),
        (Encoded first, byte[] second) => first.Bytes.AsSpan().SequenceEqual(second),
        (BitmapSource first, BitmapSource second) => SamePixels(first, second),
        _ => false
    };

    private static bool SamePixels(BitmapSource first, BitmapSource second)
    {
        if (first.PixelWidth != second.PixelWidth || first.PixelHeight != second.PixelHeight) return false;
        var stride = first.PixelWidth * 4;
        var a = new byte[stride];
        var b = new byte[stride];
        for (var y = 0; y < first.PixelHeight; y++)
        {
            var row = new Int32Rect(0, y, first.PixelWidth, 1);
            first.CopyPixels(row, a, stride, 0);
            second.CopyPixels(row, b, stride, 0);
            if (!a.AsSpan().SequenceEqual(b)) return false;
        }
        return true;
    }

    private sealed record Encoded(byte[] Bytes);
}
