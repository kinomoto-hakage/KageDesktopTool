using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Kage.Workspace;

namespace Kage.Desktop;

internal sealed partial class NotesWindow : Window
{
    private readonly IDesktopWorkspace workspace;
    private readonly Grid bodyHost = new();
    private readonly Dictionary<Guid, NoteRow> rows = new();
    // 编辑器始终保留在可视树中，切换只改变可见性，WPF 的编辑与撤销历史仍归各自条目。
    private readonly Dictionary<Guid, BodyEditor> editors = new();
    private readonly Dictionary<TextBoxBase, int> composing = new();
    private readonly SemaphoreSlim edits = new(1);
    private readonly DispatcherTimer saveTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly TextBlock heading = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock titleFeedback = new() { Visibility = Visibility.Collapsed, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock status = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button retry = new() { Content = "重试", Visibility = Visibility.Collapsed, MinWidth = 48 };
    private readonly Button title = new() { Background = Brushes.Transparent, BorderThickness = new(0), HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox rename = new() { Visibility = Visibility.Collapsed, FontSize = 17, VerticalContentAlignment = VerticalAlignment.Center };
    private bool updatingList;
    private bool presenting;
    private bool leaving;
    private bool readingDuringMigration;
    private bool restoringPlacement;
    private bool closing;
    private bool committingTitle;
    private int modalDepth;
    private bool draggingOver;
    private readonly HashSet<ContextMenu> openMenus = [];
    private int compositionVersion;
    private string? bodyError;
    private string? titleError;
    private string? navigationError;
    private string? layoutError;
    private Func<Task>? retryNavigation;
    private Guid presentedId;
    private DesktopNote? presentedNote;
    private DesktopNote Current => workspace.Notes!.Items.FirstOrDefault(item => item.Id == presentedId) ?? presentedNote!;
    private BodyEditor CurrentEditor => editors[Current.Id];
    private bool Renaming => rename.Visibility == Visibility.Visible;
    private bool WorkspaceReadOnly => readingDuringMigration || workspace.Snapshot.RecoveryRequired || workspace.Snapshot.RootMigration != null;
    private bool CurrentReadOnly => WorkspaceReadOnly || workspace.Notes?.DamagedDefaultId == Current.Id;
    private bool BodyChanged => Current.Body != CurrentEditor.Accepted.Text
        || !(Current.ImagePlacements ?? []).SequenceEqual(CurrentEditor.Accepted.Images);

    internal ListBox Index { get; } = new();
    internal Button AddNote { get; } = new() { Content = "＋", Width = 32, Height = 28, FontSize = 16 };
    internal NoteBodyEditor Body => CurrentEditor.Box;
    internal TextBox TitleEditor => rename;
    internal Button TitleDisplay => title;
    internal Button RetrySave => retry;
    internal string SaveStatus => status.Text;
    internal FrameworkElement StatusDisplay => status;
    internal NotesDesktopLayout? DesktopLayout { get; set; }
    internal event Action? PreviewChanged;
    internal bool ProtectPresentation => leaving || closing || composing.Count != 0 || Importing || rejectingBody
        || modalDepth != 0 || openMenus.Count != 0 || draggingOver;
    internal bool MayHideForPlacement => !ProtectPresentation || restoringPlacement;
    internal bool MayAutoStow => !ProtectPresentation && !Renaming && !Body.IsKeyboardFocusWithin
        && bodyError == null && titleError == null && navigationError == null && Mouse.Captured == null;

    internal NotesWindow(IDesktopWorkspace workspace)
    {
        this.workspace = workspace;
        ConfigureWindow();
        ConfigureControls();
        ConfigureImageImport();
        AddHandler(DragDrop.PreviewDragOverEvent, new DragEventHandler((_, _) => draggingOver = true), handledEventsToo: true);
        AddHandler(DragDrop.PreviewDragLeaveEvent, new DragEventHandler((_, _) => draggingOver = false), handledEventsToo: true);
        AddHandler(DragDrop.PreviewDropEvent, new DragEventHandler((_, _) => draggingOver = false), handledEventsToo: true);
        ContextMenuOpening += (_, e) => { if (leaving) e.Handled = true; };
        cleanupError = workspace.Notes?.CleanupNotice;
        ConfigureNoteResources();
        AddNote.Click += async (_, _) => await NavigateAsync(workspace.CreateNoteAsync, focusBody: true);
        Index.SelectionChanged += async (_, _) =>
        {
            if (updatingList || Index.SelectedItem is not NoteRow requested) return;
            SelectRow(presentedId, scroll: false);
            if (!leaving || WorkspaceReadOnly) await SelectAsync(requested.Id, focusIndex: Index.IsKeyboardFocusWithin);
        };
        Index.PreviewKeyDown += IndexKeyDown;
        title.PreviewMouseDoubleClick += (_, e) => { if (e.ChangedButton == MouseButton.Left) BeginRename(); };
        title.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.F2) || Keyboard.Modifiers != ModifierKeys.None) return;
            e.Handled = true;
            BeginRename();
        };
        TrackComposition(rename);
        rename.PreviewKeyDown += async (_, e) =>
        {
            if (composing.ContainsKey(rename) || e.Key is not (Key.Enter or Key.Escape)) return;
            e.Handled = true;
            if (leaving || committingTitle || Importing) return;
            if (e.Key == Key.Escape) { EndRename(focusTitle: true); UpdateStatus(); }
            else if (await TryLeaveAsync()) title.Focus();
        };
        rename.TextChanged += (_, _) => { if (Renaming) UpdateStatus(); };
        rename.LostKeyboardFocus += (_, _) =>
        {
            var id = Current.Id;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(async () =>
            {
                if (!closing && IsVisible && Renaming && Current.Id == id && !rename.IsKeyboardFocusWithin && !leaving)
                    await TrySaveOnIdleAsync(includeTitle: true);
            }));
        };
        retry.Click += async (_, _) =>
        {
            if (retryNavigation is { } again) await again();
            else if (await TryLeaveAsync()) Body.Focus();
            else RefocusFailedTitle();
        };
        saveTimer.Tick += async (_, _) => { saveTimer.Stop(); await TrySaveOnIdleAsync(includeTitle: false); };
        Closing += (_, e) =>
        {
            if (closing) return;
            e.Cancel = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(async () =>
            {
                if (DesktopLayout is { } layout) await layout.RequestStowAsync(focusBookmark: true);
                else await TryHideAsync();
            }));
        };
        PresentSelection(focusBody: false, focusIndex: false);
        RefreshWriteAvailability();
    }

    internal void RefreshWriteAvailability()
    {
        if (leaving || closing || Importing || committingTitle) return;
        Body.IsReadOnly = rename.IsReadOnly = CurrentReadOnly;
        AddNote.IsEnabled = openRecycleBin.IsEnabled = !WorkspaceReadOnly;
        importImages.IsEnabled = !CurrentReadOnly;
    }

    internal async Task<bool> TryHideAsync()
    {
        if (DesktopLayout is { } layout) return await layout.RequestStowAsync();
        var hidden = await FinishAsync(() =>
        {
            CurrentEditor.Offset = Body.VerticalOffset;
            Hide();
            return Task.FromResult(true);
        });
        if (!hidden) RefocusFailedTitle();
        else SuspendPictures();
        return hidden;
    }

    internal void ShowPanel(bool activate)
    {
        var wasHidden = !IsVisible;
        if (!IsVisible)
        {
            PreviewChanged?.Invoke();
            Show();
            RestoreScroll(CurrentEditor);
        }
        if (!activate) return;
        Activate();
        if (Renaming) rename.Focus();
        else if (wasHidden) Body.Focus();
    }

    internal void HidePanel()
    {
        if (!IsVisible) return;
        PreviewChanged?.Invoke();
        CurrentEditor.Offset = Body.VerticalOffset;
        Hide();
        SuspendPictures();
    }

    internal void CloseForDisposal()
    {
        closing = true;
        saveTimer.Stop();
        capacityTimer.Stop();
        StopImageWork();
        Close();
    }

    internal Task<bool> TryLeaveAsync() => FinishAsync();

    internal async Task<bool> RunRootMigrationAsync(Func<Task> migrate)
    {
        if (ProtectPresentation || DesktopLayout?.InputBusy == true) return false;
        var ran = await FinishAsync(async () =>
        {
            readingDuringMigration = true;
            AddNote.IsEnabled = openRecycleBin.IsEnabled = false;
            try { await migrate(); }
            finally
            {
                readingDuringMigration = false;
                AddNote.IsEnabled = openRecycleBin.IsEnabled = !WorkspaceReadOnly;
                if (Current.Id != workspace.Notes!.SelectedId) PresentSelection(focusBody: false, focusIndex: false);
            }
            return true;
        });
        if (ran) { UpdateStatus(); QueueCapacityRefresh(); }
        return ran;
    }

    internal Task<bool> TryExitAsync(Func<Task> exit) => ProtectPresentation || DesktopLayout?.InputBusy == true
        ? Task.FromResult(false)
        : FinishAsync(async () =>
        {
            await exit();
            return true;
        });

    internal Task<bool> BeforeLayoutChangeAsync(Func<Task<bool>> change)
        => ProtectPresentation ? Task.FromResult(false) : FinishAsync(change);

    internal async Task RefreshPlacementAsync(Func<Task> refresh)
    {
        if (ProtectPresentation) return;
        restoringPlacement = true;
        try
        {
            // 显示器变化只移动外框。无效标题或写盘失败都不阻止窗口找回，草稿留在原编辑器。
            await FinishAsync(async () => { await refresh(); return true; }, save: false);
        }
        finally
        {
            restoringPlacement = false;
            if (!closing && BodyChanged && composing.Count == 0) saveTimer.Start();
        }
    }

    internal void ShowLayoutFeedback(string? message)
    {
        layoutError = message;
        UpdateStatus();
    }

    private T InNoteDialog<T>(Func<T> show)
    {
        modalDepth++;
        try { return show(); }
        finally { modalDepth--; }
    }

    private void ProtectMenu(ContextMenu menu)
    {
        menu.Opened += (_, _) => openMenus.Add(menu);
        menu.Closed += (_, _) => openMenus.Remove(menu);
    }

    private async Task NavigateAsync(Func<Task<OperationResult>> change, bool focusBody = false, bool focusIndex = false)
    {
        await FinishAsync(async () =>
        {
            var result = await change();
            if (!result.Succeeded)
            {
                navigationError = result.Message;
                retryNavigation = () => NavigateAsync(change, focusBody, focusIndex);
                UpdateStatus();
                return false;
            }
            navigationError = null;
            retryNavigation = null;
            PresentSelection(focusBody, focusIndex);
            return true;
        });
        RefocusFailedTitle();
    }

    private Task SelectAsync(Guid id, bool focusIndex = false)
    {
        if (id == Current.Id) return Task.CompletedTask;
        if (!WorkspaceReadOnly) return NavigateAsync(() => workspace.SelectNoteAsync(id), focusIndex: focusIndex);
        // 只读浏览不会提交草稿。有草稿时保留当前条目，以便解除锁定后写回原便签。
        if (Renaming || BodyChanged || composing.Count != 0 || Importing || rejectingBody || leaving && !readingDuringMigration)
            return Task.CompletedTask;
        PresentSelection(focusBody: false, focusIndex, readOnlySelection: id);
        return Task.CompletedTask;
    }

    private async Task<bool> FinishAsync(Func<Task<bool>>? next = null, bool save = true)
    {
        if (leaving || closing || composing.Count != 0 || Importing || rejectingBody) return false;
        leaving = true;
        saveTimer.Stop();
        var body = Body;
        body.IsReadOnly = rename.IsReadOnly = true;
        await edits.WaitAsync();
        try
        {
            if (closing || save && !await SaveAsync(includeTitle: true)) return false;
            return next == null || await next();
        }
        finally
        {
            body.IsReadOnly = WorkspaceReadOnly || workspace.Notes?.DamagedDefaultId == presentedId;
            leaving = false;
            RefreshWriteAvailability();
            edits.Release();
        }
    }

    private async Task TrySaveOnIdleAsync(bool includeTitle)
    {
        if (leaving || closing || composing.Count != 0 || Importing || rejectingBody) return;
        if (!edits.Wait(0))
        {
            if (includeTitle) await edits.WaitAsync();
            else { saveTimer.Start(); return; }
        }
        try
        {
            if (!leaving && !closing && composing.Count == 0 && !Importing && !rejectingBody
                && (!includeTitle || !rename.IsKeyboardFocusWithin))
                await SaveAsync(includeTitle);
        }
        finally { edits.Release(); }
    }

    private async Task<bool> SaveAsync(bool includeTitle)
    {
        var note = Current;
        var editor = CurrentEditor;
        var content = editor.Accepted;
        var titleDraft = includeTitle && Renaming ? rename.Text : null;
        if (titleDraft != null && string.IsNullOrWhiteSpace(titleDraft))
        {
            titleError = "请输入非空白标题。";
            UpdateStatus();
            return false;
        }
        if (BodyChanged || titleDraft != null && titleDraft != note.Title)
        {
            if (titleDraft != null) committingTitle = rename.IsReadOnly = true;
            OperationResult result;
            var fromHistory = editor.RestoredImages.SelectMany(pair => Enumerable.Repeat(pair.Key, pair.Value)).ToArray();
            try { result = await workspace.SaveNoteAsync(note.Id, content.Text, titleDraft, content.Images, fromHistory); }
            finally
            {
                if (titleDraft != null)
                {
                    committingTitle = false;
                    rename.IsReadOnly = leaving || Importing || CurrentReadOnly;
                }
            }
            if (closing) return false;
            if (!result.Succeeded)
            {
                if (titleDraft != null) titleError = result.Message;
                else bodyError = result.Message;
                UpdateStatus();
                return false;
            }
            bodyError = null;
            if (ReferenceEquals(content, editor.Accepted)) editor.RestoredImages.Clear();
            UpdateTitleAndSummary();
            QueueCapacityRefresh(cleanup: true);
        }
        else bodyError = null;
        // 保存期间可能重新聚焦并继续编辑标题。只有已提交的输入才离开编辑态。
        if (titleDraft != null && Renaming && rename.Text == titleDraft && !composing.ContainsKey(rename))
            EndRename(focusTitle: rename.IsKeyboardFocusWithin);
        UpdateStatus();
        return true;
    }

    private async void IndexKeyDown(object sender, KeyEventArgs e)
    {
        if (leaving && !WorkspaceReadOnly || Importing) { e.Handled = true; return; }
        if (e.Key == Key.F2 && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            BeginRename();
        }
        else if ((e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift || e.Key == Key.Apps)
            && rows[Current.Id].ContextMenu is { } menu)
        {
            e.Handled = true;
            menu.PlacementTarget = rows[Current.Id];
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
        else if (e.Key == Key.Delete && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            if (!WorkspaceReadOnly && Current.Id != workspace.Notes!.Items[0].Id) await RecycleAsync(Current.Id);
        }
        else if (e.Key is Key.Up or Key.Down && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            var index = Math.Clamp(Index.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, Index.Items.Count - 1);
            await SelectAsync(((NoteRow)Index.Items[index]).Id, focusIndex: true);
        }
    }

    private void BeginRename()
    {
        if (leaving || composing.Count != 0 || Importing || CurrentReadOnly) return;
        if (!Renaming)
        {
            rename.Text = Current.Title;
            rename.Visibility = Visibility.Visible;
            title.Visibility = Visibility.Collapsed;
            rename.SelectAll();
        }
        rename.Focus();
        UpdateStatus();
    }

    private void EndRename(bool focusTitle)
    {
        titleError = null;
        title.Visibility = Visibility.Visible;
        rename.Visibility = Visibility.Collapsed;
        if (focusTitle) title.Focus();
    }

    private void RefocusFailedTitle()
    {
        if (Renaming && titleError != null) rename.Focus();
    }

    private void PresentSelection(bool focusBody, bool focusIndex, Guid? readOnlySelection = null)
    {
        PreviewChanged?.Invoke();
        presenting = true;
        updatingList = true;
        try
        {
            var snapshot = workspace.Notes!;
            var idToPresent = readOnlySelection ?? snapshot.SelectedId;
            if (presentedId != idToPresent)
            {
                inputFeedback = batchSummary = batchDetails = null;
                UpdateImportFeedback();
            }
            presentedId = idToPresent;
            presentedNote = snapshot.Items.Single(item => item.Id == presentedId);
            var activeIds = snapshot.Items.Select(item => item.Id).ToHashSet();
            foreach (var id in rows.Keys.Where(id => !activeIds.Contains(id)).ToArray())
            {
                Index.Items.Remove(rows[id]);
                rows.Remove(id);
            }
            for (var index = 0; index < snapshot.Items.Count; index++)
            {
                var item = snapshot.Items[index];
                if (rows.ContainsKey(item.Id)) continue;
                var row = new NoteRow(item.Id);
                row.Update(item.Title, item.Body);
                var command = new MenuItem { Header = "重命名" };
                command.Click += async (_, _) =>
                {
                    await SelectAsync(item.Id);
                    if (Current.Id == item.Id) BeginRename();
                };
                row.ContextMenu = new ContextMenu();
                ProtectMenu(row.ContextMenu);
                row.ContextMenu.Items.Add(command);
                if (item.Id != snapshot.Items[0].Id)
                {
                    var recycle = new MenuItem { Header = "删除到便签回收站" };
                    recycle.Click += async (_, _) => await RecycleAsync(item.Id);
                    row.ContextMenu.Items.Add(recycle);
                }
                rows.Add(item.Id, row);
                Index.Items.Insert(index, row);
            }
            foreach (var editor in editors.Values)
            {
                if (editor.Box.Visibility != Visibility.Visible || editor.Id == Current.Id) continue;
                editor.Offset = editor.Box.VerticalOffset;
                editor.Box.Visibility = Visibility.Collapsed;
            }
            if (!editors.TryGetValue(Current.Id, out var active))
            {
                var content = new NoteBodyContent(Current.Body, Current.ImagePlacements ?? []);
                var box = CreateBody(content);
                active = new BodyEditor(Current.Id, box, content);
                TrackComposition(box);
                TrackBodyCommands(box);
                box.TextChanged += (_, e) =>
                {
                    if (presenting || Current.Id != active.Id || composing.ContainsKey(box) || rejectingBody) return;
                    PreviewChanged?.Invoke();
                    BodyEdited(e.UndoAction);
                };
                editors.Add(active.Id, active);
                bodyHost.Children.Add(box);
            }
            active.Box.Visibility = Visibility.Visible;
            active.Box.IsReadOnly = CurrentReadOnly;
            if (active.Accepted.Images.Count > 0) animationTimer.Start();
            SelectRow(Current.Id);
            UpdateTitleAndSummary();
            if (focusBody) active.Box.Focus();
            if (focusIndex) rows[Current.Id].Focus();
            RestoreScroll(active);
        }
        finally { presenting = updatingList = false; }
        UpdateStatus();
        QueueCapacityRefresh(cleanup: true);
    }

    private void SelectRow(Guid id, bool scroll = true)
    {
        updatingList = true;
        try
        {
            Index.SelectedItem = rows[id];
            if (scroll) Index.ScrollIntoView(rows[id]);
        }
        finally { updatingList = false; }
    }

    private void RestoreScroll(BodyEditor editor)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (!closing && IsVisible && Current.Id == editor.Id)
                editor.Box.ScrollToVerticalOffset(editor.Offset);
        }));
    }

    private void TrackComposition(TextBoxBase box)
    {
        void Start(object sender, TextCompositionEventArgs e)
        {
            composing[box] = ++compositionVersion;
            saveTimer.Stop();
            UpdateStatus();
        }
        TextCompositionManager.AddPreviewTextInputStartHandler(box, Start);
        TextCompositionManager.AddPreviewTextInputUpdateHandler(box, Start);
        box.AddHandler(TextInputEvent, new TextCompositionEventHandler((_, _) =>
        {
            if (!composing.TryGetValue(box, out var version)) return;
            // WPF 文本服务的开始、更新和提交事件可使用不同对象。仅在没有更新的组合开始时解除保护。
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(async () =>
            {
                if (closing || !composing.TryGetValue(box, out var current) || current != version) return;
                composing.Remove(box);
                if (box == Body) BodyEdited();
                else
                {
                    UpdateStatus();
                    if (Renaming && !rename.IsKeyboardFocusWithin) await TrySaveOnIdleAsync(includeTitle: true);
                }
                if (BodyChanged && composing.Count == 0) saveTimer.Start();
            }));
        }), handledEventsToo: true);
    }

    private void BodyEdited(UndoAction undoAction = UndoAction.None)
    {
        var next = Body.ContentSnapshot;
        if (WouldExceedTextLimit(next.Text))
        {
            RejectBodyEdit();
            return;
        }
        var editor = CurrentEditor;
        if (!editor.Accepted.Images.SequenceEqual(next.Images))
            editor.TrackImageHistory(next, undoAction is UndoAction.Undo or UndoAction.Redo);
        editor.Accepted = next;
        if (next.Images.Count > 0 && IsVisible) animationTimer.Start();
        inputFeedback = null;
        UpdateImportFeedback();
        bodyError = null;
        UpdateTitleAndSummary();
        UpdateStatus();
        QueueCapacityRefresh();
        saveTimer.Stop();
        if (BodyChanged && composing.Count == 0) saveTimer.Start();
    }

    private void UpdateTitleAndSummary()
    {
        var note = Current;
        heading.Text = note.Title;
        title.ToolTip = note.Title;
        AutomationProperties.SetName(title, note.Title + "，按 Enter 或 F2 重命名");
        rows[note.Id].Update(note.Title, CurrentEditor.Accepted.Text);
    }

    private void UpdateStatus()
    {
        var error = titleError ?? bodyError ?? navigationError;
        titleFeedback.Text = titleError ?? "";
        titleFeedback.ToolTip = titleError;
        titleFeedback.Visibility = titleError == null ? Visibility.Collapsed : Visibility.Visible;
        var next = error != null ? "保存失败：" + error
            : workspace.Snapshot.RootMigration != null ? "根目录迁移待恢复，便签区只读"
            : composing.Count != 0 || BodyChanged || Renaming && rename.Text != Current.Title ? "待保存" : layoutError ?? workspace.Notes?.Notice ?? "已保存";
        retry.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
        if (status.Text == next) return;
        status.Text = next;
        status.ToolTip = next;
        AutomationProperties.SetName(status, "便签保存状态，" + next);
        UIElementAutomationPeer.FromElement(status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private sealed class BodyEditor(Guid id, NoteBodyEditor box, NoteBodyContent accepted)
    {
        internal Guid Id { get; } = id;
        internal NoteBodyEditor Box { get; } = box;
        internal NoteBodyContent Accepted { get; set; } = accepted;
        internal Dictionary<NoteImage, int> RestoredImages { get; } = [];
        internal double Offset { get; set; }

        internal void TrackImageHistory(NoteBodyContent next, bool replay)
        {
            var previous = Accepted.Images.CountBy(entry => entry.Image).ToDictionary();
            var current = next.Images.CountBy(entry => entry.Image).ToDictionary();
            foreach (var image in previous.Keys.Union(current.Keys))
            {
                var change = current.GetValueOrDefault(image) - previous.GetValueOrDefault(image);
                var restored = RestoredImages.GetValueOrDefault(image);
                if (change < 0 || replay) restored = Math.Max(0, restored + change);
                if (restored == 0) RestoredImages.Remove(image);
                else RestoredImages[image] = restored;
            }
        }
    }
}
