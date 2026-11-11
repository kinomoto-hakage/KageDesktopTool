using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kage.Workspace;

namespace Kage.Desktop;

// 不注入 WPF 事件：经过系统鼠标输入、命中与 Preview 路由验收正式窗口。
internal static partial class ContentInputChecks
{
    internal static int Run(bool identityOnly = false, bool refreshOnly = false, bool menuPlacementOnly = false, bool menuLatencyOnly = false, bool gridNamesOnly = false, bool selectionOnly = false, bool frosted = false, bool doubleClickOnly = false)
    {
        using var session = new DesktopCheckSession("content-input");
        var fixture = Path.Combine(Path.GetTempPath(), "Kage-input-" + Guid.NewGuid().ToString("N"));
        var evidence = DesktopCheckSession.EvidenceFor("desktop-folder");
        Directory.CreateDirectory(fixture);
        Directory.CreateDirectory(evidence);
        var log = Path.Combine(evidence, gridNamesOnly ? "content-grid-names-session.txt" : menuLatencyOnly ? "content-menu-latency-session.txt" : menuPlacementOnly ? "content-menu-placement-session.txt" : refreshOnly ? "content-refresh-session.txt" : identityOnly ? "content-identity-session.txt" : "content-input-session.txt");
        if (selectionOnly) log = Path.Combine(evidence, "selection-coordination-session.txt");
        if (doubleClickOnly) log = Path.Combine(evidence, "content-double-click-session.txt");
        File.WriteAllText(log, "真实 Windows 内容输入验收\n");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null;
        var exit = 1;
        var desktopShown = false;
        session.Defer(() => { if (desktopShown) FileMoveChecks.DesktopVisibility(false); });
        session.Defer(() => runtime?.Dispose());
        session.Defer(() =>
        {
            keybd_event(0x11, 0, 2, UIntPtr.Zero); keybd_event(0x10, 0, 2, UIntPtr.Zero);
            mouse_event(4, 0, 0, 0, UIntPtr.Zero);
        });
        app.Startup += async (_, _) =>
        {
            try
            {
                IDesktopWorkspace workspace = new DesktopWorkspace(new JsonWorkspaceStore(Path.Combine(fixture, "state")), new NoStartup());
                var displays = WindowsDesktop.Displays();
                Require((await workspace.InitializeAsync(displays)).Succeeded, "隔离初始化");
                Require((await workspace.SelectRootAsync(Path.Combine(fixture, "content"))).Succeeded, "隔离真实内容目录");
                await workspace.CreateFolderAsync("输入验收");
                await workspace.CreateFolderAsync("移动目标");
                var targetLayout = workspace.BeginLayout(workspace.Snapshot.Folders.Last().Folder.Id)!;
                var targetRecord = workspace.Snapshot.Folders.Last().Folder;
                targetLayout.BeginDrag(0, 0); targetLayout.DragTo(600 - targetRecord.X, 20 - targetRecord.Y); targetLayout.EndDrag();
                Require((await workspace.CommitLayoutAsync(targetLayout)).Succeeded, "隔离移动目标预留原地展开空间");
                var folder = workspace.Snapshot.Folders.First();
                var marker = Path.Combine(fixture, "opened.txt");
                var link = Path.Combine(folder.ActualPath, "01-shortcut.lnk");
                Shortcut(link, marker);
                var queuedLink = Path.Combine(folder.ActualPath, "00-queued-shortcut.lnk");
                if (menuLatencyOnly) Shortcut(queuedLink, marker);
                var command = Path.Combine(folder.ActualPath, "02-program.cmd");
                File.WriteAllText(command, "@echo off\r\necho opened>\"" + marker + "\"\r\n");
                var document = Path.Combine(folder.ActualPath, "03-document-" + Guid.NewGuid().ToString("N") + ".txt");
                File.WriteAllText(document, "用于默认关联打开检查的隔离文档。");
                var directory = Path.Combine(folder.ActualPath, "directory");
                Directory.CreateDirectory(directory);
                for (var i = 1; i <= 45; i++) File.WriteAllText(Path.Combine(folder.ActualPath, $"file{i}.txt"), "内容");
                Require((await workspace.ToggleFolderAsync(folder.Folder.Id)).Succeeded, "输入夹具原地展开");
                Require((await workspace.ToggleFolderAsync(workspace.Snapshot.Folders.Last().Folder.Id)).Succeeded, "移动目标原地展开");
                await workspace.RefreshAsync(displays);
                if (frosted)
                {
                    var placed = DesktopCheckSession.PlaceRecords(workspace.Snapshot.Folders.Select(f => f.Folder), displays[0],
                        new Rect(displays[0].X, displays[0].Y, 0, 0));
                    foreach (var record in placed)
                    {
                        var layout = workspace.BeginLayout(record.Id)!;
                        var current = layout.Folders.Single(f => f.Folder.Id == record.Id).Folder;
                        layout.BeginDrag(0, 0); layout.DragTo(record.X - current.X, record.Y - current.Y); layout.EndDrag();
                        Require((await workspace.CommitLayoutAsync(layout)).Succeeded, "内容输入夹具避开用户 Folder");
                    }
                    foreach (var item in workspace.Snapshot.Folders.ToArray())
                    {
                        var style = workspace.BeginAppearance(item.Folder.Id)!;
                        style.SetFrosted(true); style.SetOpacity(0);
                        style.SetFrostedStrength(100);
                        Require((await workspace.ApplyAppearanceAsync(style)).Succeeded, "真实内容回归保存完全透明毛玻璃");
                    }
                }
                if (menuLatencyOnly) SetCursorPos(0, 0);
                var capability = true;
                runtime = new Runtime(workspace, frostedCapability: frosted ? () => capability : null);
                if (frosted)
                {
                    await DesktopCheckSession.WaitAsync(() => runtime.Headers.Values.All(h => h.FrostedVisible), "内容输入初始背景未就绪");
                    capability = false; runtime.RefreshFrostedEnvironment();
                    Require(runtime.Headers.Values.All(h => !h.FrostedVisible), "内容输入前受控能力暂停；真实系统设置另有验收");
                    capability = true; runtime.RefreshFrostedEnvironment();
                    await DesktopCheckSession.WaitAsync(() => runtime.Headers.Values.All(h => h.FrostedVisible), "内容输入恢复背景未就绪");
                    Require(runtime.Headers.Values.All(h => h.Record.FrostedStrength == 100), "100%强度与完全透明着色恢复后再执行真实文件打开、原生菜单及内容操作");
                }
                var header = runtime.Headers[folder.Folder.Id];
                Require(header.Host != IntPtr.Zero, "真实 Explorer 宿主可见");
                await header.Contents.IconsLoaded;
                FileMoveChecks.DesktopVisibility(true); desktopShown = true;
                await Task.Delay(650);
                header.UpdateLayout();
                var contents = header.Contents;
                if (selectionOnly)
                {
                    await SelectionCoordination(workspace, runtime, header, fixture, evidence, Require, session.Input,
                        Environment.GetCommandLineArgs().Contains("--selection-moves-only"));
                    exit = 0;
                    return;
                }
                if (gridNamesOnly)
                {
                    await GridNames(workspace, runtime, header, fixture, evidence, Require);
                    exit = 0;
                    return;
                }
                ListBoxItem Item(string path) => contents.Items.Items.Cast<ListBoxItem>().Single(item => (string)item.Tag == path);
                Point Center(FrameworkElement element) => element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
                async Task EnsureHit(Point point)
                {
                    var hit = WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)point.X, Y = (int)point.Y });
                    if (!header.OwnsInputWindow(hit))
                    {
                        FileMoveChecks.DesktopVisibility(true);
                        for (var attempt = 0; attempt < 20; attempt++)
                        {
                            await Task.Delay(100);
                            hit = WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)point.X, Y = (int)point.Y });
                            if (header.OwnsInputWindow(hit)) break;
                        }
                    }
                    CheckHit(header, point);
                }
                async Task Click(FrameworkElement element, bool twice = false)
                {
                    await Task.Delay((int)GetDoubleClickTime() + 100);
                    var parent = FolderHeader.FindParent<ListBoxItem>(element);
                    if (parent != null) { contents.Items.ScrollIntoView(parent); header.UpdateLayout(); }
                    var point = Center(element);
                    await EnsureHit(point);
                    await MouseAt(point, twice);
                    await Task.Delay(550);
                }
                async Task FolderRight(ListBoxItem item)
                {
                    var point = Center(item);
                    await EnsureHit(point);
                    await MouseAt(point, false, 8);
                    await WaitUntil(() => ShellContextMenu.ActiveMenuWindow != IntPtr.Zero);
                }
                if (menuLatencyOnly)
                {
                    var point = Center(Item(link));
                    var watch = Stopwatch.StartNew();
                    await FolderRight(Item(link));
                    File.AppendAllText(log, $"首次右键到原生菜单可见：{watch.ElapsedMilliseconds} ms。\n");
                    ShellContextMenu.CancelPending(); await WaitUntil(() => !contents.InputActive);
                    await Task.Delay(350); header.UpdateLayout();
                    watch.Restart();
                    await FolderRight(Item(link));
                    File.AppendAllText(log, $"取消后重复右键到原生菜单可见：{watch.ElapsedMilliseconds} ms。\n");
                    Require(watch.ElapsedMilliseconds < 750, "取消后重复右键的原生完整菜单在 750 ms 内出现");
                    var preparedLabels = MenuLabels();
                    Require(preparedLabels.Any(label => label.Contains("属性", StringComparison.Ordinal))
                        && preparedLabels.Any(label => label.Contains("删除", StringComparison.Ordinal)), "重复右键保留真实系统属性和删除命令");
                    ShellIcons.Invalidate();
                    await Task.Delay(200);
                    ShellContextMenu.CancelPending();
                    await WaitUntil(() => !contents.InputActive);
                    await FolderRight(Item(link));
                    File.AppendAllText(log, $"菜单显示期间系统失效后构建：{ShellContextMenu.LastBuildLatency} ms。\n");
                    Require(ShellContextMenu.LastBuildTicks > 0, "显示期间系统缓存失效后取消不重新留存旧菜单");
                    ShellContextMenu.CancelPending(); await WaitUntil(() => !contents.InputActive);
                    // 用真实文件变化验证不能沿用此前的命令状态。
                    var outside = header.HeaderInput.PointToScreen(new Point(60, 20));
                    File.SetLastWriteTimeUtc(link, DateTime.UtcNow.AddSeconds(1));
                    await FolderRight(Item(link));
                    File.AppendAllText(log, $"文件变化后命令构建：{ShellContextMenu.LastBuildLatency} ms。\n");
                    Require(ShellContextMenu.LastBuildTicks > 0, "文件变化后重新取得当前完整菜单，不沿用旧结果");
                    ShellContextMenu.CancelPending(); await WaitUntil(() => !contents.InputActive);
                    keybd_event(0x10, 0, 0, UIntPtr.Zero);
                    await FolderRight(Item(link));
                    Require(ShellContextMenu.LastBuildTicks > 0, "真实 Shift 状态变化后重新构建扩展菜单");
                    ShellContextMenu.CancelPending(); await WaitUntil(() => !contents.InputActive);
                    keybd_event(0x10, 0, 2, UIntPtr.Zero);
                    // 过期资源释放之后，长时间停留仍要重新计算动态命令。
                    await Task.Delay(5500);
                    await FolderRight(Item(link));
                    File.AppendAllText(log, $"过期后命令构建：{ShellContextMenu.LastBuildLatency} ms。\n");
                    Require(ShellContextMenu.LastBuildTicks > 0, "准备结果过期后重新构建系统命令状态");
                    ShellContextMenu.CancelPending(); await WaitUntil(() => !contents.InputActive);
                    SetCursorPos((int)outside.X, (int)outside.Y); await Task.Delay(150);
                    SetCursorPos((int)Center(Item(link)).X, (int)Center(Item(link)).Y); await Task.Delay(600);
                    SetCursorPos((int)Center(Item(queuedLink)).X, (int)Center(Item(queuedLink)).Y); await Task.Delay(500);
                    watch.Restart();
                    await FolderRight(Item(queuedLink));
                    File.AppendAllText(log, $"移动到另一图标后右键：{watch.ElapsedMilliseconds} ms。\n");
                    Require(watch.ElapsedMilliseconds < 5000, "直接右键另一图标不叠加主动预构建等待");
                    ShellContextMenu.CancelPending(); await WaitUntil(() => !contents.InputActive);
                    exit = 0; return;
                }
                if (menuPlacementOnly)
                {
                    try
                    {
                        contents.Items.Focus();
                        contents.Items.SelectedItems.Clear(); Item(link).IsSelected = Item(command).IsSelected = true;
                        var selectedBeforeCancel = contents.SelectedPaths();
                        await MouseAt(Center(Item(link)), false, 8);
                        Require(contents.InputActive && ShellContextMenu.ActiveMenuWindow == IntPtr.Zero, "实际右键进入菜单准备阶段");
                        Key(0x1B);
                        await WaitUntil(() => !contents.InputActive);
                        Require(!contents.InputActive && ShellContextMenu.ActiveMenuWindow == IntPtr.Zero,
                            "准备期间真实 Esc 取消请求，之后不弹出菜单");
                        Require(contents.SelectedPaths().SequenceEqual(selectedBeforeCancel), "取消菜单准备保留当前多项选择");
                        // 取消请求结束后，业务刷新与已排队的 Render 完成再命中重新生成的行。
                        await Task.Delay(350);
                        header.UpdateLayout();
                        var click = Center(Item(link));
                        await FolderRight(Item(link));
                        Require(ShellContextMenu.ActiveMenuWindow != IntPtr.Zero, "真实鼠标右键图标后出现系统菜单");
                        Require(WindowsDesktop.GetWindowRect(ShellContextMenu.ActiveMenuWindow, out var bounds), "读取实际系统菜单位置");
                        Require((GetWindowLong(ShellContextMenu.OwnerWindow, -16) & 0x00c00000) == 0
                            && WindowsDesktop.GetWindowRect(ShellContextMenu.OwnerWindow, out var ownerBounds)
                            && ownerBounds.Left == ownerBounds.Right && ownerBounds.Top == ownerBounds.Bottom,
                            "菜单宿主没有标题栏且无可见窗口面积，不产生红叉");
                        var nearest = new Point(Math.Clamp(click.X, bounds.Left, bounds.Right), Math.Clamp(click.Y, bounds.Top, bounds.Bottom));
                        File.AppendAllText(log, $"右键位置：{click}；菜单位置：{bounds.Left},{bounds.Top},{bounds.Right},{bounds.Bottom}。\n");
                        // 只查询随机夹具的实际目录；不能把打开该目录后的菜单当作原地菜单。
                        var delegated = ExplorerAt(folder.ActualPath);
                        Key(0x1B);
                        await WaitUntil(() => ShellContextMenu.ActiveMenuWindow == IntPtr.Zero);
                        Require(delegated == IntPtr.Zero, "图标菜单直接在 Folder 中展示，不打开或导航资源管理器到内容目录");
                        Require((click - nearest).Length <= 48, "系统菜单出现在图标右键位置附近，保留屏幕边缘避让");
                        exit = 0;
                        return;
                    }
                    finally
                    {
                        ShellContextMenu.CancelPending();
                        if (ShellContextMenu.ActiveMenuWindow != IntPtr.Zero) { Key(0x1B); await Task.Delay(250); }
                        var delegated = ExplorerAt(folder.ActualPath);
                        if (delegated != IntPtr.Zero) { PostMessage(delegated, 0x10, IntPtr.Zero, IntPtr.Zero); await Task.Delay(350); }
                    }
                }
                if (refreshOnly)
                {
                    await workspace.SetContentViewAsync(folder.Folder.Id, false, 16, ContentSortKey.Name, false);
                    runtime.Render(); await contents.IconsLoaded; header.UpdateLayout();
                    var originalPath = Path.Combine(folder.ActualPath, "file1.txt");
                    var heldPoint = Center((Image)((Grid)Item(originalPath).Content).Children[0]);
                    SetCursorPos((int)heldPoint.X, (int)heldPoint.Y); await Task.Delay(70);
                    mouse_event(2, 0, 0, 0, UIntPtr.Zero); await Task.Delay(120);
                    Require(contents.InputActive, "真实鼠标按下后内容输入会话活动");
                    var countBefore = contents.Items.Items.Count;
                    var incoming = Path.Combine(folder.ActualPath, "zz-refresh.txt");
                    File.WriteAllText(incoming, "刷新期间新增");
                    await workspace.RefreshAsync(displays); runtime.Render();
                    Require(contents.Items.Items.Count == countBefore && contents.SelectedPaths().SequenceEqual(new[] { originalPath }),
                        "已开始的刷新完成后不重建活动输入列表");
                    mouse_event(4, 0, 0, 0, UIntPtr.Zero); await Task.Delay(450);
                    Require(contents.Items.Items.Count == countBefore + 1 && contents.SelectedPaths().SequenceEqual(new[] { originalPath }),
                        "鼠标释放后发布延迟刷新并保留准确选择");
                    exit = 0; return;
                }
                if (identityOnly)
                {
                    await workspace.SetContentViewAsync(folder.Folder.Id, false, 16, ContentSortKey.Name, false);
                    runtime.Render(); await contents.IconsLoaded; header.UpdateLayout();
                    var originalPath = Path.Combine(folder.ActualPath, "file1.txt");
                    await Click((Image)((Grid)Item(originalPath).Content).Children[0]);
                    var aliasPath = Path.Combine(folder.ActualPath, "zz-alias.txt");
                    Require(CreateHardLink(aliasPath, originalPath, IntPtr.Zero), "真实同目录硬链接夹具");
                    await workspace.RefreshAsync(displays); runtime.Render();
                    Require(contents.SelectedPaths().SequenceEqual(new[] { originalPath }), "刷新不连带选择同身份的其他硬链接");
                    File.Delete(originalPath);
                    await workspace.RefreshAsync(displays); runtime.Render();
                    Require(contents.SelectedPaths().Length == 0, "删除选中的别名不将选择迁移到仍存在的别名");
                    exit = 0; return;
                }
                foreach (var grid in new[] { true, false })
                {
                    await workspace.SetViewAsync(folder.Folder.Id, grid); runtime.Render();
                    await contents.IconsLoaded; header.UpdateLayout();
                    foreach (var selected in new[] { false, true })
                    foreach (var image in new[] { true, false })
                    {
                        contents.Items.SelectedItems.Clear();
                        var item = Item(link);
                        var cell = (Grid)item.Content;
                        var hit = (FrameworkElement)cell.Children[image ? 0 : 1];
                        if (selected) await Click(hit);
                        if (File.Exists(marker)) File.Delete(marker);
                        await Click(hit, true);
                        await WaitUntil(() => File.Exists(marker));
                        Require(File.Exists(marker), $"{(grid ? "网格" : "列表")} {(selected ? "已选" : "未选")} {(image ? "图像" : "文字")}真实双击启动快捷方式目标");
                    }
                    if (File.Exists(marker)) File.Delete(marker);
                    await Click(((Grid)Item(command).Content).Children[0] as FrameworkElement ?? throw new Exception(), true);
                    await WaitUntil(() => File.Exists(marker));
                    Require(File.Exists(marker), "真实程序按关联启动");
                }
                if (doubleClickOnly) { exit = 0; return; }
                await Click(((Grid)Item(document).Content).Children[1] as FrameworkElement ?? throw new Exception(), true);
                IntPtr documentWindow = IntPtr.Zero;
                for (var attempt = 0; attempt < 30 && documentWindow == IntPtr.Zero; attempt++)
                { documentWindow = WindowWithTitle(Path.GetFileName(document)); await Task.Delay(150); }
                Require(documentWindow != IntPtr.Zero, "普通文本文件真实双击按默认关联打开可辨认的文档窗口");
                SetForegroundWindow(documentWindow); await Task.Delay(150);
                keybd_event(0x11, 0, 0, UIntPtr.Zero); Key(0x57); keybd_event(0x11, 0, 2, UIntPtr.Zero); await Task.Delay(300);
                // 只关闭本次打开的隔离文档标签。
                FileMoveChecks.DesktopVisibility(true); await Task.Delay(300);
                await Click(((Grid)Item(directory).Content).Children[0] as FrameworkElement ?? throw new Exception(), true);
                IntPtr explorer = IntPtr.Zero;
                for (var attempt = 0; attempt < 30 && explorer == IntPtr.Zero; attempt++)
                { explorer = ExplorerAt(directory); await Task.Delay(150); }
                Require(explorer != IntPtr.Zero, "子目录真实双击进入 Explorer 实际路径");
                PostMessage(explorer, 0x10, IntPtr.Zero, IntPtr.Zero); await Task.Delay(400);

                // 原生菜单的窗口类区别于 WPF Folder 管理菜单；Esc 只取消本次菜单。
                var right = Center(Item(link));
                await FolderRight(Item(link));
                await Task.Delay(600);
                Require(ShellContextMenu.ActiveMenuWindow != IntPtr.Zero, "图标右键在 Folder 原地呈现 Windows 原生传统菜单");
                Key(0x1B); await Task.Delay(500);
                Require(ShellContextMenu.ActiveMenuWindow == IntPtr.Zero, "Esc 真实输入取消原生菜单");
                Require(contents.SelectedPaths().SequenceEqual(new[] { link }), "右键未选项目先切换当前选择");
                contents.Items.UpdateLayout();
                // 空白框选向上覆盖多行，真实修饰键修改集合。
                var blank = contents.Viewport.PointToScreen(new Point(contents.Viewport.ActualWidth - 5, contents.Viewport.ActualHeight - 20));
                var first = contents.Viewport.PointToScreen(new Point(2, 2));
                await EnsureHit(blank);
                CheckHit(header, first);
                await Drag(blank, first);
                Render(header, Path.Combine(evidence, "content-box.png"));
                Require(contents.Items.SelectedItems.Count > 1, "空白处真实框选多项并在释放后保留");
                var count = contents.Items.SelectedItems.Count;
                keybd_event(0x11, 0, 0, UIntPtr.Zero);
                await Click(((Grid)Item(link).Content).Children[0] as FrameworkElement ?? throw new Exception());
                keybd_event(0x11, 0, 2, UIntPtr.Zero);
                Require(contents.Items.SelectedItems.Count == count - 1, "Ctrl 点击修改当前选择集合");
                File.Delete(marker);
                await MouseAt(blank, true);
                Require(!File.Exists(marker) && contents.Items.SelectedItems.Count == 0, "空白双击不打开旧选择");
                await Click(((Grid)Item(link).Content).Children[0] as FrameworkElement ?? throw new Exception());
                var shiftEnd = Path.Combine(folder.ActualPath, "file3.txt");
                keybd_event(0x10, 0, 0, UIntPtr.Zero);
                await Click(((Grid)Item(shiftEnd).Content).Children[0] as FrameworkElement ?? throw new Exception());
                keybd_event(0x10, 0, 2, UIntPtr.Zero);
                Require(contents.SelectedPaths().SequenceEqual(new[] { link, command, document,
                    Path.Combine(folder.ActualPath, "file1.txt"), Path.Combine(folder.ActualPath, "file2.txt"), shiftEnd }),
                    "Shift 真实点击选择连续可见顺序范围");
                contents.Items.SelectedItems.Clear(); Item(link).IsSelected = true;
                var selectionScroll = ContentPointerInput.Descendant<ScrollViewer>(contents.Items)!;
                selectionScroll.ScrollToVerticalOffset(200); contents.Items.UpdateLayout();
                var modifierEnd = contents.Viewport.PointToScreen(new Point(2, 30));
                keybd_event(0x10, 0, 0, UIntPtr.Zero);
                await Drag(blank, modifierEnd);
                keybd_event(0x10, 0, 2, UIntPtr.Zero);
                Require(contents.SelectedPaths().Contains(link) && contents.Items.SelectedItems.Count > 1, "Shift 框选扩展视口之外的原选择");
                keybd_event(0x11, 0, 0, UIntPtr.Zero);
                await Drag(blank, modifierEnd);
                keybd_event(0x11, 0, 2, UIntPtr.Zero);
                Require(contents.SelectedPaths().SequenceEqual(new[] { link }), "Ctrl 框选切换命中项目而不清除视口外选择");
                selectionScroll.ScrollToTop(); contents.Items.UpdateLayout();
                var boxStart = contents.Viewport.PointToScreen(new Point(contents.Viewport.ActualWidth - 5, 3));
                var boxEnd = contents.Viewport.PointToScreen(new Point(2, contents.Viewport.ActualHeight - 2));
                await Drag(boxStart, boxEnd, hold: 850);
                Require(selectionScroll.VerticalOffset > 0 && contents.Items.SelectedItems.Count > 10, "反向框选靠近边缘自动滚动并保留视口外命中");
                await Drag(boxStart, boxEnd, beforeRelease: () => ReleaseCapture());
                Require(!contents.InputActive, "Windows 捕获丢失结束选框会话");
                selectionScroll.ScrollToTop(); contents.Items.UpdateLayout();

                // 单项系统命令及已安装编辑器处理器来自实际 .txt 对象菜单。
                contents.Items.SelectedItems.Clear();
                await Click(((Grid)Item(document).Content).Children[0] as FrameworkElement ?? throw new Exception());
                await FolderRight(Item(document)); await Task.Delay(500);
                var labels = MenuLabels();
                if (labels.Any(label => label.Contains("显示更多选项", StringComparison.Ordinal)))
                { await ClickMenu("显示更多选项"); await Task.Delay(500); labels = MenuLabels(); }
                File.AppendAllText(log, "实际原生菜单：" + string.Join(" | ", labels) + "\n");
                Require(labels.Any(label => label.Contains("Code", StringComparison.OrdinalIgnoreCase) || label.Contains("7-Zip", StringComparison.OrdinalIgnoreCase)), "已安装 Code／7-Zip 的适用对象菜单处理器呈现");
                Require(labels.Any(label => label.Contains("属性", StringComparison.Ordinal)) && labels.Any(label => label.Contains("删除", StringComparison.Ordinal)), "系统文件命令呈现");
                await ClickMenu("属性"); await Task.Delay(700);
                Require(WindowWithTitle(Path.GetFileName(document) + " 属性") != IntPtr.Zero, "原生属性命令打开实际对象属性窗口");
                Key(0x1B); await Task.Delay(400);
                await FolderRight(Item(document)); await Task.Delay(400);
                if (MenuLabels().Any(label => label.Contains("显示更多选项", StringComparison.Ordinal)))
                { await ClickMenu("显示更多选项"); await Task.Delay(400); }
                await ClickMenu("重命名"); await Task.Delay(350);
                var renameWindow = app.Windows.OfType<ContentRenameDialog>().Single(window => window.IsVisible);
                // 改名模态窗口仍属于当前内容命令，不能等待该命令结束后才输入。
                var renameTarget = DesktopInputTarget.For(null, renameWindow, FindElements<TextBox>(renameWindow).Single());
                await session.Input.ClickAsync(renameTarget);
                await TypeText("renamed.txt", renameTarget);
                await Task.Delay(150);
                await session.Input.KeyAsync(renameTarget, 0x0D); await Task.Delay(700);
                var renamedPath = Path.Combine(folder.ActualPath, "renamed.txt");
                Require(File.Exists(renamedPath) && !File.Exists(document), "原生菜单改名更新实际路径");
                await WaitUntil(() => contents.SelectedPaths().SequenceEqual(new[] { renamedPath }));
                Require(contents.SelectedPaths().SequenceEqual(new[] { renamedPath }), "改名刷新通过可靠身份保留选择");
                // 改名后的项目在自动排序末尾，先用小列表并滚动到当前对象。
                var renamedItem = Item(renamedPath);
                contents.Items.ScrollIntoView(renamedItem); contents.Items.UpdateLayout();
                await FolderRight(renamedItem); await Task.Delay(500);
                await ClickMenu("删除"); await Task.Delay(900);
                Require(!File.Exists(renamedPath), "原生删除命令执行实际文件结果");
                await WaitUntil(() => !contents.SelectedPaths().Contains(renamedPath) && workspace.Snapshot.Folders.First().FileCount == 47);
                File.AppendAllText(log, $"删除结果协调：菜单活动 {contents.InputActive}，系统窗口 {ShellContextMenu.ActiveMenuWindow}，文件计数 {workspace.Snapshot.Folders.First().FileCount}\n");
                Require(!contents.SelectedPaths().Contains(renamedPath) && workspace.Snapshot.Folders.First().FileCount == 47,
                    "菜单结束刷新项目、文件计数并清理删除选择");
                var deleteFeedback = runtime.Feedback.Entries.FirstOrDefault(entry => entry.Title.StartsWith("文件菜单", StringComparison.Ordinal)
                    && entry.Details.Contains(renamedPath, StringComparison.Ordinal));
                Require(deleteFeedback != null && deleteFeedback.Summary.Contains("成功确认移除 1", StringComparison.Ordinal),
                    "原生删除仅提交一条结果，保留可核对路径和确认移除计数");
                ContentPointerInput.Descendant<ScrollViewer>(contents.Items)?.ScrollToTop(); contents.Items.UpdateLayout();

                // 同 Folder 的多选重排与真实跨 Folder 移动使用不同落点。
                await workspace.SetContentViewAsync(folder.Folder.Id, false, 16, ContentSortKey.Name, false);
                runtime.Render(); await contents.IconsLoaded; header.UpdateLayout();
                contents.Items.SelectedItems.Clear();
                await Click(((Grid)Item(link).Content).Children[0] as FrameworkElement ?? throw new Exception());
                keybd_event(0x11, 0, 0, UIntPtr.Zero);
                await Click(((Grid)Item(command).Content).Children[0] as FrameworkElement ?? throw new Exception());
                keybd_event(0x11, 0, 2, UIntPtr.Zero);
                var selectedBeforeMenu = contents.SelectedPaths();
                var feedbackBeforeCancel = runtime.Feedback.Entries.Count(entry => entry.Title.StartsWith("文件菜单", StringComparison.Ordinal));
                await FolderRight(Item(link)); await Task.Delay(400);
                Require(contents.SelectedPaths().SequenceEqual(selectedBeforeMenu) && ShellContextMenu.ActiveMenuWindow != IntPtr.Zero,
                    "右键已选项目保留多项集合并取得原生集合菜单");
                Key(0x1B); await Task.Delay(350);
                Require(runtime.Feedback.Entries.Count(entry => entry.Title.StartsWith("文件菜单", StringComparison.Ordinal)) == feedbackBeforeCancel,
                    "取消原生菜单不伪造已执行命令或结果通知");
                var beforeOrder = workspace.Snapshot.Folders.First().Entries.Select(entry => entry.Name).ToArray();
                var origin = Center((Image)((Grid)Item(link).Content).Children[0]);
                await EnsureHit(origin);
                await Drag(origin, new Point(origin.X + 1, origin.Y));
                Require(workspace.Snapshot.Folders.First().Folder.SortKey == ContentSortKey.Name
                    && workspace.Snapshot.Folders.First().Entries.Select(entry => entry.Name).SequenceEqual(beforeOrder), "未越过系统拖动阈值不改变排序");
                await Drag(origin, new Point(origin.X + 24, origin.Y));
                Require(workspace.Snapshot.Folders.First().Folder.SortKey == ContentSortKey.Name, "原位置实际释放不切换自定义排序");
                await Drag(origin, Item(directory).PointToScreen(new Point(12, 2)), cancel: true);
                foreach (var resultWindow in app.Windows.OfType<MoveDialog>().ToArray()) resultWindow.Close();
                Require(workspace.Snapshot.Folders.First().Folder.SortKey == ContentSortKey.Name && File.Exists(link), "Esc 真实输入取消内部拖动且不改变顺序或文件");
                // 普通点击会收拢多选，重新用 Ctrl 加入第二项。
                keybd_event(0x11, 0, 0, UIntPtr.Zero);
                await Click(((Grid)Item(command).Content).Children[0] as FrameworkElement ?? throw new Exception());
                keybd_event(0x11, 0, 2, UIntPtr.Zero);
                var insertion = Item(directory).PointToScreen(new Point(12, 2));
                await Drag(origin, insertion, beforeRelease: () => Require(contents.Feedback.Children.Count > 0, "真实内部拖动提供插入标记"));
                await WaitUntil(() => workspace.Snapshot.Folders.First().Folder.SortKey == ContentSortKey.Custom);
                foreach (var resultWindow in app.Windows.OfType<MoveDialog>().ToArray()) resultWindow.Close();
                Require(workspace.Snapshot.Folders.First().Entries.Take(3).Select(entry => entry.Name).SequenceEqual(
                    new[] { "01-shortcut.lnk", "02-program.cmd", "directory" }), "真实多选内部拖动紧凑重排并保持相对顺序");
                Require(File.Exists(link) && File.Exists(command), "内部重排不移动内容文件");
                var target = runtime.Headers[workspace.Snapshot.Folders.Last().Folder.Id];
                await Drag(Center((Image)((Grid)Item(link).Content).Children[0]), target.HeaderInput.PointToScreen(new Point(60, 20)));
                await WaitUntil(() => workspace.Snapshot.Folders.Last().FileCount == 2 && runtime.ActiveMove == null);
                foreach (var resultWindow in app.Windows.OfType<MoveDialog>().ToArray()) resultWindow.Close();
                Require(!File.Exists(link) && !File.Exists(command) && workspace.Snapshot.Folders.Last().FileCount == 2,
                    "真实多选跨 Folder 拖动只执行一次实际移动");

                var viewer = ContentPointerInput.Descendant<ScrollViewer>(contents.Items)!;
                viewer.ScrollToTop(); contents.Items.UpdateLayout();
                var wheel = contents.Viewport.PointToScreen(new Point(70, 70));
                SetCursorPos((int)wheel.X, (int)wheel.Y); await Task.Delay(70);
                mouse_event(0x800, 0, 0, unchecked((uint)-120), UIntPtr.Zero); await Task.Delay(250);
                Require(viewer.VerticalOffset > 0, "圆角滚动条保留真实鼠标滚轮");
                viewer.ScrollToTop(); contents.Items.UpdateLayout();
                var bar = ContentPointerInput.Descendant<ScrollBar>(contents.Items)!;
                var track = (Track)bar.Template.FindName("PART_Track", bar);
                var thumb = track.Thumb;
                var thumbStart = Center(thumb);
                await Drag(thumbStart, new Point(thumbStart.X, thumbStart.Y + 65));
                Require(viewer.VerticalOffset > 0, "圆角滑块实际拖动有效");
                viewer.ScrollToTop(); contents.Items.UpdateLayout();
                await MouseAt(bar.PointToScreen(new Point(bar.ActualWidth / 2, bar.ActualHeight * .75)), false);
                Require(viewer.VerticalOffset > 0, "圆角轨道实际点击有效且可命中");
                viewer.ScrollToTop(); contents.Items.UpdateLayout();

                foreach (var grid in new[] { true, false })
                foreach (var size in new[] { 16, 32, 48, 96 })
                {
                    await workspace.SetContentViewAsync(folder.Folder.Id, grid, size, ContentSortKey.Name, false);
                    runtime.Render(); await contents.IconsLoaded; header.UpdateLayout();
                    Require(contents.Items.Items.Cast<ListBoxItem>().All(item =>
                    {
                        var icon = (Image)((Grid)item.Content).Children[0];
                        return icon.Width == size && icon.Height == size && icon.Source is BitmapSource source
                            && source.PixelWidth >= Math.Ceiling(size * workspace.Snapshot.Folders.First().DisplayScale);
                    }), $"{(grid ? "网格" : "列表")} {size} DIP 原生图像与物理像素");
                    Render(header, Path.Combine(evidence, $"content-{(grid ? "grid" : "list")}-{size}.png"));
                }
                var movedLink = Path.Combine(workspace.Snapshot.Folders.Last().ActualPath, Path.GetFileName(link));
                var native = (BitmapSource)ShellIcons.ForFile(movedLink, true, 24, false)!;
                var clean = (BitmapSource)ShellIcons.ForFile(movedLink, true, 24)!;
                Require(!Pixels(native).SequenceEqual(Pixels(clean)), "仅在本工具内移除快捷方式箭头，Shell 原生图像保留箭头");
                var label = (TextBlock)((Grid)target.Contents.Items.Items.Cast<ListBoxItem>().Single(item => (string)item.Tag == movedLink).Content).Children[1];
                Require(label.Text == "01-shortcut" && File.Exists(movedLink), "显示标签隐藏后缀但实际路径保留");
                var batchPaths = new[] { Path.Combine(folder.ActualPath, "00-通知批次-甲.txt"), Path.Combine(folder.ActualPath, "00-通知批次-乙.txt") };
                foreach (var path in batchPaths) File.WriteAllText(path, "原生批次结果隔离夹具");
                await workspace.RefreshAsync(displays);
                await workspace.SetContentViewAsync(folder.Folder.Id, false, 16, ContentSortKey.Name, false);
                runtime.Render(); await contents.IconsLoaded; header.UpdateLayout();
                FileMoveChecks.DesktopVisibility(true); await Task.Delay(350);
                contents.Items.ScrollIntoView(Item(batchPaths[0])); contents.Items.UpdateLayout();
                await Click(((Grid)Item(batchPaths[0]).Content).Children[0] as FrameworkElement ?? throw new Exception());
                keybd_event(0x11, 0, 0, UIntPtr.Zero);
                await Click(((Grid)Item(batchPaths[1]).Content).Children[0] as FrameworkElement ?? throw new Exception());
                keybd_event(0x11, 0, 2, UIntPtr.Zero);
                var batchFeedbackBefore = runtime.Feedback.Entries.Count(entry => entry.Title.StartsWith("文件菜单", StringComparison.Ordinal));
                await FolderRight(Item(batchPaths[0])); await Task.Delay(350);
                await ClickMenu("删除");
                await WaitUntil(() => batchPaths.All(path => !File.Exists(path)) && !contents.InputActive);
                var nativeBatch = runtime.Feedback.Entries.First(entry => entry.Title.StartsWith("文件菜单", StringComparison.Ordinal));
                Require(runtime.Feedback.Entries.Count(entry => entry.Title.StartsWith("文件菜单", StringComparison.Ordinal)) == batchFeedbackBefore + 1
                    && nativeBatch.Summary.Contains("成功确认移除 2", StringComparison.Ordinal) && batchPaths.All(path => nativeBatch.Details.Contains(path, StringComparison.Ordinal)),
                    "真实多选原生删除仅汇总一次，保留两条实际路径及确认计数");
                exit = 0;
            }
            catch (Exception e) { File.AppendAllText(log, "失败：" + e + "\n"); }
            finally
            {
                try { await session.RestoreAsync(); File.AppendAllText(log, "最终恢复：键鼠、Runtime和桌面可见性已恢复。\n"); }
                catch (Exception error) { exit = 1; File.AppendAllText(log, "恢复失败：" + error + "\n"); }
                finally { app.Shutdown(); }
            }
            void Require(bool passed, string message)
            { File.AppendAllText(log, (passed ? "通过：" : "失败：") + message + "\n"); if (!passed) throw new Exception(message); }
        };
        app.Run();
        var full = Path.GetFullPath(fixture);
        if (!full.StartsWith(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || !Path.GetFileName(full).StartsWith("Kage-input-", StringComparison.Ordinal)) throw new IOException("拒绝清理隔离目录之外的内容。");
        Directory.Delete(full, true);
        return exit;
    }

    private static byte[] Pixels(BitmapSource source)
    { var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0); var pixels = new byte[converted.PixelWidth * converted.PixelHeight * 4]; converted.CopyPixels(pixels, converted.PixelWidth * 4, 0); return pixels; }
    private static void Render(FolderHeader header, string path)
    {
        var scale = VisualTreeHelper.GetDpi(header).DpiScaleX;
        var image = new RenderTargetBitmap((int)Math.Ceiling(header.ActualWidth * scale), (int)Math.Ceiling(header.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        image.Render(header); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
        using var file = File.Create(path); encoder.Save(file);
    }
    private static void CheckHit(FolderHeader header, Point point)
    {
        var hwnd = WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)point.X, Y = (int)point.Y });
        if (!header.OwnsInputWindow(hwnd))
        {
            var screen = System.Windows.Forms.SystemInformation.VirtualScreen;
            using var bitmap = new System.Drawing.Bitmap(screen.Width, screen.Height);
            using var graphics = System.Drawing.Graphics.FromImage(bitmap);
            graphics.CopyFromScreen(screen.Left, screen.Top, 0, 0, screen.Size);
            bitmap.Save(Path.Combine(DesktopCheckSession.EvidenceFor("desktop-folder"), "content-hit-failure.png"));
            throw new IOException($"鼠标未命中夹具窗口：{point}，期望 HWND={header.Handle}，实际 HWND={hwnd}，请先结束其他桌面覆盖窗口。");
        }
    }
    private static async Task MouseAt(Point point, bool twice, uint down = 2)
    {
        SetCursorPos((int)point.X, (int)point.Y); await Task.Delay(70);
        for (var i = 0; i < (twice ? 2 : 1); i++)
        { mouse_event(down, 0, 0, 0, UIntPtr.Zero); await Task.Delay(35); mouse_event(down * 2, 0, 0, 0, UIntPtr.Zero); await Task.Delay(65); }
    }
    private static async Task Drag(Point start, Point end, Action? started = null, int hold = 0, Action? beforeRelease = null, bool cancel = false, Func<Task>? duringDrag = null, DesktopInputTarget? target = null)
    {
        if (target != null) { await target.WaitForPointerReadyAsync(); if (await target.PrepareAsync() != start) throw new IOException("拖动准备后的落点已变化。"); }
        SetCursorPos((int)start.X, (int)start.Y); await Task.Delay(70);
        if (target != null) { await target.WaitForPointerReadyAsync(); if (target.Revalidate() != start) throw new IOException("发送拖动前的真实落点已变化。"); }
        mouse_event(2, 0, 0, 0, UIntPtr.Zero); await Task.Delay(80);
        started?.Invoke();
        for (var i = 1; i <= 15; i++) { SetCursorPos((int)(start.X + (end.X - start.X) * i / 15), (int)(start.Y + (end.Y - start.Y) * i / 15)); await Task.Delay(25); }
        if (hold > 0) await Task.Delay(hold);
        beforeRelease?.Invoke();
        if (duringDrag != null) await duringDrag();
        if (cancel)
        { keybd_event(0x1B, 0, 0, UIntPtr.Zero); await Task.Delay(100); keybd_event(0x1B, 0, 2, UIntPtr.Zero); await Task.Delay(150); }
        mouse_event(4, 0, 0, 0, UIntPtr.Zero); await Task.Delay(500);
    }
    private static async Task WaitUntil(Func<bool> ready)
    { for (var i = 0; i < 80 && !ready(); i++) await Task.Delay(100); }
    private static void Key(byte key)
    {
        // 导航键使用扩展键标志，避免 Shift 时被系统当作数字键盘输入。
        var flags = key is >= 0x21 and <= 0x28 or 0x2D or 0x2E ? 1u : 0u;
        keybd_event(key, 0, flags, UIntPtr.Zero); keybd_event(key, 0, flags | 2, UIntPtr.Zero);
    }
    private static AutomationElement[] MenuItems() => AutomationElement.FromHandle(ShellContextMenu.ActiveMenuWindow).FindAll(TreeScope.Descendants,
        new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)))
        .Cast<AutomationElement>().ToArray();
    private static string[] MenuLabels() => MenuItems().Select(item => item.Current.Name).ToArray();
    private static async Task ClickMenu(string text)
    {
        var item = MenuItems().FirstOrDefault(item => item.Current.Name.Contains(text, StringComparison.Ordinal));
        if (item == null) throw new IOException("原生菜单没有可命中的命令：" + text);
        var rect = item.Current.BoundingRectangle;
        await MouseAt(new Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2), false);
    }
    private static async Task TypeText(string text, DesktopInputTarget target)
    {
        target.VerifyKeyboard();
        keybd_event(0x11, 0, 0, UIntPtr.Zero);
        try { target.VerifyKeyboard(); Key(0x41); }
        finally { keybd_event(0x11, 0, 2, UIntPtr.Zero); }
        await Task.Delay(100);
        foreach (var character in text)
        {
            target.VerifyKeyboard();
            var inputs = new[] { new NativeInput { Type = 1, Data = new InputUnion { Keyboard = new KeyboardInput { Scan = character, Flags = 4 } } },
                new NativeInput { Type = 1, Data = new InputUnion { Keyboard = new KeyboardInput { Scan = character, Flags = 6 } } } };
            if (SendInput(2, inputs, Marshal.SizeOf<NativeInput>()) != 2) throw new IOException("Windows 未接受隔离名称输入。");
            await Task.Delay(10);
        }
    }
    private static IntPtr WindowWithTitle(string token)
    {
        var result = IntPtr.Zero;
        EnumWindows((hwnd, _) => { var title = new StringBuilder(1024); GetWindowText(hwnd, title, title.Capacity); if (title.ToString().Contains(token, StringComparison.Ordinal)) result = hwnd; return true; }, IntPtr.Zero);
        return result;
    }
    private static IntPtr ExplorerAt(string path)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        dynamic windows = shell.Windows();
        try
        {
            for (var i = 0; i < (int)windows.Count; i++)
            {
                dynamic browser = windows.Item(i);
                try
                {
                    dynamic document = browser.Document; dynamic folder = document.Folder; dynamic self = folder.Self;
                    try { if (string.Equals((string)self.Path, path, StringComparison.OrdinalIgnoreCase)) return new IntPtr((long)browser.HWND); }
                    finally { Marshal.ReleaseComObject(self); Marshal.ReleaseComObject(folder); Marshal.ReleaseComObject(document); }
                }
                finally { Marshal.ReleaseComObject(browser); }
            }
        }
        finally { Marshal.ReleaseComObject(windows); Marshal.ReleaseComObject(shell); }
        return IntPtr.Zero;
    }
    private static void Desktop()
    {
        // 这里只显露夹具；避免在 Ctrl／Shift 用例中把 Win+D 合成为其他系统快捷键。
        // 真实 Win+D 输入由 DesktopRecoveryChecks 单独验收。
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        try { shell.ToggleDesktop(); }
        finally { Marshal.FinalReleaseComObject(shell); }
    }
    private static void Shortcut(string path, string marker)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic link = shell.CreateShortcut(path);
        try { link.TargetPath = Path.Combine(AppContext.BaseDirectory, "KageDesktopTool.exe"); link.Arguments = "--open-target-check \"" + marker + "\""; link.IconLocation = Path.Combine(AppContext.BaseDirectory, "Assets", "app-d.ico"); link.Save(); }
        finally { Marshal.ReleaseComObject(link); Marshal.ReleaseComObject(shell); }
    }
    private sealed class NoStartup : IStartupRegistration
    { public string LaunchCommand => "隔离输入验收不注册自启"; public string? ReadCommand() => null; public void WriteCommand(string? command) => throw new InvalidOperationException(); }
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateHardLinkW")]
    private static extern bool CreateHardLink(string path, string target, IntPtr security);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] private static extern uint GetDoubleClickTime();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string className, string? name);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wp, IntPtr lp);
    [StructLayout(LayoutKind.Sequential)] private struct NativeInput { internal uint Type; internal InputUnion Data; }
    [StructLayout(LayoutKind.Explicit, Size = 32)] private struct InputUnion { [FieldOffset(0)] internal KeyboardInput Keyboard; }
    [StructLayout(LayoutKind.Sequential)] private struct KeyboardInput { internal ushort Key, Scan; internal uint Flags, Time; internal UIntPtr Extra; }
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, NativeInput[] inputs, int size);
    private delegate bool WindowCallback(IntPtr hwnd, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, IntPtr parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int capacity);
}
