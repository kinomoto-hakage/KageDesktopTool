using System.Text.Json;
using System.Text.Json.Serialization;
using System.Runtime.InteropServices;

namespace Kage.Workspace;

public sealed record DesktopNote([property: JsonRequired] Guid Id, [property: JsonRequired] string Title,
    [property: JsonRequired] string Body,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<NoteImagePlacement>? ImagePlacements = null);
public sealed record NotesSnapshot(IReadOnlyList<DesktopNote> Items, Guid SelectedId, IReadOnlyList<DesktopNote> Recycled,
    string? Notice = null, string? CleanupNotice = null, Guid? DamagedDefaultId = null);
public enum NotesAreaPhase { Reserved, Prepared, Ready }
public sealed record NotesArea([property: JsonRequired] Guid Id, [property: JsonRequired] string DirectoryName,
    [property: JsonRequired] NotesAreaPhase Phase);

public sealed partial class DesktopWorkspace
{
    private NotesDocument? notesDocument;
    private HashSet<Guid> deletedNotes = [];
    private readonly Dictionary<Guid, HashSet<NoteImage>> committedNoteImages = [];
    private volatile NotesSnapshot? notes;
    public NotesSnapshot? Notes => notes;
    private bool NotesOpenBlocked => blocked && (state.PendingRootMigration == null || backupRestore);

