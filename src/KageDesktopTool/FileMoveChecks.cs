using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Kage.Workspace;

namespace Kage.Desktop;

// 实际 OLE、桌面及 Explorer 检查；只创建并清理随机命名的隔离项目。
internal static class FileMoveChecks
{
    internal static int Run(bool frosted = false, bool nativeFailures = false, bool transparent = false, bool tile = false)
    {
        using var session = new DesktopCheckSession("file-move-input");
        var fixture = Path.Combine(Path.GetTempPath(), "Kage-file-move-" + Guid.NewGuid().ToString("N"));
        var prefix = "Kage-move-" + Guid.NewGuid().ToString("N");
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string[] desktopNames = [prefix + "-文件.bin", prefix + "-快捷方式.lnk", prefix + "-目录"];
        var evidence = DesktopCheckSession.EvidenceFor("desktop-folder");
        Directory.CreateDirectory(fixture);
        Directory.CreateDirectory(evidence);
        var log = Path.Combine(evidence, "file-move-session.txt");
        File.WriteAllText(log, "07 实际 OLE 与文件移动检查\n");
        if (string.IsNullOrEmpty(desktop)) { File.AppendAllText(log, "失败：当前进程未获得实际用户桌面目录。\n"); return 1; }
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null;
        IntPtr explorer = IntPtr.Zero;
        var exit = 1;
        var explorerPath = Path.Combine(fixture, "Explorer 目标");
        app.Startup += async (_, _) =>
        {
            try
            {
                DesktopVisibility(true);
                await Task.Delay(500);
                IDesktopWorkspace workspace = new DesktopWorkspace(new JsonWorkspaceStore(Path.Combine(fixture, "状态")), new NoStartup());
                await workspace.InitializeAsync(WindowsDesktop.Displays());
                await workspace.SelectRootAsync(Path.Combine(fixture, "内容"));
                await workspace.CreateFolderAsync("接收");
                await workspace.CreateFolderAsync("第二个");
                var targetLayout = workspace.BeginLayout(workspace.Snapshot.Folders.Last().Folder.Id)!;
                var targetRecord = workspace.Snapshot.Folders.Last().Folder;
                targetLayout.BeginDrag(targetRecord.X, targetRecord.Y); targetLayout.DragTo(600, 20); targetLayout.EndDrag();
                Check((await workspace.CommitLayoutAsync(targetLayout)).Succeeded, "隔离第二个 Folder 预留原地展开空间");
                if (frosted || transparent)
                {
                    var placementScreen = WindowsDesktop.Displays().First();
                    var placementRecords = DesktopCheckSession.PlaceRecords(workspace.Snapshot.Folders.Select(f => f.Folder with { Expanded = true }),
                        placementScreen with { Width = placementScreen.Width / 2 - 30 }, new Rect(placementScreen.X, placementScreen.Y, 0, 0));
                    // 先移开下方记录，避免旧600,20锚点使第一个计划位置触发最近空位调整。
                    foreach (var record in placementRecords.Reverse())
                    {
                        var layout = workspace.BeginLayout(record.Id)!;
                        var current = layout.Folders.Single(f => f.Folder.Id == record.Id).Folder;
                        layout.BeginDrag(current.X, current.Y); layout.DragTo(record.X, record.Y); layout.EndDrag();
                        Check((await workspace.CommitLayoutAsync(layout)).Succeeded, "OLE 夹具只移动隔离记录并避开用户 Folder");
                    }
                    Check(workspace.Snapshot.Folders.All(f => placementRecords.Any(p => p.Id == f.Folder.Id
                        && p.X == f.Folder.X && p.Y == f.Folder.Y)), "OLE 两条实际锚点精确符合独立展开空间预置");
                    foreach (var item in workspace.Snapshot.Folders.ToArray())
                    {
                        var style = workspace.BeginAppearance(item.Folder.Id)!;
                        style.SetFrosted(frosted); style.SetOpacity(0);
                        style.SetFrostedStrength(item.Folder.Id == placementRecords[0].Id ? 0 : 100);
                        Check((await workspace.ApplyAppearanceAsync(style)).Succeeded, "OLE 验收保存完全透明样式");
                    }
                }
                if (tile)
                    foreach (var folder in workspace.Snapshot.Folders.ToArray())
                        Check((await workspace.SetContentViewAsync(folder.Folder.Id, ContentView.Tile, 32, folder.Folder.SortKey, folder.Folder.SortDescending)).Succeeded,
                            "真实OLE夹具使用平铺视图");
                var capability = true;
                runtime = new Runtime(workspace, frostedCapability: frosted ? () => capability : null);
                var first = runtime.Headers.Values.First();
                var second = runtime.Headers.Values.Last();
                await first.ToggleAsync();
                await second.ToggleAsync();
                Check(first.Record.Expanded && second.Record.Expanded, "两个真实 OLE 展示部分均已展开");
                if (frosted)
                {
                    await DesktopCheckSession.WaitAsync(() => runtime.Headers.Values.All(h => h.FrostedVisible), "OLE 初始背景未就绪");
                    capability = false; runtime.RefreshFrostedEnvironment();
                    Check(runtime.Headers.Values.All(h => !h.FrostedVisible), "OLE 输入前受控能力暂停释放背景；真实系统设置另有验收");
                    capability = true; runtime.RefreshFrostedEnvironment();
                    await DesktopCheckSession.WaitAsync(() => runtime.Headers.Values.All(h => h.FrostedVisible), "OLE 恢复背景未就绪");
                    Check(first.Record.FrostedStrength == 0 && second.Record.FrostedStrength == 100,
                        "完全透明0%与100%独立恢复后再执行真实Explorer、Folder、桌面OLE移入移出");
                }
                var firstPath = workspace.Snapshot.Folders.First().ActualPath;
                var secondPath = workspace.Snapshot.Folders.Last().ActualPath;
                Check(runtime.DesktopAvailable, "真实桌面宿主可用");
                Directory.CreateDirectory(explorerPath);
                var incomingNames = new[] { "任意类型.xyz", "真实快捷方式.lnk", "普通子文件夹" };
                File.WriteAllBytes(Path.Combine(explorerPath, incomingNames[0]), [0, 42, 255]);
                MakeShortcut(Path.Combine(explorerPath, incomingNames[1]), fixture);
                var incomingShortcutBytes = File.ReadAllBytes(Path.Combine(explorerPath, incomingNames[1]));
                var shortcutTarget = Path.Combine(fixture, "快捷方式目标.txt");
                var shortcutTargetBytes = File.ReadAllBytes(shortcutTarget);
                void CheckShortcutMove(string source, string destination, byte[] expected, string stage)
                {
                    Check(!File.Exists(source) && File.ReadAllBytes(destination).SequenceEqual(expected)
                        && File.ReadAllBytes(shortcutTarget).SequenceEqual(shortcutTargetBytes), stage + "：原 .lnk 字节完整、源消失，指向目标字节保持原位");
                    File.AppendAllText(log, $"快捷方式实查：{source} → {destination}；SHA256={Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(expected))}\n");
                }
                Directory.CreateDirectory(Path.Combine(explorerPath, incomingNames[2]));
                File.WriteAllText(Path.Combine(explorerPath, incomingNames[2], "内容.txt"), "普通子目录内容");
                using var process = Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { explorerPath }, UseShellExecute = false });
                await WaitUntil(() => (explorer = ExplorerWindow(explorerPath)) != IntPtr.Zero);
                var screen = WindowsDesktop.Displays().First();
                WindowsDesktop.SetWindowPos(explorer, IntPtr.Zero, screen.X + screen.Width / 2, screen.Y + 80, screen.Width / 2 - 30, screen.Height - 150, 0x40);
                SetForegroundWindow(explorer);
                await Task.Delay(900);
                if (nativeFailures)
                {
                    var otherHost = second.Host;
                    foreach (var points in new[] { NativeFolderFailure.BeforeCreate, NativeFolderFailure.AfterWindow,
                        NativeFolderFailure.AfterSource, NativeFolderFailure.AttachForeground, NativeFolderFailure.OleInitialize,
                        NativeFolderFailure.RegisterDrop, NativeFolderFailure.PositionBackground, NativeFolderFailure.PositionForeground }
                        .Select(p => new[] { p })
                        .Append([NativeFolderFailure.PositionForeground, NativeFolderFailure.PositionFallback])
                        .Append([NativeFolderFailure.AttachExplorer, NativeFolderFailure.DetachForeground])
                        .Append([NativeFolderFailure.OleInitialize, NativeFolderFailure.AttachExplorer, NativeFolderFailure.DetachForeground])
                        .Append([NativeFolderFailure.RegisterDrop, NativeFolderFailure.AttachExplorer, NativeFolderFailure.DetachForeground]))
                    {
                        var name = "原生失败-" + string.Join("-", points) + ".bin";
                        var entry = workspace.Snapshot.Folders.First(f => f.Folder.Id == first.FolderId);
                        var geometry = FolderGeometry.For(entry.Folder, entry.DisplayScale);
                        var display = new NativeFolderDisplay(geometry.X, geometry.Y, geometry.Width, geometry.Height,
                            entry.DisplayScale, true, true, entry.Folder.FrostedStrength, true);
                        var retained = points.Contains(NativeFolderFailure.DetachForeground);
                        if (retained && points.Length > 2) first.NativeHost.Display(display with { Frosted = false });
                        using (var failure = NativeFolderFailures.Inject(first.NativeHost, points))
                        {
                            first.NativeHost.Display(retained && points.Length == 2 ? display with { EffectsAllowed = false } : display,
                                retained && points.Length > 2 ? NativeFolderRefresh.Geometry : NativeFolderRefresh.Recreate);
                            Check(failure.Hits >= points.Length && first.NativeHost.ForegroundValid && !first.FrostedVisible,
                                name + "：真实 OLE 输入前先触发指定失败与安全降级");
                            if (retained) Check(first.NativeHost.Retained && WindowsDesktop.Attached(first.Handle, first.NativeHost.Background),
                                name + "：前景真实仍挂接在安全保留背景上");
                        }
                        runtime.RefreshFrostedEnvironment();
                        await DesktopCheckSession.WaitAsync(() => first.FrostedVisible, "指定原生失败解除后 OLE 背景未恢复");
                        Check(second.Host == otherHost && second.FrostedVisible, name + "：其他 Folder 背景和共享源未受影响");
                        File.WriteAllBytes(Path.Combine(explorerPath, name), [11, 0, 42, 255]);
                        SHChangeNotify(0x2, 0x0005, Path.Combine(explorerPath, name), IntPtr.Zero);
                        AutomationElement? source = null;
                        await WaitUntil(() => (source = ShellItem(explorer, name)) != null);
                        SelectShellItems(explorerPath, [name]);
                        var target = await DesktopCheckSession.InputPointAsync(runtime, first, first.HeaderInput, new Point(120, 18));
                        Check(first.OwnsInputWindow(WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)target.X, Y = (int)target.Y })),
                            name + "：真实 OLE 投递目标命中恢复后的透明背景 HWND");
                        await PhysicalDrag(Center(source!.Current.BoundingRectangle), target);
                        await WaitUntil(() => File.Exists(Path.Combine(firstPath, name)) && runtime.ActiveMove == null);
                        CloseResults();
                        Check(!File.Exists(Path.Combine(explorerPath, name)) && File.ReadAllBytes(Path.Combine(firstPath, name)).SequenceEqual(new byte[] { 11, 0, 42, 255 }),
                            name + "：故障恢复后真实 Explorer OLE 移入成功、源消失且字节一致");
                        File.Delete(Path.Combine(firstPath, name));
                        await workspace.RefreshAsync(WindowsDesktop.Displays()); runtime.Render();
                    }
                }
                SelectShellItems(explorerPath, incomingNames);
                var incoming = ShellItem(explorer, incomingNames[0]);
                Check(incoming != null, "资源管理器实际多选项目可定位");
                var dropPoint = HeaderCenter(first);
                Check(first.OwnsInputWindow(WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)dropPoint.X, Y = (int)dropPoint.Y })), "拖入目标未被其他窗口遮挡");
                await PhysicalDrag(Center(incoming!.Current.BoundingRectangle), HeaderCenter(first));
                await WaitUntil(() => Directory.Exists(Path.Combine(firstPath, incomingNames[2])) && runtime.ActiveMove == null);
                CloseResults();
                Check(!File.Exists(Path.Combine(explorerPath, incomingNames[0])) && !File.Exists(Path.Combine(explorerPath, incomingNames[1])) && !Directory.Exists(Path.Combine(explorerPath, incomingNames[2])), "Explorer 多选拖入后全部源消失");
                Check(File.ReadAllBytes(Path.Combine(firstPath, incomingNames[0])).SequenceEqual(new byte[] { 0, 42, 255 }) && File.ReadAllText(Path.Combine(firstPath, incomingNames[2], "内容.txt")) == "普通子目录内容", "Explorer 拖入文件及子目录字节一致");
                Check(File.Exists(Path.Combine(fixture, "快捷方式目标.txt")), "只移动真实 .lnk，指向目标未移动");
                CheckShortcutMove(Path.Combine(explorerPath, incomingNames[1]), Path.Combine(firstPath, incomingNames[1]), incomingShortcutBytes, "Explorer 移入 Folder");
                Check(workspace.Snapshot.Folders.First().FileCount == 2 && workspace.Snapshot.Folders.Count == 2, "拖入更新计数，子文件夹不转换为 Folder");

                await DragFolderItems(first, incomingNames, HeaderCenter(second));
                await WaitUntil(() => workspace.Snapshot.Folders.Last().FileCount == 2 && runtime.ActiveMove == null);
                CloseResults();
                Check(!File.Exists(Path.Combine(firstPath, incomingNames[0])) && File.Exists(Path.Combine(secondPath, incomingNames[0])), "Folder 间真实多选仅移动一次");
                CheckShortcutMove(Path.Combine(firstPath, incomingNames[1]), Path.Combine(secondPath, incomingNames[1]), incomingShortcutBytes, "Folder 间移动");
                SetForegroundWindow(explorer);
                var explorerBlank = ExplorerBackground(explorer);
                // 前台切换异步完成；先确认实际命中 Explorer，再核对目标解析。
                await WaitUntil(() =>
                {
                    var hit = WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)explorerBlank.X, Y = (int)explorerBlank.Y });
                    return hit == explorer || WindowsDesktop.IsChild(explorer, hit);
                });
                SetCursorPos((int)explorerBlank.X, (int)explorerBlank.Y);
                var detected = FileDrag.TargetAtCursor();
                Check(detected?.Path == explorerPath, "鼠标所指 Explorer 内容区识别实际目标目录");
                await DragFolderItems(second, incomingNames, explorerBlank);
                await WaitUntil(() => File.Exists(Path.Combine(explorerPath, incomingNames[0])) && runtime.ActiveMove == null);
                CloseResults();
                Check(workspace.Snapshot.Folders.Last().Entries.Count == 0 && File.ReadAllBytes(Path.Combine(explorerPath, incomingNames[0])).SequenceEqual(new byte[] { 0, 42, 255 }), "拖出 Explorer 明确目标，真实字节与源消失一致");
                CheckShortcutMove(Path.Combine(secondPath, incomingNames[1]), Path.Combine(explorerPath, incomingNames[1]), incomingShortcutBytes, "Folder 移出 Explorer");

                // 桌面夹具均有随机前缀，不选择或改动其他桌面内容。
                var desktopFixture = Path.Combine(fixture, "桌面夹具源"); Directory.CreateDirectory(desktopFixture);
                File.WriteAllBytes(Path.Combine(desktopFixture, desktopNames[0]), [7, 0, 255]);
                MakeShortcut(Path.Combine(desktopFixture, desktopNames[1]), fixture);
                var desktopShortcutBytes = File.ReadAllBytes(Path.Combine(desktopFixture, desktopNames[1]));
                Directory.CreateDirectory(Path.Combine(desktopFixture, desktopNames[2]));
                File.WriteAllText(Path.Combine(desktopFixture, desktopNames[2], "内容.txt"), "桌面子目录");
                ShowWindow(explorer, 6);
                await Task.Delay(1200);
                // 把夹具 Folder 放到右侧，避免遮挡 Windows 自动安排在左侧的桌面源图标。
                await PositionFolder(first, screen.X + screen.Width - 320, screen.Y + screen.Height - 340);
                await PositionFolder(second, screen.X + screen.Width - 320, screen.Y + 20);
                // 只安排本次真实移到桌面的随机夹具，避开用户 Folder 遮挡的默认左列。
                var desktopSetup = await workspace.MoveAsync(desktopNames.Select(name => Path.Combine(desktopFixture, name)).ToArray(), MoveTarget.Desktop);
                Check(desktopSetup.Items.All(item => item.Outcome == Outcome.Success), "真实建立桌面拖入夹具");
                CheckShortcutMove(Path.Combine(desktopFixture, desktopNames[1]), Path.Combine(desktop, desktopNames[1]), desktopShortcutBytes, "建立桌面夹具");
                var desktopPoint = DesktopBackground();
                Check(await DesktopIconPlacement.PlaceAsync(desktopSetup, new WindowsDesktop.POINT { X = (int)desktopPoint.X, Y = (int)desktopPoint.Y }) == null,
                    "只将随机桌面夹具安排到可见空白区域，不移动用户 Folder 或图标");
                await Task.Delay(700);
                var desktopView = AutomationElement.FromHandle(WindowsDesktop.Host());
                AutomationElement? desktopItem = null;
                foreach (var name in desktopNames)
                {
                    AutomationElement? item = null;
                    await WaitUntil(() => (item = FindItem(desktopView, name, Path.GetFileNameWithoutExtension(name))) != null);
                    Check(item != null, "实际桌面夹具可定位：" + name);
                    var selection = (SelectionItemPattern)item!.GetCurrentPattern(SelectionItemPattern.Pattern);
                    if (desktopItem == null) { selection.Select(); desktopItem = item; } else selection.AddToSelection();
                }
                var desktopStart = Center(desktopItem!.Current.BoundingRectangle);
                var sourceWindow = WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)desktopStart.X, Y = (int)desktopStart.Y });
                var sourceClass = new System.Text.StringBuilder(128); GetClassName(sourceWindow, sourceClass, sourceClass.Capacity);
                Check(sourceClass.ToString() == "SysListView32", "真实桌面源图标命中 Explorer 桌面，不被任何 Folder 遮挡");
                await PhysicalDrag(desktopStart, HeaderCenter(first));
                await WaitUntil(() => workspace.Snapshot.Folders.First().FileCount == 2 && runtime.ActiveMove == null);
                CloseResults();
                Check(desktopNames.All(name => !File.Exists(Path.Combine(desktop, name)) && !Directory.Exists(Path.Combine(desktop, name))), "实际桌面文件快捷方式子目录多选拖入");
                CheckShortcutMove(Path.Combine(desktop, desktopNames[1]), Path.Combine(firstPath, desktopNames[1]), desktopShortcutBytes, "桌面移入 Folder");
                var blank = DesktopBackground();
                var recorded = runtime.Feedback.Entries.Count;
                await DragFolderItems(first, desktopNames, blank);
                await WaitUntil(() => File.Exists(Path.Combine(desktop, desktopNames[0])) && runtime.ActiveMove == null);
                CloseResults();
                Check(File.ReadAllBytes(Path.Combine(desktop, desktopNames[0])).SequenceEqual(new byte[] { 7, 0, 255 }) && File.ReadAllText(Path.Combine(desktop, desktopNames[2], "内容.txt")) == "桌面子目录", "多选拖出至 Windows 实际桌面，字节一致");
                CheckShortcutMove(Path.Combine(firstPath, desktopNames[1]), Path.Combine(desktop, desktopNames[1]), desktopShortcutBytes, "Folder 移出桌面");
                Check(workspace.Snapshot.Folders.First().Entries.Count == 0, "桌面移出同步源展示与计数");
                Check(desktop == Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "桌面目录由 Windows 获取，兼容重定向");
                Check(runtime.Feedback.Entries.Count == recorded + 1, "桌面定位随同批移动仅记录一次结果");
                await Task.Delay(1000);
                var firstMovedName = Path.GetFileName(runtime.LastMoveResult!.Items.First(item => item.Outcome == Outcome.Success).ActualPath!);
                var placed = FindItem(desktopView, firstMovedName, Path.GetFileNameWithoutExtension(firstMovedName));
                File.AppendAllText(log, $"落点检查：鼠标 {blank}；首个图标 {placed?.Current.BoundingRectangle}\n");
                Check(placed != null && Math.Abs(Center(placed.Current.BoundingRectangle).X - blank.X) < 180
                    && Math.Abs(Center(placed.Current.BoundingRectangle).Y - blank.Y) < 180,
                    "移出后的首个桌面图标位于鼠标释放位置附近，而不是最左空位");
                var bounds = desktopNames.Select(name => FindItem(desktopView, name, Path.GetFileNameWithoutExtension(name))!.Current.BoundingRectangle).ToArray();
                Check(bounds.All(rectangle => Math.Abs(Center(rectangle).X - blank.X) < 250 && Math.Abs(Center(rectangle).Y - blank.Y) < 500)
                    && bounds.Select(Center).Distinct().Count() == desktopNames.Length, "多选移出在落点附近分开放置，不重叠、不留在左侧");
                Check((await workspace.MoveAsync([Path.Combine(desktop, desktopNames[0])], MoveTarget.Folder(first.FolderId))).Items.Single().Outcome == Outcome.Success,
                    "建立单项落点夹具，真实文件重新移入");
                runtime.Render();
                var singlePoint = DesktopBackground(blank);
                await DragFolderItems(first, [desktopNames[0]], singlePoint);
                await WaitUntil(() => runtime.ActiveMove == null && File.Exists(Path.Combine(desktop, desktopNames[0])));
                await Task.Delay(750);
                var single = FindItem(desktopView, desktopNames[0], Path.GetFileNameWithoutExtension(desktopNames[0]))!;
                File.AppendAllText(log, $"单项落点检查：鼠标 {singlePoint}；图标 {single.Current.BoundingRectangle}\n");
                Check(Math.Abs(Center(single.Current.BoundingRectangle).X - singlePoint.X) < 180
                    && Math.Abs(Center(single.Current.BoundingRectangle).Y - singlePoint.Y) < 180, "单项移出跟随新的鼠标落点");
                SHChangeNotify(0x1000, 5, desktop, IntPtr.Zero);
                await Task.Delay(1500);
                single = FindItem(desktopView, desktopNames[0], Path.GetFileNameWithoutExtension(desktopNames[0]))!;
                Check(Math.Abs(Center(single.Current.BoundingRectangle).X - singlePoint.X) < 180
                    && Math.Abs(Center(single.Current.BoundingRectangle).Y - singlePoint.Y) < 180, "后续 Shell 目录更新仍保持鼠标落点");

                var conflictNames = new[] { "先完成.txt", "保留两份.txt", "跳过.lnk", "取消目录", "后续.txt" };
                foreach (var name in conflictNames.Where(name => name != "取消目录")) File.WriteAllText(Path.Combine(firstPath, name), "源内容");
                Directory.CreateDirectory(Path.Combine(firstPath, "取消目录"));
                File.WriteAllText(Path.Combine(secondPath, "保留两份.txt"), "目标原内容");
                File.WriteAllText(Path.Combine(secondPath, "跳过.lnk"), "目标原快捷方式内容");
                Directory.CreateDirectory(Path.Combine(secondPath, "取消目录"));
                await workspace.RefreshAsync(WindowsDesktop.Displays());
                // 新版按可见顺序操作多选，先设置确定的手动顺序以验收完成后再取消。
                foreach (var name in conflictNames)
                    Check((await workspace.ReorderContentsAsync(first.FolderId, [Path.Combine(firstPath, name)], null)).Succeeded, "冲突夹具设置明确手动顺序");
                Check(workspace.Snapshot.Folders.First().Entries.Select(entry => entry.Name).SequenceEqual(conflictNames), "先完成、保留两份、跳过、取消与后续的可见顺序");
                runtime.Render();
                var commands = new System.Collections.Generic.Queue<int>([6, 7, 2]);
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
                var clicked = 0;
                timer.Tick += (_, _) =>
                {
                    var conflictWindow = FindWindow(null, "同名冲突");
                    if (conflictWindow == IntPtr.Zero || commands.Count == 0) return;
                    var command = commands.Dequeue();
                    WindowsDesktop.PostMessage(conflictWindow, 0x111, new IntPtr(command), IntPtr.Zero);
                    clicked++;
                };
                timer.Start();
                try
                {
                    // 当前可见顺序是批量操作次序，先完成项须先于冲突项。
                    await DragFolderItems(first, conflictNames, HeaderCenter(second));
                    await WaitUntil(() => runtime.ActiveMove == null && runtime.LastMoveResult?.Items.Count == 5);
                }
                finally { timer.Stop(); }
                var conflictResult = runtime.LastMoveResult!;
                Check(!app.Windows.OfType<MoveDialog>().Any(), "批次完成后进度自动关闭，详情在设置保留");
                Check(clicked == 3 && conflictResult.Items.Select(item => item.Outcome).SequenceEqual(new[] { Outcome.Success, Outcome.Success, Outcome.Skipped, Outcome.Cancelled, Outcome.Cancelled }), "真实冲突对话框保留两份跳过取消及逐项结果");
                Check(File.ReadAllText(Path.Combine(secondPath, "保留两份.txt")) == "目标原内容" && File.ReadAllText(Path.Combine(secondPath, "保留两份 (2).txt")) == "源内容", "真实拖放编号不覆盖原内容");
                Check(File.Exists(Path.Combine(firstPath, "跳过.lnk")) && File.Exists(Path.Combine(firstPath, "后续.txt")) && !File.Exists(Path.Combine(firstPath, "先完成.txt")), "取消保留已完成及后续未移动项目");
                CloseResults();
                await DragFolderItems(first, ["后续.txt"], HeaderCenter(second), escape: true);
                await WaitUntil(() => runtime.ActiveMove == null && runtime.LastMoveResult?.Items.Count == 1);
                Check(runtime.LastMoveResult!.Items.Single().Outcome == Outcome.Cancelled && File.Exists(Path.Combine(firstPath, "后续.txt")), "原生拖出 Esc 取消不凭效果标志删除源");
                CloseResults();

                var denied = new DirectoryInfo(Path.Combine(fixture, "拒绝写入"));
                denied.Create();
                var permissions = denied.GetAccessControl();
                var originalPermissions = denied.GetAccessControl();
                var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles | FileSystemRights.CreateDirectories, AccessControlType.Deny);
                permissions.AddAccessRule(rule);
                denied.SetAccessControl(permissions);
                try
                {
                    var deniedResult = await workspace.MoveAsync([Path.Combine(firstPath, "后续.txt")], MoveTarget.Directory(denied.FullName));
                    Check(deniedResult.Items.Single().Outcome == Outcome.Failed && File.ReadAllText(Path.Combine(firstPath, "后续.txt")) == "源内容", "真实 ACL 权限不足逐项失败并保留源字节");
                }
                finally { permissions.SetSecurityDescriptorBinaryForm(originalPermissions.GetSecurityDescriptorBinaryForm(), AccessControlSections.Access); denied.SetAccessControl(permissions); }
                await NotesImageChecks.VerifyOverlayDropsAsync(session, runtime, first, Check);
                exit = 0;
            }
            catch (Exception e)
            {
                File.AppendAllText(log, "失败：" + e + "\n");
                foreach (var window in app.Windows.OfType<MoveDialog>())
                    if (window.Result != null) foreach (var item in window.Result.Items) File.AppendAllText(log, $"实际移动结果：{item.SourcePath} {item.Outcome} {item.Message}\n");
                var bounds = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
                using var bitmap = new System.Drawing.Bitmap(bounds.Width, bounds.Height);
                using var graphics = System.Drawing.Graphics.FromImage(bitmap);
                graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size);
                bitmap.Save(Path.Combine(evidence, "07-会话失败.png"));
            }
            finally
            {
                try
                {
                    if (explorer != IntPtr.Zero) WindowsDesktop.PostMessage(explorer, 0x10, IntPtr.Zero, IntPtr.Zero);
                    CloseResults(); runtime?.Dispose(); DesktopVisibility(false);
                    await session.RestoreAsync(); File.AppendAllText(log, "最终恢复：隔离Explorer、Runtime、鼠标和桌面可见性已恢复。\n");
                }
                catch (Exception error) { exit = 1; File.AppendAllText(log, "恢复失败：" + error + "\n"); }
                finally { app.Shutdown(); }
            }
        };
        try { app.Run(); }
        finally
        {
            foreach (var name in desktopNames)
            {
                var path = Path.GetFullPath(Path.Combine(desktop, name));
                if (!string.Equals(Path.GetDirectoryName(path), Path.TrimEndingDirectorySeparator(Path.GetFullPath(desktop)), StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(path).StartsWith(prefix, StringComparison.Ordinal)) throw new IOException("拒绝清理非夹具桌面内容。");
                if (File.Exists(path)) File.Delete(path);
                if (Directory.Exists(path)) Directory.Delete(path, true);
            }
            var full = Path.GetFullPath(fixture);
            if (!full.StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(full).StartsWith("Kage-file-move-", StringComparison.Ordinal)) throw new IOException("拒绝清理隔离目录外内容。");
            Directory.Delete(full, true);
        }
        return exit;

        void Check(bool condition, string description) { if (!condition) throw new Exception(description); File.AppendAllText(log, "通过：" + description + "\n"); }
        void CloseResults() { foreach (var window in app.Windows.OfType<MoveDialog>().ToArray()) if (window.Result != null) window.Close(); }
        async Task DragFolderItems(FolderHeader header, string[] names, Point destination, bool escape = false)
        {
            await header.Contents.IconsLoaded;
            header.UpdateLayout();
            var items = header.Contents.Items;
            var selected = items.Items.Cast<ListBoxItem>().Single(item => Path.GetFileName((string)item.Tag) == names[0]);
            var image = (Image)((Grid)selected.Content).Children[0];
            image.BringIntoView();
            var start = await DesktopCheckSession.InputPointAsync(runtime!, header, image,
                new Point(image.ActualWidth / 2, image.ActualHeight / 2));
            // 先等待真实窗口与滚动稳定，再建立本次拖动的选择归属。
            // 等待期间排队的外部前台通知不能清除随后新建的选择。
            runtime!.Selection.Claim(header.Contents);
            items.SelectedItems.Clear();
            foreach (var name in names)
                items.Items.Cast<ListBoxItem>().Single(item => Path.GetFileName((string)item.Tag) == name).IsSelected = true;
            Check(items.SelectedItems.Count == names.Length, "正式展示部分实际多选集合");
            File.AppendAllText(log, $"OLE 真实源图像 {start}，目标 {destination}，选中 {names.Length} 项。\n");
            await PhysicalDrag(start, destination, escape);
        }
        async Task PositionFolder(FolderHeader header, int x, int y)
        {
            var edit = runtime!.BeginInteraction(header.FolderId)!;
            edit.BeginDrag(header.Record.X, header.Record.Y);
            edit.DragTo(header.Record.X, y);
            edit.DragTo(x, y);
            runtime.Preview(edit);
            await runtime.CommitInteractionAsync(edit);
        }
    }

    private static Point HeaderCenter(FolderHeader header) { header.TryGetVisibleBounds(out var rectangle); return new(rectangle.Left + 70, rectangle.Top + 24); }
    private static Point Center(Rect rectangle) => new(rectangle.Left + rectangle.Width / 2, rectangle.Top + rectangle.Height / 2);
    private static AutomationElement? FindItem(AutomationElement root, params string[] names) => root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem)).Cast<AutomationElement>().FirstOrDefault(item => names.Contains(item.Current.Name));
    private static AutomationElement? ShellItem(IntPtr window, string name) => FindItem(AutomationElement.FromHandle(window), name, Path.GetFileNameWithoutExtension(name));
    internal static Point ExplorerBackground(IntPtr window)
    {
        var list = AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.List));
        if (list == null) throw new Exception("Explorer 内容视图未找到。");
        var rectangle = list.Current.BoundingRectangle;
        return new(rectangle.Right - 40, rectangle.Bottom - 40);
    }
    internal static Point DesktopBackground(Point? previous = null)
    {
        var area = WindowsDesktop.Displays().First();
        for (var y = area.Y + area.Height / 2; y < area.Y + area.Height - 150; y += 100)
        for (var x = area.X + area.Width / 2; x < area.X + area.Width - 300; x += 100)
        {
            if (previous is { } old && Math.Abs(old.X - x) < 250 && Math.Abs(old.Y - y) < 250) continue;
            var hit = WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = x, Y = y });
            var className = new System.Text.StringBuilder(128);
            GetClassName(hit, className, className.Capacity);
            if (className.ToString() != "SysListView32") continue;
            SetCursorPos(x, y);
            if (FileDrag.TargetAtCursor()?.IsDesktop == true) return new(x, y);
        }
        throw new Exception("未找到桌面空白位置。");
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int count);
    internal static async Task PhysicalDrag(Point source, Point destination, bool escape = false)
    {
        SetCursorPos((int)source.X, (int)source.Y);
        mouse_event(2, 0, 0, 0, UIntPtr.Zero);
        var input = Task.Run(async () =>
        {
            await Task.Delay(250);
            for (var step = 1; step <= 18; step++)
            {
                SetCursorPos((int)(source.X + (destination.X - source.X) * step / 18), (int)(source.Y + (destination.Y - source.Y) * step / 18));
                await Task.Delay(45);
            }
            if (escape)
            {
                WindowsDesktop.keybd_event(0x1B, 0, 0, UIntPtr.Zero);
                await Task.Delay(80);
                WindowsDesktop.keybd_event(0x1B, 0, 2, UIntPtr.Zero);
            }
            mouse_event(4, 0, 0, 0, UIntPtr.Zero);
        });
        await input;
        await Task.Delay(250);
    }
    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(18);
        while (DateTime.UtcNow < deadline) { if (condition()) return; await Task.Delay(100); }
        throw new TimeoutException("真实拖放未在时限内完成。");
    }
    internal static IntPtr ExplorerWindow(string path) => WithExplorer(path, browser => new IntPtr((long)browser.HWND));
    internal static void SelectShellItems(string path, string[] names) => WithExplorer(path, browser =>
    {
        dynamic document = browser.Document;
        dynamic folder = document.Folder;
        try
        {
            for (var i = 0; i < names.Length; i++)
            {
                dynamic item = folder.ParseName(names[i]);
                try { document.SelectItem(item, i == 0 ? 29 : 9); }
                finally { Marshal.FinalReleaseComObject(item); }
            }
        }
        finally { Marshal.FinalReleaseComObject(folder); Marshal.FinalReleaseComObject(document); }
        return IntPtr.Zero;
    });
    private static IntPtr WithExplorer(string path, Func<dynamic, IntPtr> action)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        dynamic windows = shell.Windows();
        try
        {
            for (var i = 0; i < (int)windows.Count; i++)
            {
                dynamic browser = windows.Item(i);
                if (browser == null) continue;
                try { string location = browser.LocationURL; if (Uri.TryCreate(location, UriKind.Absolute, out var uri) && uri.IsFile && string.Equals(Path.GetFullPath(uri.LocalPath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)) return action(browser); }
                finally { Marshal.FinalReleaseComObject(browser); }
            }
        }
        finally { Marshal.FinalReleaseComObject(windows); Marshal.FinalReleaseComObject(shell); }
        return IntPtr.Zero;
    }
    private static void MakeShortcut(string path, string fixture)
    {
        var target = Path.Combine(fixture, "快捷方式目标.txt");
        File.WriteAllText(target, "指向文件保持原位");
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic shortcut = shell.CreateShortcut(path);
        try { shortcut.TargetPath = target; shortcut.Save(); }
        finally { Marshal.FinalReleaseComObject(shortcut); Marshal.FinalReleaseComObject(shell); }
    }
    internal static void DesktopVisibility(bool minimize)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        try { if (minimize) shell.MinimizeAll(); else shell.UndoMinimizeAll(); }
        finally { Marshal.FinalReleaseComObject(shell); }
    }
    private sealed class NoStartup : IStartupRegistration
    {
        public string LaunchCommand => "隔离移动检查不注册自启";
        public string? ReadCommand() => null;
        public void WriteCommand(string? command) => throw new InvalidOperationException("不允许检查修改自启。");
    }
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? className, string? title);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern void SHChangeNotify(uint eventId, uint flags, string path, IntPtr other);
}
