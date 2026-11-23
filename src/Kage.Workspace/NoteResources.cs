using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace Kage.Workspace;

public sealed record NoteCapacity(long Active, long Recycled, long History, long Other)
{
    public long Total => Active + Recycled + History + Other;
}

public sealed partial class DesktopWorkspace
{
    public Task<OperationResult> LocateNoteDataAsync() => Run(() =>
    {
        CheckNotesImageArea();
        if (!Directory.Exists(NotesPath)) throw new DirectoryNotFoundException("找不到便签数据目录。");
        return new(Outcome.Success, "已找到便签数据目录。", NotesPath);
    }, preserveLayout: true);

    public Task<OperationResult> CleanNoteResourcesAsync(IReadOnlyList<NoteImage> sessionImages) => Run(() =>
    {
        var stored = ReadCurrentNoteIndex();
        CheckNoteFormatWritable(stored);
        if (stored.Isolated.Length != 0)
            return new(Outcome.RecoveryRequired, "损坏便签的图片归属待核对，已暂停资源清理。");
        var entries = new DirectoryInfo(NotesPath).EnumerateFileSystemInfos().ToArray();
        var unknown = entries.FirstOrDefault(entry => !KnownNotesEntry(entry));
        if (unknown != null)
            return new(Outcome.RecoveryRequired, $"清理已暂停，存在归属或恢复用途待核对的内容：{unknown.Name}");
        RetireNoteProtections(stored);
        notes = notes! with { CleanupNotice = formatNotice };
        CompactDeletedNotes(stored);
        var protectedNames = ImageNames(notesDocument!.Items.Concat(notesDocument.Recycled ?? []));
        protectedNames.UnionWith(sessionImages.Select(NoteImageName));
        protectedNames.UnionWith(stagedNoteImages.Keys);
        var failures = new List<string>();
        foreach (var entry in entries)
        {
            if (!TryGetImageDigest(entry.Name, out var digest) || protectedNames.Contains(entry.Name)) continue;
            try { NoteDiskFile.DeleteVerifiedImage(entry.FullName, digest); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception or InvalidDataException)
            {
                failures.Add(error.Message);
            }
        }
        if (formatNotice != null) failures.Add(formatNotice);
        return failures.Count == 0 ? new(Outcome.Success, "无引用图片已清理。")
            : new(Outcome.Failed, $"有 {failures.Count} 个资源未清理，可重试。{failures[0]}");
    }, preserveLayout: true);

