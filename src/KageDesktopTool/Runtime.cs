using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kage.Workspace;
using Forms = System.Windows.Forms;
using Microsoft.Win32;

namespace Kage.Desktop;

internal sealed partial class Runtime : IDisposable
{
    internal static Runtime Current { get; private set; } = null!;
    internal static BitmapImage ApplicationIcon => Current?.applicationIcon ?? IconChoices.Image("d");
    internal IDesktopWorkspace Workspace { get; }
    // 能力事实来自 Windows 边界；隔离验收可注入不可用环境而不修改系统设置。
    private readonly Func<bool> frostedCapability;
    private readonly Func<FrostedEnvironment> readFrostedEnvironment;
    private readonly WindowsFrostedEnvironment? systemFrostedEnvironment;
    internal FrostedEnvironment FrostedEnvironment { get; private set; } = new();
    internal bool SupportsFrosted => FrostedEnvironment.AllowsFrosted;
    internal OperationFeedback Feedback { get; }
    internal SelectionCoordinator Selection { get; } = new();
    private readonly WindowsSelectionInput? selectionInput;
    internal Dictionary<Guid, FolderHeader> Headers { get; } = new();
    private readonly HashSet<NativeFolderHost> finalizingHosts = new();
    internal bool DesktopAvailable => WindowsDesktop.Host() != IntPtr.Zero
        && Headers.Values.All(h => h.NativeHost.Attached);
    internal string SessionStatus => (HotkeyRegistered ? "Ctrl+Alt+K 已启用。" : "Ctrl+Alt+K 注册失败，可能被占用；可从托盘创建。")
        + (Workspace.Snapshot.FoldersVisible ? "" : "\n已主动隐藏全部 Folder，可通过托盘恢复显示。")
        + (folderVisibilityFailure == null ? "" : "\n" + folderVisibilityFailure)
        + (TaskEntry?.ShellNotice is { } taskNotice ? "\n" + taskNotice : "")
        + (DesktopAvailable ? "" : "\n桌面展示暂不可用，头部和展示部分等待恢复；内容及配置保留，可在设置中打开实际目录。");
    internal Window Controller { get; }
    internal UnifiedTask? TaskEntry { get; }
    internal bool HotkeyRegistered { get; }
    internal Forms.NotifyIcon Tray { get; }
    internal bool Exiting => exiting || disposed;
    private readonly HwndSource source;
    private readonly HwndSourceHook hook;
    private readonly DispatcherTimer refresh;
    private Icon trayIcon;
    private BitmapImage? applicationIcon;
    private string? iconChoice;
    private readonly Dictionary<string, Forms.ToolStripMenuItem> iconMenu = new();
    private StyleDialog? appearance;
    internal AppearanceInteraction? CurrentAppearance => appearance?.Interaction;
    private SettingsWindow? settings;
    private string? taskBlockedStatus;
    private bool refreshing;
    private bool creating;
    private bool exiting;
    private bool disposed;
    private bool sessionRefreshing;
    private bool taskbarRestarted;
    private bool? reportedAvailability;
    private bool displayRefreshPending;
    private DisplayArea[] displayEnvironment = WindowsDesktop.Displays();
    private LayoutInteraction? activeInteraction;
    private FolderHeader? interactionOwner;
    private LayoutInteraction? committingInteraction;
    private readonly DispatcherTimer layoutInput = new() { Interval = TimeSpan.FromMilliseconds(25) };
    private readonly DispatcherTimer frostedThemeRecovery = new(DispatcherPriority.ContextIdle) { Interval = TimeSpan.FromSeconds(1) };
    internal bool Interacting => activeInteraction != null;
    // 共用业务准入状态，供真实检查在发送按下前等待；不改变原有拒绝规则。
    internal string? LayoutInputBlockReason => Interacting || NotesLayout?.InputBusy == true ? "布局交互进行中" : Exiting ? "正在退出"
        : Moving ? "文件操作进行中" : ChangingFolder ? "Folder 操作进行中" : appearance != null ? "样式草稿仍打开"
        : refreshing ? "目录与显示刷新进行中" : displayRefreshPending ? "显示刷新待处理" : null;
    internal bool NotesPlacementPending => displayRefreshPending;
    internal bool NotesInputBlocked => Exiting || Moving || Interacting || ChangingFolder || ContentInputActive
        || ApplyingFolderVisibility || refreshing || Workspace.Snapshot.RecoveryRequired;
    internal bool ContentInputActive => Headers.Values.Any(header => header.Contents.InputActive);
    internal bool DraggingFiles { get; set; }
    internal bool Moving => moveDialog != null || DraggingFiles || Migrating;
    private RootMigrationDialog? rootMigration;
    internal bool Migrating => rootMigration != null;
    internal RootMigrationDialog? ActiveRootMigration => rootMigration;
    private MoveDialog? moveDialog;
    private FolderActionDialog? folderAction;
    internal FolderActionDialog? ActiveFolderAction => folderAction;
    internal bool ChangingFolder => folderAction != null;
    internal MoveDialog? ActiveMove => moveDialog;
    internal BatchMoveResult? LastMoveResult { get; private set; }

