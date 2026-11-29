using System;
using System.IO;
using System.Windows.Media.Imaging;
using ImageMagick;
using Kage.Workspace;

namespace Kage.Desktop;

internal static class NoteAvif
{
    internal static NoteImageInfo Validate(byte[] bytes)
    {
        using var headers = new MagickImageCollection();
        headers.Ping(bytes, new MagickReadSettings { Format = MagickFormat.Avif });
        if (headers.Count != 1) throw new InvalidDataException("只支持静态单图 AVIF。");
        var header = headers[0];
        new NoteImageInfo(NoteImageFormat.Avif, checked((int)header.Width), checked((int)header.Height), 1).CheckLimits();
        using var original = Read(bytes);
        var info = new NoteImageInfo(NoteImageFormat.Avif, checked((int)original.Width), checked((int)original.Height), 1);
        info.CheckLimits();
        return info;
    }

    internal static BitmapSource Render(byte[] bytes, NoteImageInfo info, int? targetPixels = null)
    {
        using var image = Read(bytes);
        var ratio = targetPixels is int target
            ? Math.Min(1, Math.Min((double)target / info.Width, 8192d / Math.Max(info.Width, info.Height))) : 1;
        if (ratio < 1) image.Resize((uint)Math.Max(1, Math.Round(info.Width * ratio)), (uint)Math.Max(1, Math.Round(info.Height * ratio)));
        using var preview = new MemoryStream(image.ToByteArray(MagickFormat.Png32));
        var bitmap = BitmapFrame.Create(preview, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        bitmap.Freeze();
        return bitmap;
    }

    private static MagickImage Read(byte[] bytes)
    {
        var image = new MagickImage(bytes, new MagickReadSettings { Format = MagickFormat.Avif });
        try { image.AutoOrient(); return image; }
        catch { image.Dispose(); throw; }
    }
}
