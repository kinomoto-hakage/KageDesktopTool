using System;
using System.Diagnostics;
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
    private const string FixturePrefix = "Kage-notes-editor-";
    private const string RestartEvidence = "重启检查.txt";

    internal static int Run()
    {
        using var session = new DesktopCheckSession("notes-editor");
        var evidence = DesktopCheckSession.EvidenceFor("notes-editor");
        var log = Path.Combine(evidence, "编辑检查.txt");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null;
        session.Defer(() => runtime?.Dispose());
        var exit = 1;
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

                await Click(panel.Body);
                await Key(panel.Body, 0x41);
                await DesktopCheckSession.WaitAsync(() => workspace.Notes.Items[0].Body.Length == 1 && panel.SaveStatus == "已保存", "键盘录入后自动保存");
                Require(panel.Body.IsKeyboardFocusWithin && panel.Body.Text == workspace.Notes.Items[0].Body, "真实键盘输入写入当前正文");
                // 长文只用于滚动和样式夹具，之后的编辑路径仍走物理按键。
                panel.Body.Text = string.Join("\r\n", Enumerable.Range(1, 50).Select(index => $"第 {index} 行"));
                await Key(panel.Body, 0x23, 0x11);
                await Key(panel.Body, 0x42);
                var firstBody = panel.Body.Text;
                var firstCaret = panel.Body.CaretIndex;
                var firstOffset = panel.Body.VerticalOffset;
                Require(firstOffset > 0 && panel.Body.CanUndo, $"记录正文光标 {firstCaret}、滚动 {firstOffset} 及撤销");
                var lineA = panel.Body.GetRectFromCharacterIndex(panel.Body.GetCharacterIndexFromLineIndex(44));
                var lineB = panel.Body.GetRectFromCharacterIndex(panel.Body.GetCharacterIndexFromLineIndex(45));
                Require(!lineA.IsEmpty && !lineB.IsEmpty && Math.Abs(lineB.Y - lineA.Y - 28) < 0.7,
                    $"正文行距 {lineB.Y - lineA.Y:F2} DIP");

                await Click(panel.AddNote);
                await DesktopCheckSession.WaitAsync(() => workspace.Notes.Items.Count == 2 && panel.Body.IsKeyboardFocusWithin, "加号后选中新便签并聚焦正文");
                var second = workspace.Notes.SelectedId;
                await Key(panel.Body, 0x43);
                var secondBody = panel.Body.Text;
                await Click((ListBoxItem)panel.Index.Items[0]);
                await DesktopCheckSession.WaitAsync(() => workspace.Notes.SelectedId == first && Math.Abs(panel.Body.VerticalOffset - firstOffset) < 1,
                    "返回原便签后恢复独立滚动");
                Require(panel.Body.CaretIndex == firstCaret && panel.Body.Text == firstBody && panel.Body.CanUndo, "原条目光标、正文和撤销保留");
                await Key((ListBoxItem)panel.Index.Items[0], 0x71);
                await DesktopCheckSession.WaitAsync(() => panel.TitleEditor.IsKeyboardFocusWithin, "列表 F2 开始原位重命名");
                Require(panel.TitleEditor.SelectedText == "默认便签", "改名显示完整原名");
                await Key(panel.TitleEditor, 0x44);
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
                    await Key(panel.Body, 0x58);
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
                    await Key(panel.TitleEditor, 0x45);
                    var titleDraft = panel.TitleEditor.Text;
                    await Key(panel.TitleEditor, 0x0D);
                    await DesktopCheckSession.WaitAsync(() => !panel.SaveStatus.Contains("非空白标题"), "等待真实标题保存失败");
                    panel.Close();
                    await runtime.ExitAsync();
                    Require(panel.IsVisible && panel.TitleEditor.IsVisible && panel.TitleEditor.Text == titleDraft
                        && workspace.Notes.Items[0].Title == savedTitle && panel.Body.Text == draft && !runtime.Exiting,
                        "失败拦截收回与退出，草稿和原名均保留");
                    Capture("02-失败保护.png");
                }
                await Click(panel.RetrySave);
                await DesktopCheckSession.WaitAsync(() => panel.SaveStatus == "已保存" && !panel.TitleEditor.IsVisible, "释放占用并点击重试后提交正文和标题");
                await Click((ListBoxItem)panel.Index.Items[0]);
                await Key((ListBoxItem)panel.Index.Items[0], 0x79, 0x10);
                var menu = ((ListBoxItem)panel.Index.Items[0]).ContextMenu!;
                Require(menu.IsOpen && menu.Items.OfType<MenuItem>().Single().Header.Equals("重命名"), "Shift+F10 打开当前行管理菜单");
                menu.IsOpen = false;
                var finalized = workspace.Notes.Items[0];
                await Click((ListBoxItem)panel.Index.Items[0]);
                await Key((ListBoxItem)panel.Index.Items[0], 0x28);
                await DesktopCheckSession.WaitAsync(() => workspace.Notes.SelectedId == second, "列表方向键切换");
                Require(panel.Body.Text == secondBody && panel.Body.CanUndo, "第二条保留自己的正文和撤销");
                await Click((ListBoxItem)panel.Index.Items[0]);
                await DesktopCheckSession.WaitAsync(() => workspace.Notes.SelectedId == first, "提交重启前选择");
                Capture("01-纸面与编辑.png");

                Require(await panel.TryLeaveAsync(), "正常退出前保存");
                runtime.Dispose();
                var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
                start.ArgumentList.Add("--notes-restart-child-check");
                start.ArgumentList.Add(session.DirectoryPath);
                using var child = Process.Start(start) ?? throw new IOException("无法启动同包便签重启检查。");
                Log($"重启进程 PID {child.Id}，启动 {child.StartTime:O}，程序 {start.FileName}");
                // 外层执行器超时会保留父进程及夹具；只在确认子进程退出后继续恢复。
                await child.WaitForExitAsync();
                var restart = File.ReadAllText(Path.Combine(session.DirectoryPath, RestartEvidence));
                Log(restart);
                Require(child.ExitCode == 0, $"同包重启退出码 {child.ExitCode}");
                var reopened = new DesktopWorkspace(disk, new NoStartup());
                await reopened.InitializeAsync(displays);
                Require((await reopened.OpenNotesAsync()).Succeeded && reopened.Notes!.SelectedId == first
                    && reopened.Notes.Items[0] == finalized && reopened.Notes.Items[1].Body == secondBody, "重启精确恢复两个条目与当前选择");
                exit = 0;

                DesktopInputTarget Target(FrameworkElement element) => DesktopInputTarget.For(null, panel, element);
                Task Click(FrameworkElement element) => session.Input.ClickAsync(Target(element));
                Task Key(FrameworkElement element, int key, params int[] modifiers) => session.Input.KeyAsync(Target(element), key, modifiers);
                void Capture(string name)
                {
                    if (WindowsDesktop.GetForegroundWindow() != handle) throw new IOException("便签不是截图时的真实前台窗口。");
                    DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, name));
                }
            }
            catch (Exception error) { Log(error.ToString()); }
            finally
            {
                try { await session.RestoreAsync(); Log("应用窗口、输入与光标已恢复。"); }
                catch (Exception error) { Log(error.ToString()); exit = 1; }
                app.Shutdown(exit);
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

    internal static int RunRestart(string fixture)
    {
        if (!Path.IsPathFullyQualified(fixture)) return 2;
        fixture = Path.TrimEndingDirectorySeparator(Path.GetFullPath(fixture));
        var name = Path.GetFileName(fixture);
        if (!string.Equals(Path.GetDirectoryName(fixture), Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase)
            || !name.StartsWith(FixturePrefix, StringComparison.Ordinal) || !Guid.TryParseExact(name[FixturePrefix.Length..], "N", out _)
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
                if (store.Read().State.NotesArea is not { Preparing: false }
                    || !(await workspace.InitializeAsync(WindowsDesktop.Displays())).Succeeded)
                    throw new IOException("重启夹具没有原先已提交的便签区。");
                using var runtime = new Runtime(workspace, enableNotes: true);
                await DesktopCheckSession.WaitAsync(() => runtime.NotesPanel?.IsVisible == true, "等待重启便签区");
                var panel = runtime.NotesPanel!;
                if (panel.Body.CaretIndex != 0 || panel.Body.VerticalOffset != 0 || panel.Body.CanUndo || panel.Body.CanRedo || panel.Body.Text.Length == 0)
                    throw new IOException("重启后正文未从顶部开始，或有旧撤销／重做记录。");
                File.WriteAllText(output, "重启真实窗口正文从顶开始，光标为零，撤销与重做均为空。");
                app.Shutdown();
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

    private sealed class NoStartup : IStartupRegistration
    {
        public string LaunchCommand => "";
        public string? ReadCommand() => null;
        public void WriteCommand(string? command) => throw new NotSupportedException();
    }
}
