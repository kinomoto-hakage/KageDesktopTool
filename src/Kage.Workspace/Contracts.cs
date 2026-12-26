using System.Text.Json.Serialization;

namespace Kage.Workspace;

public enum ConflictChoice { Ask, KeepBoth, Skip, Cancel }
public enum Outcome { Success, Conflict, Skipped, Cancelled, Failed, RecoveryRequired }
public enum FolderDeleteChoice { KeepContents, Recycle, Cancel }
public enum ContentSortKey { Name, Modified, Size, Custom }
public enum ContentView { Grid, List, Tile }
public enum ContentIconSize { Small = 16, Medium = 32, Large = 48, ExtraLarge = 96 }
[Flags]
public enum ResizeEdges { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8 }
public enum HeaderPosition { Top, Bottom, Left, Right }
public enum NameOrientation { Horizontal, Vertical }
public sealed record ContentOrderItem(string Name, string? Identity = null);
public sealed record OperationResult(Outcome Outcome, string Message, string? ActualPath = null)
{
    public bool Succeeded => Outcome == Outcome.Success;
}

// 位置使用屏幕物理像素，尺寸使用 DIP；布局按显示器 Scale 换算边界。
public sealed record DisplayBounds(int X, int Y, int Width, int Height)
{
    internal bool ContainsPoint(int x, int y) => x >= X && x < (long)X + Width && y >= Y && y < (long)Y + Height;
}
public sealed record DisplayArea(int X, int Y, int Width, int Height, double Scale = 1)
{
    // 工作区决定合法落点；包含任务栏的完整监视器范围决定鼠标的目标屏。
    public DisplayBounds? MonitorBounds { get; init; }
    public string? DeviceName { get; init; }
    internal bool ContainsPointer(int x, int y)
    {
        var bounds = MonitorBounds ?? new(X, Y, Width, Height);
        return x >= bounds.X && y >= bounds.Y && x < (long)bounds.X + bounds.Width && y < (long)bounds.Y + bounds.Height;
    }
}
public sealed record FolderRecord([property: JsonRequired] Guid Id, [property: JsonRequired] string Name,
    [property: JsonRequired] int X = 0, [property: JsonRequired] int Y = 0,
    [property: JsonRequired] double HeaderWidth = 300, [property: JsonRequired] double HeaderHeight = 48, [property: JsonRequired] double BodyHeight = 260,
    [property: JsonRequired] bool Expanded = false, [property: JsonRequired] bool Grid = true,
    [property: JsonRequired] string Color = "#666666", [property: JsonRequired] double Opacity = .68,
    string? ContentRoot = null, bool LayoutHidden = false,
    int ListIconSize = (int)ContentIconSize.Medium, int GridIconSize = (int)ContentIconSize.Large, ContentSortKey SortKey = ContentSortKey.Name,
    bool SortDescending = false, ContentOrderItem[]? CustomOrder = null,
    HeaderPosition HeaderPosition = HeaderPosition.Top, NameOrientation NameOrientation = NameOrientation.Horizontal,
    double SideHeaderWidth = 96, bool Frosted = false, int FrostedStrength = 50,
    ContentView? ViewMode = null, int TileIconSize = (int)ContentIconSize.Large, ContentOrderItem[]? RenameOrder = null)
{
    // 缺少三视图字段的历史配置直接映射，不重写合法布局或旧档位。
    [JsonIgnore] public ContentView View => ViewMode ?? (Grid ? ContentView.Grid : ContentView.List);
    [JsonIgnore] public int IconSize => View switch
    { ContentView.Grid => GridIconSize, ContentView.List => ListIconSize, _ => TileIconSize };
}
public sealed record ContentEntry(string ActualPath, string Name, bool IsDirectory, long? ModifiedTicks, long? Length,
    string? Identity = null)
{
    public bool IsShortcut => !IsDirectory && (Name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
        || Name.EndsWith(".url", StringComparison.OrdinalIgnoreCase));
    public string DisplayName => IsShortcut
        ? Name[..^4] : Name;
}
public sealed record FolderSnapshot(FolderRecord Folder, string ActualPath, bool Visible, int? FileCount, string? Notice)
{
    public IReadOnlyList<ContentEntry> Entries { get; init; } = [];
    public double DisplayScale { get; init; } = 1;
}
public sealed record WorkspaceSnapshot(string Root, bool StartupEnabled, string IconChoice,
    IReadOnlyList<FolderSnapshot> Folders, bool RecoveryRequired, IReadOnlyList<string> Notices)
{
    public bool DesktopAvailable { get; init; }
    public bool FoldersVisible { get; init; } = true;
    public bool DesktopDoubleClickEnabled { get; init; } = true;
    public bool NotificationsEnabled { get; init; } = true;
    public bool TaskOnCurrentDesktopOnly { get; init; }
    public PendingRootMigration? RootMigration { get; init; }
    public IReadOnlyList<MigrationRecoveryItem> MigrationRecovery { get; init; } = [];
    public bool NotesConfigured { get; init; }
    public NotesLayoutSnapshot? NotesLayout { get; init; }

    // 调用方先用原生命中确定候选 Folder，再按投递时的屏幕物理坐标排除上层便签与书签。
    public MoveTarget? FolderDropTarget(Guid id, int x, int y)
    {
        var folder = Folders.FirstOrDefault(item => item.Folder.Id == id);
        if (!FoldersVisible || folder is not { Visible: true } || NotesLayout?.Covers(x, y) == true) return null;
        var bounds = NearestPlacement.FolderBounds(folder.Folder, folder.DisplayScale);
        return bounds.ContainsPoint(x, y) ? MoveTarget.Folder(id) : null;
    }
}

