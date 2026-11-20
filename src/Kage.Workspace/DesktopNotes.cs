using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kage.Workspace;

public sealed record DesktopNote([property: JsonRequired] Guid Id, [property: JsonRequired] string Title,
    [property: JsonRequired] string Body);
public sealed record NotesSnapshot(IReadOnlyList<DesktopNote> Items, Guid SelectedId);
public sealed record NotesArea([property: JsonRequired] Guid Id, [property: JsonRequired] string DirectoryName,
    [property: JsonRequired] bool Preparing);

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
            var area = state.NotesArea ?? PrepareNotesArea();
            if (area.Preparing) FinishNotesArea(area);
            var document = ReadNotes(NotesPath, area.Id);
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

    public Task<OperationResult> SaveNoteAsync(Guid id, string body, string? title = null) => ChangeNotesAsync(document =>
    {
        var index = FindNote(document, id);
        var item = document.Items[index];
        var updated = item with { Body = body, Title = title ?? item.Title };
        if (!ValidNote(updated)) throw new ArgumentException("请输入非空白的单行标题，并保留有效正文。");
        if (item == updated) return document;
        var items = document.Items.ToArray();
        items[index] = updated;
        return document with { Items = items };
    });

    private Task<OperationResult> ChangeNotesAsync(Func<NotesDocument, NotesDocument> change) => Run(() =>
    {
        if (blocked) return Locked();
        if (state.NotesArea is not { Preparing: false } area || notesDocument is not { } current)
            return new(Outcome.RecoveryRequired, "请先加载已确认归属的便签区。");
        var next = change(current);
        if (next == current) return new(Outcome.Success, "便签内容未改变。");
        if (ReadNotes(NotesPath, area.Id).Revision != current.Revision)
            return new(Outcome.RecoveryRequired, "便签文件已在外部改变，原文件及当前输入均保留。");
        next = next with { Revision = Guid.NewGuid() };
        WriteNotes(NotesPath, next, replace: true);
        PublishNotes(next);
        return new(Outcome.Success, "便签已保存。");
    }, preserveLayout: true);

    private string NotesPath => Path.Combine(state.Root, state.NotesArea!.DirectoryName);

    private bool IsNotesArea(string path) => state.NotesArea != null && SamePath(path, NotesPath);

    private NotesArea PrepareNotesArea()
    {
        var folderPaths = state.Folders.Select(ContentPath).Concat(state.RetainedFolders.Select(folder => folder.ContentPath)).ToArray();
        if (folderPaths.Any(path => SamePath(path, state.Root) || IsChild(state.Root, path)))
            throw new IOException("存储根目录位于已有内容文件夹内，无法独立建立便签数据区域。");
        var id = Guid.NewGuid();
        var area = new NotesArea(id, AvailableNotesDirectory(), true);
        var staged = StagedNotesPath(id);
        var item = new DesktopNote(Guid.NewGuid(), "默认便签", "");
        WindowsPaths.CreateExclusive(staged);
        WriteNotes(staged, new(1, id, Guid.NewGuid(), item.Id, item.Id, [item]), replace: false);
        SaveNotesArea(area);
        return area;
    }

    private void FinishNotesArea(NotesArea area)
    {
        var staged = StagedNotesPath(area.Id);
        // 中断后只能沿已登记的同一份完整数据继续；不存在完整暂存时保留现场。
        if (WindowsPaths.Exists(staged))
        {
            ReadNotes(staged, area.Id);
            if (WindowsPaths.Exists(NotesPath))
            {
                area = area with { DirectoryName = AvailableNotesDirectory() };
                SaveNotesArea(area);
            }
            Directory.Move(staged, NotesPath);
        }
        ReadNotes(NotesPath, area.Id);
        SaveNotesArea(area with { Preparing = false });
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
        if (document.Version > 1) throw new InvalidDataException("便签由较新版本创建，请更新程序。");
        if (document.Version != 1 || document.AreaId != id || document.Revision == Guid.Empty
            || document.Items is not { Length: > 0 } || document.Items.Any(item => item == null || !ValidNote(item))
            || document.Items[0].Id != document.DefaultId || !document.Items.Any(item => item.Id == document.SelectedId)
            || document.Items.Select(item => item.Id).Distinct().Count() != document.Items.Length)
            throw new InvalidDataException("便签版本、归属、默认项或索引无效。");
        return document;
    }

    private static void WriteNotes(string area, NotesDocument document, bool replace)
    {
        var file = NotesFile(area);
        var temporary = file + ".tmp-" + Guid.NewGuid().ToString("N");
        var created = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                created = true;
                JsonSerializer.Serialize(stream, document);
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
