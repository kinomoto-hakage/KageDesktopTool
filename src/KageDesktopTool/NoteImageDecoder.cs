using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kage.Workspace;
using SkiaSharp;

namespace Kage.Desktop;

internal sealed class NoteImageDecoder : IDisposable
{
    private readonly SKCodec codec;
    private readonly SKCodecFrameInfo[] frames;
    private readonly SKColorSpace colors = SKColorSpace.CreateSrgb();
    private SKBitmap? canvas;
    private int decoded = -1;

    internal NoteImageInfo Info { get; }
    internal int Repetitions => codec.RepetitionCount;
    internal int Duration(int frame) => frames.Length == 0 ? 0 : Math.Max(10, frames[frame].Duration);

    private NoteImageDecoder(SKCodec codec, NoteImageFormat format, int expectedFrames)
    {
        this.codec = codec;
        var dimensions = codec.Info;
        var rotated = (int)codec.EncodedOrigin >= (int)SKEncodedOrigin.LeftTop;
        var width = rotated ? dimensions.Height : dimensions.Width;
        var height = rotated ? dimensions.Width : dimensions.Height;
        Info = new(format, width, height, expectedFrames);
        Info.CheckLimits();
        if (Math.Max(1, codec.FrameCount) != expectedFrames) throw InvalidImage();
        frames = expectedFrames > 1 ? codec.FrameInfo : [];
        if (expectedFrames > 1 && frames.Length != expectedFrames) throw InvalidImage();
    }

    internal static NoteImageInfo Validate(byte[] bytes, CancellationToken cancellation)
    {
        if (IsIcon(bytes))
        {
            var entries = ReadIcon(bytes);
            foreach (var entry in entries.DistinctBy(item => (item.Offset, item.Length)))
            {
                cancellation.ThrowIfCancellationRequested();
                using var decoder = OpenCodec(ExtractIcon(bytes, entry), NoteImageFormat.Ico, 1);
                if (decoder.Info.Width != entry.Width || decoder.Info.Height != entry.Height) throw InvalidImage();
                decoder.Decode(0);
            }
            var largest = entries.MaxBy(item => item.Width * item.Height);
            return new(NoteImageFormat.Ico, largest.Width, largest.Height, 1);
        }
        if (IsStaticAvif(bytes)) return NoteAvif.Validate(bytes);
        using var image = Open(bytes, targetPixels: 0);
        for (var frame = 0; frame < image.Info.Frames; frame++)
        {
            cancellation.ThrowIfCancellationRequested();
            image.Decode(frame);
        }
        return image.Info;
    }

    internal static NoteImageDecoder Open(byte[] bytes, int targetPixels)
    {
        var span = bytes.AsSpan();
        if (span.StartsWith("GIF87a"u8) || span.StartsWith("GIF89a"u8))
            return OpenCodec(bytes, NoteImageFormat.Gif, CountGifFrames(span));
        if (span.StartsWith("RIFF"u8) && span.Length >= 12 && span[8..12].SequenceEqual("WEBP"u8))
            return OpenCodec(bytes, NoteImageFormat.WebP, CountWebPFrames(span));
        if (IsIcon(bytes))
        {
            var entries = ReadIcon(bytes).OrderBy(entry => entry.Width).ThenByDescending(entry => entry.Bits).ToArray();
            var best = entries.FirstOrDefault(entry => entry.Width >= targetPixels);
            return OpenCodec(ExtractIcon(bytes, best.Length == 0 ? entries.First(entry => entry.Width == entries[^1].Width) : best),
                NoteImageFormat.Ico, 1);
        }
        if (span.StartsWith(PngSignature))
        {
            CheckPng(span);
            return OpenCodec(bytes, NoteImageFormat.Png, 1);
        }
        if (span.StartsWith(JpegSignature))
        {
            CheckJpeg(span);
            return OpenCodec(bytes, NoteImageFormat.Jpeg, 1);
        }
        if (span.StartsWith("BM"u8)) return OpenCodec(bytes, NoteImageFormat.Bmp, 1);
        throw new InvalidDataException("不支持此图片格式。可导入 PNG、JPEG、BMP、GIF、WebP、ICO 或静态 AVIF。");
    }

