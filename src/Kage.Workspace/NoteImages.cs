using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace Kage.Workspace;

public enum NoteImageFormat { Png, Jpeg, Bmp, Gif, WebP, Ico, Avif }

public sealed record NoteImageInfo(NoteImageFormat Format, int Width, int Height, int Frames)
{
    public void CheckLimits()
    {
        if (!Enum.IsDefined(Format) || Width <= 0 || Height <= 0 || Frames <= 0)
            throw new InvalidDataException("图片格式、尺寸或帧数无效。");
        if (Width > 32768 || Height > 32768)
            throw new InvalidDataException("图片任一边最多 32768 像素。");
        var pixels = (long)Width * Height;
        if (pixels > 40_000_000)
            throw new InvalidDataException("图片画布最多 4000 万像素。");
        if (Frames > 1 && Format is not (NoteImageFormat.Gif or NoteImageFormat.WebP))
            throw new InvalidDataException("此格式不支持导入多图或序列。");
        if (Frames > NoteContentLimits.AnimationFrames || pixels * Frames > 1_000_000_000)
            throw new InvalidDataException("动画最多 1000 帧，完整画布累计最多 10 亿像素。");
    }
}

public sealed record NoteImage(string Digest, int Size, NoteImageInfo Info,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] Guid StorageId = default);

// 位置采用正文 UTF-16 偏移，同一位置的多张图按列表顺序显示。
public sealed record NoteImagePlacement(int Offset, NoteImage Image);

public static class NoteContentLimits
{
    public const int Characters = 100_000;
    public const int ImageCount = 100;
    public const int ImageBytes = 20 * 1024 * 1024;
    public const long TotalImageBytes = 200L * 1024 * 1024;
    public const int AnimationFrames = 1000;

    public static int CountCharacters(string text) => new StringInfo(text).LengthInTextElements;

    public static bool IncreasesTextBeyondLimit(string current, string next)
    {
        if (next.Length <= Characters || next == current) return false;
        var count = CountCharacters(next);
        return count > Characters && count > CountCharacters(current);
    }

    public static void CheckImageLength(long bytes)
    {
        if (bytes is <= 0 or > ImageBytes)
            throw new InvalidDataException("单张图片原始数据必须大于 0 且不超过 20 MiB。");
    }

    public static string? ImageLimit(int count, long bytes) => count > ImageCount ? "每条便签最多 100 处图片。"
        : bytes > TotalImageBytes ? "每条便签的图片原始数据最多 200 MiB。" : null;
}

public sealed partial class DesktopWorkspace
{
    private readonly Dictionary<string, int> stagedNoteImages = new(StringComparer.OrdinalIgnoreCase);

