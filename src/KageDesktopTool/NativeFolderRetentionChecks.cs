using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using Kage.Workspace;

namespace Kage.Desktop;

// 双脱离失败仍使用真实前景、父关系与系统资源，通过生产宿主 seam 验收。
internal static class NativeFolderRetentionChecks
{
    internal static int Run()
    {
        using var session = new DesktopCheckSession("native-host-retention");
        var log = Path.Combine(DesktopCheckSession.EvidenceFor("folder-native-host"), "03-retention.txt");
        File.WriteAllText(log, "双脱离失败的前景保护、恢复与终结\n");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null; NativeFolderFailures.Scope? failure = null; var exit = 1;
        session.Defer(() => runtime?.Dispose());
        session.Defer(() => failure?.Dispose());
        session.Defer(() => WindowsDesktop.keybd_event(0x1b, 0, 2, UIntPtr.Zero));
        session.Defer(() => { ReleaseCapture(); mouse_event(4, 0, 0, 0, UIntPtr.Zero); });
        app.Startup += async (_, _) =>
        {
            try
            {
                var displays = WindowsDesktop.Displays(); var area = displays.OrderByDescending(a => a.Width * a.Height).First();
                var root = Path.Combine(session.DirectoryPath, "内容"); Directory.CreateDirectory(root);
                var records = DesktopCheckSession.PlaceRecords([
                    new FolderRecord(Guid.NewGuid(), "安全保留", HeaderWidth: 300, BodyHeight: 180, Expanded: true, Opacity: 0, Frosted: true),
                    new FolderRecord(Guid.NewGuid(), "独立对照", HeaderWidth: 300, BodyHeight: 180, Expanded: true, Opacity: 0, Frosted: true)
                ], area, new Rect(area.X, area.Y, 0, 0));
                foreach (var record in records)
                {
                    var path = Path.Combine(root, record.Name); Directory.CreateDirectory(path);
                    File.WriteAllText(Path.Combine(path, ".kage-folder-id"), record.Id.ToString("N"));
                }
                var disk = new JsonWorkspaceStore(Path.Combine(session.DirectoryPath, "状态"));
                disk.Save(new WorkspaceState { Root = root, Folders = records });
                var shell = new WindowsFolderShell();
                var workspace = new DesktopWorkspace(disk, new NoStartup(), shell); await workspace.InitializeAsync(displays);
                session.ShowDesktop(); runtime = new Runtime(workspace);
                await DesktopCheckSession.WaitAsync(() => runtime.Headers.Values.All(h => h.FrostedVisible), "初始真实背景未就绪");
                var header = runtime.Headers[records[0].Id]; var other = runtime.Headers[records[1].Id];
                var native = header.NativeHost; var old = native.Host; var foreground = header.Handle; var otherHost = other.Host;
                var item = workspace.Snapshot.Folders.First(); var bounds = FolderGeometry.For(item.Folder, item.DisplayScale);
                var intent = new NativeFolderDisplay(bounds.X, bounds.Y, bounds.Width, bounds.Height, item.DisplayScale, true, true, 50, true);
                failure = NativeFolderFailures.Inject(native, NativeFolderFailure.AttachExplorer, NativeFolderFailure.DetachForeground);
                native.Display(intent with { EffectsAllowed = false });
                Require(failure.Hits >= 2 && WindowsDesktop.IsWindow(old) && WindowsDesktop.IsWindow(foreground)
                    && WindowsDesktop.GetParent(foreground) == old,
                    "两个脱离步骤均拒绝后，真实有效前景仍由唯一旧背景承载，背景没有被销毁");
                Require(!WindowsDesktop.IsWindowVisible(old) && !WindowsDesktop.IsWindowVisible(foreground)
                    && !native.Attached && native.Host == IntPtr.Zero && !native.OwnsInputWindow(old) && !native.OwnsInputWindow(foreground),
                    "保留状态区分实际父关系与可用挂接，两窗隐藏且不接收输入");
                for (var i = 0; i < 20; i++) native.Display(intent, i % 2 == 0 ? NativeFolderRefresh.Geometry : NativeFolderRefresh.Retry);
                Require(WindowsDesktop.GetParent(foreground) == old && WindowsDesktop.IsWindow(old)
                    && other.Host == otherHost && other.FrostedVisible, "重复几何和环境机会不替换保留背景，也不影响其他 Folder");
                failure.Dispose(); failure = null;
                native.Display(intent, NativeFolderRefresh.Retry);
                Require(!WindowsDesktop.IsWindow(old) && native.FrostedAttached && WindowsDesktop.GetParent(foreground) == native.Host,
                    "故障解除后经既有重试释放旧背景并恢复真实挂接");
                foreach (var point in new[] { NativeFolderFailure.OleInitialize, NativeFolderFailure.RegisterDrop })
                {
                    native.Display(intent with { Frosted = false });
                    failure = NativeFolderFailures.Inject(native, point, NativeFolderFailure.AttachExplorer, NativeFolderFailure.DetachForeground);
                    native.Display(intent);
                    var candidate = native.Background;
                    Require(candidate != IntPtr.Zero && native.Retained && native.ForegroundValid && native.ActualParent == candidate
                        && !WindowsDesktop.IsWindowVisible(candidate), point + "：已承载前景的失败候选遵守唯一安全保留");
                    failure.Dispose(); failure = null; native.Display(intent, NativeFolderRefresh.Retry);
                    Require(!WindowsDesktop.IsWindow(candidate) && native.FrostedAttached && other.Host == otherHost,
                        point + "：解除故障只释放候选自己的登记与共享引用，其他实例继续可用");
                }
                var retainedPoint = await DesktopCheckSession.InputPointAsync(runtime, header, header.HeaderDivider, new Point(20, 1));
                var retainedFeedback = runtime.Feedback.Entries.Count(e => e.Title == "Folder 布局");
                var retainedOriginal = workspace.Snapshot.Folders.First().Folder;
                SetCursorPos((int)retainedPoint.X, (int)retainedPoint.Y); mouse_event(2, 0, 0, 0, UIntPtr.Zero);
                await DesktopCheckSession.WaitAsync(() => runtime.Interacting && native.OwnsInputWindow(GetCapture()), "单纯保留未获得真实背景捕获");
                SetCursorPos((int)retainedPoint.X, (int)retainedPoint.Y + 12); await Task.Delay(120);
                failure = NativeFolderFailures.Inject(native, NativeFolderFailure.AttachExplorer, NativeFolderFailure.DetachForeground);
                var retainedCaptureWindow = native.Background;
                native.Display(intent with { EffectsAllowed = false });
                File.AppendAllText(log, $"单纯保留捕获实查：背景={retainedCaptureWindow}，前景={foreground}，GetCapture={GetCapture()}\n");
                Require(GetCapture() != retainedCaptureWindow && GetCapture() != foreground,
                    "单纯隐藏保留后立即释放本Folder原生捕获，不等待销毁或鼠标松开");
                mouse_event(4, 0, 0, 0, UIntPtr.Zero);
                await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "单纯保留后的布局交互未结束");
                Require(runtime.Feedback.Entries.Count(e => e.Title == "Folder 布局") == retainedFeedback
                    && workspace.Snapshot.Folders.First().Folder == retainedOriginal,
                    "隐藏保留与实际ReleaseCapture取消整个预览，不提交布局");
                var otherExpanded = other.Record.Expanded;
                var otherPoint = await DesktopCheckSession.InputPointAsync(runtime, other, other.ExpandButton,
                    new Point(other.ExpandButton.ActualWidth / 2, other.ExpandButton.ActualHeight / 2));
                SetCursorPos((int)otherPoint.X, (int)otherPoint.Y); mouse_event(2, 0, 0, 0, UIntPtr.Zero); mouse_event(4, 0, 0, 0, UIntPtr.Zero);
                await DesktopCheckSession.WaitAsync(() => other.Record.Expanded != otherExpanded, "另一Folder被保留捕获阻塞了真实点击");
                otherPoint = await DesktopCheckSession.InputPointAsync(runtime, other, other.ExpandButton,
                    new Point(other.ExpandButton.ActualWidth / 2, other.ExpandButton.ActualHeight / 2));
                SetCursorPos((int)otherPoint.X, (int)otherPoint.Y); mouse_event(2, 0, 0, 0, UIntPtr.Zero); mouse_event(4, 0, 0, 0, UIntPtr.Zero);
                await DesktopCheckSession.WaitAsync(() => other.Record.Expanded == otherExpanded, "另一Folder真实点击未恢复原展开状态");
                Require(native.Retained && native.Background == retainedCaptureWindow, "保留期间其他Folder可以真实操作，唯一背景仍未替换");
                SetCapture(foreground);
                Require(GetCapture() == foreground, "真实SetCapture已将捕获赋给仍有效的隐藏前景");
                native.Display(intent, NativeFolderRefresh.Retry);
                Require(GetCapture() != foreground, "保留重试也释放借用前景的实际捕获");
                var foreignCapture = new System.Windows.Interop.WindowInteropHelper(runtime.Controller).Handle;
                SetCapture(foreignCapture);
                Require(GetCapture() == foreignCapture, "真实SetCapture已将捕获赋给Controller");
                native.Display(intent, NativeFolderRefresh.Retry);
                Require(GetCapture() == foreignCapture, "重复保留不释放Controller或其他Folder的实际捕获");
                ReleaseCapture();
                failure.Dispose(); failure = null; runtime.RefreshFrostedEnvironment();
                item = workspace.Snapshot.Folders.First(); bounds = FolderGeometry.For(item.Folder, item.DisplayScale);
                intent = intent with { X = bounds.X, Y = bounds.Y, Width = bounds.Width, Height = bounds.Height };
                Require(native.FrostedAttached && !WindowsDesktop.IsWindow(retainedCaptureWindow), "原Folder恢复后释放保留背景并重新可捕获");
                var capturePoint = await DesktopCheckSession.InputPointAsync(runtime, header, header.HeaderDivider, new Point(20, 1));
                var beforeClose = runtime.Feedback.Entries.Count(e => e.Title == "Folder 布局");
                var beforeCloseRecord = workspace.Snapshot.Folders.First().Folder;
                SetCursorPos((int)capturePoint.X, (int)capturePoint.Y); mouse_event(2, 0, 0, 0, UIntPtr.Zero);
                await DesktopCheckSession.WaitAsync(() => runtime.Interacting && native.OwnsInputWindow(GetCapture()), "关闭交错未获得真实透明分隔线捕获");
                SetCursorPos((int)capturePoint.X, (int)capturePoint.Y + 12); await Task.Delay(120);
                failure = NativeFolderFailures.Inject(native, NativeFolderFailure.AttachExplorer, NativeFolderFailure.DetachForeground);
                native.Display(intent with { EffectsAllowed = false });
                // 同一 STA 消息栈内关闭，排队的捕获取消尚未执行。
                header.Close(); mouse_event(4, 0, 0, 0, UIntPtr.Zero);
                failure.Dispose(); failure = null;
                await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "捕获已排队后同栈关闭，旧active交互仍残留");
                Require(runtime.Feedback.Entries.Count(e => e.Title == "Folder 布局") == beforeClose
                    && workspace.Snapshot.Folders.First().Folder == beforeCloseRecord,
                    "真实捕获结束排队后同栈关闭仍取消整个预览，不提交布局");
                runtime.Render(); header = runtime.Headers[records[0].Id]; native = header.NativeHost; foreground = header.Handle;
                item = workspace.Snapshot.Folders.First(); bounds = FolderGeometry.For(item.Folder, item.DisplayScale);
                intent = intent with { X = bounds.X, Y = bounds.Y, Width = bounds.Width, Height = bounds.Height };
                var obsoleteInteraction = await BeginAsync(header.FolderId);
                WindowsDesktop.keybd_event(0x1b, 0, 0, UIntPtr.Zero);
                await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "真实 Esc 未取消旧交互");
                WindowsDesktop.keybd_event(0x1b, 0, 2, UIntPtr.Zero);
                var currentInteraction = await BeginAsync(other.FolderId);
                var feedback = runtime.Feedback.Entries.Count(e => e.Title == "Folder 布局");
                await runtime.CommitInteractionAsync(obsoleteInteraction);
                Require(runtime.Interacting && runtime.Feedback.Entries.Count(e => e.Title == "Folder 布局") == feedback,
                    "旧会话的迟到提交不能清除或完成新的交互");
                await runtime.CommitInteractionAsync(currentInteraction);
                Require(!runtime.Interacting && runtime.Feedback.Entries.Count(e => e.Title == "Folder 布局") == feedback + 1,
                    "新会话仍能完成且只提交一次");
                var baseline = Resources();
                for (var cycle = 0; cycle < 30; cycle++)
                {
                    failure = NativeFolderFailures.Inject(native, NativeFolderFailure.AttachExplorer, NativeFolderFailure.DetachForeground);
                    native.Display(intent with { EffectsAllowed = false }); var retained = native.Background;
                    for (var retry = 0; retry < 5; retry++) native.Display(intent, NativeFolderRefresh.Retry);
                    Require(native.Retained && native.Background == retained && native.ActualParent == retained,
                        $"第{cycle + 1}轮：重复失败只保留同一个真实背景");
                    failure.Dispose(); failure = null; native.Display(intent, NativeFolderRefresh.Retry);
                    Require(!WindowsDesktop.IsWindow(retained) && native.FrostedAttached && other.Host == otherHost,
                        $"第{cycle + 1}轮：恢复释放旧背景且其他共享来源使用者不变");
                    await Task.Delay(30);
                }
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); await Task.Delay(300);
                var final = Resources(); File.AppendAllText(log, $"保留/恢复30轮资源：预热 {baseline}；完成 {final}\n");
                Require(final.User <= baseline.User + 8 && final.Gdi <= baseline.Gdi + 8 && final.Handles <= baseline.Handles + 25,
                    "30轮失败/保留/恢复后USER、GDI与进程句柄有界");
                failure = NativeFolderFailures.Inject(native, NativeFolderFailure.AttachExplorer, NativeFolderFailure.DetachForeground);
                native.Display(intent with { EffectsAllowed = false }); old = native.Background;
                header.Closed += (_, _) =>
                {
                    var stillAttached = WindowsDesktop.Attached(foreground, old);
                    File.AppendAllText(log, $"Closed现场：WPF句柄={header.Handle}，原前景={foreground}，IsWindow={WindowsDesktop.IsWindow(foreground)}，父={WindowsDesktop.GetParent(foreground)}，背景有效={WindowsDesktop.IsWindow(old)}\n");
                    Require(!stillAttached || WindowsDesktop.IsWindow(old) && !native.Finalized,
                        "Closed内以原借用HWND实查；若仍附着则继续保留");
                };
                header.Close();
                Require(!WindowsDesktop.IsWindow(foreground) && native.Finalized && !WindowsDesktop.IsWindow(old),
                    "外部单窗口 Close 返回即同步复查并终结，关闭事件不被误作前景已脱离的证明");
                failure.Dispose(); failure = null;
                runtime.Render();
                var rebuilt = runtime.Headers[header.FolderId];
                var fresh = runtime.BeginInteraction(rebuilt.FolderId)!;
                await header.EndInteractionAsync(); header.BackdropCaptureLost();
                Require(runtime.Interacting && !ReferenceEquals(rebuilt, header) && rebuilt.NativeHost.ForegroundValid,
                    "关闭旧窗口后的通知不清除同Folder新窗口的新交互");
                await runtime.CommitInteractionAsync(fresh);
                foreach (var choice in new[] { FolderDeleteChoice.KeepContents, FolderDeleteChoice.Recycle })
                {
                    var name = "Kage-宿主03-" + Guid.NewGuid().ToString("N");
                    Require((await workspace.CreateFolderAsync(name)).Succeeded, choice + "：正式创建隔离删除夹具");
                    var deleting = workspace.Snapshot.Folders.Single(f => f.Folder.Name == name);
                    var file = Path.Combine(deleting.ActualPath, "真实字节.bin"); File.WriteAllBytes(file, [0, 42, 255]);
                    var edit = workspace.BeginAppearance(deleting.Folder.Id)!; edit.SetFrosted(true);
                    Require((await workspace.ApplyAppearanceAsync(edit)).Succeeded, choice + "：开启夹具背景"); runtime.Render();
                    var deletingHeader = runtime.Headers[deleting.Folder.Id]; var deletingNative = deletingHeader.NativeHost;
                    var deletingForeground = deletingHeader.Handle; var deletingBackground = deletingNative.Background;
                    failure = NativeFolderFailures.Inject(deletingNative, NativeFolderFailure.AttachExplorer, NativeFolderFailure.DetachForeground);
                    deletingHeader.Display.RefreshEnvironment(recreateBackdrop: true);
                    Require(deletingNative.Retained, choice + "：删除前处于真实保留状态");
                    // 真实Closing取消一次，使Close返回但前景仍有效，覆盖移出展示集合后的独立保活。
                    System.ComponentModel.CancelEventHandler hold = (_, e) => e.Cancel = true;
                    deletingHeader.Closing += hold;
                    session.Defer(() => { deletingHeader.Closing -= hold; deletingHeader.Close(); });
                    string? shortcut = null; string? recycled = null;
                    session.Defer(() =>
                    {
                        if (shortcut != null && File.Exists(shortcut) && Path.GetFileName(shortcut) == name + ".lnk") File.Delete(shortcut);
                        if (recycled != null && Directory.Exists(recycled))
                        {
                            var full = Path.GetFullPath(recycled);
                            if (!full.Contains("\\$Recycle.Bin\\", StringComparison.OrdinalIgnoreCase)
                                || !Path.GetFileName(full).StartsWith("$R", StringComparison.Ordinal)
                                || !deleting.ActualPath.StartsWith(session.DirectoryPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                                throw new IOException("拒绝恢复隔离范围外的回收目录。");
                            Directory.Move(full, deleting.ActualPath);
                            var metadata = Path.Combine(Path.GetDirectoryName(full)!, "$I" + Path.GetFileName(full)[2..]);
                            if (File.Exists(metadata)) File.Delete(metadata);
                        }
                    });
                    Require((await workspace.DeleteFolderAsync(deleting.Folder.Id, choice)).Succeeded, choice + "：正式删除入口完成原文件语义");
                    if (choice == FolderDeleteChoice.KeepContents)
                    {
                        shortcut = disk.Read().State.RetainedFolders.Single(r => r.FolderId == deleting.Folder.Id).ShortcutPath;
                        Require(shell.ShortcutTargets(shortcut, deleting.ActualPath) && File.ReadAllBytes(file).SequenceEqual(new byte[] { 0, 42, 255 }),
                            "保留内容仍留下真实桌面快捷方式，原目录字节不变");
                    }
                    else
                    {
                        recycled = shell.FindRecycledFolder(deleting.ActualPath, deleting.Folder.Id);
                        Require(recycled != null && !Directory.Exists(deleting.ActualPath)
                            && File.ReadAllBytes(Path.Combine(recycled, "真实字节.bin")).SequenceEqual(new byte[] { 0, 42, 255 }),
                            "一同删除仍进入真实回收站且内容字节完整");
                    }
                    runtime.Render();
                    Require(!runtime.Headers.ContainsKey(deleting.Folder.Id) && deletingNative.Retained
                        && WindowsDesktop.Attached(deletingForeground, deletingBackground), choice + "：Close被取消且已移出Headers，资源仍保活");
                    WindowsDesktop.SetParent(deletingForeground, WindowsDesktop.Host());
                    runtime.RefreshFrostedEnvironment();
                    Require(deletingNative.Retained && WindowsDesktop.IsWindow(deletingBackground)
                        && WindowsDesktop.IsWindow(deletingForeground), choice + "：改变父关系后仍保留 owner，不能误作安全脱离");
                    WindowsDesktop.Detach(deletingForeground);
                    Require(!WindowsDesktop.DependsOn(deletingForeground, deletingBackground)
                        && WindowsDesktop.IsWindow(deletingForeground), choice + "：实际解除父关系及 owner，前景仍有效");
                    runtime.RefreshFrostedEnvironment();
                    Require(deletingNative.Finalized && !WindowsDesktop.IsWindow(deletingBackground)
                        && WindowsDesktop.IsWindow(deletingForeground) && other.Host == otherHost,
                        choice + "：集合外宿主经原恢复机会实查已脱离并完成终结，未销毁借用前景");
                    failure.Dispose(); failure = null; deletingHeader.Closing -= hold; deletingHeader.Close();
                }
                var closing = runtime.Headers.Values.ToArray();
                var terminalScopes = closing.Select(h => NativeFolderFailures.Inject(h.NativeHost,
                    NativeFolderFailure.AttachExplorer, NativeFolderFailure.DetachForeground)).ToArray();
                session.Defer(() => { foreach (var scope in terminalScopes) scope.Dispose(); });
                foreach (var h in closing) h.Display.RefreshEnvironment(recreateBackdrop: true);
                Require(closing.All(h => h.NativeHost.Retained), "退出前全部前景均有待安全终结背景");
                var terminalWindows = closing.Select(h => (Foreground: h.Handle, Background: h.NativeHost.Background)).ToArray();
                runtime.Dispose(); runtime.Dispose();
                Require(closing.All(h => h.NativeHost.Finalized)
                    && terminalWindows.All(w => !WindowsDesktop.IsWindow(w.Foreground) && !WindowsDesktop.IsWindow(w.Background)),
                    "退出停止全部timer后，Close返回复查与最后同步复查完成全部原生终结；重复Dispose收敛");
                exit = 0;
            }
            catch (Exception error) { File.AppendAllText(log, "失败：" + error + "\n"); }
            finally
            {
                try { await session.RestoreAsync(); File.AppendAllText(log, "恢复完成：隔离窗口与桌面现场\n"); }
                catch (Exception error) { exit = 1; File.AppendAllText(log, "恢复失败：" + error + "\n"); }
                finally { app.Shutdown(); }
            }
        };
        app.Run(); return exit;
        async Task<LayoutInteraction> BeginAsync(Guid id)
        {
            // 环境刷新期间正式入口可暂时拒绝创建会话；没有会话就不能验证迟到提交。
            for (var attempt = 0; attempt < 100; attempt++)
            {
                if (runtime!.BeginInteraction(id) is { } started) return started;
                await Task.Delay(50);
            }
            throw new InvalidOperationException("迟到提交检查未能准备正式布局会话。");
        }
        void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); File.AppendAllText(log, "通过：" + message + "\n"); }
    }
    private sealed class NoStartup : IStartupRegistration
    { public string LaunchCommand => "隔离检查不注册自启"; public string? ReadCommand() => null; public void WriteCommand(string? command) => throw new InvalidOperationException(); }
    private static (int Handles, uint Gdi, uint User) Resources()
    { using var process = Process.GetCurrentProcess(); return (process.HandleCount, GetGuiResources(process.Handle, 0), GetGuiResources(process.Handle, 1)); }
    [DllImport("user32.dll")] private static extern uint GetGuiResources(IntPtr process, uint flags);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);
    [DllImport("user32.dll")] private static extern IntPtr GetCapture();
    [DllImport("user32.dll")] private static extern IntPtr SetCapture(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
}