    public async Task<NoteCapacity> ReadNoteCapacityAsync(IReadOnlyList<NoteImage> sessionImages)
    {
        NoteCapacity? capacity = null;
        var result = await Run(() =>
        {
            var stored = ReadCurrentNoteIndex();
            var active = ImageNames(notesDocument!.Items);
            var recycled = ImageNames(notesDocument.Recycled ?? []);
            var history = sessionImages.Select(NoteImageName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var files = new Dictionary<string, (long Bytes, CapacityGroup Group)>(StringComparer.Ordinal);
            long recycledIndex = 0, deletedIndex = 0;
            var area = new DirectoryInfo(NotesPath);
            var pending = new Stack<DirectoryInfo>();
            pending.Push(area);
            while (pending.TryPop(out var parent))
            {
                foreach (var entry in parent.EnumerateFileSystemInfos())
                {
                    if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                        throw new IOException($"无法核对链接的本地占用：{entry.Name}");
                    if (entry is DirectoryInfo directory) { pending.Push(directory); continue; }
                    var file = NoteDiskFile.Measure(entry.FullName);
                    var group = CapacityGroup.Other;
                    if (parent == area)
                    {
                        if (entry is FileInfo { Name: "notes.json" } index)
                        {
                            group = CapacityGroup.Active;
                            (recycledIndex, deletedIndex) = AttributeIndex(stored, index.Length, file.Bytes);
                        }
                        else if (active.Contains(entry.Name)) group = CapacityGroup.Active;
                        else if (recycled.Contains(entry.Name)) group = CapacityGroup.Recycled;
                        else if (history.Contains(entry.Name)) group = CapacityGroup.History;
                    }
                    if (!files.TryGetValue(file.Identity, out var existing) || existing.Group > group)
                        files[file.Identity] = (file.Bytes, group);
                }
            }
            _ = ReadCurrentNoteIndex();
            var totals = files.Values.GroupBy(file => file.Group).ToDictionary(group => group.Key, group => group.Sum(file => file.Bytes));
            capacity = new(totals.GetValueOrDefault(CapacityGroup.Active) - recycledIndex - deletedIndex,
                totals.GetValueOrDefault(CapacityGroup.Recycled) + recycledIndex, totals.GetValueOrDefault(CapacityGroup.History),
                totals.GetValueOrDefault(CapacityGroup.Other) + deletedIndex);
            return new(Outcome.Success, "已统计便签数据实际占用。");
        }, preserveLayout: true).ConfigureAwait(false);
        if (!result.Succeeded) throw new IOException(result.Message);
        return capacity!;
    }

    private NotesDocument ReadCurrentNoteIndex()
    {
        CheckNotesImageArea();
        var stored = ReadNotes(NotesPath, notesDocument!.AreaId);
        CheckNotesRevision(stored, ReadDeletedNotes(stored));
        return stored;
    }

    private (long Recycled, long Deleted) AttributeIndex(NotesDocument stored, long logicalSize, long allocated)
    {
        using var recycled = new ByteCounter();
        using var deleted = new ByteCounter();
        foreach (var note in stored.Recycled ?? [])
            JsonSerializer.Serialize(deletedNotes.Contains(note.Id) ? deleted : recycled, note);
        foreach (var note in stored.Items.Where(note => deletedNotes.Contains(note.Id)))
            JsonSerializer.Serialize(deleted, note);
        // 多类正文共用同一个索引。按各类记录的序列化字节比例分配实际占用，余量归正常便签。
        var recycledShare = (long)(allocated * Math.Min(1, (double)recycled.Length / logicalSize));
        var deletedShare = (long)(allocated * Math.Min(1, (double)deleted.Length / logicalSize));
        return (recycledShare, Math.Min(allocated - recycledShare, deletedShare));
    }

    private HashSet<string> ImageNames(IEnumerable<DesktopNote> items) => items.SelectMany(item => item.ImagePlacements ?? [])
        .Select(entry => NoteImageName(entry.Image)).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private bool KnownNotesEntry(FileSystemInfo entry)
    {
        if ((entry.Attributes & FileAttributes.ReparsePoint) == 0 && IsFormatProtectionName(entry.Name)) return true;
        if ((entry.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0) return false;
        if (entry.Name is "notes.json" or DeletionJournalName || TryGetImageDigest(entry.Name, out _)) return true;
        return IsNotesTemporaryFile(entry.FullName) || entry.Name.StartsWith(DeletionJournalName + ".tmp-", StringComparison.Ordinal)
            && Guid.TryParseExact(entry.Name[(DeletionJournalName.Length + 5)..], "N", out _);
    }

    private bool TryGetImageDigest(string name, out string digest)
    {
        digest = "";
        if (!name.StartsWith(NoteImagePrefix, StringComparison.Ordinal)) return false;
        var tail = name.AsSpan(NoteImagePrefix.Length);
        if (tail.Length != 64 && (tail.Length != 97 || tail[64] != '-' || !Guid.TryParseExact(tail[65..], "N", out _))) return false;
        foreach (var digit in tail[..64])
            if (digit is not (>= '0' and <= '9' or >= 'A' and <= 'F')) return false;
        digest = tail[..64].ToString();
        return true;
    }

    private enum CapacityGroup { Active, Recycled, History, Other }

    private sealed class ByteCounter : Stream
    {
        private long length;
        public override long Length => length;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Position { get => length; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Flush() { }
        public override void Write(byte[] buffer, int offset, int count) => length += count;
        public override void Write(ReadOnlySpan<byte> buffer) => length += buffer.Length;
    }
}

internal static class NoteDiskFile
{
    private const uint ReadAccess = 0x80000000;
    private const uint DeleteAccess = 0x00010000;
    private const uint ReadAttributes = 0x80;
    private const uint OpenExisting = 3;
    private const uint OpenReparsePoint = 0x00200000;

    internal static (string Identity, long Bytes) Measure(string path)
    {
        if (!OperatingSystem.IsWindows()) return (path, new FileInfo(path).Length);
        using var handle = Open(path, ReadAttributes, FileShare.ReadWrite | FileShare.Delete);
        var identity = ContentFiles.Identity(handle) ?? throw new IOException($"无法确认文件身份：{Path.GetFileName(path)}");
        var total = AllocatedBytes(handle);
        foreach (var stream in WindowsDirectoryTransfer.NamedStreams(path).Keys)
        {
            using var named = Open(path + stream, ReadAttributes, FileShare.ReadWrite | FileShare.Delete);
            total += AllocatedBytes(named);
        }
        return (identity, total);
    }

    internal static void DeleteVerifiedImage(string path, string digest) => DeleteVerifiedFile(path, digest, image: true);

    internal static void DeleteVerifiedFile(string path, string digest, bool image = false)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("资源清理需要 Windows 文件身份保护。");
        using (var handle = Open(path, ReadAccess | DeleteAccess, FileShare.None))
        {
            if (!ContentFiles.IsOrdinaryFile(handle)) throw new IOException($"文件归属待核对：{Path.GetFileName(path)}");
            if (WindowsDirectoryTransfer.NamedStreams(path).Count > 0)
                throw new IOException($"图片包含归属待核对的数据流，已保留：{Path.GetFileName(path)}");
            using var stream = new FileStream(handle, FileAccess.Read);
            if (image && stream.Length is <= 0 or > NoteContentLimits.ImageBytes
                || Convert.ToHexString(SHA256.HashData(stream)) != digest)
                throw new InvalidDataException($"资源校验失败，已保留：{Path.GetFileName(path)}");
            // 使用已校验的句柄标记删除，避免路径被替换后删到另一个文件。
            byte delete = 1;
            if (!SetFileInformationByHandle(handle, 4, ref delete, sizeof(byte)))
                throw new Win32Exception();
        }
        try { _ = File.GetAttributes(path); }
        catch (FileNotFoundException) { return; }
        throw new IOException($"资源仍未释放：{Path.GetFileName(path)}");
    }

    private static long AllocatedBytes(SafeFileHandle handle) =>
        GetFileInformationByHandleEx(handle, 1, out var info, Marshal.SizeOf<FileStandardInfo>())
            ? info.AllocationSize : throw new Win32Exception();

    private static SafeFileHandle Open(string path, uint access, FileShare share)
    {
        var handle = CreateFile(WindowsPaths.NativePath(path), access, share, IntPtr.Zero, OpenExisting, OpenReparsePoint, IntPtr.Zero);
        if (!handle.IsInvalid) return handle;
        var error = new Win32Exception();
        handle.Dispose();
        throw new IOException($"{Path.GetFileName(path)}：{error.Message}", error);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileStandardInfo
    {
        internal long AllocationSize, EndOfFile;
        internal uint NumberOfLinks;
        internal byte DeletePending, Directory;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int type, out FileStandardInfo info, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int type, ref byte info, int size);
}
