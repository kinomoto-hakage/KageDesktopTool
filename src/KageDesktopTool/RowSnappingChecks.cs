using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Kage.Workspace;

namespace Kage.Desktop;

// 从真实输入进入正式布局事务，按实际绘制的基础行和视口验收，避免用吸附算法验证自身。
internal static class RowSnappingChecks
{
    internal static int Run(bool smoke = false, bool casesOnly = false)
    {
        using var session = new DesktopCheckSession("row-snapping");
        var evidence = DesktopCheckSession.EvidenceFor("row-snapping");
        var log = Path.Combine(evidence, "完整行吸附.txt");
        File.WriteAllText(log, "完整行容量、固定边与滚动的真实 Windows 检查\n");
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
                var root = Path.Combine(session.DirectoryPath, "内容");
                var record = new FolderRecord(Guid.NewGuid(), "吸附隔离", HeaderWidth: 500, BodyHeight: 340, Expanded: true);
                var path = Path.Combine(root, record.Name);
                Directory.CreateDirectory(path);
                for (var i = 0; i < 48; i++) File.WriteAllText(Path.Combine(path, $"{i:D2}-基础行与全文{new string('长', 30)}.txt"), "保留的真实内容");
                var disk = new JsonWorkspaceStore(Path.Combine(session.DirectoryPath, "状态"));
                var store = new CountingStore(disk);
                disk.Save(new WorkspaceState { Root = root, Folders = [record] });
                IDesktopWorkspace workspace = new DesktopWorkspace(store, new NoStartup());
                Require((await workspace.InitializeAsync(displays)).Succeeded, "隔离初始化");
                runtime = new Runtime(workspace);
                session.ShowDesktop();
                var header = runtime.Headers[record.Id];
                FolderRecord Saved() => workspace.Snapshot.Folders.Single().Folder;
                async Task Seed(FolderRecord next)
                {
                    next = DesktopCheckSession.PlaceRecords([next], area, Rect.Empty).Single();
                    disk.Save(new WorkspaceState { Root = root, Folders = [next] });
                    Require((await workspace.InitializeAsync(displays)).Succeeded && Saved() == next, "夹具合法且原位初始化");
                    runtime.Render(); await header.Contents.IconsLoaded;
                    await Task.Delay(70); header.Surface.UpdateLayout();
                }
                var edges = new[] { ResizeEdges.Left, ResizeEdges.Right, ResizeEdges.Top, ResizeEdges.Bottom,
                    ResizeEdges.Top | ResizeEdges.Left, ResizeEdges.Top | ResizeEdges.Right,
                    ResizeEdges.Bottom | ResizeEdges.Left, ResizeEdges.Bottom | ResizeEdges.Right };
                var renderedRows = new Dictionary<(ContentView, int), double>();
                var renderedGaps = new Dictionary<(ContentView, int), double>();
                void RequireCapacity(double capacity, double row, double gap, string description)
                {
                    var rows = Math.Round((capacity + gap) / (row + gap));
                    Require(rows >= 1 && Math.Abs(capacity - (rows * row + (rows - 1) * gap)) < .01,
                        $"{description}；容量={capacity}；行高={row}；间距={gap}");
                }
                foreach (var direction in smoke || casesOnly ? new[] { HeaderPosition.Top } : Enum.GetValues<HeaderPosition>())
                foreach (var mode in smoke ? new[] { ContentView.List } : Enum.GetValues<ContentView>())
                foreach (var size in smoke || casesOnly ? new[] { 48 } : new[] { 16, 32, 48, 96 })
                {
                    foreach (var edge in smoke || casesOnly ? new[] { ResizeEdges.Bottom } : edges)
                    {
                        await Seed(record with { HeaderPosition = direction, ViewMode = mode, GridIconSize = size, ListIconSize = size, TileIconSize = size });
                        var before = header.VisibleBounds;
                        var original = Saved();
                        var viewer = ContentPointerInput.Descendant<ScrollViewer>(header.Contents.Items)!;
                        var first = (ListBoxItem)header.Contents.Items.Items[0];
                        var row = first.ActualHeight * area.Scale;
                        renderedRows[(mode, size)] = row;
                        var firstTop = first.PointToScreen(new Point()).Y;
                        var nextTop = header.Contents.Items.Items.Cast<ListBoxItem>().Select(item => item.PointToScreen(new Point()).Y)
                            .First(top => top > firstTop + .1);
                        var gap = nextTop - firstTop - row;
                        renderedGaps[(mode, size)] = gap;
                        viewer.ScrollToVerticalOffset(first.ActualHeight / 2);
                        await Task.Delay(30);
                        var thumb = header.ResizeHandles[edge];
                        FolderRecord? preview = null;
                        double offset = 0;
                        var saves = store.Saves;
                        await session.Input.HoldPointerAsync(DesktopInputTarget.For(runtime, header, thumb), async hold =>
                        {
                            await DesktopCheckSession.WaitAsync(() => runtime.Interacting, "真实边缘按下未开始缩放");
                            await hold.MoveAsync(hold.Start + new Vector(edge.HasFlag(ResizeEdges.Left) ? -17 : edge.HasFlag(ResizeEdges.Right) ? 17 : 0,
                                edge.HasFlag(ResizeEdges.Top) ? -17 : edge.HasFlag(ResizeEdges.Bottom) ? 17 : 0));
                            await DesktopCheckSession.WaitAsync(() => header.Record != original, "真实缩放未预览");
                            header.Surface.UpdateLayout();
                            preview = header.Record;
                            offset = viewer.VerticalOffset;
                            Require(store.Saves == saves && Saved() == original, "拖动中仅预览不写配置");
                        });
                        await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "真实松手未完成提交");
                        header.Surface.UpdateLayout();
                        var final = Saved();
                        var after = header.VisibleBounds;
                        var vertical = edge.HasFlag(ResizeEdges.Top) || edge.HasFlag(ResizeEdges.Bottom);
                        Require(final.HeaderWidth == preview!.HeaderWidth, "松手保持最后合法宽度");
                        Require(edge.HasFlag(ResizeEdges.Top) ? after.Bottom == before.Bottom : after.Top == before.Top, "固定垂直对边");
                        Require(edge.HasFlag(ResizeEdges.Left) ? after.Right == before.Right : after.Left == before.Left, "固定水平对边");
                        if (vertical)
                        {
                            var capacity = viewer.ViewportHeight * area.Scale;
                            RequireCapacity(capacity, row, gap, $"实际净视口容纳完整行：{direction}/{mode}/{size}/{edge}");
                        }
                        else Require(final.BodyHeight == original.BodyHeight, "仅改宽不吸附");
                        Require(Math.Abs(viewer.VerticalOffset - Math.Min(offset, viewer.ScrollableHeight)) < .01, "保留半行偏移，仅限制滚动末端");
                        Require(store.Saves == saves + (final == original ? 0 : 1), "正常释放一次提交，吸附回原布局不写");
                    }
                    await DesktopCheckSession.CaptureAsync(Path.Combine(evidence, $"{direction}-{mode}-{size}.png"), () => [header], () => { });
                }
                if (!smoke)
                {
                    await SpecialCases();
                    File.AppendAllText(log, casesOnly ? "附加场景完成。\n" : "矩阵完成：三视图×四档×四向×八方向，共384次真实缩放；另含空／单项、提示、覆盖层、取消与保存失败。\n");
                }
                exit = 0;