    internal BitmapSource Render(int frame, int? targetPixels = null)
    {
        Decode(frame);
        var raw = canvas!;
        var ratio = targetPixels is int target
            ? Math.Min(1, Math.Min((double)target / Info.Width, 8192d / Math.Max(Info.Width, Info.Height))) : 1;
        using var resized = ratio < 1 ? raw.Resize(raw.Info.WithSize(Math.Max(1, (int)Math.Round(raw.Width * ratio)),
            Math.Max(1, (int)Math.Round(raw.Height * ratio))), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)) : null;
        var bitmap = resized ?? raw;
        var source = BitmapSource.Create(bitmap.Width, bitmap.Height, 96, 96, PixelFormats.Pbgra32, null,
            bitmap.GetPixels(), bitmap.ByteCount, bitmap.RowBytes);
        source.Freeze();
        return Orient(source, codec.EncodedOrigin);
    }

    private static BitmapSource Orient(BitmapSource source, SKEncodedOrigin origin)
    {
        if (origin == SKEncodedOrigin.TopLeft) return source;
        var matrix = origin switch
        {
            SKEncodedOrigin.TopRight => new Matrix(-1, 0, 0, 1, 0, 0),
            SKEncodedOrigin.BottomRight => new Matrix(-1, 0, 0, -1, 0, 0),
            SKEncodedOrigin.BottomLeft => new Matrix(1, 0, 0, -1, 0, 0),
            SKEncodedOrigin.LeftTop => new Matrix(0, 1, 1, 0, 0, 0),
            SKEncodedOrigin.RightTop => new Matrix(0, 1, -1, 0, 0, 0),
            SKEncodedOrigin.RightBottom => new Matrix(0, -1, -1, 0, 0, 0),
            _ => new Matrix(0, -1, 1, 0, 0, 0)
        };
        var transformed = new TransformedBitmap(source, new MatrixTransform(matrix));
        transformed.Freeze();
        return transformed;
    }

    private void Decode(int frame)
    {
        if (frame == decoded) return;
        var size = codec.Info;
        canvas ??= new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul, colors));
        var prior = frames.Length > 0 && decoded >= 0 && decoded < frame && frames[frame].RequiredFrame >= 0
            && frames[frame].RequiredFrame <= decoded && frames[decoded].DisposalMethod != SKCodecAnimationDisposalMethod.RestorePrevious
            ? decoded : -1;
        if (codec.GetPixels(canvas.Info, canvas.GetPixels(), canvas.RowBytes, new SKCodecOptions(frame, prior)) != SKCodecResult.Success)
            throw InvalidImage();
        decoded = frame;
    }

    private static NoteImageDecoder OpenCodec(byte[] bytes, NoteImageFormat format, int frames)
    {
        using var data = SKData.CreateCopy(bytes);
        var decoder = SKCodec.Create(data) ?? throw InvalidImage();
        try { return new(decoder, format, frames); }
        catch { decoder.Dispose(); throw; }
    }

    public void Dispose()
    {
        canvas?.Dispose();
        codec.Dispose();
        colors.Dispose();
    }

    private static ReadOnlySpan<byte> PngSignature => [137, 80, 78, 71, 13, 10, 26, 10];
    private static ReadOnlySpan<byte> JpegSignature => [255, 216];
    private static bool IsIcon(ReadOnlySpan<byte> data) => data.Length >= 6 && U32(data) == 0x00010000;
    private static InvalidDataException InvalidImage() => new("图片内容已损坏或无法完整解码。");
    private static InvalidDataException MultipleImages() => new("此格式不支持导入多图或序列。");
    private static uint U32(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt32LittleEndian(data);

    private static int CountGifFrames(ReadOnlySpan<byte> data)
    {
        if (data.Length < 13) throw InvalidImage();
        var width = BinaryPrimitives.ReadUInt16LittleEndian(data[6..]);
        var height = BinaryPrimitives.ReadUInt16LittleEndian(data[8..]);
        var count = 0;
        var offset = 13 + ColorTableBytes(data[10]);
        while (offset < data.Length)
        {
            var marker = data[offset++];
            switch (marker)
            {
                case 0x3b when count > 0:
                    return count;
                case 0x21:
                    offset++;
                    break;
                case 0x2c when offset <= data.Length - 9:
                    new NoteImageInfo(NoteImageFormat.Gif, width, height, ++count).CheckLimits();
                    offset += 10 + ColorTableBytes(data[offset + 8]);
                    break;
                default:
                    throw InvalidImage();
            }
            while (true)
            {
                if (offset >= data.Length) throw InvalidImage();
                var length = data[offset++];
                if (length == 0) break;
                offset += length;
            }
        }
        throw InvalidImage();
    }

    private static int ColorTableBytes(byte flags) => (flags & 0x80) == 0 ? 0 : 3 << ((flags & 7) + 1);

    private static int CountWebPFrames(ReadOnlySpan<byte> data)
    {
        var containerSize = U32(data[4..]);
        if (containerSize != data.Length - 8) throw InvalidImage();
        var count = 0;
        var staticImages = 0;
        var animated = false;
        for (var offset = 12; offset < data.Length;)
        {
            if (offset > data.Length - 8) throw InvalidImage();
            var kind = data.Slice(offset, 4);
            var length = U32(data[(offset + 4)..]);
            if (length + (long)(length & 1) > data.Length - offset - 8) throw InvalidImage();
            if (kind.SequenceEqual("VP8X"u8)) animated = length >= 10 && (data[offset + 8] & 2) != 0;
            if (kind.SequenceEqual("ANMF"u8) && ++count > NoteContentLimits.AnimationFrames)
                throw new InvalidDataException($"动画最多 {NoteContentLimits.AnimationFrames} 帧。");
            if (kind.SequenceEqual("VP8 "u8) || kind.SequenceEqual("VP8L"u8)) staticImages++;
            offset += 8 + (int)(length + (length & 1));
        }
        if (staticImages > 1 || animated && staticImages > 0) throw MultipleImages();
        if (animated ? count == 0 : count != 0 || staticImages != 1) throw InvalidImage();
        return Math.Max(1, count);
    }

    private static void CheckPng(ReadOnlySpan<byte> data)
    {
        for (var offset = 8; offset <= data.Length - 12;)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);
            if (length > data.Length - offset - 12) throw InvalidImage();
            var kind = data.Slice(offset + 4, 4);
            if (kind.SequenceEqual("acTL"u8) || kind.SequenceEqual("fcTL"u8) || kind.SequenceEqual("fdAT"u8))
                throw MultipleImages();
            if (kind.SequenceEqual("IEND"u8)) return;
            offset += (int)length + 12;
        }
        throw InvalidImage();
    }

    private static void CheckJpeg(ReadOnlySpan<byte> data)
    {
        for (var offset = 2; offset < data.Length;)
        {
            if (data[offset++] != 255) throw InvalidImage();
            while (offset < data.Length && data[offset] == 255) offset++;
            if (offset >= data.Length) throw InvalidImage();
            var marker = data[offset++];
            if (marker == 0xda) return;
            if (offset > data.Length - 2) throw InvalidImage();
            var length = BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);
            if (length < 2 || length > data.Length - offset) throw InvalidImage();
            if (marker == 0xe2 && data.Slice(offset + 2, length - 2).StartsWith("MPF\0"u8)) throw MultipleImages();
            offset += length;
        }
        throw InvalidImage();
    }

    private static bool IsStaticAvif(ReadOnlySpan<byte> data)
    {
        if (data.Length < 16 || !data[4..8].SequenceEqual("ftyp"u8)) return false;
        var length = BinaryPrimitives.ReadUInt32BigEndian(data);
        if (length < 16 || length > data.Length || length % 4 != 0) return false;
        var avif = false;
        for (var offset = 8; offset < length; offset += 4)
        {
            if (offset == 12) continue;
            var brand = data.Slice(offset, 4);
            if (brand.SequenceEqual("avis"u8)) throw MultipleImages();
            avif |= brand.SequenceEqual("avif"u8);
        }
        if (avif)
        {
            for (var offset = 0; offset < data.Length;)
            {
                if (offset > data.Length - 8) throw InvalidImage();
                var size = (ulong)BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);
                if (data.Slice(offset + 4, 4).SequenceEqual("moov"u8)) throw MultipleImages();
                if (size == 0) break;
                if (size == 1 && offset <= data.Length - 16)
                    size = BinaryPrimitives.ReadUInt64BigEndian(data[(offset + 8)..]);
                if (size < 8 || size > (ulong)(data.Length - offset)) throw InvalidImage();
                offset += (int)size;
            }
        }
        return avif;
    }

    private static List<IconEntry> ReadIcon(ReadOnlySpan<byte> bytes)
    {
        var count = BinaryPrimitives.ReadUInt16LittleEndian(bytes[4..]);
        var end = 6 + 16 * count;
        if (count == 0 || end > bytes.Length) throw InvalidImage();
        var entries = new List<IconEntry>(count);
        for (var start = 6; start < end; start += 16)
        {
            var record = bytes.Slice(start, 16);
            var length = U32(record[8..]);
            var offset = U32(record[12..]);
            if (length == 0 || offset < end || offset + (long)length > bytes.Length) throw InvalidImage();
            entries.Add(new(start, (int)offset, (int)length, record[0] == 0 ? 256 : record[0], record[1] == 0 ? 256 : record[1],
                BinaryPrimitives.ReadUInt16LittleEndian(record[6..])));
        }
        return entries;
    }

    private static byte[] ExtractIcon(ReadOnlySpan<byte> bytes, IconEntry entry)
    {
        var payload = bytes.Slice(entry.Offset, entry.Length);
        if (payload.StartsWith(PngSignature)) CheckPng(payload);
        var icon = new byte[22 + entry.Length];
        bytes[..6].CopyTo(icon);
        BinaryPrimitives.WriteUInt16LittleEndian(icon.AsSpan(4), 1);
        bytes.Slice(entry.RecordOffset, 16).CopyTo(icon.AsSpan(6));
        BinaryPrimitives.WriteUInt32LittleEndian(icon.AsSpan(18), 22);
        payload.CopyTo(icon.AsSpan(22));
        return icon;
    }

    private readonly record struct IconEntry(int RecordOffset, int Offset, int Length, int Width, int Height, int Bits);
}