public interface IDesktopWorkspace
{
    WorkspaceSnapshot Snapshot { get; }
    NotesSnapshot? Notes { get; }
    Task<OperationResult> InitializeAsync(IReadOnlyList<DisplayArea> displays, bool enableNotesLayout = false);
    Task<OperationResult> OpenNotesAsync();
    Task<OperationResult> EnableNotesLayoutAsync();
    Task<OperationResult> ShowNotesAsync();
    Task<OperationResult> HideNotesAsync();
    Task<OperationResult> SetNotesPinnedAsync(bool pinned);
    Task<OperationResult> SwitchNotesSideAsync();
    NotesLayoutInteraction? BeginNotesLayout(NotesLayoutGesture gesture, ResizeEdges edges = ResizeEdges.None);
    Task<OperationResult> CommitNotesLayoutAsync(NotesLayoutInteraction interaction);
    Task<OperationResult> CreateNoteAsync();
    Task<OperationResult> SelectNoteAsync(Guid id);
    Task<OperationResult> SaveNoteAsync(Guid id, string body, string? title = null,
        IReadOnlyList<NoteImagePlacement>? images = null, IReadOnlyList<NoteImage>? historyImages = null);
    Task<OperationResult> RecycleNoteAsync(Guid id);
    Task<OperationResult> RestoreNoteAsync(Guid id);
    Task<OperationResult> PurgeNotesAsync(IReadOnlyList<Guid> ids);
    Task<NoteImage> StageNoteImageAsync(byte[] bytes, NoteImageInfo info, CancellationToken cancellation = default, bool independent = false);
    Task ReleaseStagedNoteImagesAsync(IReadOnlyList<NoteImage> images);
    Task<byte[]> ReadNoteImageAsync(NoteImage image, CancellationToken cancellation = default);
    Task<OperationResult> ExportNoteImageAsync(NoteImage image, string destination);
    Task<OperationResult> CleanNoteResourcesAsync(IReadOnlyList<NoteImage> sessionImages);
    Task<NoteCapacity> ReadNoteCapacityAsync(IReadOnlyList<NoteImage> sessionImages);
    Task<OperationResult> LocateNoteDataAsync();
    Task<OperationResult> SelectRootAsync(string root);
    Task<OperationResult> MigrateRootAsync(string root, IProgress<RootMigrationProgress>? progress = null, CancellationToken cancellation = default);
    Task<OperationResult> RecoverRootMigrationAsync(IProgress<RootMigrationProgress>? progress = null);
    Task<OperationResult> CreateFolderAsync(string name, ConflictChoice conflict = ConflictChoice.Ask, CancellationToken cancellation = default);
    Task<OperationResult> RenameFolderAsync(Guid id, string name, ConflictChoice conflict = ConflictChoice.Ask, CancellationToken cancellation = default);
    Task<OperationResult> DeleteFolderAsync(Guid id, FolderDeleteChoice choice, ConflictChoice conflict = ConflictChoice.Ask, CancellationToken cancellation = default);
    Task<OperationResult> SetStartupAsync(bool enabled);
    Task<OperationResult> SetNotificationsAsync(bool enabled);
    Task<OperationResult> SetDesktopDoubleClickAsync(bool enabled);
    Task<OperationResult> SetTaskOnCurrentDesktopOnlyAsync(bool currentOnly);
    Task<OperationResult> RestoreBackupAsync();
    Task<OperationResult> ConfirmPendingCreateAsync();
    Task<OperationResult> RefreshAsync(IReadOnlyList<DisplayArea> displays);
    Task<OperationResult> ReportDesktopAvailabilityAsync(bool available);
    OperationResult SetFoldersVisible(bool visible, Func<OperationResult> apply);
    Task<OperationResult> RestoreFoldersVisibleAsync(Func<OperationResult> apply);
    Task<OperationResult> ToggleFolderAsync(Guid id);
    LayoutInteraction? BeginLayout(Guid id);
    Task<OperationResult> CommitLayoutAsync(LayoutInteraction interaction);
    Task<OperationResult> SetViewAsync(Guid id, bool grid);
    Task<OperationResult> SetContentViewAsync(Guid id, bool grid, int iconSize, ContentSortKey sortKey, bool descending);
    Task<OperationResult> SetContentViewAsync(Guid id, ContentView view, int iconSize, ContentSortKey sortKey, bool descending, bool reapplySort = false);
    Task<OperationResult> ReorderContentsAsync(Guid id, IReadOnlyList<string> selectedPaths, string? beforePath);
    Task<OperationResult> RenameContentAsync(Guid id, string actualPath, string name);
    AppearanceInteraction? BeginAppearance(Guid id);
    Task<OperationResult> ApplyAppearanceAsync(AppearanceInteraction interaction);
    OperationResult CancelAppearance(AppearanceInteraction interaction);
    Task<OperationResult> SetIconAsync(string choice);
    Task<BatchMoveResult> MoveAsync(IReadOnlyList<string> sources, MoveTarget target,
        Func<MoveConflict, Task<ConflictChoice>>? resolveConflict = null,
        IProgress<MoveItemResult>? progress = null, CancellationToken cancellation = default);
}

