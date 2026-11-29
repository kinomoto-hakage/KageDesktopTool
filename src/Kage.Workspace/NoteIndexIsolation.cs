using System.Text.Json;
using System.Text.Json.Nodes;

namespace Kage.Workspace;

public sealed partial class DesktopWorkspace
{
    private static NotesDocument ReadNoteRows(JsonElement root, int version)
    {
        var isolated = new List<IsolatedNote>();
        var identities = new HashSet<Guid>();
        var active = ReadRows("Items", false);
        var recycled = ReadRows("Recycled", true);
        if (isolated.Count == 0) return root.Deserialize<NotesDocument>()!;
        var adjusted = JsonNode.Parse(root.GetRawText())!.AsObject();
        adjusted["Items"] = active;
        adjusted["Recycled"] = recycled;
        return adjusted.Deserialize<NotesDocument>()! with { Isolated = isolated.ToArray() };

        JsonArray? ReadRows(string property, bool inRecycleBin)
        {
            if (!root.TryGetProperty(property, out var rows) || rows.ValueKind == JsonValueKind.Null)
            {
                if (!inRecycleBin) throw new InvalidDataException("找不到便签索引。");
                return null;
            }
            if (rows.ValueKind != JsonValueKind.Array || inRecycleBin && version < 3 && rows.GetArrayLength() != 0)
                throw new InvalidDataException("便签索引结构无效。");
            var healthy = new JsonArray();
            int index = 0;
            foreach (var row in rows.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("Id", out var idValue)
                    || idValue.ValueKind != JsonValueKind.String || !idValue.TryGetGuid(out var id) || id == Guid.Empty
                    || row.EnumerateObject().Count(field => field.NameEquals("Id")) != 1 || !identities.Add(id))
                    throw new InvalidDataException("某条便签的身份无法确认，索引保持只读。");
                DesktopNote? note = null;
                try { note = row.Deserialize<DesktopNote>(); }
                catch (JsonException) { }
                if (note != null && ValidNote(note) && ValidPlacements(note)
                    && (version != 1 || note.ImagePlacements is not { Count: > 0 })
                    && (version != 2 || (note.ImagePlacements ?? []).All(entry => entry.Image.StorageId == Guid.Empty)))
                    healthy.Add(JsonNode.Parse(row.GetRawText()));
                else isolated.Add(new(id, inRecycleBin, index, row.GetRawText()));
                index++;
            }
            return healthy;
        }
    }

    private static void WriteNoteRows(Stream stream, NotesDocument document)
    {
        if (document.Isolated.Length == 0)
        {
            JsonSerializer.Serialize(stream, document);
            return;
        }
        using var writer = new Utf8JsonWriter(stream);
        writer.WriteStartObject();
        foreach (var field in JsonSerializer.SerializeToElement(document).EnumerateObject())
        {
            if (field.Name is not ("Items" or "Recycled")) { field.WriteTo(writer); continue; }
            writer.WritePropertyName(field.Name);
            writer.WriteStartArray();
            foreach (var row in MergeIsolatedRows(document, field.Name == "Recycled", note => JsonSerializer.Serialize(note), note => note.Raw))
                writer.WriteRawValue(row);
            writer.WriteEndArray();
        }
        writer.WriteEndObject();
    }

    private static List<T> MergeIsolatedRows<T>(NotesDocument document, bool recycled, Func<DesktopNote, T> healthy, Func<IsolatedNote, T> damaged)
    {
        var isolatedDefault = document.Isolated.Any(item => item.Id == document.DefaultId && item.Index == 0 && !item.Recycled);
        var rows = (recycled ? document.Recycled ?? [] : document.Items)
            .Where(item => !isolatedDefault || item.Id != document.DefaultId).Select(healthy).ToList();
        foreach (var item in document.Isolated.Where(item => item.Recycled == recycled))
            rows.Insert(Math.Min(item.Index, rows.Count), damaged(item));
        return rows;
    }

    private sealed record IsolatedNote(Guid Id, bool Recycled, int Index, string Raw);
}
