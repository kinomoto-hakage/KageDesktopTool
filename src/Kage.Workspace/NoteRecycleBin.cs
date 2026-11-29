using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kage.Workspace;

public sealed partial class DesktopWorkspace
{
    private const string DeletionJournalName = "deleted-notes.json";

    public Task<OperationResult> RecycleNoteAsync(Guid id) => ChangeNotesAsync(document =>
    {
        var index = FindNote(document, id);
        if (id == document.DefaultId) throw new ArgumentException("默认便签不可删除。");
        return document with
        {
            Version = 3,
            Items = document.Items.Where(item => item.Id != id).ToArray(),
            Recycled = [.. document.Recycled ?? [], document.Items[index]],
            Order = document.Order ?? AllNoteIds(document),
            SelectedId = document.SelectedId == id ? document.DefaultId : document.SelectedId
        };
    });

    public Task<OperationResult> RestoreNoteAsync(Guid id) => ChangeNotesAsync(document =>
    {
        var item = document.Recycled?.SingleOrDefault(item => item.Id == id)
            ?? throw new ArgumentException("便签回收站中没有此条目。");
        var active = document.Items.Append(item).ToDictionary(note => note.Id);
        var order = document.Order ?? AllNoteIds(document);
        return document with
        {
            Items = order.Where(active.ContainsKey).Select(noteId => active[noteId]).ToArray(),
            Recycled = document.Recycled!.Where(item => item.Id != id).ToArray(),
            Order = order,
            SelectedId = id
        };
    });

    public Task<OperationResult> PurgeNotesAsync(IReadOnlyList<Guid> ids) => Run(() =>
    {
        CheckNotesImageArea();
        var current = notesDocument!;
        var requested = ids.ToHashSet();
        if (requested.Count == 0) return new(Outcome.Success, "便签回收站没有待删除条目。");
        if (!requested.IsSubsetOf((current.Recycled ?? []).Select(item => item.Id)))
            return new(Outcome.Failed, "只能永久删除便签回收站中的条目。");
        var stored = ReadNotes(NotesPath, current.AreaId);
        CheckNotesRevision(stored, ReadDeletedNotes(stored));
        CheckNoteFormatWritable(stored);

        // 删除决定独立于正文索引。正文旧版本只可在应用同一批删除决定后恢复。
        var path = Path.Combine(NotesPath, DeletionJournalName);
        var nextDeleted = deletedNotes.Union(requested).ToHashSet();
        WriteNotesFile(path, stream => JsonSerializer.Serialize(stream, new DeletedNotes(current.AreaId, nextDeleted.ToArray())),
            replace: WindowsPaths.Exists(path), durableName: true);
        deletedNotes = nextDeleted;
        foreach (var id in requested) committedNoteImages.Remove(id);
        var next = ApplyDeletedNotes(current, nextDeleted);
        PublishNotes(next);
        try { CompactDeletedNotes(stored); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return new(Outcome.Success, "永久删除已生效，旧索引尚有残留，请重试清理：" + error.Message);
        }
        return new(Outcome.Success, "已永久删除便签。");
    }, preserveLayout: true);

    private HashSet<Guid> ReadDeletedNotes(NotesDocument document, string? area = null)
    {
        var path = Path.Combine(area ?? NotesPath, DeletionJournalName);
        if (!WindowsPaths.Exists(path))
        {
            if (document.DeletionCount > 0) throw new InvalidDataException("找不到永久删除记录，已停止读取便签。");
            return [];
        }
        CheckAncestors(path);
        using var stream = File.OpenRead(path);
        var journal = JsonSerializer.Deserialize<DeletedNotes>(stream);
        if (journal?.AreaId != document.AreaId || journal.Ids is not { Length: > 0 } ids
            || ids.Length < document.DeletionCount || ids.Contains(Guid.Empty) || ids.Contains(document.DefaultId) || ids.Distinct().Count() != ids.Length)
            throw new InvalidDataException("永久删除记录损坏或归属不符。");
        return ids.ToHashSet();
    }

    private void CheckNotesRevision(NotesDocument stored, HashSet<Guid> deleted)
    {
        var current = notesDocument!;
        var effective = ApplyDeletedNotes(stored, deleted);
        if (current.Revision != stored.Revision || !deletedNotes.SetEquals(deleted)
            || !SameNoteIndex(current, effective) || !current.Isolated.SequenceEqual(effective.Isolated))
            throw new IOException("便签文件已在外部改变，原文件及当前输入均保留。请重启后核对。");
    }

    private static bool SameNoteIndex(NotesDocument first, NotesDocument second)
    {
        return first.Version == second.Version && first.SelectedId == second.SelectedId && first.DefaultId == second.DefaultId
            && (first.Order ?? []).SequenceEqual(second.Order ?? []) && (first.ProtectionIds ?? []).SequenceEqual(second.ProtectionIds ?? [])
            && first.Isolated.Select(note => (note.Id, note.Recycled, note.Raw)).SequenceEqual(second.Isolated.Select(note => (note.Id, note.Recycled, note.Raw)))
            && SameNotes(first.Items, second.Items) && SameNotes(first.Recycled ?? [], second.Recycled ?? []);

        static bool SameNotes(DesktopNote[] first, DesktopNote[] second) => first.Length == second.Length
            && first.Zip(second).All(pair => pair.First.Id == pair.Second.Id && pair.First.Title == pair.Second.Title
                && pair.First.Body == pair.Second.Body
                && (pair.First.ImagePlacements ?? []).SequenceEqual(pair.Second.ImagePlacements ?? []));
    }

    private static NotesDocument ApplyDeletedNotes(NotesDocument document, HashSet<Guid> deleted)
    {
        if (deleted.Count == 0) return document;
        return document with
        {
            Items = document.Items.Where(item => !deleted.Contains(item.Id)).ToArray(),
            Recycled = (document.Recycled ?? []).Where(item => !deleted.Contains(item.Id)).ToArray(),
            Order = document.Order?.Where(id => !deleted.Contains(id)).ToArray(),
            Isolated = document.Isolated.Where(note => !deleted.Contains(note.Id)).ToArray(),
            SelectedId = deleted.Contains(document.SelectedId) ? document.DefaultId : document.SelectedId
        };
    }

    private static Guid[] AllNoteIds(NotesDocument document) => AllNoteIds(document, false).Concat(AllNoteIds(document, true)).ToArray();

    private static IEnumerable<Guid> AllNoteIds(NotesDocument document, bool recycled) =>
        MergeIsolatedRows(document, recycled, note => note.Id, note => note.Id);

    private NotesDocument ForSave(NotesDocument document) => document with
    {
        Revision = Guid.NewGuid(),
        DeletionCount = deletedNotes.Count,
        Version = deletedNotes.Count > 0 ? 3 : document.Version
    };

    private void CompactDeletedNotes(NotesDocument stored)
    {
        if (deletedNotes.Count == 0 || stored.DeletionCount == deletedNotes.Count
            && !AllNoteIds(stored).Any(deletedNotes.Contains)) return;
        var compacted = ForSave(ApplyDeletedNotes(stored, deletedNotes));
        SaveNoteDocument(stored, compacted);
        PublishNotes(ReadNotes(NotesPath, stored.AreaId));
    }

    private sealed record DeletedNotes([property: JsonRequired] Guid AreaId, [property: JsonRequired] Guid[] Ids);
}
