using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using Kage.Workspace;

namespace Kage.Desktop;

// 真实物理按下，再通过 Windows 捕获转移产生 WM_CAPTURECHANGED；不注入 WPF 事件。
internal static class FrostedCaptureChecks
{
    internal static int Run()
    {
        using var session = new DesktopCheckSession("frosted-capture");
        var fixture = session.DirectoryPath;
        var evidence = DesktopCheckSession.EvidenceFor("folder-frosted-background");
        Directory.CreateDirectory(fixture); Directory.CreateDirectory(evidence);
        var log = Path.Combine(evidence, "review-native-capture.txt"); File.WriteAllText(log, "审查回归：透明原生捕获丢失\n");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null; var exit = 1;
        session.Defer(() => runtime?.Dispose());
        // 捕获转移属于场景；本次左键配对责任由 session.Input 优先恢复。
        session.Defer(() => ReleaseCapture());
        app.Startup += async (_, _) =>
        {
            try
            {
                IDesktopWorkspace workspace = new DesktopWorkspace(new JsonWorkspaceStore(Path.Combine(fixture, "状态")), new NoStartup());
                await workspace.InitializeAsync(WindowsDesktop.Displays());
                await workspace.SelectRootAsync(Path.Combine(fixture, "内容")); await workspace.CreateFolderAsync("真实捕获检查");
                var id = workspace.Snapshot.Folders.Single().Folder.Id;
                var move = workspace.BeginLayout(id)!; var original = workspace.Snapshot.Folders.Single().Folder;
                move.BeginDrag(original.X, original.Y); move.DragTo(1000, 220); move.EndDrag();
                Require((await workspace.CommitLayoutAsync(move)).Succeeded, "隔离 Folder 放在空白区域");
                var style = workspace.BeginAppearance(id)!; style.SetFrosted(true); style.SetOpacity(0);
                Require((await workspace.ApplyAppearanceAsync(style)).Succeeded && (await workspace.ToggleFolderAsync(id)).Succeeded, "正式开启完全透明毛玻璃并展开");
                var file = Path.Combine(workspace.Snapshot.Folders.Single().ActualPath, "保留.bin"); File.WriteAllBytes(file, [0, 42, 255]);
                await workspace.RefreshAsync(WindowsDesktop.Displays());
                var environment = new FrostedEnvironment();
                session.ShowDesktop(); runtime = new Runtime(workspace, frostedEnvironment: () => environment);
                var header = runtime.Headers[id];
                var controller = new WindowInteropHelper(runtime.Controller).Handle;
                var transferred = await Resize(async preview =>
                {
                    SetCapture(controller);
                    Require(GetCapture() == controller, "实际 Win32 转移捕获触发原背景 WM_CAPTURECHANGED");
                    await Wait(() => !runtime.Interacting, "捕获转移后布局会话结束，不依赖返回原窗口的鼠标松开");
                });
                Require(GetCapture() == controller, "手势局部松开不解除转移给场景窗口的捕获");
                ReleaseCapture(); await Task.Delay(150);
                Require(workspace.Snapshot.Folders.Single().Folder.HeaderHeight == original.HeaderHeight
                    && header.Record == workspace.Snapshot.Folders.Single().Folder
                    && runtime.Feedback.Entries.Count(e => e.Title == "Folder 布局") == transferred.Feedback,
                    "丢捕获取消整个预览且不提交");
                var dialog = runtime.CreateAppearance(id); Require(dialog != null, "捕获丢失后正式样式入口继续可用"); dialog!.Close();
                var suspended = await Resize(async preview =>
                {
                    environment = environment with { EnergySaver = 1 }; runtime.RefreshFrostedEnvironment();
                    Require(!WindowsDesktop.IsWindow(preview.Background) && !header.FrostedVisible, "暂停实际销毁正在捕获的旧背景 HWND");
                    await Wait(() => !runtime.Interacting, "暂停释放背景后布局会话结束，不残留 activeInteraction");
                });
                Require(workspace.Snapshot.Folders.Single().Folder.HeaderHeight == original.HeaderHeight
                    && runtime.Feedback.Entries.Count(e => e.Title == "Folder 布局") == suspended.Feedback,
                    "背景释放与系统丢捕获重入均取消，保留原布局");
                dialog = runtime.CreateAppearance(id); Require(dialog != null && dialog.FrostedStatus.Text.Contains("省电模式"), "暂停后正式样式入口和系统原因继续可用"); dialog!.Close();
                environment = new FrostedEnvironment(); runtime.RefreshFrostedEnvironment();
                Require(header.FrostedVisible && header.Record.Frosted, "解除暂停后重建已保存的开启效果");
                var cancelled = await Resize(async preview =>
                {
                    session.Defer(() => { if (WindowsDesktop.IsWindow(preview.Capture)) EnableWindow(preview.Capture, true); });
                    EnableWindow(preview.Capture, false);
                    Require(!IsWindowEnabled(preview.Capture), "实际 EnableWindow 禁用原生捕获窗口触发系统 WM_CANCELMODE");
                    await Wait(() => !runtime.Interacting, "系统取消模式结束原生缩放交互");
                    EnableWindow(preview.Capture, true);
                });
                Require(workspace.Snapshot.Folders.Single().Folder.HeaderHeight == original.HeaderHeight
                    && runtime.Feedback.Entries.Count(e => e.Title == "Folder 布局") == cancelled.Feedback, "取消模式与丢捕获组合不提交");
                var released = await Resize(_ => Task.CompletedTask);
                await Wait(() => !runtime.Interacting, "普通鼠标松开结束原生缩放"); await Task.Delay(150);
                Require(workspace.Snapshot.Folders.Single().Folder.HeaderHeight == released.Height
                    && runtime.Feedback.Entries.Count(e => e.Title == "Folder 布局") == released.Feedback + 1, "普通 ReleaseCapture 同步重入不产生第二次提交");
                ResizePreview interrupted = default;
                Exception? interruption = null;
                try
                {
                    await Resize(preview => { interrupted = preview; throw new IOException("指定捕获回调中断"); });
                }
                catch (Exception error) { interruption = error; }
                Require(interruption is IOException && interruption.Message == "指定捕获回调中断"
                    && !session.Input.HasPendingInput && (WindowsDesktop.GetAsyncKeyState(1) & 0x8000) == 0,
                    "捕获回调异常保留原始主因，并在外层恢复前实际局部松开");
                var diagnostic = Directory.GetFiles(evidence, "gesture-*.txt").Select(File.ReadAllText)
                    .Single(detail => detail.Contains("指定捕获回调中断"));
                Require(WindowsDesktop.GetCursorPos(out var currentCursor), "能读取真实中断后的鼠标现场");
                var currentPoint = new Point(currentCursor.X, currentCursor.Y);
                var currentHit = WindowsDesktop.WindowFromPoint(currentCursor);
                Require(diagnostic.Contains($"Folder={id}；窗口={new WindowInteropHelper(header).Handle}；控件=Thumb/")
                    && diagnostic.Contains($"已验证落点={currentPoint - new Vector(0, 12)}；已验证命中HWND={interrupted.Capture}")
                    && diagnostic.Contains($"现场=当前落点={currentPoint}；当前命中HWND={currentHit}")
                    && diagnostic.Contains("目标窗口内落点控件=")
                    && diagnostic.Contains($"捕获HWND={interrupted.Capture}") && diagnostic.Contains("阶段=持有"),
                    "同一手势interface的真实Folder中断日志包含目标HWND、控件、已验证命中和移动后的实际落点／命中／捕获身份");
                await Wait(() => !runtime.Interacting, "异常局部松开后原生布局交互结束");
                Require(workspace.Snapshot.Folders.Single().Folder.HeaderHeight == interrupted.Height
                    && runtime.Feedback.Entries.Count(e => e.Title == "Folder 布局") == interrupted.Feedback + 1,
                    "捕获回调异常仍沿真实松开路径保留预览且只完成一次");
                await Toggle(false); await Toggle(true);
                dialog = runtime.CreateAppearance(id); Require(dialog != null, "全部捕获轨迹之后样式窗口仍可打开"); dialog!.Close();
                Require(File.ReadAllBytes(file).SequenceEqual(new byte[] { 0, 42, 255 }), "捕获丢失不改变真实内容字节");
                await ReleaseOverNotesAsync();
                exit = 0;

                async Task ReleaseOverNotesAsync()
                {
                    // 毛玻璃像素由前景绘制。保留完全透明的着色，关闭材质后验证原生输入面。
                    var transparent = workspace.BeginAppearance(id)!;
                    transparent.SetFrosted(false);
                    Require((await workspace.ApplyAppearanceAsync(transparent)).Succeeded, "切换为完全透明 Folder");
                    runtime.Render();
                    await runtime.OpenNotesPanelAsync(activate: false);
                    Require(header.TryGetVisibleBounds(out var bounds), "读取透明 Folder 外框");
                    var x = (bounds.Left + bounds.Right) / 2;
                    var y = (bounds.Top + bounds.Bottom) / 2;
                    var move = workspace.BeginNotesLayout(NotesLayoutGesture.Move)!;
                    var panel = move.Preview.Bounds;
                    move.Update(x - panel.Width - panel.X, y - panel.Height / 2 - panel.Y, x, y);
                    Require((await workspace.CommitNotesLayoutAsync(move)).Succeeded, "便签覆盖透明 Folder 左侧");
                    runtime.Render();
                    var destination = new WindowsDesktop.POINT { X = bounds.Left + 20, Y = y };
                    var notes = new WindowInteropHelper(runtime.NotesPanel!).Handle;
                    await Wait(() => WindowsDesktop.WindowFromPoint(destination) == notes, "落点真实命中上层便签");
                    var start = new WindowsDesktop.POINT();
                    var hits = new System.Collections.Generic.HashSet<IntPtr>();
                    bool FindBackground()
                    {
                        for (var row = bounds.Bottom - 25; row > y; row -= 15)
                            for (var col = bounds.Right - 25; col > x; col -= 15)
                            {
                                start = new() { X = col, Y = row };
                                var hit = WindowsDesktop.WindowFromPoint(start);
                                hits.Add(hit);
                                if (hit != IntPtr.Zero && hit == header.NativeHost.Background) return true;
                            }
                        return false;
                    }
                    try { await Wait(FindBackground, "右键起点真实命中透明输入面"); }
                    finally
                    {
                        File.AppendAllText(log, $"右键检查：前景={header.Handle}，背景={header.NativeHost.Background}，便签={notes}，"
                            + $"采样命中={string.Join('、', hits)}，起点={start.X},{start.Y}，便签外框={workspace.Snapshot.NotesLayout!.Panel!.Bounds}，Folder={header.Record}\n");
                    }
                    Point Exposed()
                    {
                        if (WindowsDesktop.WindowFromPoint(start) != header.NativeHost.Background)
                            throw new IOException("右键起点的透明输入面已被遮挡。");
                        return new Point(start.X, start.Y);
                    }
                    var target = new DesktopInputTarget(app.Dispatcher, "透明 Folder 露出区", () => Task.FromResult(Exposed()), Exposed);
                    await session.Input.HoldRightButtonAsync(target, async hold =>
                    {
                        await Wait(() => GetCapture() == header.NativeHost.Background, "露出区右键取得原生捕获");
                        await hold.MoveAsync(new Point(destination.X, destination.Y));
                    });
                    await Wait(() => !header.OwnsInputWindow(GetCapture()), "在便签上松开右键结束原生捕获");
                    Require(!header.MenuOpen && !session.Input.HasPendingInput, "松开时不打开下层 Folder 菜单");
                }

                async Task<ResizePreview> Resize(Func<ResizePreview, Task> scenario)
                {
                    ResizePreview preview = default;
                    await session.Input.HoldPointerAsync(DesktopInputTarget.For(runtime, header, header.HeaderDivider, () => new Point(20, 1)), async hold =>
                    {
                        Require(header.OwnsInputWindow(WindowsDesktop.WindowFromPoint(new WindowsDesktop.POINT { X = (int)hold.Start.X, Y = (int)hold.Start.Y })),
                            "分隔线透明样式落点真实命中当前 Folder");
                        var feedback = runtime.Feedback.Entries.Count(e => e.Title == "Folder 布局");
                        await Wait(() => runtime.Interacting && header.OwnsInputWindow(GetCapture()), "物理按下透明样式 Thumb 取得本 Folder 缩放捕获");
                        var before = header.Record.HeaderHeight;
                        await hold.MoveAsync(hold.Start + new Vector(0, 12), 150);
                        Require(header.Record.HeaderHeight > before, "持有期间真实移动产生有效尺寸预览，不等待自己结束");
                        preview = new ResizePreview(header.Record.HeaderHeight, header.NativeHost.Background, GetCapture(), feedback);
                        await scenario(preview);
                    });
                    Require(!session.Input.HasPendingInput && (WindowsDesktop.GetAsyncKeyState(1) & 0x8000) == 0,
                        "在场景恢复之前观察本次真实左键已局部松开");
                    return preview;
                }
                async Task Toggle(bool expanded)
                {
                    await session.Input.ClickAsync(DesktopInputTarget.For(runtime, header, header.ExpandButton));
                    await Wait(() => header.Record.Expanded == expanded, "捕获结束后真实展开／折叠继续可用");
                }
            }
            catch (Exception error) { File.AppendAllText(log, "失败：" + error + "\n"); }
            finally
            {
                try { await session.RestoreAsync(); File.AppendAllText(log, "恢复完成。\n"); }
                catch (Exception error) { exit = 1; File.AppendAllText(log, "恢复失败：" + error + "\n"); }
                finally { app.Shutdown(); }
            }
        };
        app.Run();
        return exit;
        void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); File.AppendAllText(log, "通过：" + message + "\n"); }
        async Task Wait(Func<bool> condition, string message)
        { await DesktopCheckSession.WaitAsync(condition, message, 25, 50); Require(true, message); }
    }
    private readonly record struct ResizePreview(double Height, IntPtr Background, IntPtr Capture, int Feedback);

    private sealed class NoStartup : IStartupRegistration
    { public string LaunchCommand => "隔离检查不注册自启"; public string? ReadCommand() => null; public void WriteCommand(string? command) => throw new InvalidOperationException(); }
    [DllImport("user32.dll")] private static extern IntPtr SetCapture(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetCapture();
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern bool EnableWindow(IntPtr hwnd, bool enabled);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr hwnd);
}
