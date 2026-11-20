using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kage.Workspace;

public sealed record DesktopNote([property: JsonRequired] Guid Id, [property: JsonRequired] string Title,
    [property: JsonRequired] string Body,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<NoteImagePlacement>? ImagePlacements = null);
public sealed record NotesSnapshot(IReadOnlyList<DesktopNote> Items, Guid SelectedId);
public enum NotesAreaPhase { Reserved, Prepared, Ready }
public sealed record NotesArea([property: JsonRequired] Guid Id, [property: JsonRequired] string DirectoryName,
    [property: JsonRequired] NotesAreaPhase Phase);

public sealed partial class DesktopWorkspace
{
    private NotesDocument? notesDocument;
    private volatile NotesSnapshot? notes;
    public NotesSnapshot? Notes => notes;

    public Task<OperationResult> OpenNotesAsync() => Run(() =>
    {
        if (blocked) return Locked();
        try
        {
            WindowsPaths.CheckRoot(state.Root, false);
            CheckAncestors(state.Root);
            var area = state.NotesArea ?? ReserveNotesArea();
            var document = area.Phase == NotesAreaPhase.Ready ? ReadNotes(NotesPath, area.Id) : FinishNotesArea(area);
            if (notesDocument != null && notesDocument.Revision != document.Revision)
                throw new IOException("便签文件已在外部改变，请重启后核对。");
            PublishNotes(document);
            return new(Outcome.Success, "便签区已加载。", NotesPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException
            or System.ComponentModel.Win32Exception)
        {
            return new(Outcome.RecoveryRequired, $"便签数据区域不可用，已保留原记录：{e.Message}", state.NotesArea == null ? null : NotesPath);
        }
    }, preserveLayout: true);

    public Task<OperationResult> CreateNoteAsync() => ChangeNotesAsync(document =>
    {
        var item = new DesktopNote(Guid.NewGuid(), "新便签", "");
        return document with { Items = [.. document.Items, item], SelectedId = item.Id };
    });

    public Task<OperationResult> SelectNoteAsync(Guid id) => ChangeNotesAsync(document =>
    {
        FindNote(document, id);
        return document with { SelectedId = id };
    });

    public Task<OperationResult> SaveNoteAsync(Guid id, string body, string? title = null,
        IReadOnlyList<NoteImagePlacement>? images = null) => ChangeNotesAsync(document =>
    {
        var index = FindNote(document, id);
        var item = document.Items[index];
        var placements = images ?? item.ImagePlacements ?? [];
        var oldPlacements = item.ImagePlacements ?? [];
        var sameImages = placements.SequenceEqual(oldPlacements);
        var updated = item with { Body = body, Title = title ?? item.Title,
            ImagePlacements = placements.Count == 0 ? null : Array.AsReadOnly(placements.ToArray()) };
        if (!ValidNote(updated)) throw new ArgumentException("请输入非空白的单行标题，并保留有效正文。");
        if (!ValidPlacements(updated)) throw new ArgumentException("便签图片位置、容量或引用无效。");
        if (body != item.Body && NoteContentLimits.CountCharacters(body) > NoteContentLimits.Characters
            && NoteContentLimits.CountCharacters(body) > NoteContentLimits.CountCharacters(item.Body))
            throw new ArgumentException("每条便签正文最多 10 万字，本次输入未保存。");
        if (body == item.Body && updated.Title == item.Title && sameImages) return document;
        // 已提交的损坏原图保留原位置。任何新增引用都必须指向已落盘且可读的独立副本。
        var retained = oldPlacements.Select(entry => entry.Image).ToHashSet();
        foreach (var image in placements.Select(entry => entry.Image).Distinct().Where(image => !retained.Contains(image)))
            ReadImage(NoteImagePath(image), image);
        var items = document.Items.ToArray();
        items[index] = updated;
        return document with { Items = items, Version = placements.Count == 0 ? document.Version : 2 };
    });

    private Task<OperationResult> ChangeNotesAsync(Func<NotesDocument, NotesDocument> change) => Run(() =>
    {
        if (blocked) return Locked();
        if (state.NotesArea is not { Phase: NotesAreaPhase.Ready } area || notesDocument is not { } current)
            return new(Outcome.RecoveryRequired, "请先加载已确认归属的便签区。");
        var next = change(current);
        if (next == current) return new(Outcome.Success, "便签内容未改变。");
        if (ReadNotes(NotesPath, area.Id).Revision != current.Revision)
            return new(Outcome.RecoveryRequired, "便签文件已在外部改变，原文件及当前输入均保留。");
        next = next with { Revision = Guid.NewGuid() };
        try { WriteNotes(NotesPath, next, replace: true); }
        catch (IOException error) when ((error.HResult & 0xffff) is 32 or 33)
        {
            return new(Outcome.Failed, "便签文件正在被其他程序占用，请关闭占用后重试。");
        }
        PublishNotes(next);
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
        if (Directory.EnumerateDirectories(state.Root, "便签数据*").Any(ContainsUnboundNotes))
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
        notesDocument = document;
        notes = new(Array.AsReadOnly(document.Items), document.SelectedId);
    }

    private static int FindNote(NotesDocument document, Guid id)
    {
        var index = Array.FindIndex(document.Items, note => note.Id == id);
        return index >= 0 ? index : throw new ArgumentException("便签不存在。");
    }

    private static bool ValidNote(DesktopNote item) => item.Id != Guid.Empty && !string.IsNullOrWhiteSpace(item.Title)
        && !item.Title.Contains('\r') && !item.Title.Contains('\n') && item.Body != null;

    private static string NotesFile(string area) => Path.Combine(area, "notes.json");

    private static NotesDocument ReadNotes(string area, Guid id)
    {
        var file = NotesFile(area);
        CheckAncestors(file);
        using var stream = File.OpenRead(file);
        var document = JsonSerializer.Deserialize<NotesDocument>(stream) ?? throw new InvalidDataException("便签文件为空。");
        if (document.Version > 2) throw new InvalidDataException("便签由较新版本创建，请更新程序。");
        if (document.Version is not (1 or 2) || document.AreaId != id || document.Revision == Guid.Empty
            || document.Items is not { Length: > 0 } || document.Items.Any(item => item == null || !ValidNote(item) || !ValidPlacements(item)
                || document.Version == 1 && item.ImagePlacements is { Count: > 0 })
            || document.Items[0].Id != document.DefaultId || !document.Items.Any(item => item.Id == document.SelectedId)
            || document.Items.Select(item => item.Id).Distinct().Count() != document.Items.Length)
            throw new InvalidDataException("便签版本、归属、默认项或索引无效。");
        return document with { Items = document.Items.Select(item => item.ImagePlacements is { Count: > 0 } placements
            ? item with { ImagePlacements = Array.AsReadOnly(placements.ToArray()) } : item with { ImagePlacements = null }).ToArray() };
    }

    private static void WriteNotes(string area, NotesDocument document, bool replace) =>
        WriteNotesFile(NotesFile(area), stream => JsonSerializer.Serialize(stream, document), replace);

    private static void WriteNotesFile(string file, Action<Stream> write, bool replace)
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
            if (replace) File.Replace(temporary, file, null);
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
        [property: JsonRequired] Guid SelectedId, [property: JsonRequired] DesktopNote[] Items);
}
