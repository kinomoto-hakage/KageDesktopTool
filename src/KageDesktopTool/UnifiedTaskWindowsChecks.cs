using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using Kage.Workspace;

namespace Kage.Desktop;

internal static class UnifiedTaskWindowsChecks
{
    internal static int Run(bool entryOnly, bool activationExit = false, bool coldStartOnly = false, bool stylePreviewOnly = false)
    {
        using var session = new DesktopCheckSession("unified-task-product", new UnifiedTaskProbeChecks.PointerEventAdapter());
        var evidence = DesktopCheckSession.EvidenceFor("unified-task-product");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var keys = new DesktopInputTarget(app.Dispatcher, "隔离统一任务的真实 Shell 快捷键",
            UnifiedTaskProbeChecks.Cursor, () => UnifiedTaskProbeChecks.Cursor().GetAwaiter().GetResult());
        var pausedTransfer = activationExit ? new PausedTransfer() : null;
        DesktopCheckGestures? switchInput = null;
        Runtime? runtime = null;
        var original = WindowsDesktop.GetForegroundWindow();
        IntPtr shellBefore = IntPtr.Zero;
        var shellOpen = false;
        var exit = 1;
        Action? verifyClosed = null;
        Task? finalGesture = null;
        Task? restoring = null;
        var normalShutdown = false;
        session.Defer(() =>
        {
            if (shellOpen && ObserveSwitcher(null, shellBefore))
                throw new InvalidOperationException("Shell 切换界面尚未恢复。");
        });
        session.Defer(() => { if (WindowsDesktop.IsWindow(original)) SetForegroundWindow(original); });
        session.Defer(() => runtime?.Dispose());
        app.Startup += async (_, _) =>
        {
            try
            {
                using var os = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
                WindowsDesktop.GetCursorPos(out var cursor);
                Write("environment", new
                {
                    windowsBuild = $"{os?.GetValue("CurrentBuild")}.{os?.GetValue("UBR")}", displays = WindowsDesktop.Displays(),
                    processId = Environment.ProcessId, executable = Environment.ProcessPath, fixture = session.DirectoryPath,
                    entryOnly, activationExit, coldStartOnly, stylePreviewOnly,
                    initialForeground = original.ToInt64(), initialCursor = new { cursor.X, cursor.Y }
                });
                var content = Path.Combine(session.DirectoryPath, "内容");
                Directory.CreateDirectory(content);
                var shortcuts = Path.Combine(session.DirectoryPath, "快捷方式");
                Directory.CreateDirectory(shortcuts);
                var state = new JsonWorkspaceStore(Path.Combine(session.DirectoryPath, "状态"));
                var existing = new FolderRecord(Guid.NewGuid(), "冷启动保留 Folder", X: 180, Y: 160);
                if (stylePreviewOnly) Directory.CreateDirectory(Path.Combine(content, existing.Name));
                state.Save(new WorkspaceState { Root = content, NotificationsEnabled = false, IconChoice = coldStartOnly ? "b" : "d",
                    Folders = stylePreviewOnly ? [existing] : [] });
                var workspace = new DesktopWorkspace(state, new NoStartup(), new WindowsFolderShell(shortcuts), pausedTransfer);
                var displays = WindowsDesktop.Displays();
                session.ShowDesktop();
                System.Windows.Forms.ToolStripMenuItem? notesEntry = null;
                if (!entryOnly && !activationExit)
                {
                    runtime = await Program.StartDesktopRuntimeAsync(workspace);
                    Require(!workspace.Snapshot.RecoveryRequired, "普通启动未加载隔离工作区");
                    runtime.Tray.Text = "Kage 整合检查 " + Guid.NewGuid().ToString("N")[..8];
                    notesEntry = runtime.Tray.ContextMenuStrip!.Items.OfType<System.Windows.Forms.ToolStripMenuItem>()
                        .SingleOrDefault(item => item.Text == "打开便签区")
                        ?? throw new InvalidOperationException("普通启动的托盘缺少打开便签区入口。");
                }
                else
                {
                    Require((await workspace.InitializeAsync(displays, enableNotesLayout: true)).Succeeded, "初始化隔离工作区失败");
                    runtime = new Runtime(workspace, enableUnifiedTask: true, onIsolatedShutdown: activationExit ? VerifyClosedAndRestore : null);
                }
                var entry = runtime.TaskEntry ?? throw new InvalidOperationException("正式 Runtime 没有建立统一任务。");
                var representative = entry.Handle;
                Require(WindowsDesktop.IsWindowVisible(representative), "统一任务代表窗口不可见");
                if (stylePreviewOnly)
                {
                    var trace = new List<object>();
                    entry.ObserveDwmForCheck = (operation, hresult) => trace.Add(new { operation, hresult, utc = DateTimeOffset.UtcNow });
                    try
                    {
                        await CaptureShell("01-已有Folder冷启动", settle: false, altTabFirst: true);
                        await DesktopCheckSession.WaitAsync(() => runtime.Headers.TryGetValue(existing.Id, out var header) && header.NativeHost.MatchesVisibility(true),
                            "普通启动未显示确切保存的 Folder");
                        runtime.ShowSettings();
                        var setupSettings = app.Windows.OfType<SettingsWindow>().Single();
                        await CaptureShell("02-设置非模态", settle: false, altTabFirst: true);
                        await CloseSettingsAfterPromptAsync(setupSettings, capture: false);
                        await CaptureStyleAsync(existing.Id, includeColorPicker: false);
                        Write("result", new { status = "NeedsReview", gatePassed = false, hwnd = representative.ToInt64(),
                            reason = "已采集非模态设置及关闭原生提示后的样式窗口，须核对实际 Shell 预览。" });
                        exit = 2;
                    }
                    finally { entry.ObserveDwmForCheck = null; Write("dwm-preview-trace", trace); }
                    return;
                }
                if (activationExit)
                {
                    await CheckActivationAndExit(workspace, state, entry);
                    return;
                }
                await CaptureShell("01-零窗口", settle: !coldStartOnly, altTabFirst: coldStartOnly);
                await CaptureTaskbar("01-零窗口", peek: false);
                if (coldStartOnly)
                {
                    Write("result", new { status = "NeedsReview", gatePassed = false, hwnd = representative.ToInt64(),
                        reason = "已采集普通冷启动的空任务，须核对 Win+Tab、Alt+Tab 和任务栏是否均显示状态图。" });
                    exit = 2;
                    return;
                }

                Require((await workspace.CreateFolderAsync("统一任务普通夹具")).Succeeded, "建立普通 Folder 失败");
                runtime.Render();
                var folder = workspace.Snapshot.Folders.Single().Folder;
                await DesktopCheckSession.WaitAsync(() => runtime.Headers.Values.Single().NativeHost.MatchesVisibility(true), "普通 Folder 未挂接");
                if (!entryOnly)
                {
                    var tray = runtime.Tray.ContextMenuStrip!;
                    System.Windows.Forms.ToolStripMenuItem VisibilityEntry(string label) => tray.Items.OfType<System.Windows.Forms.ToolStripMenuItem>()
                        .Single(item => item.Text == label);
                    await TraySessionChecks.ClickEntryAsync(runtime, session.Input, VisibilityEntry("隐藏全部 Folder"));
                    await DesktopCheckSession.WaitAsync(() => !workspace.Snapshot.FoldersVisible && runtime.Headers.Values.Single().NativeHost.MatchesVisibility(false),
                        "真实托盘全体隐藏未生效");
                    await CaptureShell("01a-仅Folder隐藏的空任务");
                    await TraySessionChecks.ClickEntryAsync(runtime, session.Input, VisibilityEntry("显示全部 Folder"));
                    await DesktopCheckSession.WaitAsync(() => workspace.Snapshot.FoldersVisible && runtime.Headers.Values.Single().NativeHost.MatchesVisibility(true),
                        "真实托盘全体显示未生效");
                    await CaptureShell("01b-空任务恢复为单Folder", settle: false);
                }
                runtime.ShowSettings();
                var settings = app.Windows.OfType<SettingsWindow>().Single();
                RequireOwned(settings, representative);
                await CaptureShell("02-设置");
                await CloseSettingsAfterPromptAsync(settings, capture: true);
                Require(!runtime.Exiting && WindowsDesktop.IsWindow(representative), "关闭设置影响统一任务");

                await CaptureStyleAsync(folder.Id, includeColorPicker: true);

                runtime.ShowFolderAction(folder.Id, rename: false);
                var deletion = runtime.ActiveFolderAction ?? throw new InvalidOperationException("未打开隔离 Folder 操作窗口。");
                try
                {
                    Require(PostMessage(representative, 0x0010, IntPtr.Zero, IntPtr.Zero), "无法向统一任务提交关闭请求");
                    await DesktopCheckSession.WaitAsync(() => runtime.Feedback.Entries.Any(item => item.Summary.Contains("Folder 操作窗口再退出")),
                        "统一任务关闭未走托盘退出的操作保护");
                    Require(!runtime.Exiting && deletion.IsVisible && workspace.Snapshot.Folders.Any(item => item.Folder.Id == folder.Id),
                        "退出等待必须保留操作窗口及 Folder");
                }
                finally { deletion.Close(); }

                if (!entryOnly)
                {
                    Require((await workspace.CreateFolderAsync("统一任务毛玻璃夹具")).Succeeded, "建立毛玻璃 Folder 失败");
                    var frosted = workspace.Snapshot.Folders.Single(item => item.Folder.Name == "统一任务毛玻璃夹具").Folder;
                    var draft = workspace.BeginAppearance(frosted.Id)!;
                    draft.SetFrosted(true);
                    draft.SetHex("#80548B");
                    Require((await workspace.ApplyAppearanceAsync(draft)).Succeeded, "无法保存毛玻璃样式");
                    runtime.Render();
                    Require(state.Read().State.NotesArea == null && workspace.Notes == null && !workspace.Snapshot.NotesConfigured,
                        "普通启动后，用户首次点开便签区前不应写入便签数据");
                    await TraySessionChecks.ClickEntryAsync(runtime, session.Input, notesEntry!);
                    await DesktopCheckSession.WaitAsync(() => runtime.NotesPanel != null, "从普通启动的托盘入口未打开便签区");
                    var opened = workspace.Notes!;
                    Require(opened.Items.Count == 1 && opened.Items[0].Id == opened.SelectedId
                        && opened.Items[0] is { Title: "默认便签", Body.Length: 0 }
                        && state.Read().State.NotesArea?.Phase == NotesAreaPhase.Ready
                        && workspace.Snapshot is { NotesConfigured: true, NotesLayout.Pinned: true },
                        "首次从正式入口打开时应只建立一条固定区内的空白默认便签");
                    var notes = runtime.NotesPanel!;
                    RequireOwned(notes, representative);
                    await DesktopCheckSession.WaitAsync(() => notes.IsVisible && runtime.Headers[frosted.Id].FrostedVisible,
                        "真实便签或毛玻璃 Folder 没有显示");
                    await CaptureShell("05-普通与毛玻璃及便签");
                    await CaptureNative("06-便签原生文件选择", notes, notes.ImportImagesButton);
                    notes.Body.Text = "切换后的隔离正文 7741";
                    await DesktopCheckSession.WaitAsync(() => workspace.Notes!.Items[0].Body.Contains("7741", StringComparison.Ordinal), "隔离便签未保存");
                    notes.AddNote.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await DesktopCheckSession.WaitAsync(() => notes.Index.SelectedIndex == 1, "第二条隔离便签未显示");
                    notes.Body.Text = "切换前的隔离正文 8852";
                    await DesktopCheckSession.WaitAsync(() => workspace.Notes!.Items[1].Body.Contains("8852", StringComparison.Ordinal), "第二条隔离便签未保存");
                    await CaptureShell("07-切换便签前");
                    await CaptureTaskbar("07-切换便签", peek: true, change: async () =>
                    {
                        notes.Index.SelectedIndex = 0;
                        await DesktopCheckSession.WaitAsync(() => notes.Body.Text.Contains("7741", StringComparison.Ordinal),
                            "切换后正文未显示");
                    });
                    await CaptureShell("08-切换便签后", settle: false);

                    var layout = runtime.NotesLayout!;
                    await CaptureTaskbar("09-收纳便签", peek: true, change: async () =>
                    {
                        Require(await layout.RequestStowAsync(), "便签未能收纳");
                        Require(!notes.IsVisible && layout.Bookmark.IsVisible && workspace.Snapshot.FoldersVisible,
                            "收纳便签应仅关闭正文窗并展示书签");
                        RequireOwned(layout.Bookmark, representative);
                    });
                    await CaptureShell("09-收纳后", settle: false);
                    await CaptureTaskbar("10-隐藏全部 Folder", peek: true, change: () =>
                    {
                        runtime.ToggleFolderVisibility();
                        Require(!workspace.Snapshot.FoldersVisible && layout.Bookmark.IsVisible, "隐藏 Folder 改变了书签");
                        return Task.CompletedTask;
                    });
                    await CaptureShell("10-隐藏后", settle: false);
                    runtime.ToggleFolderVisibility();
                    Require(workspace.Snapshot.FoldersVisible && runtime.Headers[frosted.Id].NativeHost.MatchesVisibility(true),
                        "删除前毛玻璃 Folder 应实际可见");
                    await CaptureShell("11-删除前");
                    await CaptureTaskbar("11-删除毛玻璃 Folder", peek: true, change: async () =>
                    {
                        Require((await workspace.DeleteFolderAsync(frosted.Id, FolderDeleteChoice.KeepContents)).Succeeded, "隔离 Folder 删除失败");
                        runtime.Render();
                    });
                    await CaptureShell("11-删除后", settle: false);
                    try
                    {
                        await CaptureTaskbar("12-工作区无合法位置", peek: true, change: async () =>
                        {
                            // 只收窄隔离工作区的可用区域，保留实际显示分辨率、DPI 与 Shell 状态。
                            var confined = displays[0] with { Width = 12, Height = 12 };
                            Require((await workspace.RefreshAsync([confined])).Succeeded, "隔离工作区空间不足夹具刷新失败");
                            runtime.Render();
                            Require(workspace.Snapshot.Folders.All(item => !item.Visible) && !layout.Bookmark.IsVisible
                                && !notes.IsVisible && WindowsDesktop.IsWindowVisible(representative), "无合法位置时仍须保留统一任务");
                        });
                    }
                    finally
                    {
                        await workspace.RefreshAsync(displays);
                        runtime.Render();
                    }
                }
                Require(!runtime.Exiting && WindowsDesktop.IsWindowVisible(representative), "场景变化后统一任务消失");
                Write("result", new { status = "NeedsReview", gatePassed = false, hwnd = representative.ToInt64(),
                    reason = "已采集真实 Shell 与窗口归属。须逐图核对入口数量、预览和缓存，完成自动取证不能判为通过。" });
                exit = 2;
            }
            catch (Exception error)
            {
                Write("failure", new { error = error.ToString(), gatePassed = false });
            }
            finally
            {
                if (!normalShutdown)
                {
                    await RestoreOnce();
                    app.Shutdown();
                }
            }
        };
        app.Run();
        return exit;

        Task RestoreOnce() => restoring ??= RestoreAsync();

        async Task CloseSettingsAfterPromptAsync(SettingsWindow settings, bool capture)
        {
            var navigation = UnifiedTaskProbeChecks.Descendants(settings).OfType<ListBox>().First();
            navigation.SelectedItem = navigation.Items.OfType<ListBoxItem>().Single(item => Equals(item.Content, "恢复与状态"));
            var button = UnifiedTaskProbeChecks.Descendants(settings).OfType<Button>()
                .Single(item => Equals(item.Content, "恢复状态备份"));
            await CaptureNative("02-设置原生提示", settings, button, capture);
            settings.Close();
        }

        async Task CaptureStyleAsync(Guid id, bool includeColorPicker)
        {
            var current = runtime!;
            var representative = current.TaskEntry!.Handle;
            var open = app.Dispatcher.InvokeAsync(() => current.ShowAppearance(id)).Task;
            try
            {
                await DesktopCheckSession.WaitAsync(() => app.Windows.OfType<StyleDialog>().Any(window => window.IsVisible), "样式对话框没有打开");
                var style = app.Windows.OfType<StyleDialog>().Single();
                RequireOwned(style, representative);
                await CaptureShell("03-样式");
                if (!includeColorPicker) return;
                style.Categories.SelectedItem = style.ColorTab;
                style.CustomColor.IsExpanded = true;
                style.Activate();
                await CaptureNative("04-原生调色盘", style, style.ColorPicker);
                Require(style.IsVisible && WindowsDesktop.IsWindow(representative), "关闭原生模态窗口连带关闭样式或任务");
            }
            finally
            {
                foreach (var style in app.Windows.OfType<StyleDialog>().ToArray()) style.Close();
                await open;
            }
        }

        async Task RestoreAsync()
        {
            string? error = null;
            try { if (switchInput != null) await switchInput.RestoreAsync(); }
            catch (Exception failure) { error = failure.ToString(); }
            try { if (!session.Input.HasPendingInput && switchInput?.HasPendingInput != true) await DismissShell(); }
            catch (Exception failure) { error += failure.ToString(); }
            try { await session.RestoreAsync(); }
            catch (Exception failure) { error += failure.ToString(); }
            if (error != null) exit = 1;
            Write("recovery", new { restored = error == null, error, inputPending = session.Input.HasPendingInput || switchInput?.HasPendingInput == true,
                remaining = app.Windows.OfType<Window>().Where(window => window.IsVisible).Select(window => window.Title).ToArray() });
        }

        async Task VerifyClosedAndRestore()
        {
            normalShutdown = true;
            try
            {
                if (finalGesture != null) await finalGesture;
                verifyClosed?.Invoke();
                exit = verifyClosed == null ? 1 : 2;
            }
            catch (Exception error) { Write("failure", new { error = error.ToString(), gatePassed = false }); }
            await RestoreOnce();
        }

        async Task CheckActivationAndExit(IDesktopWorkspace workspace, JsonWorkspaceStore store, UnifiedTask entry)
        {
            entry.DrawCheckMarkers = UnifiedTaskProbeChecks.PaintTaskMarkers;
            entry.InvalidatePreview();
            await ClickCard("01-零面板激活", close: false);
            Require(WindowsDesktop.IsDesktopRoot(WindowsDesktop.GetForegroundWindow()), "空统一任务未返回当前桌面");

            Require((await workspace.CreateFolderAsync("统一任务退出夹具")).Succeeded, "Folder 夹具建立失败");
            runtime!.Render();
            await runtime.OpenNotesPanelAsync(activate: true);
            var notes = runtime.NotesPanel ?? throw new InvalidOperationException("真实便签没有打开。");
            await DesktopCheckSession.WaitAsync(() => notes.IsVisible && runtime.Headers.Values.Single().NativeHost.MatchesVisibility(true), "真实面板没有显示");
            var noteHandle = new WindowInteropHelper(notes).Handle;
            const string text = "统一任务退出检查中的便签正文";
            notes.Body.Text = text;
            notes.Body.Focus();
            notes.Body.CaretPosition = notes.Body.Document.ContentStart.GetPositionAtOffset(8)!;
            var caret = notes.Body.CaretIndex;
            var display = workspace.Snapshot.NotesLayout;
            WindowsDesktop.FocusDesktop();
            await ClickCard("02-最近便签激活", close: false);
            await DesktopCheckSession.WaitAsync(() => WindowsDesktop.GetForegroundWindow() == noteHandle, "统一任务未返回最近可见便签");
            Require(notes.Body.Text == text && notes.Body.CaretIndex == caret && workspace.Snapshot.NotesLayout == display,
                "统一任务激活改变便签输入、光标或布局");

            runtime.ShowSettings();
            var settings = app.Windows.OfType<SettingsWindow>().Single();
            var settingsHandle = new WindowInteropHelper(settings).Handle;
            notes.Activate();
            WindowsDesktop.FocusDesktop();
            await ClickCard("02a-设置优先于最近面板", close: false);
            Require(WindowsDesktop.GetForegroundWindow() == settingsHandle, "设置仍打开时应优先于最近面板");
            settings.Close();

            WindowsDesktop.FocusDesktop();
            var folderWindow = runtime.Headers.Values.Single();
            await session.Input.ClickAsync(DesktopInputTarget.For(runtime, folderWindow, folderWindow.CountDisplay));
            var wasExpanded = folderWindow.Record.Expanded;
            Write("02b-Folder按下后", new { foreground = WindowsDesktop.GetForegroundWindow().ToInt64(), focus = GetFocus().ToInt64(),
                folder = folderWindow.Handle.ToInt64(), host = folderWindow.Host.ToInt64(), note = noteHandle.ToInt64(), expanded = wasExpanded });
            await ClickCard("02b-最近Folder激活", close: false);
            Write("02b-Folder激活后", new { foreground = WindowsDesktop.GetForegroundWindow().ToInt64(), focus = GetFocus().ToInt64(),
                folder = folderWindow.Handle.ToInt64(), host = folderWindow.Host.ToInt64(), note = noteHandle.ToInt64(), expanded = folderWindow.Record.Expanded });
            Require(folderWindow.OwnsInputWindow(GetFocus()) && folderWindow.Record.Expanded == wasExpanded,
                "最近 Folder 激活应交还原窗口键盘焦点并保持折叠状态");

            var record = workspace.Snapshot.Folders.Single();
            await VerifyRenameExitAsync(record);
            await VerifyMigrationExitAsync(record);
            await VerifyImportExitAsync(notes, text);
            var noteFile = Path.Combine(workspace.Snapshot.Root, store.Read().State.NotesArea!.DirectoryName, "notes.json");
            await VerifyResizeExitAsync(record, notes, noteFile);
            var openStyle = app.Dispatcher.InvokeAsync(() => runtime.ShowAppearance(record.Folder.Id)).Task;
            await DesktopCheckSession.WaitAsync(() => app.Windows.OfType<StyleDialog>().Any(window => window.IsVisible), "样式窗口未打开");
            var style = app.Windows.OfType<StyleDialog>().Single();
            style.SelectColor("#547D8E");
            var styleHandle = new WindowInteropHelper(style).Handle;
            await ClickCard("03-样式模态激活", close: false);
            Require(WindowsDesktop.GetForegroundWindow() == styleHandle && style.HasDraft, "选择任务没有保留可交互样式及草稿");

            await DesktopCheckSession.WaitAsync(() => workspace.Notes!.Items.Single().Body == text, "隔离便签初始正文未保存");
            using (File.Open(noteFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                notes.Body.Text = text + "，保存失败时保留";
                await CloseCardAndObserveBlockAsync("04-保存失败拦截退出", "先完成便签操作并保存");
                Require(notes.Body.Text.EndsWith("保存失败时保留", StringComparison.Ordinal) && style.HasDraft && !runtime.Exiting,
                    "保存失败丢失了输入、样式草稿或程序");
            }

            await ClickCard("05-检查样式草稿退出确认", close: true);
            var prompt = IntPtr.Zero;
            await DesktopCheckSession.WaitAsync(() =>
            {
                prompt = WindowsDesktop.GetForegroundWindow();
                return GetWindow(prompt, 4) == styleHandle && WindowClass(prompt) == "#32770" && GetDlgItem(prompt, 7) != IntPtr.Zero;
            }, "提交便签后没有弹出样式退出确认");
            Capture("05-样式退出确认");
            var no = GetDlgItem(prompt, 7); // IDNO
            await session.Input.ClickAsync(new DesktopInputTarget(app.Dispatcher, "退出确认中的否", () => Task.FromResult(NoButton()), NoButton));
            Point NoButton()
            {
                if (WindowsDesktop.GetForegroundWindow() != prompt || !WindowsDesktop.GetWindowRect(no, out var bounds))
                    throw new InvalidOperationException("退出确认的否按钮尚未就绪");
                var center = new Point((bounds.Left + bounds.Right) / 2d, (bounds.Top + bounds.Bottom) / 2d);
                Require(WindowAt(center) == no, "退出确认的否按钮已被遮挡");
                return center;
            }
            await DesktopCheckSession.WaitAsync(() => !WindowsDesktop.IsWindow(prompt), "退出返回没有关闭确认");
            Require(style.IsVisible && style.HasDraft && !runtime.Exiting && workspace.Snapshot.Folders.Single().Folder == record.Folder,
                "取消退出应保留未应用草稿及原记录");
            style.Close();
            await openStyle;
            verifyClosed = () =>
            {
                Require(!WindowsDesktop.IsWindow(entry.Handle) && workspace.Notes!.Items.Single().Body.EndsWith("保存失败时保留", StringComparison.Ordinal)
                    && workspace.Snapshot.Folders.Single().Folder == record.Folder, "安全退出后代表、便签保存或 Folder 记录有误");
                Write("result", new { status = "NeedsReview", gatePassed = false, notesSaved = true, appClosed = true, hwndRemoved = true });
            };
            finalGesture = ClickCard("06-无草稿关闭整个工具", close: true);
            await finalGesture;
            await DesktopCheckSession.WaitAsync(() => runtime.Exiting, "无草稿的真实 Shell 关闭未完成正常退出");

            async Task VerifyRenameExitAsync(FolderSnapshot folder)
            {
                runtime.ShowFolderAction(folder.Folder.Id, rename: true);
                var rename = runtime.ActiveFolderAction ?? throw new InvalidOperationException("未打开 Folder 改名窗口。");
                try
                {
                    rename.NameInput.Text = "?";
                    await CloseCardAndObserveBlockAsync("02c-改名失败拦截退出", "Folder 改名尚未保存");
                    Require(rename.IsVisible && rename.NameInput.Text == "?" && !runtime.Exiting
                        && store.Read().State.Folders.Single() == folder.Folder && Directory.Exists(folder.ActualPath),
                        "无效改名应保留输入和原目录");
                }
                finally { rename.Close(); }
            }

            async Task VerifyMigrationExitAsync(FolderSnapshot folder)
            {
                var nextRoot = Path.Combine(session.DirectoryPath, "退出时待取消的目标根");
                Directory.CreateDirectory(nextRoot);
                var sample = Path.Combine(folder.ActualPath, "迁移退出核对.txt");
                File.WriteAllText(sample, text);
                var original = store.Read().State;
                var notePath = Path.Combine(original.Root, original.NotesArea!.DirectoryName, "notes.json");
                var noteBytes = File.ReadAllBytes(notePath);
                var migration = runtime.MigrateRootAsync(nextRoot);
                try
                {
                    await pausedTransfer!.Moved.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    Require(!File.Exists(sample) && File.Exists(Path.Combine(nextRoot, folder.Folder.Name, Path.GetFileName(sample))),
                        "发出退出前要有已移动但未提交的真实目录");
                    await ClickCard("02d-取消未提交迁移", close: true);
                    Require((await migration)?.Outcome == Outcome.Cancelled, "真实 Shell 退出未取消未提交迁移");
                    var restored = store.Read().State;
                    Require(!runtime.Exiting && workspace.Snapshot.RootMigration == null && restored.PendingRootMigration == null
                        && restored.Root == original.Root && File.ReadAllText(sample) == text && File.ReadAllBytes(notePath).SequenceEqual(noteBytes)
                        && !Directory.EnumerateFileSystemEntries(nextRoot).Any(), "退出请求应等待迁移恢复，原根、Folder 和便签应完整保留");
                }
                finally
                {
                    runtime.ActiveRootMigration?.Cancel();
                    await migration;
                }
            }

            async Task VerifyImportExitAsync(NotesWindow panel, string originalText)
            {
                var source = Path.Combine(session.DirectoryPath, "退出时仍在导入的大图.png");
                File.WriteAllBytes(source, await Task.Run(NotesImageChecks.CreateLargeImportImage));
                var clipboard = DesktopClipboardChecks.Capture();
                session.Defer(clipboard.Restore);
                panel.Activate();
                panel.Body.Focus();
                var files = new DataObject();
                files.SetData(DataFormats.FileDrop, Enumerable.Repeat(source, 90).ToArray());
                Clipboard.SetDataObject(files, copy: true);
                await session.Input.KeyAsync(DesktopInputTarget.For(null, panel, panel.Body), 0x56, 0x11);
                await DesktopCheckSession.WaitAsync(() => panel.CancelImageImport.IsVisible, "粘贴后没有开始真实的图片导入");
                await CloseCardAndObserveBlockAsync("02e-导入中拦截退出", "先完成便签操作并保存",
                    beforeClick: () => Require(panel.CancelImageImport.IsVisible, "发出 Shell 关闭时导入仍在进行"));
                Require(panel.IsVisible && !runtime.Exiting, "真实 Shell 退出在图片导入中应保留程序及便签");
                if (panel.CancelImageImport.IsVisible)
                {
                    await session.Input.ClickAsync(DesktopInputTarget.For(null, panel, panel.CancelImageImport));
                    await DesktopCheckSession.WaitAsync(() => panel.ImageImportStatus.StartsWith("已取消剩余项", StringComparison.Ordinal),
                        "真实点击应结束剩余图片导入");
                }
                panel.Body.Text = originalText;
                Require(await panel.TryLeaveAsync() && workspace.Notes!.Items.Single().Body == originalText,
                    "取消剩余图片后仍可保存原便签");
            }

            async Task VerifyResizeExitAsync(FolderSnapshot folder, NotesWindow panel, string path)
            {
                var header = runtime.Headers[folder.Folder.Id];
                var original = header.Record;
                var shellKeys = AuxiliaryShellInput();
                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var before = File.ReadAllBytes(path);
                    var draft = text + "，退出仍需保存";
                    panel.Body.Text = draft;
                    // 先单独核对退出入口处理尚未松开的预览，再观察实际 Shell 是否先接管捕获。
                    await HoldResizeAsync(async () =>
                    {
                        await runtime.ExitAsync();
                        Require(!runtime.Interacting && !runtime.Exiting && store.Read().State.Folders.Single().Equals(original),
                            "退出入口应在鼠标仍按住时取消未提交缩放，不应写入预览几何");
                    });
                    await HoldResizeAsync(async () =>
                    {
                        await OpenTaskViewAsync(shellKeys);
                        Write("02f-任务视图出现时的缩放状态", new { previewActive = runtime.Interacting });
                    });
                    await CloseCardAndObserveBlockAsync("02f-缩放期间进入任务视图后退出", "先完成便签操作并保存", alreadyOpen: true);
                    Require(!runtime.Interacting && !session.Input.HasPendingInput && !runtime.Exiting
                        && store.Read().State.Folders.Single().Equals(original),
                        "任务视图打断缩放后应释放输入并保留原落盘几何");
                    Require(panel.Body.Text == draft && File.ReadAllBytes(path).SequenceEqual(before),
                        "退出保存失败时保留未保存便签和原落盘内容");
                }
                panel.Body.Text = text;
                Require(await panel.TryLeaveAsync(), "缩放退出复查后恢复隔离便签基线");

                Task HoldResizeAsync(Func<Task> action)
                {
                    WindowsDesktop.FocusDesktop();
                    return session.Input.HoldPointerAsync(DesktopInputTarget.For(runtime, header, header.ResizeGrip), async hold =>
                    {
                        await hold.MoveAsync(hold.Start + new Vector(18, 12));
                        await DesktopCheckSession.WaitAsync(() => runtime.Interacting && header.Record.HeaderWidth > original.HeaderWidth,
                            "应有尚未松开的真实缩放预览");
                        await action();
                    });
                }
            }

            async Task CloseCardAndObserveBlockAsync(string name, string summary, bool alreadyOpen = false, Action? beforeClick = null)
            {
                var previous = runtime.Feedback.Entries.FirstOrDefault()?.Id;
                await ClickCard(name, close: true, alreadyOpen: alreadyOpen, beforeClick: beforeClick);
                await DesktopCheckSession.WaitAsync(() => runtime.Feedback.Entries.TakeWhile(item => item.Id != previous)
                    .Any(item => item.Summary.Contains(summary, StringComparison.Ordinal)), "未观察到此次真实任务视图退出反馈：" + summary);
            }
        }

        IDesktopCheckGestures AuxiliaryShellInput() => switchInput ??= new DesktopCheckGestures(
            new UnifiedTaskProbeChecks.PointerEventAdapter(), detail => Write("shell-input-error", new { detail }));

        async Task OpenTaskViewAsync(IDesktopCheckGestures input)
        {
            shellBefore = WindowsDesktop.GetForegroundWindow();
            shellOpen = true;
            await input.KeyAsync(keys, 0x09, 0x5B);
            await DesktopCheckSession.WaitAsync(() => ObserveSwitcher(null, shellBefore), "真实 Win+Tab 未打开");
        }

        async Task ClickCard(string name, bool close, bool alreadyOpen = false, Action? beforeClick = null)
        {
            if (!alreadyOpen) await OpenTaskViewAsync(session.Input);
            await Task.Delay(950);
            Capture(name + "-定位");
            var dpi = WindowsDesktop.GetDpiForWindow(runtime!.TaskEntry!.Handle) / 96d;
            var point = UnifiedTaskProbeChecks.FindMarkedTaskPoint(close, dpi);
            var root = WindowsDesktop.GetForegroundWindow();
            var clicking = false;
            var target = new DesktopInputTarget(app.Dispatcher, "用隔离双角标定位的 Win+Tab 统一任务", () => Task.FromResult(Validate()), Validate);
            Point Validate()
            {
                var current = UnifiedTaskProbeChecks.FindMarkedTaskPoint(close, dpi);
                Require(WindowsDesktop.GetForegroundWindow() == root && WindowsDesktop.IsTaskSwitchSurface(WindowAt(point)),
                    "任务卡片落点不在已核对的 Shell 界面");
                Require((current - point).Length <= 4, "隔离任务卡片已移动，停止发送真实点击");
                if (clicking) beforeClick?.Invoke();
                return point;
            }
            await session.Input.HoverAsync(target);
            await Task.Delay(700);
            Capture(name + "-点击前");
            clicking = true;
            await session.Input.ClickAsync(target);
            await Task.Delay(600);
            await DismissShell();
            Capture(name + "-点击后");
        }

        async Task CaptureShell(string name, bool settle = true, bool altTabFirst = false)
        {
            if (settle) await Task.Delay(400);
            var previous = WindowsDesktop.GetForegroundWindow();
            Write(name + "-HWND", UnifiedTaskProbeChecks.OwnWindows());
            shellBefore = previous;
            if (altTabFirst)
            {
                await CaptureAltTabAsync();
                if (WindowsDesktop.IsWindow(previous)) SetForegroundWindow(previous);
                await Task.Delay(250);
            }
            shellOpen = true;
            await session.Input.KeyAsync(keys, 0x09, 0x5B);
            if (!settle)
            {
                await Task.Delay(300);
                if (ObserveSwitcher(name + "-WinTab-初帧", previous)) Capture(name + "-WinTab-初帧");
            }
            await Task.Delay(settle ? 1050 : 750);
            Require(ObserveSwitcher(name + "-WinTab", previous), "Win+Tab 取证时统一任务切换界面不在前景");
            Capture(name + "-WinTab");
            Write(name + "-WinTab", await Task.Run(UnifiedTaskProbeChecks.ShellElements));
            await DismissShell();
            if (!altTabFirst)
            {
                await Task.Delay(250);
                await CaptureAltTabAsync();
            }
            if (WindowsDesktop.IsWindow(previous)) SetForegroundWindow(previous);

            async Task CaptureAltTabAsync()
            {
                shellOpen = true;
                await session.Input.HoldKeysAsync(keys, [0x12, 0x09], async () =>
                {
                    var switcher = IntPtr.Zero;
                    Exception? captureError = null;
                    try
                    {
                        if (!settle)
                        {
                            await Task.Delay(250);
                            if (altTabFirst)
                                await DesktopCheckSession.WaitAsync(() => ObserveSwitcher(null, previous), "Alt+Tab 冷启动取证缺少首帧",
                                    attempts: 12, delay: 16);
                            switcher = VerifiedSwitcher(name + "-AltTab-初帧", previous);
                            Require(switcher != IntPtr.Zero || !altTabFirst, "Alt+Tab 冷启动首帧采样前已失去前景");
                            if (switcher != IntPtr.Zero) Capture(name + "-AltTab-初帧");
                        }
                        await Task.Delay(settle ? 700 : 450);
                        var current = VerifiedSwitcher(name + "-AltTab", previous);
                        Require(current != IntPtr.Zero && (switcher == IntPtr.Zero || current == switcher), "Alt+Tab 取证时实际切换界面已改变");
                        switcher = current;
                        Capture(name + "-AltTab");
                        Write(name + "-AltTab", await Task.Run(UnifiedTaskProbeChecks.ShellElements));
                    }
                    catch (Exception error) { captureError = error; throw; }
                    finally
                    {
                        // Alt 仍按住时尝试取消同一切换器，避免采集或恢复失败时激活另一应用。
                        try { await DismissShell(AuxiliaryShellInput(), switcher); }
                        catch (Exception restoreError) when (captureError != null) { throw new AggregateException(captureError, restoreError); }
                    }
                });
                shellOpen = false;
            }
        }

        async Task CaptureTaskbar(string name, bool peek, Func<Task>? change = null)
        {
            var taskbar = FindWindow("Shell_TrayWnd", null);
            var buttons = await Task.Run(() => AutomationElement.FromHandle(taskbar).FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button))
                .Cast<AutomationElement>().Select(element => element.Current)
                .Where(item => !item.IsOffscreen && item.Name.StartsWith(UnifiedTask.Title + " -", StringComparison.Ordinal))
                .Select(item => new { item.Name, Bounds = item.BoundingRectangle }).ToArray());
            Write(name + "-任务栏", buttons.Select(item => new { item.Name, bounds = item.Bounds.ToString() }));
            Require(buttons.Length == 1, "实际任务栏未找到恰好一个统一任务按钮");
            var bounds = buttons[0].Bounds;
            var button = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
            await Hover(button, taskbar);
            await Task.Delay(1300);
            Capture(name + "-任务栏");
            if (!peek) return;
            var popup = FindWindow("TaskListThumbnailWnd", null);
            var point = WindowsDesktop.IsWindowVisible(popup) && WindowsDesktop.GetWindowRect(popup, out var thumbnail)
                ? new Point((thumbnail.Left + thumbnail.Right) / 2d, (thumbnail.Top + thumbnail.Bottom) / 2d)
                : new Point(button.X, bounds.Top - bounds.Height * 1.55);
            var hit = WindowAt(point);
            GetWindowThreadProcessId(hit, out var processId);
            GetWindowThreadProcessId(taskbar, out var shellProcess);
            var hitClass = WindowClass(hit);
            var observed = processId == shellProcess
                && (hit == popup || hitClass == "XamlExplorerHostIslandWindow");
            Write(name + "-Peek", new { observed, hwnd = hit.ToInt64(), hitClass, point = point.ToString() });
            if (observed)
            {
                await Hover(point, hit);
                await Task.Delay(1500);
                Require(WindowAt(point) == hit || WindowsDesktop.IsChild(hit, WindowAt(point)), "Peek 取证前缩略图失去命中");
                Capture(name + "-Peek");
                if (change != null)
                {
                    await change();
                    await Task.Delay(200);
                    Require(WindowAt(point) == hit || WindowsDesktop.IsChild(hit, WindowAt(point)), "变更后任务栏缩略图已离开检查位置");
                    Capture(name + "-变更初帧");
                    await Task.Delay(400);
                    Capture(name + "-变更稳定");
                }
            }
            else Require(change == null, "未能打开真实 Peek，无法验证变更后的缓存");
            await session.Input.HoverAsync(new DesktopInputTarget(app.Dispatcher, "离开任务栏",
                () => Task.FromResult(new Point(button.X, Math.Max(0, button.Y - 220))),
                () => new Point(button.X, Math.Max(0, button.Y - 220))));
            await Task.Delay(200);
        }

        Task Hover(Point point, IntPtr expected)
        {
            Point Verify()
            {
                var hit = WindowAt(point);
                Require(hit == expected || WindowsDesktop.IsChild(expected, hit), "鼠标落点不属于指定 Shell 窗口");
                return point;
            }
            return session.Input.HoverAsync(new DesktopInputTarget(app.Dispatcher, "实际 Shell 缩略图区域", () => Task.FromResult(Verify()), Verify));
        }

        async Task CaptureNative(string name, Window owner, Button button, bool capture = true)
        {
            var handle = new WindowInteropHelper(owner).Handle;
            var originalPopup = GetLastActivePopup(handle);
            IntPtr dialog = IntPtr.Zero;
            session.Defer(CloseDialog);
            try
            {
                owner.Activate();
                await DesktopCheckSession.WaitAsync(() =>
                {
                    owner.UpdateLayout();
                    return button.IsVisible && PresentationSource.FromVisual(button) != null;
                }, "原生对话框入口未连接到可见窗口");
                await session.Input.ClickAsync(DesktopInputTarget.For(runtime, owner, button));
                await DesktopCheckSession.WaitAsync(() =>
                {
                    var active = WindowsDesktop.GetForegroundWindow();
                    GetWindowThreadProcessId(active, out var process);
                    if (process != Environment.ProcessId || GetWindow(active, 4) != handle || WindowClass(active) != "#32770") return false;
                    dialog = active;
                    return true;
                }, "真实原生模态窗口未出现或归属不符");
                if (capture) await CaptureShell(name);
            }
            finally
            {
                try { await DismissShell(); }
                finally { await CloseDialog(); }
            }
            Require(owner.IsVisible, "关闭原生模态后所属窗口消失");

            async Task CloseDialog()
            {
                if (dialog == IntPtr.Zero) dialog = GetLastActivePopup(handle);
                GetWindowThreadProcessId(dialog, out var process);
                if (dialog == originalPopup || process != Environment.ProcessId || GetWindow(dialog, 4) != handle
                    || WindowClass(dialog) != "#32770" || !WindowsDesktop.IsWindow(dialog)) return;
                PostMessage(dialog, 0x0010, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE
                await DesktopCheckSession.WaitAsync(() => !WindowsDesktop.IsWindow(dialog), "原生模态窗未关闭");
            }
        }

        async Task DismissShell(IDesktopCheckGestures? input = null, IntPtr expected = default)
        {
            if (!shellOpen) return;
            var foreground = VerifiedSwitcher(null, shellBefore);
            if (foreground != IntPtr.Zero && (expected == IntPtr.Zero || expected == foreground))
            {
                var close = new DesktopInputTarget(app.Dispatcher, "关闭已经核对的 Shell 切换界面",
                    UnifiedTaskProbeChecks.Cursor, () => UnifiedTaskProbeChecks.Cursor().GetAwaiter().GetResult(), () =>
                        Require(VerifiedSwitcher(null, shellBefore) == foreground, "Shell 切换器已变化，停止发送 Esc"));
                await (input ?? session.Input).KeyAsync(close, 0x1B);
                await DesktopCheckSession.WaitAsync(() => !ObserveSwitcher(null, shellBefore), "Shell 未退出切换界面", attempts: 20);
            }
            shellOpen = false;
        }

        bool ObserveSwitcher(string? name, IntPtr previous) => VerifiedSwitcher(name, previous) != IntPtr.Zero;

        IntPtr VerifiedSwitcher(string? name, IntPtr previous)
        {
            var current = WindowsDesktop.GetForegroundWindow();
            GetWindowThreadProcessId(current, out var owner);
            var kind = WindowClass(current);
            var visible = current != previous && WindowsDesktop.IsWindowVisible(current)
                && WindowsDesktop.IsTaskSwitchSurface(current, includeTaskbar: false);
            if (name != null) Write(name + "-前景", new { hwnd = current.ToInt64(), processId = owner, kind, visible });
            return visible ? current : IntPtr.Zero;
        }

        void Write(string name, object data) => File.WriteAllText(Path.Combine(evidence, name + ".json"),
            JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
        void Capture(string name) => DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, name + ".png"));
    }

    private static IntPtr WindowAt(Point point) => WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)point.X, Y = (int)point.Y });

    private static string WindowClass(IntPtr hwnd)
    {
        var result = new StringBuilder(128);
        GetClassName(hwnd, result, result.Capacity);
        return result.ToString();
    }

    private static void RequireOwned(Window window, IntPtr representative)
        => Require(!window.ShowInTaskbar && GetWindow(new WindowInteropHelper(window).Handle, 4) == representative,
            $"窗口未归入统一任务：{window.Title}");

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class PausedTransfer : IRootDirectoryTransfer
    {
        private readonly WindowsDirectoryTransfer transfer = new();
        internal TaskCompletionSource Moved { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Move(string source, string destination, CancellationToken cancellation)
        {
            transfer.Move(source, destination, cancellation);
            Moved.TrySetResult();
            if (!cancellation.WaitHandle.WaitOne(TimeSpan.FromSeconds(20))) throw new TimeoutException("未收到统一任务发出的迁移取消请求。");
            cancellation.ThrowIfCancellationRequested();
        }

        public void Restore(string source, string destination, CancellationToken cancellation) => transfer.Restore(source, destination, cancellation);
    }

    private sealed class NoStartup : IStartupRegistration
    {
        public string LaunchCommand => "统一任务隔离检查";
        public string? ReadCommand() => null;
        public void WriteCommand(string? command) => throw new NotSupportedException();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? title);
    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")]
    private static extern IntPtr GetLastActivePopup(IntPtr window);
    [DllImport("user32.dll")]
    private static extern IntPtr GetDlgItem(IntPtr window, int id);
    [DllImport("user32.dll")]
    private static extern IntPtr GetFocus();
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder result, int capacity);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wp, IntPtr lp);
}
