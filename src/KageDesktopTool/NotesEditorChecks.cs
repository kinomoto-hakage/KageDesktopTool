using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Kage.Workspace;

namespace Kage.Desktop;

internal static class NotesEditorChecks
{
    private static readonly string[] RestartFixturePrefixes = ["Kage-notes-editor-", "Kage-notes-images-"];
    private const string RestartEvidence = "重启检查.txt";

    internal static int Run(string scenario = "notes-editor")
    {
        if (!WindowsDesktop.GetCursorPos(out var checkpoint)) return 1;
        using var session = new DesktopCheckSession(scenario);
        var evidence = DesktopCheckSession.EvidenceFor(scenario);
        var log = Path.Combine(evidence, "编辑检查.txt");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null;
        session.Defer(() => runtime?.Dispose());
        var exit = 1;
        var dispatcherFailed = false;
        app.DispatcherUnhandledException += (_, e) =>
        {
            // 检查进程保留 UI 消息循环，让输入和剪贴板仍能在 finally 中恢复。
            e.Handled = true;
            dispatcherFailed = true;
            Log(e.Exception.ToString());
        };
        app.Startup += async (_, _) =>
        {
            try
            {
                var disk = Store(session.DirectoryPath);
                var root = Path.Combine(session.DirectoryPath, "内容");
                Directory.CreateDirectory(root);
                disk.Save(new WorkspaceState { Root = root, NotificationsEnabled = false });
                var workspace = new DesktopWorkspace(disk, new NoStartup());
                var displays = WindowsDesktop.Displays();
                Log($"{Environment.OSVersion}；会话 {Process.GetCurrentProcess().SessionId}；显示器 {string.Join("；", displays.Select(area => area.ToString()))}");
                Log($"检查入口光标={checkpoint.X},{checkpoint.Y}；隔离目录={session.DirectoryPath}");
                if (scenario is "notes-layout" or "notes-images") session.ShowDesktop();
                Require((await workspace.InitializeAsync(displays)).Succeeded, "加载隔离工作区");
                runtime = new Runtime(workspace, enableNotes: true);
                await DesktopCheckSession.WaitAsync(() => runtime.NotesPanel?.IsVisible == true, "等待生产入口首次展示便签区");
                var panel = runtime.NotesPanel!;
                panel.ShowPanel(activate: true);
                var handle = new WindowInteropHelper(panel).Handle;
                Require(WindowsDesktop.GetDpiForWindow(handle) == 144, $"本机窗口实际 DPI 为 {WindowsDesktop.GetDpiForWindow(handle)}");
                Require(workspace.Notes!.Items.Single() is { Title: "默认便签", Body: "" } && panel.Index.SelectedIndex == 0,
                    "唯一便签区首次固定展示，选中空白默认便签");
                Require(app.Windows.OfType<NotesWindow>().Single() == panel, "只有一个真实便签 HWND");
                var first = workspace.Notes.SelectedId;
                var file = Path.Combine(root, disk.Read().State.NotesArea!.DirectoryName, "notes.json");
                if (scenario == "notes-layout")
                {
                    await NotesLayoutWindowsChecks.VerifyAsync(session, runtime, workspace, file, Require, Capture);
                    exit = 0;
                    return;
                }
                if (scenario is "notes-resources" or "notes-migration")
                {
                    await NotesResourceChecks.VerifyAsync(session, runtime, workspace, file, Log, Capture, migrate: scenario == "notes-migration");
                    exit = 0;
                    return;
                }
                if (scenario == "notes-images")
                {
                    await NotesImageChecks.VerifyAsync(session, runtime, workspace, file, Log, Capture);
                    var committed = workspace.Notes.Items[0];
                    runtime.Dispose();
                    await CheckChildAsync("interrupt", 41);
                    await CheckChildAsync("reopen", 0);
                    var restored = new DesktopWorkspace(disk, new NoStartup());
                    await restored.InitializeAsync(displays);
                    Require((await restored.OpenNotesAsync()).Succeeded && restored.Notes!.Items[0].Body == committed.Body
                        && restored.Notes.Items[0].ImagePlacements!.SequenceEqual(committed.ImagePlacements!),
                        "异常重启回到已提交的完整图文及原图引用集合");
                    foreach (var image in committed.ImagePlacements!)
                        Require((await restored.ReadNoteImageAsync(image.Image)).Length == image.Image.Size, "异常重启可读完整原图");
                    exit = 0;
                    return;
                }

                await Click(panel.Body);
                await Key(panel.Body, 0x31);
                await DesktopCheckSession.WaitAsync(() => workspace.Notes.Items[0].Body.Length == 1 && panel.SaveStatus == "已保存",
                    $"键盘录入后自动保存；焦点 {panel.Body.IsKeyboardFocusWithin}；输入语言 {InputLanguageManager.Current.CurrentInputLanguage}；输入长度 {panel.Body.Text.Length}；状态 {panel.SaveStatus}");
                Require(panel.Body.IsKeyboardFocusWithin && panel.Body.Text == workspace.Notes.Items[0].Body, "真实键盘输入写入当前正文");
                // 长文只用于滚动和样式夹具，之后的编辑路径仍走物理按键。
                panel.Body.Text = string.Join("\r\n", Enumerable.Range(1, 50).Select(index => $"第 {index} 行"));
                await Key(panel.Body, 0x23, 0x11);
                await Key(panel.Body, 0x32);
                var firstBody = panel.Body.Text;
                var firstCaret = panel.Body.CaretIndex;
                var firstOffset = panel.Body.VerticalOffset;
                Require(firstOffset > 0 && panel.Body.CanUndo, $"记录正文光标 {firstCaret}、滚动 {firstOffset} 及撤销");
                NotesSpacingChecks.Check(panel);
                var lineA = panel.Body.LineTop(44);
                var lineB = panel.Body.LineTop(45);
                Require(Math.Abs(lineB - lineA - 28) < 0.7, $"正文行距 {lineB - lineA:F2} DIP");

                await Click(panel.AddNote);
                await DesktopCheckSession.WaitAsync(() => workspace.Notes.Items.Count == 2 && panel.Body.IsKeyboardFocusWithin, "加号后选中新便签并聚焦正文");
                var second = workspace.Notes.SelectedId;
                await Key(panel.Body, 0x33);
                var secondBody = panel.Body.Text;
                await Click((ListBoxItem)panel.Index.Items[0]);
                await DesktopCheckSession.WaitAsync(() => workspace.Notes.SelectedId == first && Math.Abs(panel.Body.VerticalOffset - firstOffset) < 1,
                    "返回原便签后恢复独立滚动");
                Require(panel.Body.CaretIndex == firstCaret && panel.Body.Text == firstBody && panel.Body.CanUndo, "原条目光标、正文和撤销保留");
                await Key((ListBoxItem)panel.Index.Items[0], 0x71);
                await DesktopCheckSession.WaitAsync(() => panel.TitleEditor.IsKeyboardFocusWithin, "列表 F2 开始原位重命名");
                Require(panel.TitleEditor.SelectedText == "默认便签", "改名显示完整原名");
                await Key(panel.TitleEditor, 0x34);
                await Key(panel.TitleEditor, 0x0D);
                await DesktopCheckSession.WaitAsync(() => !panel.TitleEditor.IsVisible && workspace.Notes.Items[0].Title != "默认便签", "Enter 可靠提交标题");
                var savedTitle = workspace.Notes.Items[0].Title;
                Require((string)((TextBlock)panel.TitleDisplay.Content).Text == savedTitle
                    && System.Windows.Automation.AutomationProperties.GetName((ListBoxItem)panel.Index.Items[0]) == savedTitle,
                    "两处标题同步");
                Require(panel.Body.CaretIndex == firstCaret && Math.Abs(panel.Body.VerticalOffset - firstOffset) < 1 && panel.Body.CanUndo,
                    "标题保存未重建正文编辑器");
                await Key(panel.TitleDisplay, 0x09);
                Require(panel.Body.IsKeyboardFocusWithin, "Tab 从标题进入正文");
                await Key(panel.Body, 0x5A, 0x11);
                Require(panel.Body.Text != firstBody, "真实 Ctrl+Z 撤销原便签输入");
                await Key(panel.Body, 0x59, 0x11);
                Require(panel.Body.Text == firstBody, "真实 Ctrl+Y 恢复原便签输入");

                using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    await Key(panel.Body, 0x35);
                    await DesktopCheckSession.WaitAsync(() => panel.SaveStatus.StartsWith("保存失败", StringComparison.Ordinal), "实际占用文件触发自动保存失败");
                    var draft = panel.Body.Text;
                    await Click((ListBoxItem)panel.Index.Items[1]);
                    Require(workspace.Notes.SelectedId == first && panel.Body.Text == draft && workspace.Notes.Items[0].Body != draft,
                        "失败阻止切换，原保存和输入现场均保留");
                    await session.Input.DoubleClickAsync(Target(panel.TitleDisplay), checked((int)WindowsDesktop.GetDoubleClickTime()));
                    await DesktopCheckSession.WaitAsync(() => panel.TitleEditor.IsKeyboardFocusWithin, "正文标题真实双击改名");
                    await Key(panel.TitleEditor, 0x41, 0x11);
                    await Key(panel.TitleEditor, 0x08);
                    await Key(panel.TitleEditor, 0x0D);
                    await DesktopCheckSession.WaitAsync(() => panel.SaveStatus.Contains("非空白标题"), "空标题拒绝并保持输入");
                    await Key(panel.TitleEditor, 0x36);
                    var titleDraft = panel.TitleEditor.Text;
                    await Key(panel.TitleEditor, 0x0D);
                    await DesktopCheckSession.WaitAsync(() => !panel.SaveStatus.Contains("非空白标题"), "等待真实标题保存失败");
                    Require(!await panel.TryHideAsync(), "保存失败阻止收回");
                    await runtime.ExitAsync();
                    Require(panel.IsVisible && panel.TitleEditor.IsVisible && panel.TitleEditor.Text == titleDraft
                        && workspace.Notes.Items[0].Title == savedTitle && panel.Body.Text == draft && !runtime.Exiting,
                        "失败拦截收回与退出，草稿和原名均保留");
                    Capture("02-失败保护.png");
                    NotesSpacingChecks.Check(panel);
                }
                await Click(panel.RetrySave);
                await DesktopCheckSession.WaitAsync(() => panel.SaveStatus == "已保存" && !panel.TitleEditor.IsVisible, "释放占用并点击重试后提交正文和标题");
                await Click((ListBoxItem)panel.Index.Items[0]);
                await Key((ListBoxItem)panel.Index.Items[0], 0x79, 0x10);
                var menu = ((ListBoxItem)panel.Index.Items[0]).ContextMenu!;
                Require(menu.IsOpen && menu.Items.OfType<MenuItem>().Single().Header.Equals("重命名"), "Shift+F10 打开当前行管理菜单");
                menu.IsOpen = false;
                await Click((ListBoxItem)panel.Index.Items[0]);
                await session.Input.RightClickAsync(Target((ListBoxItem)panel.Index.Items[0]));
                await DesktopCheckSession.WaitAsync(() => menu.IsOpen, "鼠标右键打开列表管理菜单");
                var renameCommand = menu.Items.OfType<MenuItem>().Single();
                await session.Input.ClickAsync(new DesktopInputTarget(panel.Dispatcher, "便签列表重命名",
                    () => Task.FromResult(MenuHit()), MenuHit));
                await DesktopCheckSession.WaitAsync(() => panel.TitleEditor.IsKeyboardFocusWithin, "右键命令聚焦原位标题");
                var originalTitle = workspace.Notes.Items[0].Title;
                var originalBody = panel.Body.Text;
                await Key(panel.TitleEditor, 0x41, 0x11);
                Require(panel.TitleEditor.SelectedText == originalTitle && panel.Body.Text == originalBody, "标题 Ctrl+A 仅选择焦点内文字");
                await Key(panel.TitleEditor, 0x37);
                await Key(panel.TitleEditor, 0x1B);
                Require(!panel.TitleEditor.IsVisible && workspace.Notes.Items[0].Title == originalTitle, "Esc 取消改名，保留原名");
                await Key(panel.TitleDisplay, 0x71);
                await Key(panel.TitleEditor, 0x38);
                var blurTitle = panel.TitleEditor.Text;
                await Click(panel.Body);
                await DesktopCheckSession.WaitAsync(() => !panel.TitleEditor.IsVisible && workspace.Notes.Items[0].Title == blurTitle, "失焦提交有效标题");
                Require(panel.Body.Text == originalBody, "标题操作保留正文");
                await CheckClipboardAsync();
                await Click((ListBoxItem)panel.Index.Items[0]);
                await Key((ListBoxItem)panel.Index.Items[0], 0x28);
                await DesktopCheckSession.WaitAsync(() => workspace.Notes.SelectedId == second, "列表方向键切换");
                Require(panel.Body.Text == secondBody && panel.Body.CanUndo, "第二条保留自己的正文和撤销");
                await Click((ListBoxItem)panel.Index.Items[0]);
                await DesktopCheckSession.WaitAsync(() => workspace.Notes.SelectedId == first, "提交重启前选择");
                await CheckImeAsync();
                var finalized = workspace.Notes.Items[0];
                Capture("01-纸面与编辑.png");

                var secondTitle = workspace.Notes.Items[1].Title;
                await Click(panel.TitleDisplay);
                Require(panel.TitleDisplay.IsKeyboardFocusWithin, "F2 前标题按钮取得真实键盘焦点");
                await Key(panel.TitleDisplay, 0x71);
                await DesktopCheckSession.WaitAsync(() => panel.TitleEditor.IsKeyboardFocusWithin, "F2 启动真实标题输入");
                await Key(panel.TitleEditor, 0x39);
                var pendingTitle = panel.TitleEditor.Text;
                Require(pendingTitle != finalized.Title, "进入恢复锁定前在第一条便签留下真实标题草稿");
                var workspacePath = Path.Combine(session.DirectoryPath, "状态", "workspace.json");
                var workspaceBytes = File.ReadAllBytes(workspacePath);
                try
                {
                    File.WriteAllText(workspacePath, "{\"Version\":42}");
                    Require(!(await workspace.InitializeAsync(displays, enableNotesLayout: true)).Succeeded
                        && workspace.Snapshot.RecoveryRequired, "加载较新工作区时进入恢复锁定");
                    runtime.Render();
                    Require(panel.Body.IsReadOnly && !panel.AddNote.IsEnabled, "已打开便签立即切换为只读");
                    await Click(panel.Body);
                    await Key(panel.Body, 0x31);
                    Require(panel.Body.Text == finalized.Body, "真实键盘输入无法改变只读便签正文");
                    await Click((ListBoxItem)panel.Index.Items[1]);
                    Require(panel.Index.SelectedIndex == 0 && panel.TitleEditor.IsVisible && panel.TitleEditor.Text == pendingTitle,
                        "只读切换不带走第一条便签的未保存标题");
                }
                finally
                {
                    File.WriteAllBytes(workspacePath, workspaceBytes);
                    Require((await workspace.InitializeAsync(displays, enableNotesLayout: true)).Succeeded, "恢复原隔离工作区配置");
                    runtime.Render();
                }
                Require(!panel.Body.IsReadOnly && panel.AddNote.IsEnabled && workspace.Notes.Items[0] == finalized,
                    "解除恢复锁定后编辑入口恢复且原内容照旧");
                await Click(panel.TitleEditor);
                Require(panel.TitleEditor.IsKeyboardFocusWithin, "解锁后真实点击返回原标题编辑器");
                await Key(panel.TitleEditor, 0x0D);
                await DesktopCheckSession.WaitAsync(() => !panel.TitleEditor.IsVisible && workspace.Notes.Items[0].Title == pendingTitle,
                    "解锁后只向第一条便签提交原草稿");
                finalized = workspace.Notes.Items[0];
                Require(await panel.TryLeaveAsync(), "正常退出前保存");
                runtime.Dispose();
                await CheckChildAsync("interrupt", 41);
                await CheckChildAsync("reopen", 0);
                var reopened = new DesktopWorkspace(disk, new NoStartup());
                await reopened.InitializeAsync(displays);
                Require((await reopened.OpenNotesAsync()).Succeeded && reopened.Notes!.SelectedId == first
                    && reopened.Notes.Items[0] == finalized && reopened.Notes.Items[1].Title == secondTitle
                    && reopened.Notes.Items[1].Body == secondBody, "重启精确恢复两个条目与当前选择");
                exit = 0;

                DesktopInputTarget Target(FrameworkElement element) => DesktopInputTarget.For(null, panel, element);
                Task Click(FrameworkElement element) => session.Input.ClickAsync(Target(element));
                Task Key(FrameworkElement element, int key, params int[] modifiers) => session.Input.KeyAsync(Target(element), key, modifiers);
                async Task CheckChildAsync(string mode, int expectedExit)
                {
                    var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
                    start.ArgumentList.Add("--notes-restart-child-check");
                    start.ArgumentList.Add(session.DirectoryPath);
                    start.ArgumentList.Add(mode);
                    using var child = Process.Start(start) ?? throw new IOException("无法启动同包便签重启检查。");
                    Log($"子进程 {mode}；PID {child.Id}；启动 {child.StartTime:O}；命令 {start.FileName} {string.Join(" ", start.ArgumentList)}");
                    // 外层执行器超时会保留父进程及夹具；只在确认子进程退出后继续恢复。
                    await child.WaitForExitAsync();
                    Log(File.ReadAllText(Path.Combine(session.DirectoryPath, RestartEvidence)));
                    Require(child.ExitCode == expectedExit, $"子进程 {mode} 退出码 {child.ExitCode}");
                }
                Point MenuHit()
                {
                    if (!menu.IsOpen || PresentationSource.FromVisual(renameCommand) is not HwndSource source)
                        throw new IOException("重命名菜单的真实窗口已关闭。");
                    var point = renameCommand.PointToScreen(new Point(renameCommand.ActualWidth / 2, renameCommand.ActualHeight / 2));
                    if (WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)point.X, Y = (int)point.Y }) != source.Handle)
                        throw new IOException("重命名菜单的真实落点被遮挡。");
                    return point;
                }
                async Task CheckClipboardAsync()
                {
                    var originalClipboard = Clipboard.GetDataObject();
                    var text = panel.Body.Text;
                    try
                    {
                        await Key(panel.Body, 0x41, 0x11);
                        Require(panel.Body.SelectedText == text, "正文 Ctrl+A 仅作用于正文");
                        await Key(panel.Body, 0x43, 0x11);
                        Require(Clipboard.GetText() == text, "真实系统剪贴板收到正文纯文本");
                        await Key(panel.TitleDisplay, 0x09, 0x10);
                        if (!panel.TitleDisplay.IsKeyboardFocusWithin) panel.TitleDisplay.Focus();
                        await Key(panel.TitleDisplay, 0x71);
                        await Key(panel.TitleEditor, 0x56, 0x11);
                        Require(panel.TitleEditor.Text.Length > 1 && panel.Body.Text == text, "粘贴仅作用于标题焦点");
                        await Key(panel.TitleEditor, 0x1B);
                        await Click(panel.Body);
                    }
                    finally
                    {
                        if (originalClipboard == null) Clipboard.Clear();
                        else Clipboard.SetDataObject(originalClipboard, copy: true);
                        Log("原系统剪贴板已恢复。");
                    }
                }
                async Task CheckImeAsync()
                {
                    await Click(panel.Body);
                    await Key(panel.Body, 0x23, 0x11);
                    var originalText = panel.Body.Text;
                    var language = InputLanguageManager.Current;
                    var originalLanguage = language.CurrentInputLanguage;
                    var chinese = language.AvailableInputLanguages.OfType<CultureInfo>().FirstOrDefault(culture => culture.Name == "zh-CN")
                        ?? throw new InvalidOperationException("当前 Windows 会话未提供简体中文输入法。");
                    language.CurrentInputLanguage = chinese;
                    var input = InputMethod.Current;
                    var originalState = input.ImeState;
                    var originalMode = input.ImeConversionMode;
                    try
                    {
                        input.ImeState = InputMethodState.On;
                        input.ImeConversionMode = ImeConversionModeValues.Native;
                        await Key(panel.Body, 0x4E);
                        await Key(panel.Body, 0x49);
                        await Task.Delay(850);
                        Require(workspace.Notes.Items[0].Body == originalText && panel.SaveStatus == "待保存",
                            $"真实拼音组合停留超过保存间隔，未把临时文本写入磁盘（{language.CurrentInputLanguage}，{input.ImeState}，{input.ImeConversionMode}）");
                        await Key(panel.Body, 0x20);
                        Log($"选词后即时状态 {panel.SaveStatus}；正文末尾 {panel.Body.Text[^Math.Min(panel.Body.Text.Length, 12)..]}。");
                        await DesktopCheckSession.WaitAsync(() => panel.SaveStatus == "已保存"
                            && panel.Body.Text.Length > originalText.Length && HasHan(panel.Body.Text[originalText.Length..]),
                            "中文输入法选词后保存完整候选内容");
                        Require(workspace.Notes.Items[0].Body == panel.Body.Text, "中文组合提交后磁盘内容一致");
                        var bodyAfterIme = panel.Body.Text;
                        var titleBeforeIme = workspace.Notes.Items[0].Title;
                        await session.Input.DoubleClickAsync(Target(panel.TitleDisplay), checked((int)WindowsDesktop.GetDoubleClickTime()));
                        await DesktopCheckSession.WaitAsync(() => panel.TitleEditor.IsKeyboardFocusWithin, "聚焦标题输入法场景");
                        await Key(panel.TitleEditor, 0x4E);
                        await Key(panel.TitleEditor, 0x49);
                        await Task.Delay(650);
                        Require(workspace.Notes.Items[0].Title == titleBeforeIme && panel.SaveStatus == "待保存", "标题拼音组合未提前提交");
                        await Key(panel.TitleEditor, 0x1B);
                        Require(panel.TitleEditor.IsVisible && workspace.Notes.Items[0].Title == titleBeforeIme, "首次 Esc 取消输入法组合，保留标题编辑");
                        await Key(panel.TitleEditor, 0x41, 0x11);
                        await Key(panel.TitleEditor, 0x4E);
                        await Key(panel.TitleEditor, 0x49);
                        await Key(panel.TitleEditor, 0x20);
                        await DesktopCheckSession.WaitAsync(() => HasHan(panel.TitleEditor.Text) && panel.TitleEditor.IsVisible, "标题选词后仍等待显式提交");
                        var confirmedTitle = panel.TitleEditor.Text;
                        await Key(panel.TitleEditor, 0x0D);
                        await DesktopCheckSession.WaitAsync(() => workspace.Notes.Items[0].Title == confirmedTitle && !panel.TitleEditor.IsVisible,
                            "确认标题完整输入法结果");
                        Require(panel.Body.Text == bodyAfterIme, "标题中文输入及取消均保留正文");
                    }
                    finally
                    {
                        input.ImeConversionMode = originalMode;
                        input.ImeState = originalState;
                        language.CurrentInputLanguage = originalLanguage;
                        Log("便签窗口原输入法和转换模式已恢复。");
                    }
                }
                void Capture(string name) => DesktopCheckSession.CaptureWindow(Path.Combine(evidence, name), panel,
                    [panel.Index, panel.Body, panel.StatusDisplay, panel.ImportImagesButton,
                     panel.TitleEditor.IsVisible ? panel.TitleEditor : panel.TitleDisplay]);
            }
            catch (Exception error) { Log(error.ToString()); }
            finally
            {
                try
                {
                    await session.RestoreAsync();
                    if (!WindowsDesktop.GetCursorPos(out var cursor) || cursor.X != checkpoint.X || cursor.Y != checkpoint.Y)
                        throw new IOException("恢复后的光标与入口记录不一致。");
                    Log($"应用窗口、输入与光标已恢复；核对光标={cursor.X},{cursor.Y}。");
                }
                catch (Exception error) { Log(error.ToString()); exit = 1; }
                app.Shutdown(dispatcherFailed ? 1 : exit);
            }
        };
        return app.Run();

        void Log(string line) => File.AppendAllText(log, line + Environment.NewLine);
        void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
            Log("通过：" + message);
        }
    }

    internal static int RunRestart(string fixture, string mode)
    {
        if (mode is not ("interrupt" or "reopen")) return 2;
        if (!Path.IsPathFullyQualified(fixture)) return 2;
        fixture = Path.TrimEndingDirectorySeparator(Path.GetFullPath(fixture));
        var name = Path.GetFileName(fixture);
        var prefix = RestartFixturePrefixes.FirstOrDefault(value => name.StartsWith(value, StringComparison.Ordinal));
        if (!string.Equals(Path.GetDirectoryName(fixture), Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase)
            || prefix == null || !Guid.TryParseExact(name[prefix.Length..], "N", out _)
            || !Directory.Exists(fixture) || (File.GetAttributes(fixture) & FileAttributes.ReparsePoint) != 0)
            return 2;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            var output = Path.Combine(fixture, RestartEvidence);
            try
            {
                var store = Store(fixture);
                var workspace = new DesktopWorkspace(store, new NoStartup());
                var state = store.Read().State;
                if (state.NotesArea is not { Phase: NotesAreaPhase.Ready }
                    || !(await workspace.InitializeAsync(WindowsDesktop.Displays(), enableNotesLayout: true)).Succeeded)
                    throw new IOException("重启夹具没有原先已提交的便签区。");
                using var runtime = new Runtime(workspace, enableNotes: true);
                if (state.NotesLayout?.Pinned == false)
                {
                    await DesktopCheckSession.WaitAsync(() => runtime.NotesLayout != null && !runtime.NotesInputBlocked,
                        "等待重启书签布局稳定");
                    if (runtime.NotesPanel!.IsVisible) throw new IOException("重启恢复了已收纳便签的临时展开。");
                    await runtime.OpenNotesPanelAsync(activate: true);
                }
                await DesktopCheckSession.WaitAsync(() => runtime.NotesPanel?.IsVisible == true, "等待重启便签区");
                var panel = runtime.NotesPanel!;
                if (panel.Body.CaretIndex != 0 || panel.Body.VerticalOffset != 0 || panel.Body.CanUndo || panel.Body.CanRedo || panel.Body.Text.Length == 0)
                    throw new IOException("重启后正文未从顶部开始，或有旧撤销／重做记录。");
                if (workspace.Notes!.Items[0].ImagePlacements is { } images && !panel.Body.ContentSnapshot.Images.SequenceEqual(images))
                    throw new IOException("重启后的正文图片顺序与保存记录不一致。");
                if (mode == "interrupt")
                {
                    if (workspace.Notes.Items[0].ImagePlacements is { Count: > 0 } committed)
                    {
                        var first = committed[0].Image;
                        var original = await workspace.ReadNoteImageAsync(first);
                        var staged = await workspace.StageNoteImageAsync([.. original, 0], first.Info);
                        var notesFile = Path.Combine(store.Read().State.Root, store.Read().State.NotesArea!.DirectoryName, "notes.json");
                        using var lease = File.Open(notesFile, FileMode.Open, FileAccess.Read, FileShare.Read);
                        panel.Body.InsertPictures(panel.Body.Document.ContentStart, panel.Body.Document.ContentStart, [staged]);
                        if (await panel.TryLeaveAsync() || !panel.SaveStatus.StartsWith("保存失败") || staged.Digest == first.Digest)
                            throw new IOException("未能建立原图副本已完成但正文尚未提交的中断状态。");
                        File.WriteAllText(output, "新原图副本已落盘，正文原子替换被真实文件占用拦截，绕过正常退出结束进程。");
                        Environment.Exit(41);
                    }
                    panel.Body.AppendText("模拟中断前的隔离草稿");
                    if (panel.SaveStatus != "待保存" || workspace.Notes!.Items[0].Body == panel.Body.Text)
                        throw new IOException("未能建立尚未提交的草稿。");
                    File.WriteAllText(output, "已有成功版本；窗口进入待保存，绕过正常退出和自动保存结束进程。");
                    Environment.Exit(41);
                }
                var detail = "重启真实窗口正文从顶开始，光标为零，撤销与重做均为空。";
                if (workspace.Notes.Items[0].ImagePlacements is { Count: > 0 })
                {
                    await NotesImageChecks.VerifyRestartPlaybackAsync(panel);
                    detail += " GIF 和 WebP 均从首帧播放。";
                }
                File.WriteAllText(output, detail);
                await runtime.ExitAsync();
            }
            catch (Exception error)
            {
                File.WriteAllText(output, error.ToString());
                app.Shutdown(1);
            }
        };
        return app.Run();
    }

    private static JsonWorkspaceStore Store(string fixture) => new(Path.Combine(fixture, "状态"));
    private static bool HasHan(string text) => text.Any(c => c is >= '\u4e00' and <= '\u9fff');

    private sealed class NoStartup : IStartupRegistration
    {
        public string LaunchCommand => "";
        public string? ReadCommand() => null;
        public void WriteCommand(string? command) => throw new NotSupportedException();
    }
}