    private readonly string? isolatedStorageRoot;
    private readonly Func<Task>? onIsolatedShutdown;

    internal Runtime(IDesktopWorkspace workspace, string? resultDirectory = null, Func<bool>? frostedCapability = null,
        Func<FrostedEnvironment>? frostedEnvironment = null, bool enableNotes = false, string? isolatedStorageRoot = null,
        bool enableUnifiedTask = false, Func<Task>? onIsolatedShutdown = null, bool openNotesOnStartup = true)
    {
        Current = this;
        this.isolatedStorageRoot = isolatedStorageRoot;
        this.onIsolatedShutdown = onIsolatedShutdown;
        frostedThemeRecovery.Tick += (_, _) =>
        {
            frostedThemeRecovery.Stop();
            if (Exiting) return;
            if (Interacting || ContentInputActive || DraggingFiles || !DesktopAvailable)
            { frostedThemeRecovery.Start(); return; }
            RefreshFrostedEnvironment(recreateBackdrop: true);
        };
        this.frostedCapability = frostedCapability ?? (() => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000));
        DesktopBackdropSource.ReadinessChanged += FrostedEnvironmentChanged;
        if (frostedEnvironment == null)
        {
            systemFrostedEnvironment = new WindowsFrostedEnvironment();
            systemFrostedEnvironment.Changed += FrostedEnvironmentChanged;
            readFrostedEnvironment = systemFrostedEnvironment.Read;
        }
        else readFrostedEnvironment = frostedEnvironment;
        RefreshFrostedEnvironment();
        layoutInput.Tick += (_, _) =>
        {
            // Explorer 子窗口不一定持有键盘焦点，Esc 仍须取消当前捕获会话。
            if (activeInteraction != null && (activeInteraction.Closed || (WindowsDesktop.GetAsyncKeyState(0x1B) & 0x8000) != 0))
            {
                CancelLayoutPreview();
            }
        };
        Workspace = workspace;
        Feedback = new OperationFeedback(resultDirectory, resultDirectory == null ? null : WindowsNotifications.Send);
        Controller = new Window { Width = 1, Height = 1, ShowInTaskbar = false, WindowStyle = WindowStyle.ToolWindow, Title = "Kage 桌面整理控制器" };
        var handle = new WindowInteropHelper(Controller).EnsureHandle();
        source = HwndSource.FromHwnd(handle);
        hook = (IntPtr hwnd, int message, IntPtr wp, IntPtr lp, ref bool handled) =>
        {
            if (message == 0x312 && wp.ToInt32() == 1) { _ = CreateAsync(); handled = true; }
            if (message == WindowsDesktop.TaskbarCreated)
            {
                selectionInput?.ResetDesktopGesture();
                taskbarRestarted = true;
                Dispatch(async () => await RefreshDesktopSessionAsync());
            }
            if (message is 0x7E or 0x1A or 0x2E0) RequestDisplayRefresh();
            return IntPtr.Zero;
        };
        source.AddHook(hook);
        // WPF 可在 HWND hook 之前消费 WM_SETTINGCHANGE；系统事件补足字体／间距变化。
        SystemEvents.DisplaySettingsChanged += SystemDisplayChanged;
        SystemEvents.UserPreferenceChanged += SystemPreferenceChanged;
        HotkeyRegistered = WindowsDesktop.RegisterHotKey(handle, 1, 0x4003, 0x4B);
        trayIcon = IconChoices.Tray("d");
        Tray = new Forms.NotifyIcon { Icon = trayIcon, Text = "Kage 桌面整理", Visible = true };
        var menu = new Forms.ContextMenuStrip();
        var taskStatus = new Forms.ToolStripMenuItem { Enabled = false, Visible = false };
        menu.Items.Add(taskStatus);
        menu.Opening += (_, _) =>
        {
            taskStatus.Text = taskBlockedStatus ?? TaskEntry?.ShellNotice ?? string.Empty;
            taskStatus.Visible = taskStatus.Text.Length != 0;
        };
        menu.Items.Add("新建 Folder", null, (_, _) => Dispatch(async () => await CreateAsync()));
        menu.Items.Add("设置", null, (_, _) => Dispatch(ShowSettings));
        var icons = new Forms.ToolStripMenuItem("图标方案");
        foreach (var option in IconChoices.Options)
        {
            var item = new Forms.ToolStripMenuItem(option.Name);
            item.Click += (_, _) => Dispatch(async () => await SelectIconAsync(option.Key));
            icons.DropDownItems.Add(item);
            iconMenu.Add(option.Key, item);
        }
        menu.Items.Add(icons);
        var visibility = new Forms.ToolStripMenuItem();
        void UpdateVisibilityLabel() => visibility.Text = Workspace.Snapshot.FoldersVisible ? "隐藏全部 Folder" : "显示全部 Folder";
        UpdateVisibilityLabel();
        menu.Opening += (_, _) => UpdateVisibilityLabel();
        visibility.Click += (_, _) => { ToggleFolderVisibility(); UpdateVisibilityLabel(); };
        menu.Items.Add(visibility);
        if (enableNotes) menu.Items.Add("打开便签区", null, (_, _) => Dispatch(async () => await OpenNotesPanelAsync(activate: true)));
        menu.Items.Add("退出", null, (_, _) => RequestExit());
        Tray.ContextMenuStrip = menu;
        Tray.DoubleClick += (_, _) => Dispatch(ShowSettings);
        if (enableUnifiedTask)
        {
            ApplyIcons(Workspace.Snapshot.IconChoice);
            try { TaskEntry = new UnifiedTask(this); }
            catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
            { ReportTaskBlocked("统一任务入口暂不可用，仍可从托盘操作。"); }
        }
        if (TaskEntry != null) SystemEvents.SessionSwitch += SystemSessionSwitched;
        refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        refresh.Tick += async (_, _) =>
        {
            RefreshFrostedEnvironment();
            await RefreshDesktopSessionAsync();
            await RefreshDisplayEnvironmentAsync();
        };
        refresh.Start();
        Render();
        try { selectionInput = new WindowsSelectionInput(this, Selection); }
        catch (Exception e) { ReportStatus("外部选择清除暂不可用：" + e.Message); }
        _ = RefreshDesktopSessionAsync();
        if (enableNotes && openNotesOnStartup) Dispatch(async () => await OpenNotesPanelAsync(activate: false));
        if (!HotkeyRegistered) ReportStatus("Ctrl+Alt+K 注册失败，可能被其他程序占用；仍可从托盘创建 Folder。");
    }

    internal void Dispatch(Action action)
    {
        if (!disposed) Application.Current.Dispatcher.BeginInvoke(action);
    }

    private T OwnTaskDialog<T>(T dialog, Window? owner = null, bool modal = false) where T : Window
    {
        TaskEntry?.Own(dialog, owner, dialog: true, modal: modal);
        return dialog;
    }

    internal bool PreserveSelectionWhileActivating(IntPtr target, Func<bool> activate)
    {
        var began = unchecked((uint)Environment.TickCount);
        if (!activate()) return false;
        selectionInput?.PreserveVisibilitySelection(target, began, unchecked((uint)Environment.TickCount));
        return true;
    }

    internal void RefreshFrostedEnvironment(bool recreateBackdrop = false)
    {
        FinalizeNativeHosts();
        if (Exiting) return;
        try
        {
            var environment = readFrostedEnvironment();
            FrostedEnvironment = environment with { Available = environment.Available && frostedCapability() };
        }
        catch { FrostedEnvironment = new FrostedEnvironment(Available: false); }
        // 效果刷新独立于目录、布局和输入刷新，保留最近显示的有效草稿／拖动几何。
        foreach (var header in Headers.Values) header.Display.RefreshEnvironment(recreateBackdrop);
        appearance?.RefreshFrostedStatus();
    }

    private void FrostedEnvironmentChanged() => Dispatch(() => RefreshFrostedEnvironment());

    private void RequestDisplayRefresh()
    {
        displayRefreshPending = true;
        TaskEntry?.InvalidatePreview();
        if (Interacting) CancelLayoutPreview();
        NotesLayout?.CancelGesture();
        NativeViewMetrics.Invalidate();
        ShellIcons.Invalidate();
        Dispatch(async () => await RefreshDisplayEnvironmentAsync());
    }

    private void SystemDisplayChanged(object? sender, EventArgs args) => Dispatch(RequestDisplayRefresh);
    private void SystemSessionSwitched(object sender, SessionSwitchEventArgs args)
    {
        if (args.Reason != SessionSwitchReason.SessionUnlock) return;
        Dispatch(async () =>
        {
            TaskEntry?.InvalidatePreview();
            RequestDisplayRefresh();
            await RefreshDesktopSessionAsync();
        });
    }

    private void SystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs args) => Dispatch(() =>
    {
        RefreshFrostedEnvironment();
        if (args.Category == UserPreferenceCategory.VisualStyle)
        {
            // 主题广播与 DWM 材质恢复并非同一帧。合并通知后延迟重建背景，
            // 避免高对比解除时过早建立的 HostBackdrop 一直保留黑色资源。
            frostedThemeRecovery.Stop();
            frostedThemeRecovery.Start();
        }
        RequestDisplayRefresh();
    });

    internal async Task<OperationResult?> RefreshDisplayEnvironmentAsync(bool report = false)
    {
        if (refreshing || Exiting || Moving || ChangingFolder || ContentInputActive || ApplyingFolderVisibility) return null;
        var displays = WindowsDesktop.Displays();
        var differentDisplays = !displayEnvironment.SequenceEqual(displays);
        if (differentDisplays) selectionInput?.ResetDesktopGesture();
        var changed = displayRefreshPending || differentDisplays;
        if (changed)
        {
            displayRefreshPending = true;
            NotesLayout?.CancelGesture();
        }
        if (NotesLayout?.InputBusy == true || NotesPanel?.ProtectPresentation == true) return null;
        if (Interacting)
        {
            if (changed) CancelLayoutPreview();
        }
        refreshing = true;
        var hidden = Workspace.Snapshot.Folders.Count(f => !f.Visible);
        OperationResult? result = null;
        try
        {
            if (changed && NotesPanel is { } notes) await notes.RefreshPlacementAsync(Refresh);
            else await Refresh();
            return result;
        }
        finally { refreshing = false; }

        async Task Refresh()
        {
            if (changed) NativeViewMetrics.Invalidate();
            result = await Workspace.RefreshAsync(displays);
            displayEnvironment = displays;
            displayRefreshPending = false;
            if (Interacting)
                foreach (var header in Headers.Values) header.Display.Refresh();
            else Render();
            if (report || !result.Succeeded) Complete("刷新展示", result);
            else if (Workspace.Snapshot.Folders.Count(f => !f.Visible) > hidden)
                ReportStatus("当前显示区域容纳不下部分 Folder，内容和记录保留；可在设置打开内容文件夹，释放空间后刷新展示。");
        }
    }

    internal void ReportStatus(string message)
    {
        if (disposed) return;
        Complete("状态", new OperationResult(Outcome.Success, message));
    }

    internal void ReportTaskBlocked(string message)
    {
        if (disposed) return;
        taskBlockedStatus = message;
        Feedback.Record("当前操作", new OperationResult(Outcome.Conflict, message), enabled: false);
        settings?.Refresh();
        Tray.ShowBalloonTip(5000, UnifiedTask.Title, message, Forms.ToolTipIcon.Info);
    }

    internal void Complete(string title, OperationResult result)
    {
        if (disposed) return;
        Feedback.Record(title, result, Workspace.Snapshot.NotificationsEnabled);
        settings?.Refresh();
    }

    internal void Complete(BatchMoveResult result, string? targetNotice = null)
    {
        Feedback.Record(result, Workspace.Snapshot.NotificationsEnabled, targetNotice);
        settings?.Refresh();
    }

    internal void Complete(ShellCommandResult command, OperationResult refreshResult)
    {
        if (disposed) return;
        Feedback.Record(command, refreshResult, Workspace.Snapshot.NotificationsEnabled);
        settings?.Refresh();
    }

    internal void ShowResults(Guid? id = null)
    {
        if (ShowSettingsCore()) settings?.SelectResults(id);
    }

    internal void Render()
    {
        if (activeInteraction is { Closed: true }) { CancelLayoutPreview(); return; }
        FinalizeNativeHosts();
        if (disposed || exiting || Interacting || ContentInputActive || DraggingFiles || ApplyingFolderVisibility) return;
        var snapshot = Workspace.Snapshot;
        ApplyIcons(snapshot.IconChoice);
        TaskEntry?.InvalidatePreview();
        foreach (var obsolete in Headers.Keys.Where(id => !snapshot.Folders.Any(folder => folder.Folder.Id == id)).ToArray())
        {
            CloseHeader(Headers[obsolete]);
            Headers.Remove(obsolete);
        }
        foreach (var folder in snapshot.Folders)
        {
            // Explorer 退出可销毁跨进程子窗口；失效 HWND 必须重建 WPF 窗口。
            if (Headers.TryGetValue(folder.Folder.Id, out var lost) && !lost.NativeHost.ForegroundValid)
            {
                CloseHeader(lost);
                Headers.Remove(folder.Folder.Id);
            }
            if (!Headers.TryGetValue(folder.Folder.Id, out var header))
            {
                header = new FolderHeader(folder);
                TaskEntry?.TrackPanel(header);
                new WindowInteropHelper(header).EnsureHandle();
                Headers.Add(folder.Folder.Id, header);
            }
            header.Display.Refresh();
        }
        appearance?.RefreshFrostedStatus();
        NotesLayout?.Sync();
        settings?.Refresh();
        TaskEntry?.InvalidatePreview();
    }

    internal async Task RefreshDesktopSessionAsync()
    {
        if (Exiting || sessionRefreshing) return;
        sessionRefreshing = true;
        try
        {
            if (taskbarRestarted)
            {
                // 复用同一个 NotifyIcon 和菜单；控制器热键无需重新注册。
                ApplyIcons(Workspace.Snapshot.IconChoice);
                Tray.Visible = false;
                Tray.Icon = trayIcon;
                Tray.Visible = true;
                taskbarRestarted = false;
            }
            if (TaskEntry is { } task) await task.RefreshShellAsync();
            // 不在文件移动、迁移或鼠标捕获期间重新挂接窗口。
            if (Exiting || Interacting || Moving || ChangingFolder || refreshing || ContentInputActive || ApplyingFolderVisibility
                || NotesLayout?.InputBusy == true || NotesPanel?.ProtectPresentation == true) return;
            NotesLayout?.Sync();
            if (!DesktopAvailable || reportedAvailability != DesktopAvailable) Render();
            var available = DesktopAvailable;
            if (reportedAvailability == available) return;
            var previous = reportedAvailability;
            var result = await Workspace.ReportDesktopAvailabilityAsync(available);
            if (Exiting) return;
            reportedAvailability = available;
            settings?.Refresh();
            if (!available || previous == false) ReportStatus(result.Message);
        }
        finally { sessionRefreshing = false; }
    }

    private void ApplyIcons(string key)
    {
        if (iconChoice == key && trayIcon.Size == WindowsDesktop.TrayIconSize()) return;
        var image = IconChoices.Image(key);
        var next = IconChoices.Tray(key);
        Tray.Icon = next;
        trayIcon.Dispose();
        trayIcon = next;
        applicationIcon = image;
        iconChoice = key;
        foreach (Window window in Application.Current.Windows) window.Icon = image;
        foreach (var option in iconMenu) option.Value.Checked = option.Key == key;
    }

    internal async Task<OperationResult> SelectIconAsync(string key)
    {
        if (Exiting) return new(Outcome.Cancelled, "程序正在退出。");
        try
        {
            // 保存前核对包内资源可加载，失败保留当前显示及偏好。
            _ = IconChoices.Image(key);
            using var available = IconChoices.Tray(key);
            var result = await Workspace.SetIconAsync(key);
            Render();
            Complete("图标方案", result);
            return result;
        }
        catch (Exception e)
        {
            var result = new OperationResult(Outcome.Failed, $"图标无法加载，原方案保留：{e.Message}");
            Complete("图标方案", result);
            return result;
        }
    }

    internal void ShowAppearance(Guid id)
    {
        if (TaskEntry?.ModalAllows(appearance) == false) return;
        var dialog = CreateAppearance(id);
        if (dialog == null) return;
        if (dialog.IsVisible) { dialog.Activate(); return; }
        dialog.ShowDialog();
    }

    internal StyleDialog? CreateAppearance(Guid id)
    {
        CancelLayoutPreview();
        if (Exiting || Moving || ChangingFolder) return null;
        if (appearance != null) return appearance;
        var interaction = Workspace.BeginAppearance(id);
        if (interaction == null) { ReportStatus("工作区正在恢复或 Folder 不存在，暂不能修改外观。"); return null; }
        if (!Workspace.Snapshot.FoldersVisible)
        {
            var restored = ChangeFolderVisibility(visible: true);
            if (!restored.Succeeded)
            {
                Workspace.CancelAppearance(interaction);
                return null;
            }
        }
        var name = Workspace.Snapshot.Folders.Single(folder => folder.Folder.Id == id).Folder.Name;
        appearance = OwnTaskDialog(new StyleDialog(this, interaction, name), modal: true);
        return appearance;
    }

    internal void PreviewAppearance(AppearanceInteraction interaction)
    {
        TaskEntry?.InvalidatePreview();
        if (Headers.TryGetValue(interaction.FolderId, out var header)) header.Display.Preview();
    }

    internal void EndAppearance(StyleDialog dialog)
    {
        if (appearance == dialog) appearance = null;
        Render();
    }

    internal void ShowSettings()
    {
        if (ShowSettingsCore()) Complete("查看设置", new OperationResult(Outcome.Success, "设置已打开。"));
    }

    private bool ShowSettingsCore()
    {
        if (Exiting || checkingExit || TaskEntry?.ModalAllows(settings) == false) return false;
        if (settings is { IsVisible: true } && TaskEntry?.IsOnCurrentDesktop(settings) == false)
        {
            ReportTaskBlocked("设置窗口在其他虚拟桌面，请返回该桌面查看。");
            return false;
        }
        if (settings == null)
        {
            settings = OwnTaskDialog(new SettingsWindow(this));
            settings.Closed += (_, _) => settings = null;
        }
        settings.Show();
        if (settings.WindowState == WindowState.Minimized) settings.WindowState = WindowState.Normal;
        settings.Activate();
        taskBlockedStatus = null;
        return true;
    }

    internal void CancelLayoutPreview()
    {
        if (activeInteraction == null) return;
        var cancelled = activeInteraction;
        activeInteraction = null; interactionOwner = null; layoutInput.Stop();
        cancelled.Cancel();
        foreach (var header in Headers.Values) header.CancelInteraction();
        Render();
    }

    internal LayoutInteraction? BeginInteraction(Guid id)
    {
        if (LayoutInputBlockReason != null) return null;
        activeInteraction = Workspace.BeginLayout(id);
        interactionOwner = Headers.GetValueOrDefault(id);
        if (activeInteraction != null) layoutInput.Start();
        return activeInteraction;
    }

    internal void Preview(LayoutInteraction interaction)
    {
        if (!ReferenceEquals(CurrentLayoutForDisplay, interaction)) return;
        foreach (var folder in interaction.Folders)
            if (Headers.TryGetValue(folder.Folder.Id, out var header) && header.Record != folder.Folder) header.Display.Preview();
    }

    // 当前会话与原始拥有窗口由运行时裁定；其他显示目标并不要求等于 owner。
    internal LayoutInteraction? CurrentLayoutForDisplay => activeInteraction != null
        && interactionOwner is { DisplayCurrent: true } ? activeInteraction : null;

    internal async Task CommitInteractionAsync(LayoutInteraction interaction)
    {
        if (!ReferenceEquals(activeInteraction, interaction) || ReferenceEquals(committingInteraction, interaction)) return;
        committingInteraction = interaction;
        layoutInput.Stop();
        try
        {
            var result = await Workspace.CommitLayoutAsync(interaction);
            Complete("Folder 布局", result);
        }
        finally
        {
            if (ReferenceEquals(activeInteraction, interaction))
            { activeInteraction = null; interactionOwner = null; layoutInput.Stop(); Render(); }
            if (ReferenceEquals(committingInteraction, interaction)) committingInteraction = null;
        }
    }

    internal bool OwnsInteraction(FolderHeader header, LayoutInteraction interaction) =>
        ReferenceEquals(activeInteraction, interaction) && ReferenceEquals(interactionOwner, header);

    internal bool Owns(FolderHeader header) => !Exiting
        && Headers.TryGetValue(header.FolderId, out var current) && ReferenceEquals(current, header);

    internal void RetainForFinalization(NativeFolderHost host)
    {
        host.Dispose();
        if (host.Finalized) finalizingHosts.Remove(host); else finalizingHosts.Add(host);
    }

    private void FinalizeNativeHosts()
    {
        foreach (var host in finalizingHosts.ToArray()) RetainForFinalization(host);
    }

    private void CloseHeader(FolderHeader header)
    {
        header.Close();
        RetainForFinalization(header.NativeHost);
    }

    internal Task CreateAsync() => CreateAsync(null);

    internal async Task CreateAsync(Window? owner)
    {
        if (checkingExit || TaskEntry?.ModalAllows() == false) return;
        CancelLayoutPreview();
        if (creating || exiting || disposed || ChangingFolder || Migrating) return;
        creating = true;
        try
        {
            var name = AskName(owner);
            if (name == null || exiting) return;
            var result = await Workspace.CreateFolderAsync(name);
            if (result.Outcome == Outcome.Conflict)
            {
                const string question = "目标已存在。\n是：保留两份并自动编号\n否：跳过\n取消：取消创建";
                var choice = TaskEntry?.ShowPrompt(owner, question, "同名冲突", MessageBoxButton.YesNoCancel)
                    ?? MessageBox.Show(question, "同名冲突", MessageBoxButton.YesNoCancel);
                result = await Workspace.CreateFolderAsync(name, choice switch
                {
                    MessageBoxResult.Yes => ConflictChoice.KeepBoth,
                    MessageBoxResult.No => ConflictChoice.Skip,
                    _ => ConflictChoice.Cancel
                });
            }
            Render();
            if (Exiting) return;
            if (result.Succeeded)
            {
                var restored = await RestoreFolderVisibilityAsync();
                if (restored.Outcome is Outcome.Failed or Outcome.Conflict)
                    result = result with { Message = "Folder 已创建，恢复展示遇到问题。\n" + result.Message + "\n" + restored.Message };
            }
            Complete("新建 Folder", result);
        }
        finally { creating = false; }
    }

    private string? AskName(Window? owner)
    {
        var dialog = OwnTaskDialog(new Window { Title = "新建 Folder", Width = 400, Height = 180, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Icon = ApplicationIcon }, owner, modal: true);
        var body = new StackPanel { Margin = new Thickness(20) };
        var name = new TextBox { Text = "新建文件夹", Margin = new Thickness(0, 10, 0, 12) };
        var confirm = new Button { Content = "创建", Width = 90, IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right };
        confirm.Click += (_, _) => dialog.DialogResult = true;
        body.Children.Add(new TextBlock { Text = "内容文件夹名称" });
        body.Children.Add(name);
        body.Children.Add(confirm);
        dialog.Content = body;
        dialog.Loaded += (_, _) => { name.Focus(); name.SelectAll(); };
        // 原样校验名称，不通过修剪把非法的末尾空格伪装为有效输入。
        return dialog.ShowDialog() == true ? name.Text : null;
    }

    internal async Task<BatchMoveResult?> MoveFilesAsync(string[] paths, MoveTarget target, bool cancelled = false, string? targetError = null,
        WindowsDesktop.POINT? desktopPosition = null)
    {
        if (Exiting || Moving || ChangingFolder) return null;
        moveDialog = OwnTaskDialog(new MoveDialog());
        var dialog = moveDialog;
        if (cancelled) dialog.Cancel();
        try { return LastMoveResult = await dialog.MoveAsync(paths, target, targetError, desktopPosition); }
        finally { moveDialog = null; Render(); }
    }

    internal async Task<OperationResult?> MigrateRootAsync(string target)
    {
        if (StorageTargetAllowed(target)) return await RunRootMigrationAsync(target);
        var result = IsolatedStorageViolation();
        Complete("迁移根目录", result);
        return result;
    }

    internal Task<OperationResult> SelectRootAsync(string target) => StorageTargetAllowed(target)
        ? Workspace.SelectRootAsync(target) : Task.FromResult(IsolatedStorageViolation());

    private bool StorageTargetAllowed(string target) => isolatedStorageRoot == null
        || NotesManualChecks.InsideFixture(isolatedStorageRoot, target);

    private OperationResult IsolatedStorageViolation()
        => new(Outcome.Failed, $"请在人工检查目录内选择存储位置：{isolatedStorageRoot}");

    internal async Task<OperationResult?> RecoverRootMigrationAsync()
        => await RunRootMigrationAsync(null);

    private async Task<OperationResult?> RunRootMigrationAsync(string? target)
    {
        CancelLayoutPreview();
        if (Exiting || Moving || ChangingFolder || creating || openingNotes || appearance != null)
        {
            ReportStatus("请先结束当前操作，再迁移或恢复存储根目录。");
            return null;
        }
        var dialog = rootMigration = OwnTaskDialog(new RootMigrationDialog(recovering: target == null));
        OperationResult? result = null;
        try
        {
            async Task RunMigration()
            {
                dialog.Show();
                result = target == null ? await dialog.StartRecoveryAsync(Workspace) : await dialog.StartAsync(Workspace, target);
                Complete(target == null ? "恢复根目录" : "迁移根目录", result);
            }
            if (NotesPanel is { } notes)
            {
                if (!await notes.RunRootMigrationAsync(RunMigration))
                {
                    dialog.CloseBeforeStart();
                    result = new(Outcome.Failed, "请先完成便签输入并保存修改，根目录迁移尚未开始。");
                    Complete("迁移根目录", result);
                }
            }
            else await RunMigration();
            return result;
        }
        finally
        {
            rootMigration = null;
            Render();
        }
    }

    internal static void Open(string path)
    {
        try
        {
            var start = Directory.Exists(path)
                ? new ProcessStartInfo("explorer.exe") { UseShellExecute = false, ArgumentList = { path } }
                : new ProcessStartInfo(path) { UseShellExecute = true };
            Process.Start(start);
        }
        catch (Exception e) { Current.Complete("打开项目", new OperationResult(Outcome.Failed, e.Message, path)); return; }
        Current.Complete("打开项目", new OperationResult(Outcome.Success, "已交给 Windows 打开。", path));
    }

    internal void ShowFolderAction(Guid id, bool rename)
    {
        if (checkingExit || TaskEntry?.ModalAllows() == false) return;
        CancelLayoutPreview();
        if (Exiting || Moving || creating || appearance != null) return;
        if (folderAction != null) { folderAction.Activate(); return; }
        var folder = Workspace.Snapshot.Folders.FirstOrDefault(item => item.Folder.Id == id);
        if (folder == null) return;
        folderAction = OwnTaskDialog(new FolderActionDialog(this, folder, rename));
        folderAction.Closed += (_, _) => { folderAction = null; Render(); };
        folderAction.Show();
        folderAction.Activate();
    }

    public void Dispose()
    {
        if (disposed) { FinalizeNativeHosts(); return; }
        disposed = true;
        if (systemFrostedEnvironment != null)
        {
            systemFrostedEnvironment.Changed -= FrostedEnvironmentChanged;
            systemFrostedEnvironment.Dispose();
        }
        DesktopBackdropSource.ReadinessChanged -= FrostedEnvironmentChanged;
        selectionInput?.Dispose();
        Selection.Dispose();
        layoutInput.Stop();
        ShellContextMenu.CancelPending();
        ShellContextMenu.InvalidatePrepared();
        refresh.Stop();
        frostedThemeRecovery.Stop();
        source.RemoveHook(hook);
        SystemEvents.DisplaySettingsChanged -= SystemDisplayChanged;
        SystemEvents.UserPreferenceChanged -= SystemPreferenceChanged;
        if (TaskEntry != null) SystemEvents.SessionSwitch -= SystemSessionSwitched;
        if (HotkeyRegistered) WindowsDesktop.UnregisterHotKey(new WindowInteropHelper(Controller).Handle, 1);
        settings?.Close();
        appearance?.Close();
        folderAction?.Close();
        NotesLayout?.Dispose();
        NotesPanel?.CloseForDisposal();
        foreach (var header in Headers.Values.ToArray()) CloseHeader(header);
        Headers.Clear();
        // 全部前景 Close 返回后同步复查，不依赖已经停止的计时器。
        FinalizeNativeHosts();
        Tray.Visible = false;
        var menu = Tray.ContextMenuStrip;
        Tray.Dispose();
        menu?.Dispose();
        trayIcon.Dispose();
        TaskEntry?.Dispose();
        Controller.Close();
    }
}
