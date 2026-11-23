using System.Text.Json;

namespace Kage.Workspace;

public sealed class JsonWorkspaceStore(string directory) : IWorkspaceStore
{
    private string Primary => Path.Combine(directory, "workspace.json");
    private string Backup => Primary + ".bak";
    private string Temporary => Primary + ".tmp";
    private string NotesOwner => Path.Combine(directory, "workspace.notes-owner");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public StateRead Read()
    {
        if (!File.Exists(Primary) && !File.Exists(Backup) && !File.Exists(Temporary) && !WindowsPaths.Exists(NotesOwner)) return new(new());
        try
        {
            var state = ReadFile(Primary);
            CheckNotesOwner(state);
            return new(state);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or JsonException or ArgumentException)
        {
            if (!File.Exists(Backup)) throw new InvalidDataException($"状态不可读，停止写入以保留证据：{Primary}。{e.Message}", e);
            var backup = ReadFile(Backup);
            CheckNotesOwner(backup);
            if (backup.NotesArea is { Phase: NotesAreaPhase.Ready })
                throw new InvalidDataException("主状态不可核对，旧状态备份无法证明当前便签位置及迁移提交状态。已停止写入并保留两份状态。", e);
            return new(backup, true, $"主状态损坏或缺失：{e.Message}。已只读加载最近有效备份；需明确恢复后才能继续修改。");
        }
    }

    private static WorkspaceState ReadFile(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        RejectNewerFormat(document.RootElement);
        var state = document.RootElement.Deserialize<WorkspaceState>(Json)
            ?? throw new InvalidDataException("状态为空。");
        Validate(state);
        return state;
    }

