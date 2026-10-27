using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Kage.Workspace;

namespace Kage.Desktop;

// 用真实普通窗口遮挡、物理输入和屏幕像素检查 Folder 激活后是否仍处于桌面层。
internal static class NativeFolderZOrderChecks
{
    internal static int Run(bool plain = false)
    {
        using var session = new DesktopCheckSession("native-host-zorder");
        var evidence = DesktopCheckSession.EvidenceFor("native-host-zorder");
        var log = Path.Combine(evidence, "zorder.txt");
        var errors = new List<Exception>();
        var observations = new List<object>();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null; Window? covering = null;
        FolderHeader? header = null;
        var ownedWindows = new List<IntPtr>();
        var exit = 1;
        session.Defer(() => runtime?.Dispose());
        session.Defer(() => covering?.Close());
        session.Defer(() => { if (header?.ContextMenu != null) header.ContextMenu.IsOpen = false; });
        app.Startup += async (_, _) =>
        {
            try
            {
                File.WriteAllText(log, "普通应用遮挡与 Folder 激活后的真实层级检查\n");
                File.AppendAllText(log, $"PID={Environment.ProcessId}；隔离目录={session.DirectoryPath}\n");
                var displays = WindowsDesktop.Displays();
                var area = displays.OrderByDescending(d => (long)d.Width * d.Height).First();
                var root = Path.Combine(session.DirectoryPath, "内容");
                var source = new FolderRecord(Guid.NewGuid(), "层级与输入夹具", HeaderWidth: 480, BodyHeight: 240,
                    Expanded: true, Frosted: !plain, Opacity: 0, Color: "#18334A");
                var record = DesktopCheckSession.PlaceRecords([source], area, Rect.Empty)[0];
                var content = Path.Combine(root, record.Name); Directory.CreateDirectory(content);
                File.WriteAllText(Path.Combine(content, ".kage-folder-id"), record.Id.ToString("N"));
                var paths = new[] { "01.txt", "02.txt", "03.txt" }.Select(name => Path.Combine(content, name)).ToArray();
                var bytes = System.Text.Encoding.UTF8.GetBytes("保留真实内容");
                foreach (var path in paths) File.WriteAllBytes(path, bytes);
                var disk = new JsonWorkspaceStore(Path.Combine(session.DirectoryPath, "状态"));
                disk.Save(new WorkspaceState { Root = root, Folders = [record] });
                IDesktopWorkspace workspace = new DesktopWorkspace(disk, new NoStartup());
                Require((await workspace.InitializeAsync(displays)).Succeeded, "正式工作区加载隔离记录与三个真实文件");
                session.ShowDesktop(); runtime = new Runtime(workspace); header = runtime.Headers[record.Id];
                await DesktopCheckSession.WaitAsync(() => plain ? header.NativeHost.Attached && !header.FrostedVisible : header.FrostedVisible,
                    plain ? "普通夹具尚未真实挂接" : "材质夹具尚未真实挂接");
                await header.Contents.IconsLoaded; header.UpdateLayout();
                Require(header.Contents.Items.Items.Count == 3, "真实展示包含全部夹具文件");
                ownedWindows.Add(header.Handle); ownedWindows.Add(header.NativeHost.Background);
                var color = Color.FromRgb(177, 41, 131);
                covering = new Window { Title = "Kage 层级验收普通应用", WindowStyle = WindowStyle.None,
                    ResizeMode = ResizeMode.NoResize, Left = record.X / area.Scale + 320, Top = record.Y / area.Scale,
                    Width = 220, Height = 288, Background = new SolidColorBrush(color),
                    Content = new TextBlock { Text = "普通应用应保持覆盖", Foreground = Brushes.White, Margin = new Thickness(12) } };
                covering.Show(); covering.Activate();
                var coverHandle = new WindowInteropHelper(covering).Handle; ownedWindows.Add(coverHandle);
                var overlap = covering.PointToScreen(new Point(70, 130));
                await DesktopCheckSession.WaitAsync(() => WindowsDesktop.WindowFromPoint(Pixel(overlap)) == coverHandle,
                    "普通应用尚未覆盖 Folder 右侧");
                await Task.Delay(200);
                Observe("01-普通应用初始覆盖");
                Require(IsCovering(), "普通应用初始遮挡的真实命中与物理像素一致");

                var item = header.Contents.Items.Items.Cast<ListBoxItem>().Single(i => (string)i.Tag == paths[0]);
                var icon = ((Grid)item.Content).Children.OfType<Image>().First();
                await session.Input.ClickAsync(DesktopInputTarget.For(runtime, header, icon));
                await DesktopCheckSession.WaitAsync(() => header.Contents.SelectedPaths().SequenceEqual(new[] { paths[0] }),
                    "真实点击未选择左侧未遮挡图标");
                await Task.Delay(180);
                Observe("02-点击Folder图标后");
                Check(IsCovering(), "点击未遮挡图标取得焦点后，普通应用仍覆盖交叠区");
                await session.Input.KeyAsync(DesktopInputTarget.For(runtime, header, icon), 0x41, 0x11);
                Require(header.Contents.SelectedPaths().OrderBy(p => p).SequenceEqual(paths.OrderBy(p => p)),
                    "真实 Ctrl+A 只选择当前 Folder 的三个文件");
                Observe("03-Folder全选后");
                Check(IsCovering(), "Folder 键盘选择后仍不覆盖普通应用");

                // 沿已有头部菜单进入正式改名窗口，不提前增加 F2 或其他新入口。
                await session.Input.RightClickAsync(DesktopInputTarget.For(runtime, header, header.HeaderInput,
                    () => new Point(60, 20)));
                await DesktopCheckSession.WaitAsync(() => header.ContextMenu?.IsOpen == true, "真实头部右键菜单未打开");
                var menu = header.ContextMenu!;
                var rename = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "重命名…"));
                var menuSource = PresentationSource.FromVisual(rename) as HwndSource
                    ?? throw new InvalidOperationException("改名菜单没有真实 HWND");
                Point MenuPoint()
                {
                    if (!menu.IsOpen || !rename.IsVisible) throw new InvalidOperationException("真实改名菜单目标已失效");
                    rename.UpdateLayout(); var point = rename.PointToScreen(new Point(rename.ActualWidth / 2, rename.ActualHeight / 2));
                    if (GetAncestor(WindowsDesktop.WindowFromPoint(Pixel(point)), 2) != menuSource.Handle)
                        throw new InvalidOperationException("改名菜单实际落点被遮挡");
                    return point;
                }
                await session.Input.ClickAsync(new DesktopInputTarget(rename.Dispatcher, "Folder头部重命名菜单",
                    () => Task.FromResult(MenuPoint()), MenuPoint));
                await DesktopCheckSession.WaitAsync(() => runtime.ActiveFolderAction?.IsVisible == true, "正式改名窗口未打开");
                var dialog = runtime.ActiveFolderAction!; ownedWindows.Add(new WindowInteropHelper(dialog).Handle);
                session.Defer(() => { if (dialog.IsVisible) dialog.Close(); });
                var originalClipboard = Clipboard.GetDataObject();
                session.Defer(() => { if (originalClipboard == null) Clipboard.Clear(); else Clipboard.SetDataObject(originalClipboard, true); });
                const string typed = "真实键盘层级检查";
                Clipboard.SetText(typed);
                var textTarget = DesktopInputTarget.For(runtime, dialog, dialog.NameInput);
                await session.Input.ClickAsync(textTarget);
                await session.Input.KeyAsync(textTarget, 0x41, 0x11);
                await session.Input.KeyAsync(textTarget, 0x56, 0x11);
                Require(dialog.NameInput.Text == typed, "正式改名输入框接受真实 Ctrl+V 文字输入");
                await session.Input.KeyAsync(textTarget, 0x41, 0x11);
                Require(dialog.NameInput.SelectedText == typed, "正式文字输入框的真实 Ctrl+A 选择完整文本");
                await session.Input.KeyAsync(textTarget, 0x1B);
                await DesktopCheckSession.WaitAsync(() => !dialog.IsVisible, "真实 Esc 未取消改名窗口");
                Require(header.Record.Name == record.Name && Directory.Exists(content)
                    && paths.All(path => File.ReadAllBytes(path).SequenceEqual(bytes)), "取消文字操作保留正式名称、目录及全部文件字节");
                Observe("04-取消文字输入后");
                Check(IsCovering(), "关闭正常文字窗口后，Folder 仍保持桌面层级");

                bool IsCovering()
                {
                    var pixel = ReadPixel(overlap);
                    return WindowsDesktop.WindowFromPoint(Pixel(overlap)) == coverHandle
                        && Math.Abs(pixel.R - color.R) <= 6 && Math.Abs(pixel.G - color.G) <= 6 && Math.Abs(pixel.B - color.B) <= 6;
                }
                void Observe(string stage)
                {
                    var pixel = ReadPixel(overlap);
                    observations.Add(new { stage, qpc = System.Diagnostics.Stopwatch.GetTimestamp(), overlap,
                        hit = WindowsDesktop.WindowFromPoint(Pixel(overlap)).ToInt64(), cover = coverHandle.ToInt64(),
                        foreground = GetForegroundWindow().ToInt64(), folder = header.Handle.ToInt64(),
                        pixel = new { pixel.R, pixel.G, pixel.B }, folderFocus = header.IsKeyboardFocusWithin,
                        popupOwner = GetWindow(header.Handle, 4).ToInt64() });
                    var bounds = FolderGeometry.For(record, area.Scale);
                    using var bitmap = new System.Drawing.Bitmap(bounds.Width + (int)Math.Ceiling(80 * area.Scale), bounds.Height);
                    using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
                        graphics.CopyFromScreen(bounds.X, bounds.Y, 0, 0, bitmap.Size);
                    bitmap.Save(Path.Combine(evidence, stage + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            catch (Exception error) { errors.Add(error); }
            finally
            {
                try
                {
                    try { await session.RestoreAsync(); File.AppendAllText(log, "会话恢复步骤完成。\n"); }
                    catch (Exception error) { errors.Add(error); }
                    try
                    {
                        Require(ownedWindows.All(h => !WindowsDesktop.IsWindow(h)), "全部隔离窗口已销毁");
                        Require(!session.Input.HasPendingInput && (WindowsDesktop.GetAsyncKeyState(1) & 0x8000) == 0,
                            "真实输入责任和左键已释放");
                    }
                    catch (Exception error) { errors.Add(error); }
                    try
                    {
                        File.WriteAllText(Path.Combine(evidence, "observations.json"), JsonSerializer.Serialize(observations, new JsonSerializerOptions { WriteIndented = true }));
                        File.AppendAllText(log, errors.Count == 0 ? "检查及恢复完成。\n" : "检查／恢复错误：" + new AggregateException(errors) + "\n");
                    }
                    catch (Exception error) { errors.Add(error); }
                    exit = errors.Count == 0 ? 0 : 1;
                    if (errors.Count != 0)
                    {
                        try { Console.Error.WriteLine(new AggregateException("Folder 层级检查失败。", errors)); }
                        catch (Exception reporting)
                        {
                            errors.Add(reporting);
                            try { File.AppendAllText(log, "标准错误报告也失败：" + new AggregateException(errors) + "\n"); }
                            catch (Exception diagnostic) { errors.Add(diagnostic); }
                        }
                    }
                }
                finally { app.Shutdown(); }
            }
        };
        app.Run(); return exit;
        void Require(bool value, string message)
        { if (!value) throw new InvalidOperationException(message); File.AppendAllText(log, "通过：" + message + "\n"); }
        void Check(bool value, string message)
        { if (value) Require(true, message); else { errors.Add(new InvalidOperationException(message)); File.AppendAllText(log, "失败：" + message + "\n"); } }
    }
    private static WindowsDesktop.POINT Pixel(Point point) => new() { X = (int)Math.Round(point.X), Y = (int)Math.Round(point.Y) };
    private static System.Drawing.Color ReadPixel(Point point)
    {
        using var bitmap = new System.Drawing.Bitmap(1, 1);
        using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
            graphics.CopyFromScreen((int)Math.Round(point.X), (int)Math.Round(point.Y), 0, 0, bitmap.Size);
        return bitmap.GetPixel(0, 0);
    }
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    private sealed class NoStartup : IStartupRegistration
    { public string LaunchCommand => "层级检查不注册自启"; public string? ReadCommand() => null; public void WriteCommand(string? command) => throw new InvalidOperationException(); }
}