                async Task SpecialCases()
                {
                    async Task Resize(ResizeEdges edge, Vector delta, Func<Task>? held = null)
                    {
                        await session.Input.HoldPointerAsync(DesktopInputTarget.For(runtime, header, header.ResizeHandles[edge]), async hold =>
                        {
                            await hold.MoveAsync(hold.Start + delta);
                            await DesktopCheckSession.WaitAsync(() => runtime.Interacting, "附加场景未进入真实缩放");
                            if (held != null) await held();
                        });
                        await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "附加场景未完成释放");
                        header.Surface.UpdateLayout();
                    }
                    void Capacity(ContentView mode, int size)
                    {
                        var viewer = ContentPointerInput.Descendant<ScrollViewer>(header.Contents.Items)!;
                        var capacity = viewer.ViewportHeight * area.Scale;
                        var row = renderedRows[(mode, size)];
                        var gap = renderedGaps[(mode, size)];
                        RequireCapacity(capacity, row, gap, $"附加场景实际净容量完整：{mode}/{size}");
                    }
                    // 空／单项的容量仍使用同一真实字体基线，不由项目数量压缩。
                    var holding = Path.Combine(root, "暂存内容");
                    Directory.CreateDirectory(holding);
                    foreach (var file in Directory.GetFiles(path, "*.txt")) File.Move(file, Path.Combine(holding, Path.GetFileName(file)));
                    foreach (var count in new[] { 0, 1 })
                    {
                        if (count == 1) File.WriteAllText(Path.Combine(path, "唯一内容.txt"), "保留");
                        foreach (var mode in Enum.GetValues<ContentView>())
                        {
                            await Seed(record with { ViewMode = mode, GridIconSize = 48, ListIconSize = 48, TileIconSize = 48, BodyHeight = 540 });
                            Require(header.Contents.Items.Items.Count == count, "空／单项夹具数量正确");
                            await Resize(ResizeEdges.Bottom, new Vector(0, 17));
                            Capacity(mode, 48);
                            Require(header.Record.BodyHeight > 300, "空／单项保留多行空白容量");
                        }
                    }
                    File.Delete(Path.Combine(path, "唯一内容.txt"));
                    foreach (var file in Directory.GetFiles(holding)) File.Move(file, Path.Combine(path, Path.GetFileName(file)));
                    await Seed(record with { ViewMode = ContentView.Tile, TileIconSize = 48 });
                    var cells = header.Contents.Items.Items.Cast<ListBoxItem>().ToArray();
                    var icon = (Image)((Grid)cells[0].Content).Children[0];
                    await session.Input.ClickAsync(DesktopInputTarget.For(runtime, header, icon));
                    await session.Input.KeyAsync(DesktopInputTarget.For(runtime, header, icon), 0x71);
                    Require(header.Contents.Renaming, "真实F2建立临时改名覆盖层");
                    var cellHeight = cells[0].ActualHeight;
                    Require(cellHeight * area.Scale == renderedRows[(ContentView.Tile, 48)] && Saved().BodyHeight == record.BodyHeight,
                        "全文／改名覆盖层不改变基础行和外框");
                    if (header.Contents.Renaming)
                    {
                        header.Activate();
                        var editor = ContentPointerInput.Descendant<TextBox>(header.Contents.Items)!;
                        editor.Focus();
                        await session.Input.KeyAsync(DesktopInputTarget.For(runtime, header, editor), 0x1B);
                    }
                    await Resize(ResizeEdges.Right | ResizeEdges.Bottom, new Vector(17, 17));
                    Capacity(ContentView.Tile, 48);
                    // 失联提示按最终窄宽度换行；恢复后不自行调整外框。
                    var disconnected = path + "-断开";
                    Directory.Move(path, disconnected);
                    try
                    {
                        await Seed(record with { ViewMode = ContentView.Tile, TileIconSize = 48, HeaderWidth = 250 });
                        Require(workspace.Snapshot.Folders.Single().Notice != null, "显示真实失联提示");
                        await Resize(ResizeEdges.Left | ResizeEdges.Bottom, new Vector(9, 17));
                        Capacity(ContentView.Tile, 48);
                        await DesktopCheckSession.CaptureAsync(Path.Combine(evidence, "最终窄宽提示.png"), () => [header], () => { });
                    }
                    finally { Directory.Move(disconnected, path); }
                    var withNotice = Saved();
                    await workspace.RefreshAsync(displays); runtime.Render();
                    Require(Saved() == withNotice, "提示消失与普通刷新不自行调整外框");
                    await Seed(record with { ViewMode = ContentView.List, ListIconSize = 48 });
                    var original = Saved();
                    var saves = store.Saves;
                    await Resize(ResizeEdges.Left | ResizeEdges.Top, new Vector(-17, -17), () =>
                    {
                        store.Fail = true;
                        return Task.CompletedTask;
                    });
                    Require(Saved() == original && header.Record == original && store.Saves == saves,
                        "真实保存失败恢复整个拖动前位置与宽高");
                    await Resize(ResizeEdges.Bottom, new Vector(0, 17), async () =>
                    {
                        File.WriteAllText(Path.Combine(path, "普通刷新.txt"), "保留");
                        await runtime.RefreshDisplayEnvironmentAsync();
                        Require(runtime.Interacting && header.Contents.Items.Items.Count == 49, "普通目录刷新不取消缩放");
                        ReleaseCapture();
                        await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "丢失捕获未取消");
                    });
                    Require(Saved() == original && header.Record == original, "真实捕获丢失不提交吸附");
                    await Resize(ResizeEdges.Bottom, new Vector(0, 17), async () =>
                    {
                        SendMessage(new System.Windows.Interop.WindowInteropHelper(runtime.Controller).Handle, 0x1A, IntPtr.Zero, IntPtr.Zero);
                        await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "系统度量变化通知未取消预览");
                    });
                    Require(Saved() == original && header.Record == original, "系统字体／显示度量通知立即取消，不用旧度量吸附");
                    var restarted = new DesktopWorkspace(disk, new NoStartup());
                    Require((await restarted.InitializeAsync(displays)).Succeeded && restarted.Snapshot.Folders.Single().Folder == original,
                        "重启不自行吸附合法旧高度");
                    foreach (var direction in Enum.GetValues<HeaderPosition>())
                    {
                        await Seed(record with { HeaderHeight = 48.2, SideHeaderWidth = 96.2, HeaderPosition = direction,
                            ViewMode = ContentView.Tile, TileIconSize = 48 });
                        var before = Saved();
                        await Resize(ResizeEdges.Bottom, new Vector(0, 17));
                        Capacity(ContentView.Tile, 48);
                        Require(Saved().HeaderHeight == before.HeaderHeight && Saved().SideHeaderWidth == before.SideHeaderWidth,
                            "小数头部厚度不随吸附改变");
                    }
                }
            }
            catch (Exception error) { File.AppendAllText(log, "失败：" + error + "\n"); }
            finally
            {
                try { await session.RestoreAsync(); File.AppendAllText(log, "输入、窗口、桌面及光标恢复完成。\n"); }
                catch (Exception error) { exit = 1; File.AppendAllText(log, "恢复失败：" + error + "\n"); }
                app.Shutdown();
            }
        };
        app.Run(); return exit;
        void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); File.AppendAllText(log, "通过：" + message + "\n"); }
    }

    private sealed class CountingStore(IWorkspaceStore inner) : IWorkspaceStore
    {
        internal int Saves;
        internal bool Fail;
        public StateRead Read() => inner.Read();
        public void Save(WorkspaceState state)
        { if (Fail) { Fail = false; throw new IOException("吸附保存失败注入"); } inner.Save(state); Saves++; }
        public void RestoreBackup() => inner.RestoreBackup();
    }
    private sealed class NoStartup : IStartupRegistration
    {
        public string LaunchCommand => "吸附检查不注册自启";
        public string? ReadCommand() => null;
        public void WriteCommand(string? command) => throw new InvalidOperationException();
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wp, IntPtr lp);
}
