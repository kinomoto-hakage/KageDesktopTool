using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using Kage.Workspace;
using Forms = System.Windows.Forms;

namespace Kage.Desktop;

// 验证正式启动和托盘操作。任务栏及两种切换器的实际画面另行人工复核。
internal static class ToolWindowChecks
{
    internal static int Run()
    {
        using var session = new DesktopCheckSession("tool-windows");
        var log = Path.Combine(DesktopCheckSession.EvidenceFor("desktop-folder"), "tool-windows.txt");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null;
        session.Defer(() => runtime?.Dispose());
        var remoteWindow = IntPtr.Zero;
        var unknownWindow = IntPtr.Zero;
        var exit = 1;
        var shutdownStarted = false;
        var exitClickFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Startup += async (_, _) =>
        {
            try
            {
                session.ShowDesktop();
                var content = Path.Combine(session.DirectoryPath, "内容");
                Directory.CreateDirectory(content);
                var store = new JsonWorkspaceStore(Path.Combine(session.DirectoryPath, "状态"));
                store.Save(new WorkspaceState { Root = content, NotificationsEnabled = false });
                var workspace = new DesktopWorkspace(store, new NoStartup());
                runtime = await Program.StartDesktopRuntimeAsync(workspace);
                runtime.Tray.Text = "Kage 新装检查 " + Guid.NewGuid().ToString("N")[..8];
                await app.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                Require(runtime.Tray.Visible && !workspace.Snapshot.NotesConfigured && store.Read().State.NotesArea == null
                    && !Directory.EnumerateFileSystemEntries(content).Any(), "首次启动可用托盘，未建立便签数据");
                await ClickTrayAsync("打开便签区");
                await DesktopCheckSession.WaitAsync(() => runtime.NotesPanel?.IsVisible == true, "托盘打开便签区失败");
                var original = runtime.NotesPanel!;
                await VerifySharedAsync(original, "固定便签");
                var layout = runtime.NotesLayout!;
                Require(await layout.RequestStowAsync(), "首次收纳便签");
                await VerifySharedAsync(layout.Bookmark, "侧边书签");
                await layout.OpenAsync(activate: true);
                await VerifySharedAsync(original, "临时展开便签");
                Require((await workspace.SetNotesPinnedAsync(true)).Succeeded, "重新固定便签");
                layout.Sync();
                await VerifyNoteDialogAsync(original, "回收站", "便签回收站");
                await VerifyNoteDialogAsync(original, "便签占用 ", "便签容量详情");
                original.Body.Text = "升级保留的正文";
                Require(await original.TryLeaveAsync(), "保存升级前正文");
                runtime.Dispose();
                store.Save(store.Read().State with { TaskOnCurrentDesktopOnly = true });
                var pausedTransfer = new PausedTransfer();
                workspace = new DesktopWorkspace(store, new NoStartup(), new WindowsFolderShell(session.DirectoryPath), pausedTransfer);
                // 只替换虚拟桌面归属查询。托盘、模态消息循环、窗口最小化和还原均沿用正式路径。
                runtime = await Program.StartDesktopRuntimeAsync(workspace,
                    isOnCurrentDesktop: hwnd => hwnd == unknownWindow ? null : hwnd == remoteWindow ? false : ToolWindows.IsOnCurrentDesktop(hwnd),
                    onIsolatedShutdown: async () =>
                {
                    shutdownStarted = true;
                    try
                    {
                        Require(!runtime!.Tray.Visible, "退出已释放托盘");
                        var restored = new DesktopWorkspace(store, new NoStartup());
                        await restored.InitializeAsync(WindowsDesktop.Displays(), enableNotesLayout: true);
                        Require((await restored.OpenNotesAsync()).Succeeded && restored.Notes!.Items.Single().Body == "退出时的最后修改",
                            "正常退出前保存尚未写入的正文");
                        exit = 0;
                    }
                    catch (Exception error) { File.AppendAllText(log, $"退出核对失败：{error}\n"); }
                    finally
                    {
                        // 退出回调可能早于最后一次点击的局部释放完成。
                        await exitClickFinished.Task;
                        await RestoreAsync();
                    }
                });
                runtime.Tray.Text = "Kage 升级检查 " + Guid.NewGuid().ToString("N")[..8];
                await DesktopCheckSession.WaitAsync(() => runtime.NotesPanel?.IsVisible == true, "已有便签未恢复");
                Require(runtime.NotesPanel!.Body.Text == "升级保留的正文" && runtime.Tray.Visible, "升级恢复已有正文与托盘");
                await ClickTrayAsync("设置");
                await DesktopCheckSession.WaitAsync(() => app.Windows.OfType<SettingsWindow>().Any(w => w.IsActive), "托盘未打开设置");
                var settings = app.Windows.OfType<SettingsWindow>().Single(w => w.IsActive);
                await VerifySharedAsync(runtime.NotesPanel, "升级后恢复的便签");
                using (var views = new WindowsTaskViews())
                    Require(!views.IsPinned(new WindowInteropHelper(settings).Handle), "独立设置未随便签一起固定");
                settings.WindowState = WindowState.Minimized;
                remoteWindow = new WindowInteropHelper(settings).Handle;
                runtime.ShowSettings();
                Require(settings.WindowState == WindowState.Minimized && runtime.Feedback.Entries.First().Summary.Contains("其他虚拟桌面"),
                    "模拟设置在异桌面时提示返回，不抢先还原");
                remoteWindow = IntPtr.Zero;
                unknownWindow = new WindowInteropHelper(settings).Handle;
                runtime.ShowSettings();
                Require(settings.WindowState == WindowState.Minimized && runtime.Feedback.Entries.First().Summary.Contains("无法确认"),
                    "桌面归属未知时保留设置最小化并提示重试");
                unknownWindow = IntPtr.Zero;
                runtime.ShowSettings();
                Require(settings.IsActive && settings.WindowState == WindowState.Normal, "回到原桌面可还原同一设置窗口");
                await ClickTrayAsync("新建 Folder");
                Window? create = null;
                try
                {
                    await DesktopCheckSession.WaitAsync(() => (create = app.Windows.OfType<Window>()
                        .FirstOrDefault(w => w.Title == "新建 Folder" && w.IsVisible)) != null, "托盘未打开新建窗口");
                    remoteWindow = new WindowInteropHelper(create!).Handle;
                    await runtime.ExitAsync();
                    Require(!runtime.Exiting && create!.IsVisible && runtime.Feedback.Entries.First().Summary.Contains("其他虚拟桌面"),
                        "模拟异桌面模态窗口时阻断退出并提示回到原桌面");
                    remoteWindow = IntPtr.Zero;
                    var choice = workspace.Snapshot.IconChoice;
                    var blocked = await runtime.SelectIconAsync(IconChoices.Options.First(option => option.Key != choice).Key);
                    Require(blocked.Outcome == Outcome.Conflict && workspace.Snapshot.IconChoice == choice
                        && runtime.Feedback.Entries.First().Summary.Contains("请先处理"),
                        "命令检查：新建窗口打开时不能越过模态确认更改图标");
                    runtime.ShowSettings();
                    Require(create!.IsActive && !settings.IsActive, "重复请求设置优先激活待处理窗口");
                }
                finally { create?.Close(); }
                await app.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                runtime.ShowSettings();
                Require(settings.IsActive, "关闭新建窗口仍可返回原设置");
                settings.Close();
                Require(!runtime.Exiting && runtime.Tray.Visible && runtime.NotesPanel.IsVisible, "关闭最后一个工具窗口保留托盘及便签");
                await VerifyExitProtectionAsync(runtime, workspace, store, pausedTransfer);
                var notes = runtime.NotesPanel;
                notes.Body.Text = "退出时的最后修改";
                try { await ClickTrayAsync("退出"); }
                finally { exitClickFinished.TrySetResult(); }
                await DesktopCheckSession.WaitAsync(() => shutdownStarted, "托盘退出请求未完成");
            }
            catch (Exception e) { File.AppendAllText(log, $"失败：{e}\n"); }
            finally
            {
                if (!shutdownStarted)
                {
                    await RestoreAsync();
                    app.Shutdown();
                }
            }
        };
        app.Run();
        return exit;

        async Task VerifyNoteDialogAsync(NotesWindow panel, string button, string title)
        {
            var target = NotesResourceChecks.ButtonStartingWith(panel, button);
            await session.Input.ClickAsync(DesktopInputTarget.For(runtime, panel, target));
            Window? dialog = null;
            try
            {
                await DesktopCheckSession.WaitAsync(() => (dialog = app.Windows.OfType<Window>()
                    .SingleOrDefault(w => w.Title == title && w.IsVisible)) != null, title + "未打开");
                using var views = new WindowsTaskViews();
                Require(!views.IsPinned(new WindowInteropHelper(dialog!).Handle), title + "留在当前桌面");
                Require(views.IsPinned(new WindowInteropHelper(panel).Handle), $"打开{title}后便签仍跨桌面共享");
                runtime!.ShowSettings();
                Require(dialog!.IsActive && runtime.Feedback.Entries.First().Summary.Contains("请先处理"),
                    "请求设置时优先处理" + title);
                Require(!IsWindowEnabled(new WindowInteropHelper(panel).Handle), $"打开{title}时原生便签窗口不可输入");
            }
            finally { dialog?.Close(); }
        }

        async Task VerifySharedAsync(Window window, string label)
        {
            await runtime!.RefreshDesktopSessionAsync();
            using var views = new WindowsTaskViews();
            Require(window.IsVisible && views.IsPinned(new WindowInteropHelper(window).Handle),
                $"Windows 已确认{label}跨桌面共享。{runtime.SessionStatus}");
        }

        async Task VerifyExitProtectionAsync(Runtime runtime, IDesktopWorkspace workspace, JsonWorkspaceStore store, PausedTransfer pausedTransfer)
        {
            var notes = runtime.NotesPanel!;
            var text = notes.Body.Text;
            notes.Activate();
            notes.Body.Focus();
            notes.Body.CaretPosition = notes.Body.Document.ContentStart.GetPositionAtOffset(4)!;
            var caret = notes.Body.CaretIndex;
            var display = workspace.Snapshot.NotesLayout;
            runtime.ShowSettings();
            app.Windows.OfType<SettingsWindow>().Single().Close();
            notes.Activate();
            notes.Body.Focus();
            Require(notes.Body.IsKeyboardFocusWithin && notes.Body.Text == text && notes.Body.CaretIndex == caret
                && workspace.Snapshot.NotesLayout == display, "返回便签后保留焦点、正文、光标及布局");
            Require((await workspace.CreateFolderAsync("退出检查")).Succeeded, "建立退出检查 Folder");
            runtime.Render();
            var record = workspace.Snapshot.Folders.Single();
            var header = runtime.Headers[record.Folder.Id];
            Require(WindowsDesktop.IsWindowVisible(header.Handle)
                && WindowsDesktop.IsDesktopRoot(GetAncestor(header.Handle, 3)), "可见 Folder 由 Explorer 桌面承载");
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
            runtime.ShowSettings();
            Require(WindowsDesktop.GetForegroundWindow() == styleHandle && style.HasDraft, "重复请求设置应保留样式焦点及草稿");

            await DesktopCheckSession.WaitAsync(() => workspace.Notes!.Items.Single().Body == text, "隔离便签初始正文未保存");
            using (File.Open(noteFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                notes.Body.Text = text + "，保存失败时保留";
                await VerifyBlockedExitAsync("先完成便签操作并保存");
                Require(notes.Body.Text.EndsWith("保存失败时保留", StringComparison.Ordinal) && style.HasDraft && !runtime.Exiting,
                    "保存失败丢失了输入、样式草稿或程序");
            }

            // 以下场景在已有模态窗口或未完成操作中请求退出，直接验证命令，不插入额外鼠标输入。
            runtime.RequestExit();
            var prompt = IntPtr.Zero;
            await DesktopCheckSession.WaitAsync(() =>
            {
                prompt = WindowsDesktop.GetForegroundWindow();
                return GetWindow(prompt, 4) == styleHandle && GetDlgItem(prompt, 7) != IntPtr.Zero;
            }, "提交便签后没有弹出样式退出确认");
            unknownWindow = prompt;
            runtime.ShowSettings();
            Require(WindowsDesktop.GetForegroundWindow() == prompt && runtime.Feedback.Entries.First().Summary.Contains("请先处理"),
                "原生确认没有独立桌面归属时，按当前桌面的样式窗口处理");
            remoteWindow = styleHandle;
            runtime.ShowSettings();
            Require(runtime.Feedback.Entries.First().Summary.Contains("其他虚拟桌面"), "原生确认的父窗口位于异桌面时提示返回");
            remoteWindow = unknownWindow = IntPtr.Zero;
            var no = GetDlgItem(prompt, 7); // IDNO
            await session.Input.ClickAsync(new DesktopInputTarget(app.Dispatcher, "退出确认中的否", () => Task.FromResult(NoButton()), NoButton));
            Point NoButton()
            {
                if (WindowsDesktop.GetForegroundWindow() != prompt || !WindowsDesktop.GetWindowRect(no, out var bounds))
                    throw new InvalidOperationException("退出确认的否按钮尚未就绪");
                var center = new Point((bounds.Left + bounds.Right) / 2d, (bounds.Top + bounds.Bottom) / 2d);
                Require(WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)center.X, Y = (int)center.Y }) == no, "退出确认的否按钮真实命中");
                return center;
            }
            await DesktopCheckSession.WaitAsync(() => !WindowsDesktop.IsWindow(prompt), "退出返回没有关闭确认");
            Require(style.IsVisible && style.HasDraft && !runtime.Exiting && workspace.Snapshot.Folders.Single().Folder == record.Folder,
                "取消退出应保留未应用草稿及原记录");
            style.Close();
            await openStyle;
            async Task VerifyRenameExitAsync(FolderSnapshot folder)
            {
                runtime.ShowFolderAction(folder.Folder.Id, rename: true);
                var rename = runtime.ActiveFolderAction ?? throw new InvalidOperationException("未打开 Folder 改名窗口。");
                try
                {
                    rename.NameInput.Text = "异桌面未提交改名";
                    remoteWindow = new WindowInteropHelper(rename).Handle;
                    runtime.ShowFolderAction(folder.Folder.Id, rename: true);
                    Require(runtime.Feedback.Entries.First().Summary.Contains("其他虚拟桌面"), "模拟异桌面改名提示返回");
                    await runtime.ExitAsync();
                    Require(!runtime.Exiting && rename.HasRenameDraft && Directory.Exists(folder.ActualPath),
                        "异桌面退出不能直接提交改名草稿");
                    remoteWindow = IntPtr.Zero;
                    rename.NameInput.Text = "?";
                    await VerifyBlockedExitAsync("Folder 改名尚未保存");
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
                await DesktopCheckSession.WaitAsync(() => !runtime.ChangingFolder && !notes.ProtectPresentation
                    && !runtime.NotesInputBlocked, "等待改名和便签退出保护结束");
                var migration = runtime.MigrateRootAsync(nextRoot);
                try
                {
                    if (await Task.WhenAny(pausedTransfer.Moved.Task, migration).WaitAsync(TimeSpan.FromSeconds(15)) == migration)
                        throw new InvalidOperationException("未进到待取消的迁移步骤：" + (await migration)?.Message);
                    Require(!File.Exists(sample) && File.Exists(Path.Combine(nextRoot, folder.Folder.Name, Path.GetFileName(sample))),
                        "发出退出前要有已移动但未提交的真实目录");
                    runtime.RequestExit();
                    Require((await migration)?.Outcome == Outcome.Cancelled, "退出命令未取消未提交迁移");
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
                await VerifyBlockedExitAsync("先完成便签操作并保存");
                Require(panel.IsVisible && !runtime.Exiting, "图片导入中发出退出命令应保留程序及便签");
                if (panel.CancelImageImport.IsVisible)
                {
                    await session.Input.ClickAsync(DesktopInputTarget.For(null, panel, panel.CancelImageImport));
                    await DesktopCheckSession.WaitAsync(() => panel.ImageImportStatus.StartsWith("已取消剩余项", StringComparison.Ordinal),
                        "真实点击应结束剩余图片导入");
                }
                await VerifyNoteDialogAsync(panel, "详情", panel.ImageImportStatus);
                panel.Body.Text = originalText;
                Require(await panel.TryLeaveAsync() && workspace.Notes!.Items.Single().Body == originalText,
                    "取消剩余图片后仍可保存原便签");
            }

            async Task VerifyResizeExitAsync(FolderSnapshot folder, NotesWindow panel, string path)
            {
                var header = runtime.Headers[folder.Folder.Id];
                var original = header.Record;
                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var before = File.ReadAllBytes(path);
                    var draft = text + "，退出仍需保存";
                    panel.Body.Text = draft;
                    await HoldResizeAsync(async () =>
                    {
                        await runtime.ExitAsync();
                        Require(!runtime.Interacting && !runtime.Exiting && store.Read().State.Folders.Single().Equals(original),
                            "退出入口应在鼠标仍按住时取消未提交缩放，不应写入预览几何");
                    });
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

            async Task VerifyBlockedExitAsync(string summary)
            {
                var previous = runtime.Feedback.Entries.FirstOrDefault()?.Id;
                runtime.RequestExit();
                await DesktopCheckSession.WaitAsync(() => runtime.Feedback.Entries.TakeWhile(item => item.Id != previous)
                    .Any(item => item.Summary.Contains(summary, StringComparison.Ordinal)), "未观察到此次退出命令反馈：" + summary);
            }
        }

        async Task RestoreAsync()
        {
            try { await session.RestoreAsync(); }
            catch (Exception e) { exit = 1; File.AppendAllText(log, $"恢复失败：{e}\n"); }
        }

        async Task ClickTrayAsync(string label)
        {
            var item = runtime!.Tray.ContextMenuStrip!.Items.OfType<Forms.ToolStripMenuItem>().Single(item => item.Text == label);
            await TraySessionChecks.ClickEntryAsync(runtime, session.Input, item);
            File.AppendAllText(log, $"真实点击托盘菜单「{label}」\n");
        }

        void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
            File.AppendAllText(log, $"通过：{message}\n");
        }
    }

    [DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(IntPtr hwnd);
    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")]
    private static extern IntPtr GetDlgItem(IntPtr window, int id);

    private sealed class PausedTransfer : IRootDirectoryTransfer
    {
        private readonly WindowsDirectoryTransfer transfer = new();
        internal TaskCompletionSource Moved { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Move(string source, string destination, CancellationToken cancellation)
        {
            transfer.Move(source, destination, cancellation);
            Moved.TrySetResult();
            if (!cancellation.WaitHandle.WaitOne(TimeSpan.FromSeconds(20))) throw new TimeoutException("未收到退出命令发出的迁移取消请求。");
            cancellation.ThrowIfCancellationRequested();
        }

        public void Restore(string source, string destination, CancellationToken cancellation) => transfer.Restore(source, destination, cancellation);
    }

    private sealed class NoStartup : IStartupRegistration
    {
        public string LaunchCommand => "托盘窗口检查";
        public string? ReadCommand() => null;
        public void WriteCommand(string? command) => throw new NotSupportedException();
    }
}
