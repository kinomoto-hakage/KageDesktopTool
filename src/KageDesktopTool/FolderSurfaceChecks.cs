using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Kage.Workspace;

namespace Kage.Desktop;

// 真实 Explorer 宿主的基础外观与输入；屏幕像素用于核对实际着色和透明语义。
internal static class FolderSurfaceChecks
{
    internal static int Run()
    {
        using var session = new DesktopCheckSession("folder-surface");
        var evidence = DesktopCheckSession.EvidenceFor("folder-base-appearance");
        var log = Path.Combine(evidence, "基础外观.txt");
        File.WriteAllText(log, "一体面板真实画面与菜单输入\n");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null;
        Window? background = null;
        var exit = 1;
        session.Defer(() => background?.Close());
        session.Defer(() => runtime?.Dispose());
        app.Startup += async (_, _) =>
        {
            try
            {
                var displays = WindowsDesktop.Displays();
                var area = displays.OrderByDescending(a => (long)a.Width * a.Height).First();
                File.AppendAllText(log, "实际显示器：" + string.Join("；", displays.Select(d => d.ToString())) + "\n");
                session.ShowDesktop();
                var root = Path.Combine(session.DirectoryPath, "内容");
                var original = new FolderRecord(Guid.NewGuid(), "项目资料", HeaderWidth: 440, BodyHeight: 280,
                    Expanded: true, Color: "#2B5058", Opacity: 1);
                // 头部左上角是锚点；为向上／向左展开也保留整段正文空间。
                var envelope = Rect.Empty;
                foreach (var direction in Enum.GetValues<HeaderPosition>())
                {
                    var bounds = FolderGeometry.For(original with { X = 0, Y = 0, HeaderPosition = direction }, area.Scale);
                    envelope.Union(new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height));
                }
                var envelopeRecord = original with { HeaderWidth = envelope.Width / area.Scale,
                    HeaderHeight = 0, BodyHeight = envelope.Height / area.Scale };
                var placed = DesktopCheckSession.PlaceRecords([envelopeRecord], area, new Rect(area.X, area.Y, 0, 0))[0];
                original = original with { X = placed.X - (int)envelope.X, Y = placed.Y - (int)envelope.Y };
                var directory = Path.Combine(root, original.Name);
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, ".kage-folder-id"), original.Id.ToString("N"));
                foreach (var name in new[] { "工作计划.docx", "界面参考图.png", "预算与支出汇总.xlsx", "README.md" })
                    File.WriteAllText(Path.Combine(directory, name), "隔离视觉夹具，不是用户文件。");
                var disk = new JsonWorkspaceStore(Path.Combine(session.DirectoryPath, "状态"));
                disk.Save(new WorkspaceState { Root = root, Folders = [original] });
                IDesktopWorkspace workspace = new DesktopWorkspace(disk, new NoStartup());
                Require((await workspace.InitializeAsync(displays)).Succeeded, "隔离工作区初始化");
                background = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                    ShowInTaskbar = false, ShowActivated = false,
                    Background = new SolidColorBrush(Color.FromRgb(18, 49, 58)), Width = envelope.Width / area.Scale + 64, Height = envelope.Height / area.Scale + 64 };
                background.Show();
                var backgroundHandle = new WindowInteropHelper(background).Handle;
                var host = WindowsDesktop.Attach(backgroundHandle);
                // 采样点必须在背景客户区内，不能采到其系统非客户区边缘。
                Require(host != IntPtr.Zero && WindowsDesktop.Position(backgroundHandle, host,
                    placed.X - (int)(32 * area.Scale), placed.Y - (int)(32 * area.Scale),
                    (int)(envelope.Width + 64 * area.Scale), (int)(envelope.Height + 64 * area.Scale)), "仅在隔离面板后方建立已知颜色背景");
                runtime = new Runtime(workspace);
                var header = runtime.Headers[original.Id];
                await header.Contents.IconsLoaded;
                foreach (var direction in Enum.GetValues<HeaderPosition>())
                {
                    var edit = workspace.BeginAppearance(original.Id)!;
                    Require(edit.SetHeaderPosition(direction).Succeeded, direction + " 方向草稿有效");
                    Require((await workspace.ApplyAppearanceAsync(edit)).Succeeded, direction + " 方向保存");
                    runtime.Render();
                    await Capture(direction + "-不透明.png");
                    var headPixel = Sample(HeaderSample());
                    var bodyPixel = Sample(BodySample());
                    Require(Near(bodyPixel, 43, 80, 88) && headPixel.R > bodyPixel.R && headPixel.G > bodyPixel.G,
                        direction + " 实际头部提亮、正文保持指定颜色");
                    Require(Near(Sample(header.Surface.PointToScreen(new Point(.5, .5))), 18, 49, 58),
                        direction + " 圆角外侧实际露出后方画面");
                    await session.Input.ClickAsync(DesktopInputTarget.For(runtime, header, header.MenuButton));
                    await DesktopCheckSession.WaitAsync(() => header.ContextMenu?.IsOpen == true, "真实菜单按钮未打开 Folder 菜单");
                    Require(header.ContextMenu!.Items.OfType<MenuItem>().Any(m => Equals(m.Header, "样式…")), direction + " 菜单复用样式入口");
                    header.ContextMenu.IsOpen = false;
                    await session.Input.ClickAsync(DesktopInputTarget.For(runtime, header, header.ExpandButton));
                    await DesktopCheckSession.WaitAsync(() => !header.Record.Expanded, "真实折叠未完成");
                    await Capture(direction + "-折叠.png");
                    Require(!header.Contents.IsVisible, direction + " 折叠仅保留完整圆角头部");
                    await session.Input.ClickAsync(DesktopInputTarget.For(runtime, header, header.ExpandButton));
                    await DesktopCheckSession.WaitAsync(() => header.Record.Expanded, "真实展开未完成");
                }
                var reset = workspace.BeginAppearance(original.Id)!;
                reset.SetHeaderPosition(HeaderPosition.Top);
                Require((await workspace.ApplyAppearanceAsync(reset)).Succeeded, "恢复上方头部");
                runtime.Render();
                var beforeDrag = header.Record;
                var shift = (int)Math.Round(4 * area.Scale);
                await session.Input.HoldPointerAsync(DesktopInputTarget.For(runtime, header, header.NameDisplay,
                    () => new Point(20, 10)), async hold =>
                {
                    await hold.MoveAsync(new Point(hold.Start.X + shift, hold.Start.Y + shift));
                    await DesktopCheckSession.WaitAsync(() => runtime.Interacting && header.Record.X != beforeDrag.X, "真实头部拖动未进入预览");
                });
                await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "真实头部拖动未结束");
                Require(header.Record.X == beforeDrag.X + shift && header.Record.Y == beforeDrag.Y + shift
                    && workspace.Snapshot.Folders.Single().Folder == header.Record, "新外观的真实头部拖动保持物理位移并提交");
                var beforeResize = header.Record;
                await session.Input.HoldPointerAsync(DesktopInputTarget.For(runtime, header, header.HeaderDivider,
                    () => new Point(20, header.HeaderDivider.ActualHeight / 2)), async hold =>
                {
                    await hold.MoveAsync(new Point(hold.Start.X, hold.Start.Y + shift));
                    await DesktopCheckSession.WaitAsync(() => runtime.Interacting && header.Record.HeaderHeight > beforeResize.HeaderHeight,
                        "真实头部分隔线未进入缩放预览");
                });
                await DesktopCheckSession.WaitAsync(() => !runtime.Interacting, "真实分隔线缩放未结束");
                var beforeBounds = FolderGeometry.For(beforeResize, area.Scale);
                var afterBounds = FolderGeometry.For(header.Record, area.Scale);
                Require(Math.Abs(header.Record.HeaderHeight - beforeResize.HeaderHeight - 4) < 1e-9
                    && Math.Abs(header.Record.BodyHeight - beforeResize.BodyHeight + 4) < 1e-9
                    && (beforeBounds.X, beforeBounds.Y, beforeBounds.Width, beforeBounds.Height)
                        == (afterBounds.X, afterBounds.Y, afterBounds.Width, afterBounds.Height),
                    "贯穿分隔线可真实缩放，头部与正文等量增减且完整物理外框保持不变");
                foreach (var opacity in new[] { .5, 0d })
                {
                    var edit = workspace.BeginAppearance(original.Id)!;
                    edit.SetOpacity(opacity);
                    Require((await workspace.ApplyAppearanceAsync(edit)).Succeeded, "保存透明度 " + opacity);
                    runtime.Render();
                    await Capture("透明度-" + opacity + ".png");
                    var headPixel = Sample(HeaderSample()); var bodyPixel = Sample(BodySample());
                    if (opacity == 0)
                        Require(Near(headPixel, 18, 49, 58) && Near(bodyPixel, 18, 49, 58), "零背景不残留头部提亮色或正文着色");
                    else
                        Require(Near(bodyPixel, 31, 65, 73) && Near(headPixel, 37, 70, 78), "半透明头部向白混合6%，与正文单独合成，无重复背景 alpha");
                }
                var frost = workspace.BeginAppearance(original.Id)!;
                frost.SetFrosted(true); frost.SetOpacity(0);
                Require((await workspace.ApplyAppearanceAsync(frost)).Succeeded, "保存完全透明毛玻璃");
                runtime.Render();
                await DesktopCheckSession.WaitAsync(() => header.FrostedVisible, "真实毛玻璃未挂接");
                await session.Input.ClickAsync(DesktopInputTarget.For(runtime, header, header.MenuButton));
                await DesktopCheckSession.WaitAsync(() => header.ContextMenu?.IsOpen == true, "透明毛玻璃菜单未打开");
                header.ContextMenu!.IsOpen = false;
                Require(header.FrostedVisible, "零背景 alpha 下菜单仍通过真实原生输入打开");
                var tint = workspace.BeginAppearance(original.Id)!; tint.SetOpacity(.68);
                Require((await workspace.ApplyAppearanceAsync(tint)).Succeeded, "保存毛玻璃和半透明外观");
                runtime.Render();
                await Capture("毛玻璃-基础外观.png");
                Require(header.Surface.CornerRadius.TopLeft == FolderVisualStyle.CornerRadius, "前景圆角和原生毛玻璃共用尺寸");
                exit = 0;

                async Task Capture(string file)
                {
                    await DesktopCheckSession.CaptureAsync(Path.Combine(evidence, file), () => [header], () => { });
                    if (!header.TryGetVisibleBounds(out var bounds)) throw new IOException("无法取得面板截图范围。");
                    using var panel = new System.Drawing.Bitmap(bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
                    using (var graphics = System.Drawing.Graphics.FromImage(panel))
                        graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, panel.Size);
                    panel.Save(Path.Combine(evidence, Path.GetFileNameWithoutExtension(file) + "-面板.png"), System.Drawing.Imaging.ImageFormat.Png);
                    File.AppendAllText(log, "画面：" + file + "\n");
                }
                Point HeaderSample() => header.HeaderInput.PointToScreen(FolderGeometry.Side(header.Record)
                    ? new Point(-4, header.HeaderInput.ActualHeight / 2) : new Point(header.HeaderInput.ActualWidth / 2, 2));
                Point BodySample() => header.Contents.PointToScreen(new Point(-4, header.Contents.ActualHeight / 2));
                System.Drawing.Color Sample(Point point)
                {
                    using var pixel = new System.Drawing.Bitmap(1, 1);
                    using var graphics = System.Drawing.Graphics.FromImage(pixel);
                    graphics.CopyFromScreen((int)Math.Round(point.X), (int)Math.Round(point.Y), 0, 0, new System.Drawing.Size(1, 1));
                    var value = pixel.GetPixel(0, 0);
                    File.AppendAllText(log, $"像素 {point}：{value.R},{value.G},{value.B}\n");
                    return value;
                }
            }
            catch (Exception error) { File.AppendAllText(log, "失败：" + error + "\n"); }
            finally
            {
                try { await session.RestoreAsync(); File.AppendAllText(log, "恢复完成：临时窗口、鼠标与桌面状态已恢复。\n"); }
                catch (Exception error) { exit = 1; File.AppendAllText(log, "恢复失败：" + error + "\n"); }
                app.Shutdown();
            }
        };
        app.Run();
        return exit;
        void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); File.AppendAllText(log, "通过：" + message + "\n"); }
    }

    private static bool Near(System.Drawing.Color color, int r, int g, int b) => Math.Abs(color.R - r) <= 3 && Math.Abs(color.G - g) <= 3 && Math.Abs(color.B - b) <= 3;
    private sealed class NoStartup : IStartupRegistration
    { public string LaunchCommand => "隔离外观检查不注册自启"; public string? ReadCommand() => null; public void WriteCommand(string? command) => throw new InvalidOperationException(); }
}