    public async Task<NoteImage> StageNoteImageAsync(byte[] bytes, NoteImageInfo info, CancellationToken cancellation = default,
        bool independent = false)
    {
        NoteImage? image = null;
        var result = await Run(() =>
        {
            cancellation.ThrowIfCancellationRequested();
            CheckNotesImageArea();
            CheckNoteFormatWritable(ReadCurrentNoteIndex());
            NoteContentLimits.CheckImageLength(bytes.Length);
            info.CheckLimits();
            image = new(Convert.ToHexString(SHA256.HashData(bytes)), bytes.Length, info, independent ? Guid.NewGuid() : default);
            var path = NoteImagePath(image);
            if (WindowsPaths.Exists(path)) ReadImage(path, image);
            else WriteNotesFile(path, stream => stream.Write(bytes), replace: false);
            var name = Path.GetFileName(path);
            stagedNoteImages[name] = stagedNoteImages.GetValueOrDefault(name) + 1;
            return new(Outcome.Success, "已取得独立原图副本。");
        }, preserveLayout: true).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            cancellation.ThrowIfCancellationRequested();
            throw new IOException(result.Message);
        }
        return image!;
    }

    public Task ReleaseStagedNoteImagesAsync(IReadOnlyList<NoteImage> images) => Run(() =>
    {
        foreach (var image in images)
        {
            var name = NoteImageName(image);
            if (stagedNoteImages.GetValueOrDefault(name) > 1) stagedNoteImages[name]--;
            else stagedNoteImages.Remove(name);
        }
        return new(Outcome.Success, "");
    }, preserveLayout: true);

    public async Task<byte[]> ReadNoteImageAsync(NoteImage image, CancellationToken cancellation = default)
    {
        if (Snapshot.RootMigration?.Items.SingleOrDefault(item => item.IsNotes) is { } noteItem && ValidImage(image))
        {
            try
            {
                return await Task.Run(() => ReadImage(Path.Combine(noteItem.SourcePath, NoteImageName(image)), image), cancellation).ConfigureAwait(false);
            }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
            {
                // 提交与清理可能刚好完成，沿已提交位置重试。
            }
        }
        byte[]? bytes = null;
        var result = await Run(() =>
        {
            cancellation.ThrowIfCancellationRequested();
            CheckNotesImageArea();
            bytes = ReadImage(NoteImagePath(image), image);
            return new(Outcome.Success, "已读取原图。");
        }, preserveLayout: true).ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        if (!result.Succeeded) throw new IOException(result.Message);
        return bytes!;
    }

    public Task<OperationResult> ExportNoteImageAsync(NoteImage image, string destination) => Run(() =>
    {
        CheckNotesImageArea();
        destination = Path.GetFullPath(destination);
        if (IsNotesArea(destination) || IsChild(destination, NotesPath))
            throw new IOException("请选择便签数据区域之外的另存位置。");
        CheckAncestors(Path.GetDirectoryName(destination) ?? throw new IOException("请选择有效的另存位置。"));
        if (WindowsPaths.Exists(destination)) CheckAncestors(destination);
        var bytes = ReadImage(NoteImagePath(image), image);
        WriteNotesFile(destination, stream => stream.Write(bytes), replace: File.Exists(destination));
        return new(Outcome.Success, "已另存完整原图。", destination);
    }, preserveLayout: true);

    private void CheckNotesImageArea()
    {
        if (blocked || state.NotesArea is not { Phase: NotesAreaPhase.Ready } || notesDocument == null)
            throw new IOException("请先加载已确认归属的便签区。");
        CheckAncestors(NotesPath);
    }

    private string NoteImagePath(NoteImage image)
    {
        if (!ValidImage(image)) throw new InvalidDataException("图片引用无效。");
        return Path.Combine(NotesPath, NoteImageName(image));
    }

    private string NoteImagePrefix => $"image-{state.NotesArea!.Id:N}-";

    private string NoteImageName(NoteImage image) => NoteImagePrefix + image.Digest
        + (image.StorageId == Guid.Empty ? "" : $"-{image.StorageId:N}");

    private static byte[] ReadImage(string path, NoteImage image)
    {
        CheckAncestors(path);
        using var stream = File.OpenRead(path);
        if (image.Size == 0) throw new InvalidDataException("原图保存记录缺少大小，需要重新选择文件修复。");
        if (stream.Length != image.Size) throw new InvalidDataException("原图大小与保存记录不一致。");
        var data = new byte[image.Size];
        stream.ReadExactly(data);
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(data)), image.Digest, StringComparison.Ordinal))
            throw new InvalidDataException("原图校验未通过。");
        return data;
    }

    private static bool ValidImage(NoteImage? image)
    {
        if (image is not { Digest.Length: 64, Size: >= 0 and <= NoteContentLimits.ImageBytes, Info: not null }
            || image.Digest.Any(digit => digit is not (>= '0' and <= '9' or >= 'A' and <= 'F'))) return false;
        try { image.Info.CheckLimits(); return true; }
        catch (InvalidDataException) { return false; }
    }

    private static bool ValidPlacements(DesktopNote item)
    {
        if (item.ImagePlacements is not { } images) return true;
        var previous = 0;
        foreach (var entry in images)
        {
            if (entry == null || entry.Offset < previous || entry.Offset > item.Body.Length || !ValidImage(entry.Image)) return false;
            var offset = entry.Offset;
            if (offset > 0 && offset < item.Body.Length && (char.IsSurrogatePair(item.Body, offset - 1)
                || item.Body[offset - 1] == '\r' && item.Body[offset] == '\n')) return false;
            previous = offset;
        }
        return NoteContentLimits.ImageLimit(images.Count, images.Sum(entry => (long)entry.Image.Size)) == null;
    }
}