    public Task<OperationResult> OpenNotesAsync() => Run(() =>
    {
        if (NotesOpenBlocked) return Locked();
        try
        {
            WindowsPaths.CheckRoot(state.Root, false);
            CheckAncestors(state.Root);
            var area = state.NotesArea ?? (blocked ? throw new IOException("请先恢复原位置，再建立便签区。") : ReserveNotesArea());
            var stored = area.Phase == NotesAreaPhase.Ready ? ReadNotes(NotesPath, area.Id) : FinishNotesArea(area);
            var deleted = ReadDeletedNotes(stored);
            if (notesDocument != null) CheckNotesRevision(stored, deleted);
            var document = ApplyDeletedNotes(stored, deleted);
            deletedNotes = deleted;
            CheckNoteFormatWritable(stored);
            if (!blocked) RetireNoteProtections(stored);
            PublishNotes(document);
            return new(Outcome.Success, notes!.Notice ?? "便签区已加载。", NotesPath);
        }
        catch (NewerDataFormatException e) { return new(Outcome.RecoveryRequired, e.Message, NotesPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException
            or System.ComponentModel.Win32Exception)
        {
            return new(Outcome.RecoveryRequired, $"便签数据区域不可用，已保留原记录：{e.Message}", state.NotesArea == null ? null : NotesPath);
        }
    }, preserveLayout: true);

    private bool CanRestoreSavedNotesLayout()
    {
        if (NotesOpenBlocked || state.NotesArea is not { Phase: NotesAreaPhase.Ready } area) return false;
        try
        {
            WindowsPaths.CheckRoot(state.Root, false);
            var stored = ReadNotes(NotesPath, area.Id);
            _ = ReadDeletedNotes(stored);
            CheckNoteFormatWritable(stored);
            return true;
        }
        catch (Exception error) when (error is NewerDataFormatException or IOException or UnauthorizedAccessException
            or JsonException or InvalidDataException or System.ComponentModel.Win32Exception) { return false; }
    }

    public Task<OperationResult> CreateNoteAsync() => ChangeNotesAsync(document =>
    {
        var item = new DesktopNote(Guid.NewGuid(), "新便签", "");
        return document with
        {
            Items = [.. document.Items, item],
            SelectedId = item.Id,
            Order = document.Order is { } order ? [.. order, item.Id] : null
        };
    });

    public Task<OperationResult> SelectNoteAsync(Guid id) => ChangeNotesAsync(document =>
    {
        FindNote(document, id);
        return document with { SelectedId = id };
    });

    public Task<OperationResult> SaveNoteAsync(Guid id, string body, string? title = null,
        IReadOnlyList<NoteImagePlacement>? images = null, IReadOnlyList<NoteImage>? historyImages = null) => ChangeNotesAsync(document =>
    {
        if (document.Isolated.Any(item => item.Id == id)) throw new InvalidDataException("该便签已隔离，原记录保持只读。");
        var index = FindNote(document, id);
        var item = document.Items[index];
        var placements = images ?? item.ImagePlacements ?? [];
        var oldPlacements = item.ImagePlacements ?? [];
        var sameImages = placements.SequenceEqual(oldPlacements);
        var updated = item with { Body = body, Title = title ?? item.Title,
            ImagePlacements = placements.Count == 0 ? null : Array.AsReadOnly(placements.ToArray()) };
        if (!ValidNote(updated)) throw new ArgumentException("请输入非空白的单行标题，并保留有效正文。");
        if (!ValidPlacements(updated)) throw new ArgumentException("便签图片位置、容量或引用无效。");
        if (NoteContentLimits.IncreasesTextBeyondLimit(item.Body, body))
            throw new ArgumentException("每条便签正文最多 10 万字，本次输入未保存。");
        if (body == item.Body && updated.Title == item.Title && sameImages) return document;
        // 会话内可撤销已提交占位的移除。首次使用的原图必须完整落盘并可读。
        var known = committedNoteImages[id];
        var previousCounts = oldPlacements.CountBy(entry => entry.Image).ToDictionary();
        var restoredCounts = (historyImages ?? []).CountBy(image => image).ToDictionary();
        var newImages = placements.CountBy(entry => entry.Image)
            .Where(entry => entry.Value > previousCounts.GetValueOrDefault(entry.Key)
                + (known.Contains(entry.Key) ? restoredCounts.GetValueOrDefault(entry.Key) : 0))
            .Select(entry => entry.Key).ToArray();
        var unknown = placements.Count(entry => entry.Image.Size == 0);
        if (newImages.Length > 0 && unknown != 0
            && (unknown >= oldPlacements.Count(entry => entry.Image.Size == 0) || placements.Count > oldPlacements.Count
                || placements.Sum(entry => (long)entry.Image.Size) + (long)unknown * NoteContentLimits.ImageBytes > NoteContentLimits.TotalImageBytes))
            throw new ArgumentException("便签图片大小未知，无法确认本次变动符合容量限制。");
        foreach (var image in newImages)
            ReadImage(NoteImagePath(image), image);
        var items = document.Items.ToArray();
        items[index] = updated;
        var imageVersion = placements.Any(entry => entry.Image.StorageId != Guid.Empty || entry.Image.Size == 0) ? 3 : 2;
        return document with { Items = items, Version = placements.Count == 0 ? document.Version : Math.Max(imageVersion, document.Version) };
    });

    private Task<OperationResult> ChangeNotesAsync(Func<NotesDocument, NotesDocument> change) => Run(() =>
    {
        if (blocked) return Locked();
        if (state.NotesArea is not { Phase: NotesAreaPhase.Ready } area || notesDocument is not { } current)
            return new(Outcome.RecoveryRequired, "请先加载已确认归属的便签区。");
        var next = change(current);
        if (next == current) return new(Outcome.Success, "便签内容未改变。");
        var stored = ReadNotes(NotesPath, area.Id);
        CheckNotesRevision(stored, ReadDeletedNotes(stored));
        CheckNoteFormatWritable(stored);
        next = ForSave(next);
        try { SaveNoteDocument(stored, next); }
        catch (IOException error) when ((error.HResult & 0xffff) is 32 or 33)
        {
            return new(Outcome.Failed, "便签文件正在被其他程序占用，请关闭占用后重试。");
        }
        PublishNotes(ReadNotes(NotesPath, area.Id));
        return new(Outcome.Success, "便签已保存。");
    }, preserveLayout: true);

    private string NotesPath => Path.Combine(state.Root, state.NotesArea!.DirectoryName);

    private bool IsNotesArea(string path) => state.NotesArea != null && SamePath(path, NotesPath);

    private bool TouchesNotesArea(string source, string target)
    {
        if (state.NotesArea is not { } area) return false;
        bool Touches(string path) => SamePath(source, path) || IsChild(source, path) || IsChild(path, source)
            || SamePath(target, path) || IsChild(target, path);
        return Touches(NotesPath) || area.Phase != NotesAreaPhase.Ready && Touches(StagedNotesPath(area.Id));
    }

    private NotesArea ReserveNotesArea()
    {
        var folderPaths = state.Folders.Select(ContentPath).Concat(state.RetainedFolders.Select(folder => folder.ContentPath)).ToArray();
        if (folderPaths.Any(path => SamePath(path, state.Root) || IsChild(state.Root, path)))
            throw new IOException("存储根目录位于已有内容文件夹内，无法独立建立便签数据区域。");
        if (Directory.EnumerateDirectories(state.Root).Any(path => HasNotesIndex(path) || ContainsUnboundNotes(path)
            || Path.GetFileName(path).StartsWith(".kage-notes-", StringComparison.Ordinal)))
            throw new IOException("根目录已有便签数据，但工作区没有相应归属记录。请核对原工作区配置。");
        var area = new NotesArea(Guid.NewGuid(), AvailableNotesDirectory(), NotesAreaPhase.Reserved);
        SaveNotesArea(area);
        return area;
    }

    private static bool ContainsUnboundNotes(string directory)
    {
        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) return false;
        var file = NotesFile(directory);
        if (!File.Exists(file) || (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) return false;
        try
        {
            using var stream = File.OpenRead(file);
            var document = JsonSerializer.Deserialize<NotesDocument>(stream);
            return document is { AreaId: var id, DefaultId: var defaultId } && id != Guid.Empty && defaultId != Guid.Empty;
        }
        catch (JsonException) { return false; }
    }

    private static bool HasNotesIndex(string path) => IsNotesDirectoryName(Path.GetFileName(path)) && WindowsPaths.Exists(NotesFile(path));

    private NotesDocument FinishNotesArea(NotesArea area)
    {
        var staged = StagedNotesPath(area.Id);
        if (area.Phase == NotesAreaPhase.Reserved)
        {
            // 创建暂存目录前，让主配置和备份都能找回同一个事务。
            SaveNotesArea(area);
            if (!Directory.Exists(staged)) WindowsPaths.CreateExclusive(staged);
            CheckAncestors(staged);
            if (!File.Exists(NotesFile(staged)))
            {
                if (Directory.EnumerateFileSystemEntries(staged).Any(path => !IsNotesTemporaryFile(path)))
                    throw new IOException("便签初始化暂存目录存在无法确认归属的内容。");
                var item = new DesktopNote(Guid.NewGuid(), "默认便签", "");
                WriteNotes(staged, new(1, area.Id, Guid.NewGuid(), item.Id, item.Id, [item]), replace: false);
            }
            ReadNotes(staged, area.Id);
            area = area with { Phase = NotesAreaPhase.Prepared };
            SaveNotesArea(area);
        }
        // 完整便签一旦登记，缺失时停止。提升目录前同步配置备份，使备份也无法重新初始化。
        if (WindowsPaths.Exists(staged))
        {
            ReadNotes(staged, area.Id);
            if (WindowsPaths.Exists(NotesPath))
            {
                area = area with { DirectoryName = AvailableNotesDirectory() };
                SaveNotesArea(area);
            }
            SaveNotesArea(area);
            Directory.Move(staged, NotesPath);
        }
        var document = ReadNotes(NotesPath, area.Id);
        SaveNotesArea(area with { Phase = NotesAreaPhase.Ready });
        return document;
    }

    private static bool IsNotesTemporaryFile(string path)
    {
        const string prefix = "notes.json.tmp-";
        var name = Path.GetFileName(path);
        return name.StartsWith(prefix, StringComparison.Ordinal) && Guid.TryParseExact(name[prefix.Length..], "N", out _)
            && (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0;
    }

    private void SaveNotesArea(NotesArea area)
    {
        var next = state with { NotesArea = area };
        store.Save(next);
        state = next;
        if (!snapshot.NotesConfigured) snapshot = snapshot with { NotesConfigured = true };
    }

    private string StagedNotesPath(Guid id) => Path.Combine(state.Root, $".kage-notes-{id:N}");

    private string AvailableNotesDirectory()
    {
        for (var index = 1; ; index++)
        {
            var name = index == 1 ? "便签数据" : $"便签数据 ({index})";
            var path = Path.Combine(state.Root, name);
            if (!WindowsPaths.Exists(path) && !state.Folders.Any(folder => SamePath(path, ContentPath(folder)))
                && !state.RetainedFolders.Any(folder => SamePath(path, folder.ContentPath)))
                return name;
        }
    }

    private void PublishNotes(NotesDocument document)
    {
        foreach (var item in document.Items.Concat(document.Recycled ?? []))
        {
            if (!committedNoteImages.TryGetValue(item.Id, out var known))
                committedNoteImages.Add(item.Id, known = []);
            known.UnionWith((item.ImagePlacements ?? []).Select(entry => entry.Image));
        }
        notesDocument = document;
        var notice = document.Isolated.Length == 0 ? null : $"已隔离 {document.Isolated.Length} 条损坏便签，原件保留。资源清理已暂停。";
        notes = new(Array.AsReadOnly(document.Items), document.SelectedId, Array.AsReadOnly(document.Recycled ?? []), notice, formatNotice,
            document.Isolated.Any(item => item.Id == document.DefaultId) ? document.DefaultId : null);
    }

    private static int FindNote(NotesDocument document, Guid id)
    {
        var index = Array.FindIndex(document.Items, note => note.Id == id);
        return index >= 0 ? index : throw new ArgumentException("便签不存在。");
    }

    private static bool ValidNote(DesktopNote item) => item.Id != Guid.Empty && !string.IsNullOrWhiteSpace(item.Title)
        && !item.Title.Contains('\r') && !item.Title.Contains('\n') && item.Body != null;

    private static string NotesFile(string area) => Path.Combine(area, "notes.json");

    private static NotesDocument ReadNotes(string area, Guid id) => ReadNotesFile(NotesFile(area), id);

    private static NotesDocument ReadNotesFile(string file, Guid id)
    {
        CheckAncestors(file);
        using var stream = File.OpenRead(file);
        using var raw = JsonDocument.Parse(stream);
        var root = raw.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Version", out var value)
            || value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var version))
            throw new InvalidDataException("便签版本字段无效。");
        if (version > 3) throw new NewerDataFormatException($"便签由较新版本创建（格式 {version}），请更新程序。");
        var document = ReadNoteRows(root, version);
        var recycled = document.Recycled ?? [];
        var ids = AllNoteIds(document);
        if (document.Version is not (1 or 2 or 3) || document.AreaId != id || document.Revision == Guid.Empty
            || document.DeletionCount < 0 || document.Version < 3 && (recycled.Length > 0 || document.DeletionCount != 0 || document.Order != null)
            || document.ProtectionIds is { } protections && (version == 1 || protections.Contains(Guid.Empty) || protections.Distinct().Count() != protections.Length)
            || document.Items == null || document.Items.Concat(recycled).Any(item => item == null || !ValidNote(item) || !ValidPlacements(item)
                || document.Version == 1 && item.ImagePlacements is { Count: > 0 }
                || document.Version == 2 && (item.ImagePlacements ?? []).Any(entry => entry.Image.StorageId != Guid.Empty))
            || ids.Length == 0 || ids[0] != document.DefaultId || !ids.Contains(document.SelectedId)
            || !document.Items.Any(item => item.Id == document.SelectedId) && !document.Isolated.Any(item => !item.Recycled && item.Id == document.SelectedId)
            || ids.Distinct().Count() != ids.Length)
            throw new InvalidDataException("便签版本、归属、默认项或索引无效。");
        if (document.Order is { } order && (order.Length != ids.Length
            || order[0] != document.DefaultId || !order.ToHashSet().SetEquals(ids)))
            throw new InvalidDataException("便签创建顺序记录损坏。");
        var active = document.Items.Select(Freeze).ToArray();
        if (document.Isolated.Any(item => !item.Recycled && item.Index == 0 && item.Id == document.DefaultId))
            active = [new(document.DefaultId, "默认便签（损坏）", ""), .. active];
        return document with { Items = active, Recycled = recycled.Select(Freeze).ToArray(),
            SelectedId = document.Items.Any(item => item.Id == document.SelectedId) ? document.SelectedId : document.DefaultId };

        static DesktopNote Freeze(DesktopNote item) => item.ImagePlacements is { Count: > 0 } placements
            ? item with { ImagePlacements = Array.AsReadOnly(placements.ToArray()) } : item with { ImagePlacements = null };
    }

