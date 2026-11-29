using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kage.Workspace;

public sealed partial class DesktopWorkspace
{
    private const string ProtectionPrefix = ".kage-note-protection-";
    private const string UpgradePrefix = "notes-format-";
    private static readonly Guid NoteProcess = Guid.NewGuid();
    private string? formatNotice;

    private void SaveNoteDocument(NotesDocument before, NotesDocument after)
    {
        if (after.Version == before.Version)
        {
            WriteNotes(NotesPath, after, replace: true);
            return;
        }
        var id = Guid.NewGuid();
        // 发现占用时在写升级事务前返回，解除占用后可按原会话重试。
        using (File.Open(NotesFile(NotesPath), FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) { }
        var directory = Path.Combine(NotesPath, ProtectionPrefix + id.ToString("N"));
        var manifestPath = Path.Combine(NotesPath, UpgradePrefix + id.ToString("N") + ".json");
        var files = GetLiveNoteFiles();
        var fingerprints = files.ToDictionary(file => file.Name, file => Fingerprint(file.FullName), StringComparer.OrdinalIgnoreCase);
        var protection = new FormatProtection(id, before.AreaId, NoteProcess, after.Revision, after.Version, fingerprints);
        WriteProtection(manifestPath, protection, false);
        WindowsPaths.CreateExclusive(directory);
        foreach (var file in files)
        {
            var copy = Path.Combine(directory, file.Name);
            WindowsDirectoryTransfer.CopyAndFlush(file.FullName, copy);
            if (Fingerprint(copy) != fingerprints[file.Name]) throw new IOException($"便签保护副本校验失败：{file.Name}");
        }
        if (WindowsDirectoryTransfer.NamedStreams(NotesPath).Count != 0 || GetLiveNoteFiles().Length != files.Length
            || files.Any(file => Fingerprint(file.FullName) != fingerprints[file.Name]))
            throw new IOException("便签数据已改变或含额外数据流，格式转换已暂停，原件和副本保留。");
        WriteVerifiedNoteIndex(after with { ProtectionIds = [.. after.ProtectionIds ?? [], id] });
        WriteProtection(manifestPath, protection with { Committed = true }, true);
    }

    private FileInfo[] GetLiveNoteFiles() => new DirectoryInfo(NotesPath).EnumerateFileSystemInfos()
        .Where(entry => !IsFormatProtectionName(entry.Name))
        .Select(entry => entry is FileInfo file && KnownNotesEntry(file) ? file
            : throw new IOException($"便签保护副本无法确认内容归属：{entry.FullName}"))
        .ToArray();

    private static string Fingerprint(string path)
    {
        CheckAncestors(path);
        if (WindowsDirectoryTransfer.NamedStreams(path).Count != 0) throw new IOException($"便签文件含额外数据流，已保留：{path}");
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private void WriteVerifiedNoteIndex(NotesDocument document)
    {
        WriteNotesFile(NotesFile(NotesPath), stream => WriteNoteRows(stream, document), replace: true,
            verify: path =>
            {
                var candidate = ReadNotesFile(path, document.AreaId);
                if (candidate.Version != document.Version || candidate.Revision != document.Revision || !SameNoteIndex(candidate, document)
                    || !ReadDeletedNotes(candidate).SetEquals(deletedNotes))
                    throw new InvalidDataException("便签转换文件核对失败，未替换现有索引。");
            });
        _ = ReadNotes(NotesPath, document.AreaId);
    }

    private static Dictionary<string, FormatProtection> ReadFormatProtections(string area, Guid areaId)
    {
        var protections = new Dictionary<string, FormatProtection>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(area, UpgradePrefix + "*.json"))
        {
            CheckAncestors(file);
            using var stream = File.OpenRead(file);
            var protection = JsonSerializer.Deserialize<FormatProtection>(stream);
            if (protection == null || protection.Id == Guid.Empty || protection.AreaId != areaId
                || protection.CreatedBy == Guid.Empty || protection.Revision == Guid.Empty || protection.Version is < 2 or > 3
                || !Path.GetFileName(file).Equals(UpgradePrefix + protection.Id.ToString("N") + ".json", StringComparison.Ordinal)
                || protection.Files == null || !protection.Files.ContainsKey("notes.json"))
                throw new InvalidDataException($"便签升级记录损坏，已暂停修改：{file}");
            if (!protection.Committed)
                throw new InvalidDataException($"便签格式转换中断或尚未核对，原件和保护副本保留：{file}");
            var directory = Path.Combine(area, ProtectionPrefix + protection.Id.ToString("N"));
            CheckAncestors(directory);
            if (!protection.Cleaning && !Directory.Exists(directory))
                throw new IOException($"找不到便签保护副本，已暂停修改：{directory}");
            protections.Add(directory, protection);
        }
        foreach (var entry in Directory.EnumerateFileSystemEntries(area, ProtectionPrefix + "*"))
            if (!protections.ContainsKey(entry)) throw new IOException($"便签保护副本归属待核对，已暂停修改：{entry}");
        return protections;
    }

    private void CheckNoteFormatWritable(NotesDocument stored) => _ = ReadFormatProtections(NotesPath, stored.AreaId);

    private void RetireNoteProtections(NotesDocument stored)
    {
        var protections = ReadFormatProtections(NotesPath, stored.AreaId);
        var eligible = protections.Where(entry => entry.Value.CreatedBy != NoteProcess && entry.Value.Version <= stored.Version
            && stored.ProtectionIds?.Contains(entry.Value.Id) == true).ToArray();
        if (eligible.Length == 0 || stored.Isolated.Length != 0) return;
        formatNotice = null;
        try
        {
            _ = GetLiveNoteFiles();
            var active = ApplyDeletedNotes(stored, deletedNotes);
            foreach (var image in active.Items.Concat(active.Recycled ?? []).SelectMany(note => note.ImagePlacements ?? [])
                .Select(placement => placement.Image).Distinct())
                _ = ReadImage(NoteImagePath(image), image);
            WriteVerifiedNoteIndex(stored);
            foreach (var (directory, protection) in eligible)
            {
                var manifest = Path.Combine(NotesPath, UpgradePrefix + protection.Id.ToString("N") + ".json");
                if (Directory.Exists(directory))
                {
                    var files = VerifyProtectionFiles(directory, protection);
                    WriteProtection(manifest, protection with { Cleaning = true }, true);
                    foreach (var file in files) NoteDiskFile.DeleteVerifiedFile(file.FullName, protection.Files[file.Name]);
                    Directory.Delete(directory, false);
                }
                File.Delete(manifest);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or System.ComponentModel.Win32Exception)
        { formatNotice = "便签升级保护副本清理未完成，可在容量详情重试。" + error.Message; }
    }

    private static FileSystemInfo[] VerifyProtectionFiles(string directory, FormatProtection protection)
    {
        CheckAncestors(directory);
        if (WindowsDirectoryTransfer.NamedStreams(directory).Count != 0)
            throw new IOException($"保护目录含额外数据流，已保留：{directory}");
        var files = new DirectoryInfo(directory).GetFileSystemInfos();
        if (!protection.Cleaning && files.Length != protection.Files.Count || files.Any(file => file is not FileInfo
            || !protection.Files.TryGetValue(file.Name, out var digest) || Fingerprint(file.FullName) != digest))
            throw new IOException($"保护副本内容已变化，已保留：{directory}");
        return files;
    }

    private static bool IsFormatProtectionName(string name) => name.StartsWith(ProtectionPrefix, StringComparison.Ordinal)
        || name.StartsWith(UpgradePrefix, StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.Ordinal);

    private static void WriteProtection(string path, FormatProtection protection, bool replace) =>
        WriteNotesFile(path, stream => JsonSerializer.Serialize(stream, protection), replace, durableName: true);

    private sealed record FormatProtection([property: JsonRequired] Guid Id, [property: JsonRequired] Guid AreaId,
        [property: JsonRequired] Guid CreatedBy, [property: JsonRequired] Guid Revision, [property: JsonRequired] int Version,
        [property: JsonRequired] Dictionary<string, string> Files, bool Committed = false, bool Cleaning = false);
}
