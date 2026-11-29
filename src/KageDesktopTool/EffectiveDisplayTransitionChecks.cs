using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Kage.Workspace;

namespace Kage.Desktop;

// 真实工作区与存储边界控制交接时机；窗口、捕获、鼠标和像素仍走正式路径。
internal static class EffectiveDisplayTransitionChecks
{
    internal static int Run()
    {
        using var session = new DesktopCheckSession("effective-display-transition");
        var evidence = DesktopCheckSession.EvidenceFor("folder-effective-display");
        var log = Path.Combine(evidence, "02-transition.txt");
        File.WriteAllText(log, "有效显示：提交中、样式交接、输入避让与真实背景恢复\n");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null; Window? background = null; StyleDialog? dialog = null;
        using var release = new ManualResetEventSlim(false);
        session.Defer(() => background?.Close()); session.Defer(() => runtime?.Dispose());
        session.Defer(() => dialog?.Close());
        session.Defer(() => { release.Set(); mouse_event(4, 0, 0, 0, UIntPtr.Zero); });
        var exit = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                var displays = WindowsDesktop.Displays(); var area = displays.First();
                File.AppendAllText(log, string.Join("\n", displays.Select(d => "实际硬件：" + d)) + "\n");
                var root = Path.Combine(session.DirectoryPath, "内容");
                var record = DesktopCheckSession.PlaceRecords([new FolderRecord(Guid.NewGuid(), "交接轨迹", 0, 0,
                    HeaderWidth: 300, BodyHeight: 180, Expanded: true, Opacity: 0, Frosted: true)], area, Rect.Empty).Single();
                Directory.CreateDirectory(Path.Combine(root, record.Name));
                var file = Path.Combine(root, record.Name, "保留.bin"); File.WriteAllBytes(file, [0, 42, 255]);
                var disk = new JsonWorkspaceStore(Path.Combine(session.DirectoryPath, "状态"));
                disk.Save(new WorkspaceState { Root = root, Folders = [record] });
                var store = new PausingStore(disk, release);
                var isolatedDesktop = Path.Combine(session.DirectoryPath, "替换桌面"); Directory.CreateDirectory(isolatedDesktop);
                IDesktopWorkspace workspace = new DesktopWorkspace(store, new NoStartup(), new WindowsFolderShell(isolatedDesktop));
                Require((await workspace.InitializeAsync(displays)).Succeeded, "隔离真实工作区初始化");
                var pattern = new Border { Background = Brushes.DarkBlue };
                background = new Window { WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
                    Width = area.Width / area.Scale, Height = area.Height / area.Scale, Content = pattern };
                session.ShowDesktop(); background.Show();
                var wall = new WindowInteropHelper(background).Handle; var parent = WindowsDesktop.Attach(wall);
                Require(WindowsDesktop.Position(wall, parent, area.X, area.Y, area.Width, area.Height), "真实蓝绿背景置于Folder后方");
                var environment = new FrostedEnvironment();
                runtime = new Runtime(workspace, frostedEnvironment: () => environment);
                var header = runtime.Headers[record.Id];
                await header.Contents.IconsLoaded;
                var start = await DesktopCheckSession.InputPointAsync(runtime, header, header.HeaderInput, new Point(60, 20));
                SetCursorPos((int)start.X, (int)start.Y); mouse_event(2, 0, 0, 0, UIntPtr.Zero);
                await Wait(() => runtime.Interacting, "真实鼠标按下开始布局");
                SetCursorPos((int)start.X + 40, (int)start.Y + 30); await Task.Delay(180);
                var preview = header.Record;
                Require(preview.X == record.X + 40 && preview.Y == record.Y + 30, "物理拖动产生当前布局预览");
                store.PauseNext = true; mouse_event(4, 0, 0, 0, UIntPtr.Zero);
                try
                {
                    await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(8));
                    Require(runtime.Interacting && runtime.CurrentLayoutForDisplay != null && workspace.Snapshot.Folders.Single().Folder == record,
                        "真实松开已进入存储提交但会话与旧正式状态仍保留");
                    environment = new FrostedEnvironment(TransparencyEnabled: false); runtime.RefreshFrostedEnvironment();
                    Require(!header.FrostedVisible && header.Record == preview, "提交暂停中效果关闭保留当前预览几何");
                    environment = new FrostedEnvironment(); runtime.RefreshFrostedEnvironment(true);
                    Require(header.FrostedVisible && header.Record == preview, "提交暂停中效果恢复不回切旧正式几何");
                    await LivePixels("提交尚未完成");
                }
                finally { release.Set(); }
                await Wait(() => !runtime.Interacting, "释放存储后布局完成并交接");
                Require(header.Record == workspace.Snapshot.Folders.Single().Folder && header.Record == preview,
                    "获准正式刷新显示真实布局提交结果");