public sealed record PendingStartup([property: JsonRequired] bool Enabled,
    [property: JsonRequired] string? PreviousCommand, [property: JsonRequired] string? TargetCommand);
public enum FolderChangeKind { Rename, KeepContents, Recycle }
public sealed record PendingFolderChange([property: JsonRequired] Guid FolderId,
    [property: JsonRequired] FolderChangeKind Kind, [property: JsonRequired] string Destination);
public sealed record PendingContentRename([property: JsonRequired] Guid FolderId, [property: JsonRequired] string SourceName,
    [property: JsonRequired] string DestinationName, [property: JsonRequired] string Identity, ContentOrderItem[]? OrderBeforeRename = null);
public sealed record RetainedFolder([property: JsonRequired] Guid FolderId,
    [property: JsonRequired] string ContentPath, [property: JsonRequired] string ShortcutPath);
public enum MigrationPhase { Planned, Moving, Moved, UpdatingShortcut, Completed, Restoring, Restored, RecoveryRequired }
public sealed record RootMigrationItem([property: JsonRequired] Guid FolderId,
    [property: JsonRequired] string SourcePath, [property: JsonRequired] string DestinationPath,
    [property: JsonRequired] string? ShortcutPath, [property: JsonRequired] MigrationPhase Phase = MigrationPhase.Planned,
    string? Error = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsNotes = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NotesCopyIdentity = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NotesStageIdentity = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NotesCopyDigest = null);