    private static void WriteNotes(string area, NotesDocument document, bool replace) =>
        WriteNotesFile(NotesFile(area), stream => WriteNoteRows(stream, document), replace);

    private static void WriteNotesFile(string file, Action<Stream> write, bool replace, bool durableName = false, Action<string>? verify = null)
    {
        var temporary = file + ".tmp-" + Guid.NewGuid().ToString("N");
        var created = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                created = true;
                write(stream);
                stream.Flush(flushToDisk: true);
            }
            verify?.Invoke(temporary);
            if (durableName && OperatingSystem.IsWindows())
            {
                const int writeThrough = 8, replaceExisting = 1;
                if (!MoveFileEx(WindowsPaths.NativePath(temporary), WindowsPaths.NativePath(file), writeThrough | (replace ? replaceExisting : 0)))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            }
            else if (replace) File.Replace(temporary, file, null);
            else File.Move(temporary, file);
            created = false;
        }
        finally
        {
            // 临时写入失败不影响现有提交，清理失败时保留原始保存错误。
            try { if (created) File.Delete(temporary); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private sealed record NotesDocument([property: JsonRequired] int Version, [property: JsonRequired] Guid AreaId,
        [property: JsonRequired] Guid Revision, [property: JsonRequired] Guid DefaultId,
        [property: JsonRequired] Guid SelectedId, [property: JsonRequired] DesktopNote[] Items,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DesktopNote[]? Recycled = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int DeletionCount = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid[]? Order = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid[]? ProtectionIds = null)
    {
        [JsonIgnore] public IsolatedNote[] Isolated { get; init; } = [];
    }
}