                dialog = runtime.CreateAppearance(record.Id)!;
                dialog.Interaction.SetHex("#123456"); dialog.Interaction.SetFrostedStrength(83); dialog.UpdatePreview();
                var draft = header.Record; var transient = 0;
                var source = HwndSource.FromHwnd(header.Handle);
                HwndSourceHook hook = (IntPtr hwnd, int message, IntPtr wp, IntPtr lp, ref bool handled) =>
                { if (message == 0x47 && header.Record != draft) transient++; return IntPtr.Zero; };
                source.AddHook(hook);
                try
                {
                    Require((await workspace.ApplyAppearanceAsync(dialog.Interaction)).Succeeded && dialog.Interaction.Closed,
                        "真实外观事务保存成功且会话先结束，保留窗口关闭前的窄交接");
                    runtime.RefreshFrostedEnvironment(true); header.Display.ReprojectDpi();
                    Require(header.Record == draft && transient == 0 && header.FrostedVisible,
                        "正式完整刷新前环境与DPI通知均沿最近显示，HWND通知瞬时回切次数为0");
                }
                finally { source.RemoveHook(hook); }
                dialog.Close(); dialog = null;

                var point = await DesktopCheckSession.InputPointAsync(runtime, header, header.Contents.Viewport,
                    new Point(header.Contents.Viewport.ActualWidth - 30, header.Contents.Viewport.ActualHeight - 30));
                SetCursorPos((int)point.X, (int)point.Y); mouse_event(2, 0, 0, 0, UIntPtr.Zero);
                await Wait(() => runtime.ContentInputActive, "真实内容按下建立输入避让");
                var shown = header.Record;
                var incoming = workspace.BeginLayout(record.Id)!; incoming.BeginDrag(0, 0); incoming.DragTo(60, 0);
                Require((await workspace.CommitLayoutAsync(incoming)).Succeeded, "输入期间准备后来正式几何");
                File.WriteAllText(Path.Combine(root, record.Name, "避让新增.txt"), "真实新增内容");
                runtime.Render();
                Require(await runtime.RefreshDisplayEnvironmentAsync() == null, "活动内容输入沿既有规则避让完整刷新");
                runtime.RefreshFrostedEnvironment(true);
                Require(header.Record == shown && header.Contents.Items.Items.Count == 1,
                    "环境恢复不提前应用被避让的正式几何或目录内容");
                mouse_event(4, 0, 0, 0, UIntPtr.Zero);
                await Wait(() => !runtime.ContentInputActive, "真实松开结束内容避让");
                await runtime.RefreshDisplayEnvironmentAsync();
                Require(header.Record.X == shown.X + 60 && header.Contents.Items.Items.Count == 2,
                    "后续获准完整刷新同时交接后来正式位置与真实新增内容");
                Require(File.ReadAllBytes(file).SequenceEqual(new byte[] { 0, 42, 255 }), "交接和效果恢复保留原内容字节");

                dialog = runtime.CreateAppearance(record.Id)!;
                dialog.Interaction.SetHex("#ABCDEF"); dialog.Interaction.SetFrostedStrength(25); dialog.UpdatePreview();
                var retired = header; var retiredDisplay = header.Display; var retiredState = header.Record;
                var retiredHandle = header.Handle;
                header.Close();
                Require(!WindowsDesktop.IsWindow(retiredHandle), "关闭旧WPF后原生前景实际失效");
                retiredDisplay.Refresh(); retiredDisplay.Preview(); retiredDisplay.RefreshEnvironment(true); retiredDisplay.ReprojectDpi();
                Require(retired.Record == retiredState, "已关闭且原生失效窗口的四种显示请求均无副作用");
                dialog.Interaction.SetHex("#345678"); dialog.Interaction.SetFrostedStrength(75);
                runtime.Render(); header = runtime.Headers[record.Id];
                Require(!ReferenceEquals(header, retired) && !ReferenceEquals(header.Display, retiredDisplay)
                    && header.Record is { Color: "#345678", FrostedStrength: 75 } && header.NativeHost.ForegroundValid,
                    "真实新WPF和新局部对象从仍有效草稿初始化，未复制旧窗口25%缓存");
                await header.Contents.IconsLoaded;
                retiredDisplay.Preview(); retiredDisplay.RefreshEnvironment(true); retiredDisplay.ReprojectDpi();
                Require(header.Record is { Color: "#345678", FrostedStrength: 75 } && header.FrostedVisible,
                    "旧代迟到请求不转发或覆盖新窗口有效75%草稿");
                await LivePixels("新WPF保留活动草稿");
                dialog.Close(); dialog = null;

                var beforeOwnerClose = workspace.Snapshot.Folders.Single().Folder;
                var ownerSession = runtime.BeginInteraction(record.Id)!;
                Require(ownerSession != null && runtime.CurrentLayoutForDisplay == ownerSession, "当前布局绑定真实原拥有窗口");
                var owner = header; var ownerDisplay = owner.Display;
                owner.Close();
                Require(ownerSession!.Closed && !runtime.Interacting && runtime.CurrentLayoutForDisplay == null && !owner.NativeHost.ForegroundValid,
                    "原拥有窗口关闭时取消布局事务，旧前景和显示来源一同失效");
                await runtime.CommitInteractionAsync(ownerSession!);
                header = runtime.Headers[record.Id];
                ownerDisplay.Preview(); ownerDisplay.RefreshEnvironment(true);
                Require(!ReferenceEquals(header, owner) && header.Record == beforeOwnerClose
                    && workspace.Snapshot.Folders.Single().Folder == beforeOwnerClose,
                    "原owner结束后新窗口只读取当前业务状态，不沿历史布局来源");

