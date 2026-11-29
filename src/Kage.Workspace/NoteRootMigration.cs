namespace Kage.Workspace;

public sealed partial class DesktopWorkspace
{
    internal static bool IsNotesDirectoryName(string name) => name == "便签数据"
        || name.StartsWith("便签数据 (", StringComparison.Ordinal) && name.EndsWith(')')
        && int.TryParse(name.AsSpan(6, name.Length - 7), out var number) && number >= 2;

    private RootMigrationItem[] PlanNoteMigration(string target, RootMigrationItem[] folders)
    {
        if (Directory.Exists(target) && Directory.EnumerateDirectories(target).Any(directory => HasNotesIndex(directory) || ContainsUnboundNotes(directory)))
            throw new MigrationConflict("目标根目录已有便签数据或待核对的便签索引，迁移未开始。");
        if (state.NotesArea == null) return folders;
        if (state.NotesArea is not { Phase: NotesAreaPhase.Ready } area)
            throw new IOException("请先完成原便签区域初始化，再迁移存储根目录。");
        _ = ValidateNoteMigrationArea(NotesPath, area.Id, checkCurrent: true);
        for (var number = 1; ; number++)
        {
            var destination = Path.Combine(target, number == 1 ? "便签数据" : $"便签数据 ({number})");
            if (!WindowsPaths.Exists(destination) && folders.All(item => !SamePath(item.DestinationPath, destination)))
                return [.. folders, new(area.Id, NotesPath, destination, null, IsNotes: true)];
        }
    }

    private List<string> ValidateNoteMigrationArea(string path, Guid id, bool checkCurrent)
    {
        var document = ReadNotes(path, id);
        var deleted = ReadDeletedNotes(document, path);
        foreach (var (directory, protection) in ReadFormatProtections(path, id))
            if (Directory.Exists(directory)) _ = VerifyProtectionFiles(directory, protection);
        if (checkCurrent && notesDocument != null) CheckNotesRevision(document, deleted);
        var unknown = new DirectoryInfo(path).EnumerateFileSystemInfos().FirstOrDefault(entry => !KnownNotesEntry(entry));
        if (unknown != null) throw new IOException($"便签内容的归属无法确认，迁移未执行：{unknown.FullName}");

        var issues = new List<string>();
        if (document.Isolated.Length != 0) issues.Add($"已原样迁移 {document.Isolated.Length} 条隔离便签记录，资源清理继续暂停。");
        foreach (var image in ApplyDeletedNotes(document, deleted).Items.Concat(document.Recycled ?? [])
            .SelectMany(item => item.ImagePlacements ?? []).Select(placement => placement.Image).Distinct())
        {
            var file = Path.Combine(path, NoteImageName(image));
            try { _ = ReadImage(file, image); }
            catch (Exception error) when (error is FileNotFoundException or InvalidDataException)
            { issues.Add($"保留便签原图片引用及占位：{Path.GetFileName(file)}。{error.Message}"); }
        }
        return issues;
    }

    private static string NoteMigrationStage(PendingRootMigration pending)
        => Path.Combine(pending.NewRoot, $".kage-notes-move-{pending.OperationId:N}");

    private RootMigrationItem CopyNotesForMigration(PendingRootMigration pending, RootMigrationItem item, CancellationToken cancellation)
    {
        var stage = NoteMigrationStage(pending);
        WindowsPaths.CreateExclusive(stage);
        item = item with { NotesStageIdentity = ContentFiles.Identity(stage) ?? throw new IOException("无法登记便签迁移暂存目录身份。") };
        SaveMigrationItem(item);
        var data = Path.Combine(stage, "data");
        WindowsPaths.CreateExclusive(data);
        WindowsDirectoryTransfer.CopyVerified(item.SourcePath, data, cancellation);
        cancellation.ThrowIfCancellationRequested();
        item = item with { NotesCopyIdentity = ContentFiles.Identity(data) ?? throw new IOException("无法登记便签迁移副本身份。"),
            NotesCopyDigest = WindowsDirectoryTransfer.MeasureTree(data, cancellation).Digest };
        SaveMigrationItem(item);
        Directory.Move(data, item.DestinationPath);
        return item;
    }

    private NoteMigrationResidue? RestoreNotesMigration(PendingRootMigration pending, RootMigrationItem item)
    {
        CheckAncestors(item.SourcePath);
        _ = ValidateNoteMigrationArea(item.SourcePath, item.FolderId, checkCurrent: false);
        CheckAncestors(pending.NewRoot);
        if (!Directory.Exists(pending.NewRoot)) throw new IOException("迁移目标根目录不可用，请重新连接后重试。");
        var stage = NoteMigrationStage(pending);
        if (WindowsPaths.Exists(stage))
        {
            CheckAncestors(stage);
            var data = Path.Combine(stage, "data");
            if (item.NotesStageIdentity != null && ContentFiles.Identity(stage) == item.NotesStageIdentity)
            {
                if (!WindowsPaths.Exists(data) && item.NotesCopyIdentity != null && ContentFiles.Identity(item.DestinationPath) == item.NotesCopyIdentity)
                {
                    CheckAncestors(item.DestinationPath);
                    Directory.Move(item.DestinationPath, data);
                }
                if (WindowsPaths.Exists(data))
                {
                    try { WindowsDirectoryTransfer.VerifySubset(data, item.SourcePath); }
                    catch (IOException) when (item.NotesCopyDigest != null && ContentFiles.Identity(data) == item.NotesCopyIdentity
                        && WindowsDirectoryTransfer.MeasureTree(data, CancellationToken.None).Digest == item.NotesCopyDigest)
                    {
                        // 源仍完整但已被外部修改。保留本次复制的历史字节，恢复旧位置的唯一写入权。
                        return new(item.SourcePath, stage);
                    }
                    WindowsDirectoryTransfer.RemoveVerifiedCopy(data, item.SourcePath);
                }
            }
            RemoveEmptyNoteMigrationStage(pending, item.NotesStageIdentity);
        }
        if (item.NotesCopyIdentity != null && ContentFiles.Identity(item.DestinationPath) == item.NotesCopyIdentity)
            throw new IOException($"目标位置仍有本次迁移副本：{item.DestinationPath}");
        return null;
    }

    private static void RemoveEmptyNoteMigrationStage(PendingRootMigration pending, string? identity)
    {
        var stage = NoteMigrationStage(pending);
        CheckAncestors(stage);
        if (identity != null && ContentFiles.Identity(stage) != identity || !WindowsDirectoryTransfer.EmptyWithoutStreams(stage))
            throw new IOException($"暂存目录仍有待核对的数据：{stage}");
        Directory.Delete(stage, false);
    }
}
