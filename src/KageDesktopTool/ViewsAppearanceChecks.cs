using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Kage.Workspace;

namespace Kage.Desktop;

// 正式工作区驱动布局，真实输入验证全文与改名；所有文件均归属本次隔离会话。
internal static class ViewsAppearanceChecks
{
    internal static int Run(bool renameOnly = false)
    {
        using var session = new DesktopCheckSession("views-appearance");
        var evidence = DesktopCheckSession.EvidenceFor("views-appearance");
        var log = Path.Combine(evidence, "三视图与基础外观.txt");
        File.WriteAllText(log, "三视图、四档、四向头部与真实改名检查\n");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null;
        var exit = 1;
        session.Defer(() => runtime?.Dispose());
        app.Startup += async (_, _) =>
        {
            try
            {
                var displays = WindowsDesktop.Displays();
                File.AppendAllText(log, "系统：" + Environment.OSVersion + "\n实际显示：" + string.Join("；", displays) + "\n");
                var area = displays.OrderByDescending(d => (long)d.Width * d.Height).First();
                session.ShowDesktop();
                foreach (var direction in renameOnly ? new[] { HeaderPosition.Top } : Enum.GetValues<HeaderPosition>())
                {
                    var record = new FolderRecord(Guid.NewGuid(), "三视图与很长的Folder名称窄头部测试", HeaderWidth: 720, BodyHeight: 380,
                        HeaderPosition: direction, Expanded: true, Color: "#31575F");
                    record = DesktopCheckSession.PlaceRecords([record], area, Rect.Empty).Single();
                    var root = Path.Combine(session.DirectoryPath, direction.ToString());
                    var content = Path.Combine(root, record.Name);
                    Directory.CreateDirectory(content);
                    File.WriteAllText(Path.Combine(content, ".kage-folder-id"), record.Id.ToString("N"));
                    var names = new[] { "00-" + new string('长', 90) + ".txt", "01-短.txt", "02-项目.txt", "03-文件.txt", "04-资料.txt", "05-末行.txt", "06-末项.txt" };
                    foreach (var name in names) File.WriteAllText(Path.Combine(content, name), "真实字节：" + name);
                    var disk = new JsonWorkspaceStore(Path.Combine(root, "状态"));
                    disk.Save(new WorkspaceState { Root = root, Folders = [record] });
                    IDesktopWorkspace workspace = new DesktopWorkspace(disk, new NoStartup());
                    Require((await workspace.InitializeAsync(displays)).Succeeded, "隔离初始化 " + direction);
                    runtime = new Runtime(workspace);
                    var header = runtime.Headers[record.Id];
                    var contents = header.Contents;
                    foreach (var mode in renameOnly ? Array.Empty<ContentView>() : Enum.GetValues<ContentView>())
                    foreach (var size in new[] { 16, 32, 48, 96 })
                    {
                        Require((await workspace.SetContentViewAsync(record.Id, mode, size, ContentSortKey.Name, false)).Succeeded,
                            $"{direction}/{mode}/{size} 正式视图保存");
                        runtime.Render();
                        await contents.IconsLoaded;
                        await Task.Delay(100);
                        header.UpdateLayout();
                        var items = contents.Items.Items.Cast<ListBoxItem>().ToArray();
                        Require(items.All(item => ((Image)((Grid)item.Content).Children[0]).Source != null), "全部真实 Shell 图标已加载");
                        Require(items.Select(item => Path.GetFileName((string)item.Tag)).SequenceEqual(names), "视图切换不改排序");
                        Require(workspace.Snapshot.Folders.Single().Folder.HeaderWidth == record.HeaderWidth
                            && workspace.Snapshot.Folders.Single().Folder.BodyHeight == record.BodyHeight, "视图与数量不改外框");
                        if (mode == ContentView.Tile)
                        {
                            var first = items[0];
                            Require(items.All(item => Math.Abs(item.ActualWidth - first.ActualWidth) < .7
                                && Math.Abs(item.ActualHeight - first.ActualHeight) < .7), "平铺末行与前行等宽等高");
                            Require(((TextBlock)((Grid)first.Content).Children[1]).TextWrapping == TextWrapping.Wrap, "平铺名称保留三行换行");
                            var point = items[1].TranslatePoint(new Point(), contents.Items);
                            Require(point.X > first.TranslatePoint(new Point(), contents.Items).X && Math.Abs(point.Y - first.TranslatePoint(new Point(), contents.Items).Y) < .7,
                                "平铺在足够宽度下从左向右排列多列");
                        }
                        await DesktopCheckSession.CaptureAsync(Path.Combine(evidence, $"{direction}-{mode}-{size}.png"), () => [header], () => { });
                    }
                    if (direction == HeaderPosition.Top)
                    {
                        if (!renameOnly) await CheckWidthsAsync(workspace, runtime, header, evidence, Require);
                        await workspace.SetContentViewAsync(record.Id, ContentView.Tile, 16, ContentSortKey.Name, false);
                        runtime.Render(); await contents.IconsLoaded; await Task.Delay(150);
                        var cells = contents.Items.Items.Cast<ListBoxItem>().ToArray();
                        var positions = cells.Select(item => item.TranslatePoint(new Point(), contents.Items)).ToArray();
                        var icon = (Image)((Grid)cells[0].Content).Children[0];
                        await session.Input.ClickAsync(DesktopInputTarget.For(runtime, header, icon));
                        await Task.Delay(150);
                        Require(contents.SelectedPaths().SequenceEqual([Path.Combine(content, names[0])]), "真实点击选择长名称");
                        Require(cells.Select(item => item.TranslatePoint(new Point(), contents.Items)).SequenceEqual(positions), "全文展开不挪动基础行与图标");
                        await DesktopCheckSession.CaptureAsync(Path.Combine(evidence, "平铺全文.png"), () => [header], () => { });
                        var secondIcon = (Image)((Grid)cells[1].Content).Children[0];
                        await session.Input.ClickAsync(DesktopInputTarget.For(runtime, header, secondIcon), 0x11);
                        Require(contents.SelectedPaths().Length == 2, "真实Ctrl点击保留两项选择");
                        await Task.Delay(System.Windows.Forms.SystemInformation.DoubleClickTime + 50);
                        await session.Input.ClickAsync(DesktopInputTarget.For(runtime, header, secondIcon), 0x11);
                        await Task.Delay(120);
                        Require(contents.SelectedPaths().SequenceEqual([Path.Combine(content, names[0])])
                            && ((Grid)cells[0].Content).Children.OfType<Canvas>().SelectMany(c => c.Children.OfType<TextBlock>()).Any(),
                            "取消最后操作项回到仍选中的上一项全文");
                        await session.Input.KeyAsync(DesktopInputTarget.For(runtime, header, icon), 0x71);
                        await DesktopCheckSession.WaitAsync(() => contents.Renaming, "F2 未打开正文改名覆盖层");
                        var editor = ContentPointerInput.Descendant<TextBox>(contents.Items)!;
                        Require(cells.Select(item => item.TranslatePoint(new Point(), contents.Items)).SequenceEqual(positions), "F2 编辑不挪图标或重排基础行");
                        await DesktopCheckSession.CaptureAsync(Path.Combine(evidence, "平铺改名.png"), () => [header], () => { });
                        await session.Input.KeyAsync(DesktopInputTarget.For(runtime, header, editor), 0x1B);
                        Require(!contents.Renaming && File.Exists(Path.Combine(content, names[0])), "真实 Esc 取消保留原文件");
                        await session.Input.KeyAsync(DesktopInputTarget.For(runtime, header, icon), 0x71);
                        editor = ContentPointerInput.Descendant<TextBox>(contents.Items)!;
                        var keyboard = DesktopInputTarget.For(runtime, header, editor);
                        await session.Input.KeyAsync(keyboard, 0x41, 0x11);
                        await session.Input.KeyAsync(keyboard, 0x41);
                        File.AppendAllText(log, $"[改名诊断] Enter前文字={editor.Text}；焦点={Keyboard.FocusedElement}；组合状态={InputMethod.Current.ImeState}\n");
                        await DesktopCheckSession.CaptureAsync(Path.Combine(evidence, "Enter前.png"), () => [header], () => { });
                        await session.Input.KeyAsync(keyboard, 0x0D);
                        File.AppendAllText(log, $"[改名诊断] Enter后文字={editor.Text}；焦点={Keyboard.FocusedElement}；提示={editor.ToolTip}；仍编辑={contents.Renaming}\n");
                        await DesktopCheckSession.CaptureAsync(Path.Combine(evidence, "Enter后.png"), () => [header], () => { });
                        if (contents.Renaming && editor.Text == "a")
                        {
                            // 中文输入法第一次Enter结束组合；文字提交后再确认文件操作。
                            File.AppendAllText(log, "真实输入法已提交组合文字a；再次Enter确认文件改名。\n");
                            await session.Input.KeyAsync(keyboard, 0x0D);
                        }
                        await DesktopCheckSession.WaitAsync(() => !contents.Renaming, "Enter 未完成真实改名");
                        Require(!File.Exists(Path.Combine(content, names[0])) && File.ReadAllText(Path.Combine(content, "a")) == "真实字节：" + names[0],
                            "真实 Enter 改名保持内容字节");
                        header.UpdateLayout();
                        Require(contents.Items.Items.Cast<ListBoxItem>().Select(item => item.TranslatePoint(new Point(), contents.Items)).SequenceEqual(positions),
                            "确认真实改名后其他图标仍在原位");
                        var restored = new DesktopWorkspace(disk, new NoStartup());
                        Require((await restored.InitializeAsync(displays)).Succeeded && restored.Snapshot.Folders.Single().Folder.View == ContentView.Tile,
                            "新工作区实例恢复平铺与当前档位");
                        if (!renameOnly)
                        {
                            foreach (var file in Directory.GetFiles(content).Where(file => Path.GetFileName(file) != ".kage-folder-id")) File.Delete(file);
                            await workspace.RefreshAsync(displays); runtime.Render(); await contents.IconsLoaded;
                            Require(contents.Items.Items.Count == 0 && header.Record.Expanded && header.Record.HeaderWidth == 720,
                                "空目录保留当前视图、档位及外框，不自动折叠");
                            File.WriteAllText(Path.Combine(content, "单项.txt"), "单项");
                            await workspace.RefreshAsync(displays); runtime.Render(); await contents.IconsLoaded;
                            Require(contents.Items.Items.Count == 1 && header.Record.HeaderWidth == 720, "单项不自动缩小");
                            for (var i = 0; i < 40; i++) File.WriteAllText(Path.Combine(content, $"大量-{i:D2}.txt"), "大量");
                            await workspace.RefreshAsync(displays); runtime.Render(); await contents.IconsLoaded; header.UpdateLayout();
                            var viewer = ContentPointerInput.Descendant<ScrollViewer>(contents.Items)!;
                            Require(viewer.ScrollableHeight > 0 && header.Record.HeaderWidth == 720 && header.Record.BodyHeight == record.BodyHeight,
                                "大量内容只增加内部滚动，不改变外框");
                            var firstCell = (ListBoxItem)contents.Items.Items[0];
                            await session.Input.ClickAsync(DesktopInputTarget.For(runtime, header, (Image)((Grid)firstCell.Content).Children[0]));
                            var paths = contents.SelectedPaths();
                            var bar = ContentPointerInput.Descendant<ScrollBar>(contents.Items)!;
                            var track = (Track)bar.Template.FindName("PART_Track", bar);
                            await session.Input.HoldPointerAsync(DesktopInputTarget.For(runtime, header, track.Thumb), async hold =>
                                await hold.MoveAsync(hold.Start + new Vector(0, Math.Min(150, bar.ActualHeight - track.Thumb.ActualHeight))));
                            Require(viewer.VerticalOffset > 0 && contents.SelectedPaths().SequenceEqual(paths), "真实滚动条拖动保留平铺选择");
                            await DesktopCheckSession.CaptureAsync(Path.Combine(evidence, "平铺大量滚动.png"), () => [header], () => { });
                        }
                    }
                    runtime.Dispose(); runtime = null;
                    await Task.Delay(150);
                }
                exit = 0;
            }
            catch (Exception error) { File.AppendAllText(log, "失败：" + error + "\n"); }
            finally
            {
                try { await session.RestoreAsync(); File.AppendAllText(log, "恢复完成：输入、桌面、隔离窗口与夹具均已恢复。\n"); }
                catch (Exception error) { exit = 1; File.AppendAllText(log, "恢复失败：" + error + "\n"); }
                app.Shutdown();
            }
        };
        app.Run();
        return exit;
        void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); File.AppendAllText(log, "通过：" + message + "\n"); }
    }

    private static async Task CheckWidthsAsync(IDesktopWorkspace workspace, Runtime runtime, FolderHeader header,
        string evidence, Action<bool, string> require)
    {
        var contents = header.Contents;
        foreach (var (size, threshold) in new[] { (16, 360d), (32, 424d), (48, 488d), (96, 648d) })
        {
            await workspace.SetContentViewAsync(header.FolderId, ContentView.Tile, size, ContentSortKey.Name, false);
            runtime.Render(); await contents.IconsLoaded; header.UpdateLayout();
            var viewer = ContentPointerInput.Descendant<ScrollViewer>(contents.Items)!;
            var chrome = header.Record.HeaderWidth - viewer.ViewportWidth;
            foreach (var (width, columns) in new[] { (215d, 1), (threshold - 2, 1), (threshold + 2, 2), (threshold + 40, 2) })
            {
                var edit = workspace.BeginLayout(header.FolderId)!;
                require(edit.ResizeEdgesBy(ResizeEdges.Right, width + chrome - header.Record.HeaderWidth, 0), "列阈值夹具宽度合法");
                require((await workspace.CommitLayoutAsync(edit)).Succeeded, "提交净视口宽度");
                runtime.Render(); await contents.IconsLoaded; await Task.Delay(80); header.UpdateLayout();
                var cells = contents.Items.Items.Cast<ListBoxItem>().ToArray();
                var top = cells[0].TranslatePoint(new Point(), contents.Items).Y;
                require(cells.Count(item => Math.Abs(item.TranslatePoint(new Point(), contents.Items).Y - top) < .7) == columns,
                    $"{size} DIP 净宽{width}的独立阈值示例为{columns}列");
                require(cells.All(item => Math.Abs(item.ActualWidth - cells[0].ActualWidth) < .7)
                    && viewer.ScrollableWidth == 0 && ((Image)((Grid)cells[0].Content).Children[0]).Width == size,
                    "窄尺寸保留图标、末行等宽且无横向滚动");
                if (width == 215)
                    require(header.CountDisplay.Visibility == Visibility.Collapsed && header.MenuButton.IsVisible && header.ExpandButton.IsVisible,
                        "窄头部先隐藏数量，为名称和两个操作入口保留空间");
            }
            await DesktopCheckSession.CaptureAsync(Path.Combine(evidence, $"平铺阈值-{size}.png"), () => [header], () => { });
        }
        var restore = workspace.BeginLayout(header.FolderId)!;
        restore.ResizeEdgesBy(ResizeEdges.Right, 720 - header.Record.HeaderWidth, 0);
        require((await workspace.CommitLayoutAsync(restore)).Succeeded, "恢复原外框宽度");
        runtime.Render();
    }

    private sealed class NoStartup : IStartupRegistration
    { public string LaunchCommand => "隔离视图检查"; public string? ReadCommand() => null; public void WriteCommand(string? command) => throw new InvalidOperationException(); }
}