public sealed record PendingRootMigration([property: JsonRequired] Guid OperationId,
    [property: JsonRequired] string OldRoot, [property: JsonRequired] string NewRoot,
    [property: JsonRequired] RootMigrationItem[] Items);
public sealed record NoteMigrationResidue([property: JsonRequired] string Source, [property: JsonRequired] string Stage);
public sealed record RootMigrationProgress(int Completed, int Total, string Message, RootMigrationItem? Item = null);
public enum MigrationPathStatus { Missing, Owned, Unverified, Unavailable }
public sealed record MigrationRecoveryItem(RootMigrationItem Item, MigrationPathStatus SourceStatus,
    MigrationPathStatus DestinationStatus, string? ShortcutTarget, bool Restored, string? Notice);
public sealed record WorkspaceState
{
    [System.Text.Json.Serialization.JsonRequired]
    public int Version { get; init; } = 1;
    [System.Text.Json.Serialization.JsonRequired]
    public string Root { get; init; } = @"D:\KageFiles\";
    [System.Text.Json.Serialization.JsonRequired]
    public bool StartupEnabled { get; init; }
    [System.Text.Json.Serialization.JsonRequired]
    public string IconChoice { get; init; } = "d";
    [System.Text.Json.Serialization.JsonRequired]
    public FolderRecord[] Folders { get; init; } = [];
    public FolderRecord? PendingCreate { get; init; }
    public PendingStartup? PendingStartup { get; init; }
    public PendingFolderChange? PendingFolderChange { get; init; }
    public PendingContentRename? PendingContentRename { get; init; }
    public RetainedFolder[] RetainedFolders { get; init; } = [];
    public bool NotificationsEnabled { get; init; } = true;
    public bool DesktopDoubleClickEnabled { get; init; } = true;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TaskOnCurrentDesktopOnly { get; init; }
    public PendingRootMigration? PendingRootMigration { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NotesArea? NotesArea { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NotesLayoutState? NotesLayout { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NoteMigrationResidue[]? NoteMigrationResidues { get; init; }
}

public sealed record StateRead(WorkspaceState State, bool NeedsBackupRestore = false, string? Notice = null);
public interface IWorkspaceStore
{
    StateRead Read();
    void Save(WorkspaceState state);
    void RestoreBackup();
}
public interface IStartupRegistration
{
    string LaunchCommand { get; }
    string? ReadCommand();
    void WriteCommand(string? command);
}

// 仅 Windows Shell 能力与桌面位置可替换；目录操作和状态事务由业务模块负责。
public interface IFolderShell
{
    string DesktopDirectory { get; }
    void CreateShortcut(string shortcutPath, string targetPath);
    bool ShortcutTargets(string shortcutPath, string targetPath);
    string? ReadShortcutTarget(string shortcutPath, Guid folderId);
    void RetargetShortcut(string shortcutPath, string previousTarget, string targetPath, Guid folderId);
    OperationResult Recycle(string contentPath, Guid folderId);
    string? FindRecycledFolder(string contentPath, Guid folderId);
}

// 只替换指定目录的文件系统故障；默认适配器执行真实复制、字节核对和源移除。
public interface IRootDirectoryTransfer
{
    void Move(string source, string destination, CancellationToken cancellation);
    void Restore(string source, string destination, CancellationToken cancellation);
}