    private static void Validate(WorkspaceState state)
    {
        if (state.Version > 1) throw new NewerDataFormatException($"工作区由较新版本创建（格式 {state.Version}），请更新程序。");
        if (state.Version != 1) throw new InvalidDataException($"工作区格式版本损坏：{state.Version}。");
        WindowsPaths.Root(state.Root);
        if (state.Folders == null || state.IconChoice is not ("a" or "b" or "c" or "d")) throw new InvalidDataException("状态字段无效。");
        if (state.PendingStartup is { } startup && startup.Enabled != (startup.TargetCommand != null))
            throw new InvalidDataException("未完成自启记录的目标配置与开关不一致。");
        if (new[] { state.PendingStartup != null, state.PendingCreate != null, state.PendingFolderChange != null, state.PendingRootMigration != null, state.PendingContentRename != null }.Count(value => value) > 1)
            throw new InvalidDataException("状态存在冲突的未完成操作。");
        if (state.RetainedFolders == null) throw new InvalidDataException("保留内容关联无效。");
        var retainedIds = new HashSet<Guid>();
        var shortcuts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var retained in state.RetainedFolders)
        {
            if (retained == null || retained.FolderId == Guid.Empty || !retainedIds.Add(retained.FolderId)
                || state.Folders.Any(folder => folder.Id == retained.FolderId)) throw new InvalidDataException("保留内容标识重复或仍在活动映射中。");
            WindowsPaths.Root(retained.ContentPath);
            if (!shortcuts.Add(WindowsPaths.Root(retained.ShortcutPath)) || !retained.ShortcutPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("保留快捷方式路径无效或重复。");
        }
        if (state.PendingFolderChange is { } change)
        {
            var source = state.Folders.SingleOrDefault(folder => folder.Id == change.FolderId)
                ?? throw new InvalidDataException("未完成 Folder 操作没有对应活动记录。");
            var destination = WindowsPaths.Root(change.Destination);
            var content = Path.Combine(source.ContentRoot ?? state.Root, source.Name);
            if (!Enum.IsDefined(change.Kind)
                || (change.Kind == FolderChangeKind.Rename && !string.Equals(Path.GetDirectoryName(destination), WindowsPaths.Root(source.ContentRoot ?? state.Root), StringComparison.OrdinalIgnoreCase))
                || (change.Kind == FolderChangeKind.KeepContents && !destination.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                || (change.Kind == FolderChangeKind.Recycle && !string.Equals(destination, content, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("未完成 Folder 操作的目标路径无效。");
        }
        if (state.PendingContentRename is { } contentRename)
        {
            if (!state.Folders.Any(folder => folder.Id == contentRename.FolderId) || string.IsNullOrWhiteSpace(contentRename.Identity))
                throw new InvalidDataException("未完成内容改名缺少 Folder 或可靠身份。");
            ValidateContentOrder(contentRename.OrderBeforeRename);
            WindowsPaths.Name(contentRename.SourceName);
            WindowsPaths.Name(contentRename.DestinationName);
            if (WindowsPaths.IsIdentityFile(contentRename.SourceName) || WindowsPaths.IsIdentityFile(contentRename.DestinationName))
                throw new InvalidDataException("未完成内容改名包含内部标识。");
        }
        var ids = new HashSet<Guid>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in state.Folders.Concat(state.PendingCreate is null ? [] : new[] { state.PendingCreate }))
        {
            if (folder == null || folder.Id == Guid.Empty || !ids.Add(folder.Id) || !names.Add(folder.Name)) throw new InvalidDataException("Folder 标识或名称重复／无效。");
            WindowsPaths.Name(folder.Name);
            if (folder.ContentRoot != null) WindowsPaths.Root(folder.ContentRoot);
            if (!Enum.IsDefined((ContentIconSize)folder.ListIconSize) || !Enum.IsDefined((ContentIconSize)folder.GridIconSize)
                || !Enum.IsDefined(folder.SortKey) || folder.CustomOrder?.Any(item => item == null) == true)
                throw new InvalidDataException("内容视图或排序字段无效。");
            ValidateContentOrder(folder.CustomOrder);
            ValidateContentOrder(folder.RenameOrder);
            if (folder.ViewMode is { } view && !Enum.IsDefined(view)
                || !Enum.IsDefined((ContentIconSize)folder.TileIconSize)
                || !FolderSizeLimits.Valid(folder)
                || !Enum.IsDefined(folder.HeaderPosition) || !Enum.IsDefined(folder.NameOrientation)
                || !double.IsFinite(folder.Opacity) || folder.Opacity is < 0 or > 1
                || folder.FrostedStrength is < 0 or > 100
                || folder.Color == null || !System.Text.RegularExpressions.Regex.IsMatch(folder.Color, "^#[0-9a-fA-F]{6}$"))
                throw new InvalidDataException("Folder 尺寸或外观无效。");
        }
        if (state.NotesLayout is { } layout && (state.NotesArea == null || !layout.Valid))
            throw new InvalidDataException("便签布局字段无效，已保留原配置。");
        if (state.NotesArea is { } notes)
        {
            WindowsPaths.Name(notes.DirectoryName);
            var path = Path.Combine(WindowsPaths.Root(state.Root), notes.DirectoryName);
            bool Overlaps(string other)
            {
                var full = WindowsPaths.Root(other);
                return string.Equals(path, full, StringComparison.OrdinalIgnoreCase)
                    || full.StartsWith(path + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || path.StartsWith(full + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            }
            if (notes.Id == Guid.Empty || !Enum.IsDefined(notes.Phase)
                || state.Folders.Any(folder => Overlaps(Path.Combine(folder.ContentRoot ?? state.Root, folder.Name)))
                || state.RetainedFolders.Any(folder => Overlaps(folder.ContentPath))
                || state.PendingCreate is { } pending && Overlaps(Path.Combine(pending.ContentRoot ?? state.Root, pending.Name)))
                throw new InvalidDataException("便签数据区域的标识或目录归属无效。");
        }
        if (state.PendingRootMigration is { } migration) ValidateMigration(state, migration);
        foreach (var residue in state.NoteMigrationResidues ?? [])
        {
            if (residue == null || !DesktopWorkspace.IsNotesDirectoryName(Path.GetFileName(WindowsPaths.Root(residue.Source)))
                || !Path.GetFileName(WindowsPaths.Root(residue.Stage)).StartsWith(".kage-notes-move-", StringComparison.Ordinal))
                throw new InvalidDataException("迁移残留记录路径无效。");
        }
    }

    private static void ValidateContentOrder(ContentOrderItem[]? order)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in order ?? [])
        {
            if (item == null) throw new InvalidDataException("内容顺序包含空项。");
            WindowsPaths.Name(item.Name);
            if (!names.Add(item.Name) || WindowsPaths.IsIdentityFile(item.Name))
                throw new InvalidDataException("内容顺序重复或包含内部标识。");
        }
    }

    private static void ValidateMigration(WorkspaceState state, PendingRootMigration migration)
    {
        var oldRoot = WindowsPaths.Root(migration.OldRoot);
        var newRoot = WindowsPaths.Root(migration.NewRoot);
        bool Same(string first, string second) => string.Equals(WindowsPaths.Root(first), WindowsPaths.Root(second), StringComparison.OrdinalIgnoreCase);
        if (migration.OperationId == Guid.Empty || !Same(oldRoot, state.Root) || Same(oldRoot, newRoot)
            || newRoot.StartsWith(oldRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || migration.Items == null || migration.Items.Length != state.Folders.Length + state.RetainedFolders.Length + (state.NotesArea == null ? 0 : 1))
            throw new InvalidDataException("根迁移日志的根目录、标识或清单无效。");
        var expected = state.Folders.Select(folder => (folder.Id, Path: Path.Combine(folder.ContentRoot ?? state.Root, folder.Name), Shortcut: (string?)null))
            .Concat(state.RetainedFolders.Select(folder => (folder.FolderId, Path: folder.ContentPath, Shortcut: (string?)folder.ShortcutPath)))
            .ToDictionary(folder => folder.Item1);
        var ids = new HashSet<Guid>();
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in migration.Items)
        {
            if (item == null || !ids.Add(item.FolderId) || !Enum.IsDefined(item.Phase)
                || !sources.Add(WindowsPaths.Root(item.SourcePath)) || !targets.Add(WindowsPaths.Root(item.DestinationPath))
                || Same(newRoot, item.SourcePath) || newRoot.StartsWith(Path.TrimEndingDirectorySeparator(item.SourcePath) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("根迁移逐项日志的路径或标识无效，停止写入。");
            if (item.IsNotes)
            {
                if (state.NotesArea is not { Phase: NotesAreaPhase.Ready } notes || item.FolderId != notes.Id || item.ShortcutPath != null
                    || !Same(item.SourcePath, Path.Combine(oldRoot, notes.DirectoryName))
                    || !Same(Path.GetDirectoryName(item.DestinationPath)!, newRoot) || !DesktopWorkspace.IsNotesDirectoryName(Path.GetFileName(item.DestinationPath)))
                    throw new InvalidDataException("便签迁移日志与原区域归属不一致。");
                continue;
            }
            if (!expected.TryGetValue(item.FolderId, out var folder) || !Same(item.SourcePath, folder.Path)
                || (folder.Shortcut == null ? item.ShortcutPath != null : item.ShortcutPath == null || !Same(item.ShortcutPath, folder.Shortcut))
                || !Same(item.DestinationPath, Path.Combine(newRoot, Path.GetFileName(folder.Path))))
                throw new InvalidDataException("根迁移逐项日志与正常映射不一致，停止写入。");
        }
        if (migration.Items.Count(item => item.IsNotes) != (state.NotesArea == null ? 0 : 1))
            throw new InvalidDataException("根迁移日志缺少便签区域。");
    }

    public void Save(WorkspaceState state)
    {
        Validate(state);
        CheckPrimaryFormat();
        CheckNotesOwner(state);
        Directory.CreateDirectory(directory);
        if (state.NotesArea is { Phase: NotesAreaPhase.Ready } notes) RegisterNotesOwner(notes.Id);
        // 刷新临时文件后在同目录原子替换，旧主文件成为最近有效备份。
        using (var file = new FileStream(Temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            JsonSerializer.Serialize(file, state, Json);
            file.Flush(true);
        }
        if (File.Exists(Primary)) File.Replace(Temporary, Primary, Backup);
        else File.Move(Temporary, Primary);
    }

    public void RestoreBackup()
    {
        CheckPrimaryFormat();
        var valid = ReadFile(Backup);
        CheckNotesOwner(valid);
        if (valid.NotesArea is { Phase: NotesAreaPhase.Ready })
            throw new InvalidDataException("旧状态备份无法证明当前便签位置及迁移提交状态，禁止覆盖。");
        if (File.Exists(Primary)) File.Copy(Primary, Primary + ".damaged-" + Guid.NewGuid().ToString("N"));
        // 显式恢复保留损坏证据及原备份，后续提交才轮换备份。
        using (var file = new FileStream(Temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            JsonSerializer.Serialize(file, valid, Json);
            file.Flush(true);
        }
        File.Move(Temporary, Primary, true);
    }

    private void CheckPrimaryFormat()
    {
        if (!File.Exists(Primary)) return;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(Primary));
            RejectNewerFormat(document.RootElement);
        }
        catch (JsonException) { }
    }

    private static void RejectNewerFormat(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("Version", out var value)
            && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var version) && version > 1)
            throw new NewerDataFormatException($"工作区由较新版本创建（格式 {version}），请更新程序。");
    }

    private void CheckNotesOwner(WorkspaceState state)
    {
        if (!WindowsPaths.Exists(NotesOwner)) return;
        if ((File.GetAttributes(NotesOwner) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0
            || !Guid.TryParseExact(File.ReadAllText(NotesOwner), "N", out var id) || id == Guid.Empty || state.NotesArea?.Id != id)
            throw new InvalidDataException("工作区已有便签启用记录，当前配置无法确认同一数据区域。已停止写入并保留现场。");
    }

    private void RegisterNotesOwner(Guid id)
    {
        if (WindowsPaths.Exists(NotesOwner)) return;
        var temporary = NotesOwner + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                file.Write(System.Text.Encoding.UTF8.GetBytes(id.ToString("N")));
                file.Flush(true);
            }
            File.Move(temporary, NotesOwner);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

internal sealed class NewerDataFormatException(string message) : Exception(message);
