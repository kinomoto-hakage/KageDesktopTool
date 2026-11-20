using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kage.Workspace;
using static Kage.Desktop.StyleDialogChecks;
using Forms = System.Windows.Forms;

namespace Kage.Desktop;

// 真实外观窗口、调色盘和托盘使用隔离工作区，不读写用户的正式设置。
internal static class AppearanceChecks
{
    internal static int Run()
    {
        using var session = new DesktopCheckSession("appearance");
        var fixture = session.DirectoryPath;
        var evidence = DesktopCheckSession.EvidenceFor("desktop-folder");
        Directory.CreateDirectory(fixture);
        Directory.CreateDirectory(evidence);
        var log = Path.Combine(evidence, "appearance-session.txt");
        File.WriteAllText(log, "06 外观、图标及调色盘 Windows 会话检查\n");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null;
        session.Defer(() => runtime?.Dispose());
        var result = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                using (var builtIn = System.Drawing.Icon.ExtractAssociatedIcon(Path.Combine(AppContext.BaseDirectory, "KageDesktopTool.exe")))
                using (var expected = new System.Drawing.Icon(Path.Combine(AppContext.BaseDirectory, "Assets", "app-d.ico"), builtIn!.Size))
                using (var actualPixels = builtIn.ToBitmap())
                using (var expectedPixels = expected.ToBitmap())
                    Check(Enumerable.Range(0, actualPixels.Width).All(x => Enumerable.Range(0, actualPixels.Height)
                        .All(y => actualPixels.GetPixel(x, y) == expectedPixels.GetPixel(x, y))), "发布 EXE 内置图标与已选 D 资源一致");
                var store = new JsonWorkspaceStore(Path.Combine(fixture, "状态"));
                IDesktopWorkspace workspace = new DesktopWorkspace(store, new NoStartup());
                var displays = WindowsDesktop.Displays();
                Check((await workspace.InitializeAsync(displays)).Succeeded, "隔离工作区初始化");
                await workspace.SelectRootAsync(Path.Combine(fixture, "内容"));
                await workspace.CreateFolderAsync("外观预览");
                await workspace.CreateFolderAsync("独立外观");
                var first = workspace.Snapshot.Folders.First();
                File.WriteAllText(Path.Combine(first.ActualPath, "Windows 原生文件图标.txt"), "保留实际内容");
                // 原地展开不会移动其他 Folder；夹具先给展示部分留出真实空位。
                var other = workspace.BeginLayout(workspace.Snapshot.Folders.Last().Folder.Id)!;
                other.BeginDrag(0, 0); other.DragTo(600, 300); other.EndDrag();
                Check((await workspace.CommitLayoutAsync(other)).Succeeded, "隔离第二个 Folder 留出展示空位");
                Check((await workspace.ToggleFolderAsync(first.Folder.Id)).Succeeded, "真实隔离展示部分展开成功");
                session.ShowDesktop();
                await Task.Delay(650);
                runtime = new Runtime(workspace);
                var header = runtime.Headers[first.Folder.Id];
                Check(header.Host != IntPtr.Zero && WindowsDesktop.IsWindowVisible(header.Handle), "真实桌面透明窗口可见");
                await header.Contents.IconsLoaded.WaitAsync(TimeSpan.FromSeconds(15));
                header.TryGetVisibleBounds(out var originalBounds);
                var original = header.Record;
                var dialog = runtime.CreateAppearance(header.FolderId)!;
                dialog.Show();
                dialog.Activate();
                await Task.Delay(250);
                var dpi = VisualTreeHelper.GetDpi(dialog);
                File.AppendAllText(log, $"Windows={Environment.OSVersion.Version}；会话={System.Diagnostics.Process.GetCurrentProcess().SessionId}；窗口 DPI={dpi.PixelsPerInchX}；工作区={string.Join("；", displays.AsEnumerable())}。\n");
                Check(dialog.ResizeMode == ResizeMode.CanResize && dialog.Width == Math.Min(820, dialog.MaxWidth)
                    && dialog.Height == Math.Min(660, dialog.MaxHeight)
                    && !dialog.Hex.IsVisible && !dialog.Hex.IsKeyboardFocused, "样式窗口可缩放，自定义颜色初始折叠");
                var colors = Descendants<RadioButton>(dialog).ToArray();
                Check(colors.Select(AutomationProperties.GetName).SequenceEqual(new[]
                {
                    "珊瑚红 #A55B63", "琥珀黄 #C89B4B", "暖沙黄 #B69A67", "可可棕 #59514C",
                    "青瓷绿 #367F79", "松叶绿 #607C4A", "晴空蓝 #4679AB", "靛青蓝 #4B5973",
                    "藤萝紫 #785C96", "岩石灰 #666666", "雾银灰 #959BA3", "石墨灰 #3D434B"
                }) && colors.All(button => AutomationProperties.GetName(button).EndsWith((string)button.ToolTip, StringComparison.Ordinal))
                    && colors.Single(button => button.IsChecked == true) == colors[9],
                    "十二色名称、顺序、精确悬停与读屏名称完整，打开时准确选中原岩石灰");
                await Click(colors[1]);
                Check(header.Record.Color == "#C89B4B" && colors[1].IsChecked == true, "真实点击琥珀黄同步 Folder 预览与色板选中");
                var peer = new RadioButtonAutomationPeer(colors[2]);
                ((ISelectionItemProvider)peer.GetPattern(PatternInterface.SelectionItem)!).Select();
                Check(header.Record.Color == "#B69A67" && colors[2].IsChecked == true, "UI Automation 选色同步 Folder 预览和草稿");
                await Click(dialog.CustomColor);
                dialog.Hex.Text = "#1A2B3C";
                Check(dialog.Rgb.Select(field => field.Text).SequenceEqual(new[] { "26", "43", "60" }), "HEX 控件同步 RGB");
                Check(colors.All(button => button.IsChecked != true)
                    && Descendants<TextBlock>(dialog).Any(text => text.Text.Contains("自定义  #1A2B3C")), "非精确匹配显示自定义");
                dialog.Rgb[0].Text = "255";
                Check(dialog.Hex.Text == "#FF2B3C", "RGB 控件同步 HEX");
                dialog.Hex.Text = "#GG0000";
                Check(!dialog.ApplyButton.IsEnabled && AutomationProperties.GetItemStatus(dialog.Hex).Length != 0
                    && header.Record.Color == "#FF2B3C", "无效颜色保留真实有效预览，行内提示并禁用应用");
                await StyleDialogChecks.SelectCategoryAsync(session.Input, runtime, dialog, dialog.MaterialTab);
                Check(dialog.Error.Text.Contains("HEX") && !dialog.ApplyButton.IsEnabled, "切换分类后仍显示错误并禁止应用");
                await StyleDialogChecks.SelectCategoryAsync(session.Input, runtime, dialog, dialog.ColorTab);
                Check(dialog.CustomColor.IsExpanded && dialog.Hex.Text == "#GG0000" && !dialog.ApplyButton.IsEnabled,
                    "回到颜色保留展开状态和待修正文本");
                await Click(colors[6]);
                Check(dialog.ApplyButton.IsEnabled && dialog.Rgb[0].Text == "70", "色板颜色同步并清除输入错误");
                dialog.Rgb[1].Text = "";
                await Click(colors[6]);
                Check(dialog.ApplyButton.IsEnabled && dialog.Rgb[1].Text == "121", "重新选择已选色可显式修正不完整的 RGB");
                dialog.Transparency.Value = 100;
                Check(((SolidColorBrush)header.Surface.Background).Color.A == 0, "滑块即时完全透明背景");
                Check(header.Opacity == 1 && header.Surface.Opacity == 1 && header.Contents.Opacity == 1, "透明度只作用于背景画刷");
                header.UpdateLayout();
                var item = (ListBoxItem)header.Contents.Items.Items[0];
                var content = (Grid)item.Content;
                var image = (Image)content.Children[0];
                var text = (TextBlock)content.Children[1];
                Check(image.Source != null && image.Opacity == 1 && text.Opacity == 1
                    && ((SolidColorBrush)text.Foreground).Color.A == 255, "Windows 图标及文件名保持不透明");
                Render(header.Surface, "06-完全透明背景.png");
                dialog.Transparency.Value = 75;
                Check(((SolidColorBrush)header.Surface.Background).Color.A == 64, "75% 透明度实时改变背景");
                await workspace.RefreshAsync(displays);
                runtime.Render();
                Check(((SolidColorBrush)header.Surface.Background).Color.A == 64, "后台刷新保留尚未应用的实时预览");
                header.TryGetVisibleBounds(out var previewBounds);
                Check(originalBounds.Equals(previewBounds) && workspace.Snapshot.Folders.Single(f => f.Folder.Id == header.FolderId).Folder == original,
                    "预览不改变实际 HWND 边界及正式样式与布局记录");
                Render(header.Surface, "06-半透明预览.png");
                Render(dialog, "06-外观设置.png");

                var owner = new WindowInteropHelper(dialog).Handle;
                Check(GetForegroundWindow() == owner, "真实鼠标操作后样式窗口保持前台");
                var nativeFocused = false;
                var owned = false;
                var ticks = 0;
                using (var timer = new Forms.Timer { Interval = 400 })
                {
                    timer.Tick += (_, _) =>
                    {
                        var popup = GetWindow(owner, 6);
                        if (popup == IntPtr.Zero || popup == owner) return;
                        owned = GetWindow(popup, 4) == owner && !IsWindowEnabled(owner);
                        nativeFocused = GetForegroundWindow() == popup;
                        if ((!owned || !nativeFocused) && ++ticks < 10) return;
                        File.AppendAllText(log, $"调色盘 HWND={popup}，owner={owner}，实际 owner={GetWindow(popup, 4)}，前台={GetForegroundWindow()}\n");
                        timer.Stop();
                        PostMessage(popup, 0x111, new IntPtr(2), IntPtr.Zero);
                    };
                    timer.Start();
                    await Click(dialog.ColorPicker);
                    await DesktopCheckSession.WaitAsync(() => owned && nativeFocused && dialog.ColorPicker.IsKeyboardFocused,
                        "原生调色盘关闭后未恢复按钮焦点。");
                    timer.Stop();
                }
                Check(owned && nativeFocused, "原生调色盘正确拥有 owner 并取得前台焦点");
                Check(dialog.Interaction.Color == "#4679AB", "取消原生调色盘保留草稿颜色");

                dialog.Width = 340;
                dialog.Height = 475;
                dialog.UpdateLayout();
                var preview = Descendants<StyleFolderPreview>(dialog).Single();
                var settings = (ScrollViewer)dialog.ColorTab.Content;
                Check(Math.Abs(preview.ActualHeight - 115) <= 2 && settings.ScrollableHeight > 0 && dialog.ApplyButton.IsVisible,
                    "实际 DPI 下窄短窗口压缩预览且只滚动设置区域");
                settings.ScrollToBottom();
                dialog.UpdateLayout();
                WindowsDesktop.GetWindowRect(owner, out var shortBounds);
                var cancel = Descendants<Button>(dialog).Single(button => button.IsCancel);
                Check(new[] { dialog.ApplyButton, cancel }.All(button =>
                {
                    var topLeft = button.PointToScreen(new Point());
                    var bottomRight = button.PointToScreen(new Point(button.ActualWidth, button.ActualHeight));
                    return button.IsVisible && topLeft.X >= shortBounds.Left && topLeft.Y >= shortBounds.Top
                        && bottomRight.X <= shortBounds.Right && bottomRight.Y <= shortBounds.Bottom;
                }), "滚动设置后应用和取消完整留在实际窗口范围内");
                Check(GetForegroundWindow() == owner, "短窄截图时样式窗口保持前台");
                await DesktopCheckSession.CaptureAsync(Path.Combine(evidence, "06-短窄窗口-物理.png"), () => [header], () => dialog.Activate());
                await session.Input.KeyAsync(DesktopInputTarget.For(runtime, dialog, dialog.ColorTab), 0x1B);
                Check(!dialog.IsVisible && ((SolidColorBrush)header.Surface.Background).Color.A == 173 && header.Record == original,
                    "真实 Esc 恢复打开前外观及几何");

                dialog = runtime.CreateAppearance(header.FolderId)!;
                dialog.Show();
                dialog.Hex.Text = "#123456";
                dialog.Transparency.Value = 75;
                await dialog.ApplyAsync();
                Check(!dialog.IsVisible && header.Record.Color == "#123456" && header.Record.Opacity == .25, "真实应用入口保存外观并关闭窗口");
                runtime.ShowSettings();
                foreach (var option in IconChoices.Options)
                {
                    var selection = await runtime.SelectIconAsync(option.Key);
                    Check(workspace.Snapshot.IconChoice == option.Key && runtime.Tray.Icon != null, "托盘候选可切换 " + option.Name + "：" + selection.Message);
                    Check(app.Windows.Cast<Window>().All(window => ReferenceEquals(window.Icon, Runtime.ApplicationIcon)), "所有已打开窗口采用所选图标");
                    var icons = (Forms.ToolStripMenuItem)runtime.Tray.ContextMenuStrip!.Items[2];
                    Check(icons.DropDownItems.Cast<Forms.ToolStripMenuItem>().Single(menu => menu.Checked).Text == option.Name, "托盘选中标记正确");
                }
                await runtime.SelectIconAsync("b");
                runtime.Dispose();
                workspace = new DesktopWorkspace(store, new NoStartup());
                await workspace.InitializeAsync(displays);
                runtime = new Runtime(workspace);
                Check(workspace.Snapshot.IconChoice == "b" && ReferenceEquals(runtime.Controller.Icon, Runtime.ApplicationIcon), "重启加载保存的 B 图标及窗口图标");
                Check(runtime.Headers[first.Folder.Id].Record.Color == "#123456"
                    && runtime.Headers.Values.Single(h => h.FolderId != first.Folder.Id).Record.Color == "#666666", "真实重启恢复各 Folder 独立外观");
                Check(File.ReadAllText(Path.Combine(first.ActualPath, "Windows 原生文件图标.txt")) == "保留实际内容", "内容字节保留");
                result = 0;
                File.AppendAllText(log, "全部检查通过。\n");

                Task Click(FrameworkElement element) => session.Input.ClickAsync(DesktopInputTarget.For(runtime, dialog, element));
            }
            catch (Exception e) { File.AppendAllText(log, "失败：" + e + "\n"); }
            finally
            {
                try { await session.RestoreAsync(); File.AppendAllText(log, "恢复完成：窗口、隔离夹具和鼠标。\n"); }
                catch (Exception error) { result = 1; File.AppendAllText(log, "恢复失败：" + error + "\n"); }
                app.Shutdown();
            }
        };
        app.Run();
        return result;

        void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
            File.AppendAllText(log, "通过：" + message + "\n");
        }

        void Render(FrameworkElement visual, string name)
        {
            visual.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth), (int)Math.Ceiling(visual.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(evidence, name));
            png.Save(file);
        }

    }

    private sealed class NoStartup : IStartupRegistration
    {
        public string LaunchCommand => "隔离检查，不注册自启";
        public string? ReadCommand() => null;
        public void WriteCommand(string? command) => throw new InvalidOperationException("外观检查不得修改自启。");
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wp, IntPtr lp);
}