                // 删除必须通过正式创建获得目录归属标识，不能删除仅用于几何的手工种子记录。
                Require((await workspace.CreateFolderAsync("删除交错")).Succeeded, "正式创建带目录归属标识的隔离删除目标");
                runtime.Render();
                var deletingId = workspace.Snapshot.Folders.Single(f => f.Folder.Name == "删除交错").Folder.Id;
                header = runtime.Headers[deletingId];
                dialog = runtime.CreateAppearance(deletingId)!; dialog.Interaction.SetHex("#987654"); dialog.UpdatePreview();
                var deleting = header.Record;
                var deleted = await workspace.DeleteFolderAsync(deletingId, FolderDeleteChoice.KeepContents);
                Require(deleted.Succeeded, "真实工作区先删除展示记录，保留隔离目录和真实快捷方式：" + deleted.Message);
                // 当前WPF尚在字典且草稿仍开放，若越过存在性检查读取Preview会抛出不存在目标异常。
                header.Display.Refresh(); header.Display.Preview(); header.Display.RefreshEnvironment(true); header.Display.ReprojectDpi();
                runtime.PreviewAppearance(dialog.Interaction);
                Require(header.Record == deleting && !dialog.Interaction.Closed,
                    "删除与迟到会话通知交错时先核对存在性，不读取不存在目标的开放草稿");
                dialog.Close(); dialog = null; runtime.Render();
                Require(!runtime.Headers.ContainsKey(deletingId) && !header.NativeHost.ForegroundValid
                    && File.ReadAllBytes(file).SequenceEqual(new byte[] { 0, 42, 255 }), "删除后旧WPF终结且原内容字节保留");
                runtime.Dispose();
                header.Display.Refresh(); header.Display.Preview(); header.Display.RefreshEnvironment(true); header.Display.ReprojectDpi();
                Require(runtime.Exiting && runtime.Headers.Count == 0, "退出后迟到显示请求无目标应用或复活");
                exit = 0;

                async Task LivePixels(string stage)
                {
                    header.UpdateLayout();
                    var bounds = FolderGeometry.For(header.Record, area.Scale);
                    var sample = new Point(bounds.X + bounds.Width * .85, bounds.Y + bounds.Height * .8);
                    pattern.Background = Brushes.DarkBlue; await Task.Delay(400);
                    await DesktopCheckSession.CaptureAsync(Path.Combine(evidence, stage + "-blue.png"), () => [header], session.ShowDesktop);
                    var blue = DesktopCheckSession.Pixel(sample);
                    pattern.Background = Brushes.DarkGreen; await Task.Delay(400);
                    await DesktopCheckSession.CaptureAsync(Path.Combine(evidence, stage + "-green.png"), () => [header], session.ShowDesktop);
                    var green = DesktopCheckSession.Pixel(sample);
                    File.AppendAllText(log, $"{stage}：采样={sample}，蓝={blue}，绿={green}\n");
                    Require(DesktopCheckSession.FollowsBlueToGreen([blue], [green]), stage + "恢复后的真实物理像素跟随后方蓝变绿");
                }
            }
            catch (Exception error) { File.AppendAllText(log, "失败：" + error + "\n"); }
            finally
            {
                try { await session.RestoreAsync(); File.AppendAllText(log, "恢复完成：存储边界、鼠标、样式、运行时、背景和桌面。\n"); }
                catch (Exception error) { exit = 1; File.AppendAllText(log, "恢复失败：" + error + "\n"); }
                app.Shutdown();
            }
        };
        app.Run(); return exit;
        void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); File.AppendAllText(log, "通过：" + message + "\n"); }
        async Task Wait(Func<bool> condition, string message)
        { await DesktopCheckSession.WaitAsync(condition, message); Require(true, message); }
    }

    private sealed class PausingStore(IWorkspaceStore inner, ManualResetEventSlim release) : IWorkspaceStore
    {
        internal bool PauseNext;
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public StateRead Read() => inner.Read();
        public void Save(WorkspaceState state)
        {
            if (PauseNext)
            {
                PauseNext = false; Entered.TrySetResult();
                if (!release.Wait(TimeSpan.FromSeconds(25))) throw new IOException("真实提交检查未及时释放存储边界");
            }
            inner.Save(state);
        }
        public void RestoreBackup() => inner.RestoreBackup();
    }
    private sealed class NoStartup : IStartupRegistration
    { public string LaunchCommand => "隔离检查不注册自启"; public string? ReadCommand() => null; public void WriteCommand(string? command) => throw new InvalidOperationException(); }
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);
}
