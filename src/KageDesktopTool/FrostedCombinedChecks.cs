using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using Kage.Workspace;
using Microsoft.Win32;
using Windows.UI.ViewManagement;

namespace Kage.Desktop;

// 真实系统限制、四向多实例与 Explorer 重启的组合，始终恢复原系统设置。
internal static class FrostedCombinedChecks
{
    internal static int Run()
    {
        using var session = new DesktopCheckSession("frosted-combined");
        var fixture = session.DirectoryPath;
        var evidence = DesktopCheckSession.EvidenceFor("folder-frosted-strength");
        Directory.CreateDirectory(fixture); Directory.CreateDirectory(evidence);
        var journal = DesktopRecoveryChecks.CreateJournal(fixture, evidence);
        var log = Path.Combine(evidence, "03-combined.txt"); File.WriteAllText(log, "独立0/25/100/75%四向＋真实系统限制＋Explorer 生命周期组合\n");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var observeScreen = Environment.GetEnvironmentVariable("KAGE_CHECK_OBSERVE_SCREEN") == "1";
        Runtime? runtime = null; StyleDialog? dialog = null; Window? patternWindow = null; var exit = 1;
        Canvas? observationPattern = null;
        NativeFolderFailures.Scope? detachFailure = null;
        session.Defer(() => patternWindow?.Close());
        session.Defer(() => runtime?.Dispose());
        session.Defer(() => dialog?.Close());
        session.Defer(() => detachFailure?.Dispose());
        app.Startup += async (_, _) =>
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", true)!;
            var transparency = key.GetValue("EnableTransparency");
            var contrast = new HighContrast { Size = (uint)Marshal.SizeOf<HighContrast>() };
            var contrastChanged = false;
            session.Defer(async () =>
            {
                if (contrastChanged && !await Task.Run(() => SystemParametersInfo(0x43, contrast.Size, ref contrast, 3)))
                    throw new InvalidOperationException("恢复原高对比度设置失败。");
            });
            session.Defer(async () =>
            {
                if (transparency == null) key.DeleteValue("EnableTransparency", false); else key.SetValue("EnableTransparency", transparency, RegistryValueKind.DWord);
                await Task.Run(Broadcast);
                await Task.Delay(1000);
            });
            try
            {
                Require(SystemParametersInfo(0x42, contrast.Size, ref contrast, 0), "读取高对比度原设置");
                journal.CaptureSystemState(new { transparencyValuePresent = transparency != null, transparencyValue = transparency,
                    highContrastFlags = contrast.Flags, highContrastScheme = Marshal.PtrToStringUni(contrast.Scheme) });
                var ui = new UISettings();
                Require(ui.AdvancedEffectsEnabled && !SystemParameters.HighContrast, "组合验收从原无限制系统状态开始");
                var displays = WindowsDesktop.Displays(); var area = displays.First(); var scale = area.Scale;
                var root = Path.Combine(fixture, "内容");
                var records = Enum.GetValues<HeaderPosition>().Select((direction, i) => new FolderRecord(Guid.NewGuid(), $"组合 {direction}",
                    area.X + 280 + i % 2 * 650 + (direction == HeaderPosition.Right ? 360 : 0),
                    area.Y + 150 + i / 2 * 520 + (direction == HeaderPosition.Bottom ? 270 : 0),
                    HeaderWidth: 240, BodyHeight: 180, Expanded: true, HeaderPosition: direction,
                    NameOrientation: i % 2 == 0 ? NameOrientation.Horizontal : NameOrientation.Vertical, Color: "#426A7F", Opacity: 0,
                    Frosted: i != 3, FrostedStrength: new[] { 0, 25, 100, 75 }[i])).ToArray();
                records = DesktopCheckSession.PlaceRecords(records, area, new Rect(area.X + 1580, area.Y + 60, 800, 1320));
                File.AppendAllText(log, "避开已有实例后的夹具锚点：" + string.Join("；", records.Select(r => $"{r.Name}={r.X},{r.Y}")) + "\n");
                foreach (var record in records)
                { Directory.CreateDirectory(Path.Combine(root, record.Name)); File.WriteAllBytes(Path.Combine(root, record.Name, "原内容.bin"), [0, 42, 255]); }
                var store = new JsonWorkspaceStore(Path.Combine(fixture, "状态")); store.Save(new WorkspaceState { Root = root, Folders = records });
                IDesktopWorkspace workspace = new DesktopWorkspace(store, new NoStartup());
                Require((await workspace.InitializeAsync(displays)).Succeeded, "真实四向组合状态加载");
                session.ShowDesktop();
                await Task.Delay(700);
                runtime = new Runtime(workspace);
                await Wait(() => runtime.Headers.Values.Count(h => h.FrostedVisible) == 3, "三个正式开启实例显示毛玻璃，正式关闭实例保持关闭");
                var previewId = records[3].Id;
                var statePath = Path.Combine(fixture, "状态", "workspace.json");
                var originalJson = File.ReadAllBytes(statePath);
                dialog = runtime.CreateAppearance(previewId)!; dialog.WindowStartupLocation = WindowStartupLocation.Manual;
                dialog.Width = 430;
                dialog.Left = (area.X + 1600) / scale; dialog.Top = (area.Y + 80) / scale;
                dialog.Show(); dialog.Activate(); await Task.Delay(250);
                await StyleDialogChecks.SelectCategoryAsync(session.Input, runtime, dialog, dialog.MaterialTab);
                await session.Input.ClickAsync(DesktopInputTarget.For(runtime, dialog, dialog.Frosted,
                    () => new Point(15, dialog.Frosted.ActualHeight / 2)));
                await Wait(() => runtime.Headers.Values.All(h => h.FrostedVisible), "真实开关使第四个实例即时预览，四向同时显示");
                await DragStrength(25);
                await Click(dialog.ResetStrengthButton);
                Require(runtime.Headers[previewId].Record.FrostedStrength == 50 && dialog.StrengthValue.Text == "50%", "正式恢复默认即时预览50%");
                await KeyboardStrength25();
                Require(runtime.Headers[previewId].Record.FrostedStrength == 25 && dialog.StrengthValue.Text == "25%"
                    && File.ReadAllBytes(statePath).SequenceEqual(originalJson), "真实强度草稿25%不改变正式75%与磁盘");
                Require(!workspace.Snapshot.Folders.Single(f => f.Folder.Id == previewId).Folder.Frosted, "有效开启草稿没有提前保存");
                await Screenshot("02-03-四向预览开启.png");
                var oldBackdrops = runtime.Headers.Values.Select(h => h.Host).ToArray();
                var retainedHeader = runtime.Headers[previewId]; var retainedNative = retainedHeader.NativeHost;
                var retainedBackground = retainedNative.Background; var retainedForeground = retainedHeader.Handle;
                detachFailure = NativeFolderFailures.Inject(retainedNative, NativeFolderFailure.AttachExplorer, NativeFolderFailure.DetachForeground);
                key.SetValue("EnableTransparency", 0, RegistryValueKind.DWord); await Task.Run(Broadcast);
                await Wait(() => !ui.AdvancedEffectsEnabled && runtime.Headers.Values.All(h => !h.FrostedVisible), "真实关闭透明效果后四向全部暂停");
                Require(retainedNative.Retained && WindowsDesktop.Attached(retainedForeground, retainedBackground)
                    && !WindowsDesktop.IsWindowVisible(retainedForeground) && !WindowsDesktop.IsWindowVisible(retainedBackground)
                    && oldBackdrops.Where(h => h != retainedBackground).All(h => !WindowsDesktop.IsWindow(h))
                    && runtime.Headers.Values.Where(h => h.FolderId != previewId).All(h => WindowsDesktop.IsWindowVisible(h.Handle))
                    && dialog.FrostedStatus.Text.Contains("透明效果"), "真实暂停保留无法脱离的一对窗口，其余三个正常降级，样式实时解释原因");
                Require(dialog.FrostedStrength.IsEnabled, "真实系统暂停时正式滑块仍可编辑");
                await DragStrength(100);
                await Click(dialog.ApplyButton);
                await Wait(() => !dialog.IsVisible && dialog.Interaction.Closed
                    && workspace.Snapshot.Folders.Single(f => f.Folder.Id == previewId).Folder is { Frosted: true, FrostedStrength: 100 },
                    "真实暂停期间应用已完成异步保存并关闭样式窗口");
                Require(workspace.Snapshot.Folders.Single(f => f.Folder.Id == previewId).Folder is { Frosted: true, FrostedStrength: 100 }
                    && !runtime.Headers[previewId].FrostedVisible, "真实暂停期间应用保存100%，继续保留系统回退");
                dialog = runtime.CreateAppearance(previewId)!; dialog.WindowStartupLocation = WindowStartupLocation.Manual;
                dialog.Width = 430;
                dialog.Left = (area.X + 1600) / scale; dialog.Top = (area.Y + 80) / scale; dialog.Show(); dialog.Activate();
                await StyleDialogChecks.SelectCategoryAsync(session.Input, runtime, dialog, dialog.MaterialTab);
                await Click(dialog.ResetStrengthButton);
                Require(dialog.StrengthValue.Text == "50%" && dialog.FrostedStatus.Text.Contains("透明效果"), "真实暂停期间恢复默认仍可预览50%并显示原因");
                await KeyboardStrength25();
                await Task.Delay(1000); await Screenshot("02-03-四向真实透明暂停.png");
                await DesktopRecoveryChecks.RestartExplorerAsync(journal, async () =>
                {
                    await runtime.RefreshDesktopSessionAsync();
                    Require(runtime.Headers.Values.All(h => !h.FrostedVisible), "Explorer 退出期间停止旧效果且不绕过系统限制");
                }, async () =>
                {
                    detachFailure.Dispose(); detachFailure = null;
                    await Wait(() => runtime.DesktopAvailable && workspace.Snapshot.DesktopAvailable, "Explorer 新宿主恢复四个前景");
                    runtime.Render();
                    var restoredHeader = runtime.Headers[previewId];
                    var sameWindow = ReferenceEquals(restoredHeader, retainedHeader);
                    var restoredNative = restoredHeader.NativeHost;
                    var currentInput = restoredNative.Background;
                    File.AppendAllText(log, $"Explorer恢复原生实查：旧前景={retainedForeground}，有效={WindowsDesktop.IsWindow(retainedForeground)}，旧背景={retainedBackground}，有效={WindowsDesktop.IsWindow(retainedBackground)}，同一WPF={sameWindow}，旧宿主终结={retainedNative.Finalized}，背景槽={retainedNative.Background}，当前前景={restoredHeader.Handle}，父={WindowsDesktop.GetParent(restoredHeader.Handle)}，Explorer={WindowsDesktop.Host()}\n");
                    Require(!WindowsDesktop.IsWindow(retainedBackground)
                        && restoredNative.ForegroundValid && restoredNative.Attached && !restoredNative.FrostedAttached
                        && currentInput != IntPtr.Zero && currentInput != retainedBackground
                        && WindowsDesktop.Attached(restoredHeader.Handle, currentInput)
                        && (sameWindow ? !retainedNative.Retained
                            : retainedNative.Finalized && retainedNative.Background == IntPtr.Zero),
                        "Explorer恢复后旧材质窗口安全释放，按真实HWND复用或重建前景，暂停期间保留新的透明输入面");
                    Require(runtime.Headers.Count == 4 && runtime.Headers.Values.All(h => !h.FrostedVisible && WindowsDesktop.IsWindowVisible(h.Handle))
                        && runtime.Headers[previewId].Record is { Frosted: true, FrostedStrength: 25 }
                        && workspace.Snapshot.Folders.Single(f => f.Folder.Id == previewId).Folder.FrostedStrength == 100,
                        "真实 Explorer 重启后保持暂停、有效25%草稿及正式100%记录");
                    Require(workspace.Snapshot.Folders.Select(f => f.Folder).SequenceEqual(records.Select(r => r.Id == previewId ? r with { Frosted = true, FrostedStrength = 100 } : r)),
                        "Explorer 恢复不改变任何正式布局和样式");
                await Task.Delay(800); await Screenshot("02-03-Explorer恢复仍暂停.png");
                key.SetValue("EnableTransparency", 1, RegistryValueKind.DWord); await Task.Run(Broadcast);
                await Wait(() => ui.AdvancedEffectsEnabled && runtime.Headers.Values.All(h => h.FrostedVisible), "真实限制解除后按有效草稿自动恢复四向效果");
                Require(runtime.Headers[previewId].Record.FrostedStrength == 25, "限制解除选择最新有效25%而非已存100%");
                await Screenshot("02-03-Explorer后自动恢复.png");
                dialog.Close(); dialog = null;
                Require(runtime.Headers[previewId].Record is { Frosted: true, FrostedStrength: 100 } && runtime.Headers[previewId].FrostedVisible
                    && runtime.Headers.Values.Count(h => h.FrostedVisible) == 4, "Explorer 重建后取消恢复正式100%，其他三个实例不受影响");
                var pattern = new Canvas { Background = Brushes.DarkBlue };
                observationPattern = pattern;
                foreach (var record in records)
                {
                    var bounds = FolderGeometry.For(record, scale);
                    var stripe = new Border { Width = bounds.Width / scale / 2, Height = bounds.Height / scale + 160, Background = Brushes.White };
                    Canvas.SetLeft(stripe, (bounds.X - area.X) / scale); Canvas.SetTop(stripe, (bounds.Y - area.Y) / scale - 80);
                    pattern.Children.Add(stripe);
                }
                patternWindow = new Window { WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
                    Width = area.Width / scale, Height = area.Height / scale, Content = pattern }; patternWindow.Show();
                var patternHandle = new WindowInteropHelper(patternWindow).Handle;
                var patternHost = WindowsDesktop.Attach(patternHandle);
                Require(WindowsDesktop.Position(patternHandle, patternHost, area.X, area.Y, area.Width, area.Height), "真实宽边缘背景图案置于四向实例后方");
                var contrastNative = runtime.Headers[records[0].Id].NativeHost;
                var contrastBackground = contrastNative.Background;
                detachFailure = NativeFolderFailures.Inject(contrastNative, NativeFolderFailure.AttachExplorer, NativeFolderFailure.DetachForeground);
                key.SetValue("EnableTransparency", 0, RegistryValueKind.DWord); await Task.Run(Broadcast);
                var high = contrast; high.Flags |= 1; contrastChanged = true;
                Require(await Task.Run(() => SystemParametersInfo(0x43, high.Size, ref high, 3)), "Windows 接受真实高对比度开启");
                await Wait(() => SystemParameters.HighContrast && runtime.Headers.Values.All(h => !h.FrostedVisible), "真实高对比度暂停全部四向实例");
                key.SetValue("EnableTransparency", 1, RegistryValueKind.DWord); await Task.Run(Broadcast);
                await Wait(() => ui.AdvancedEffectsEnabled && runtime.FrostedEnvironment.HighContrast, "真实透明限制解除，高对比仍存在");
                Require(runtime.Headers.Values.All(h => !h.FrostedVisible), "同时存在的真实限制只解除透明一项时仍暂停");
                Require(contrastNative.Retained && contrastNative.ActualParent == contrastBackground,
                    "真实透明与高对比限制交叠期间，脱离失败仍只保留原背景");
                await Task.Delay(4000); await Screenshot("02-03-四向高对比稳定暂停.png");
                detachFailure.Dispose(); detachFailure = null;
                Require(await Task.Run(() => SystemParametersInfo(0x43, contrast.Size, ref contrast, 3)), "恢复原高对比度设置"); contrastChanged = false;
                await Wait(() => !SystemParameters.HighContrast && runtime.Headers.Values.All(h => h.FrostedVisible), "真实高对比度解除自动恢复四向效果");
                Require(!WindowsDesktop.IsWindow(contrastBackground) && !contrastNative.Retained,
                    "故障与真实高对比限制解除后，释放保留背景并沿原主题恢复时机重建");
                await Task.Delay(3000); await Screenshot("02-03-四向高对比稳定恢复.png");
                async Task<bool> LivePixels(string stage)
                {
                    var points = workspace.Snapshot.Folders.Select(f => FolderGeometry.For(f.Folder, f.DisplayScale))
                        .Select(b => new Point(b.X + b.Width * .85, b.Y + b.Height * .70)).ToArray();
                    pattern.Background = Brushes.DarkBlue; await Task.Delay(400);
                    var blue = points.Select(DesktopCheckSession.Pixel).ToArray(); await Screenshot("02-03-" + stage + "蓝.png");
                    pattern.Background = Brushes.DarkGreen; await Task.Delay(400);
                    var green = points.Select(DesktopCheckSession.Pixel).ToArray(); await Screenshot("02-03-" + stage + "绿.png");
                    File.AppendAllText(log, $"{stage}实际像素：{string.Join("；", blue.Zip(green, (b, g) => $"{b.R},{b.G},{b.B}->{g.R},{g.G},{g.B}"))}\n");
                    return DesktopCheckSession.FollowsBlueToGreen(blue, green);
                }
                var live = await LivePixels("高对比恢复");
                Require(live, "高对比解除后四向实际模糊继续跟随真实动态背景，不能仅以HWND挂接判定恢复");
                var deviations = workspace.Snapshot.Folders.Select(f => FolderGeometry.For(f.Folder, f.DisplayScale))
                    .Select(b => Deviation(b.X + 20, b.Y + (int)(b.Height * .7), b.Width - 40)).ToArray();
                File.AppendAllText(log, "恢复后0/25/100/100%实际宽边缘红通道标准差：" + string.Join(" / ", deviations.Select(d => d.ToString("F3"))) + "\n");
                Require(workspace.Snapshot.Folders.Select(f => f.Folder).SequenceEqual(records.Select(f => f.Id == previewId ? f with { Frosted = true, FrostedStrength = 100 } : f))
                    && workspace.Snapshot.Folders.All(f => File.ReadAllBytes(Path.Combine(f.ActualPath, "原内容.bin")).SequenceEqual(new byte[] { 0, 42, 255 })),
                    "组合系统与宿主变化不改变布局、其他样式和真实内容字节");
                if (observeScreen) throw new InvalidOperationException("人工观察运行已结束；原始像素指标保留，不作自动通过。");
                Require(deviations[0] > deviations[1] + 2 && deviations[1] > deviations[2] + 2,
                    "恢复后的实际0/25/100%强度保留清晰到柔和方向与端点差别");
                exit = 0;
                });

                Task Click(FrameworkElement element) => session.Input.ClickAsync(DesktopInputTarget.For(runtime, dialog!, element));
                Task DragStrength(int value) => session.Input.DragSliderAsync(runtime, dialog!, dialog!.FrostedStrength, value);
                async Task KeyboardStrength25()
                {
                    var slider = dialog!.FrostedStrength; slider.UpdateLayout();
                    var track = (Track)slider.Template.FindName("PART_Track", slider);
                    await Click(track.Thumb);
                    foreach (var key in new byte[] { 0x24, 0x21, 0x21, 0x27, 0x27, 0x27, 0x27, 0x27 })
                        await session.Input.KeyAsync(DesktopInputTarget.For(runtime, dialog, slider), key);
                    Require(slider.IsKeyboardFocusWithin && runtime.Headers[previewId].Record.FrostedStrength == 25,
                        "实际聚焦滑块后Home、大步进和方向键预览25%，后续系统与Explorer恢复应使用该有效草稿");
                }
            }
            catch (Exception error)
            {
                // 原操作已经失败；失败截图自身不能逃出 Startup 或掩盖主因。
                exit = 1;
                File.AppendAllText(log, "失败：" + error + "\n");
                try { await Screenshot("02-03-combined-failure.png", false); }
                catch (Exception diagnostic)
                { File.AppendAllText(log, "失败证据：" + new AggregateException("组合操作与失败截图均失败。", error, diagnostic) + "\n"); }
            }
            finally
            {
                var errors = new List<Exception>();
                try
                {
                    try { await session.RestoreAsync(); }
                    catch (Exception error) { errors.Add(error); exit = 1; }
                    if (!journal.TryCheckpoint(errors.Count != 0 ? "NeedsAttention" : exit == 0 ? "Restored" : "FailedAndRestored", errors)) exit = 1;
                    if (errors.Count != 0) File.AppendAllText(log, "恢复失败：" + new AggregateException(errors) + "\n");
                    else File.AppendAllText(log, $"最终恢复：透明注册值 {key.GetValue("EnableTransparency")}，实际透明 {new UISettings().AdvancedEffectsEnabled}，高对比 {SystemParameters.HighContrast}，现代节能 {runtime?.FrostedEnvironment.EnergySaver}。\n");
                }
                catch (Exception diagnostic) { errors.Add(diagnostic); Console.Error.WriteLine(new AggregateException(errors)); exit = 1; }
                finally { app.Shutdown(); }
            }
        };
        app.Run();
        return exit;
        void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); File.AppendAllText(log, "通过：" + message + "\n"); }
        async Task Wait(Func<bool> condition, string message)
        { await DesktopCheckSession.WaitAsync(condition, message); Require(true, message); }
        async Task Screenshot(string name, bool requireVisible = true)
        {
            if (observeScreen && name == "02-03-四向高对比稳定恢复.png" && observationPattern != null)
            {
                File.WriteAllText(Path.Combine(evidence, "observation-ready.txt"), $"解除高对比后动态背景观察\n{DateTimeOffset.UtcNow:O}");
                File.WriteAllText(Path.Combine(evidence, "observation-background.csv"), "utc,color\n");
                var deadline = DateTime.UtcNow.AddMinutes(10); var green = false;
                while (DateTime.UtcNow < deadline && !File.Exists(Path.Combine(evidence, "observation-release.txt")))
                {
                    green = !green;
                    observationPattern.Background = green ? Brushes.DarkGreen : Brushes.DarkBlue;
                    File.AppendAllText(Path.Combine(evidence, "observation-background.csv"), $"{DateTimeOffset.UtcNow:O},{(green ? "green" : "blue")}\n");
                    await Task.Delay(1000);
                }
            }
            if (requireVisible && runtime != null)
            {
                await DesktopCheckSession.CaptureAsync(Path.Combine(evidence, name), () => runtime.Headers.Values.Where(h => !h.NativeHost.Retained), () =>
                {
                    session.ShowDesktop();
                    if (dialog != null) { dialog.WindowState = WindowState.Normal; dialog.Show(); }
                });
                Require(runtime.Headers.Values.Where(h => h.NativeHost.Retained).All(h =>
                    !WindowsDesktop.IsWindowVisible(h.Handle) && !WindowsDesktop.IsWindowVisible(h.NativeHost.Background)),
                    "截图前可用前景均无遮挡，保留前景与背景均按合同隐藏：" + name);
            }
            else DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, name));
        }
    }
    private static double Deviation(int x, int y, int width)
    {
        using var bitmap = new System.Drawing.Bitmap(width, 1); using (var graphics = System.Drawing.Graphics.FromImage(bitmap)) graphics.CopyFromScreen(x, y, 0, 0, bitmap.Size);
        double sum = 0, squares = 0; for (var i = 0; i < width; i++) { var value = bitmap.GetPixel(i, 0).R; sum += value; squares += value * value; }
        return Math.Sqrt(Math.Max(0, squares / width - sum / width * (sum / width)));
    }
    private static void Broadcast() => SendMessageTimeout(new IntPtr(0xffff), 0x1A, IntPtr.Zero, "ImmersiveColorSet", 2, 2000, out _);
    [StructLayout(LayoutKind.Sequential)] private struct HighContrast { internal uint Size, Flags; internal IntPtr Scheme; }
    private sealed class NoStartup : IStartupRegistration
    { public string LaunchCommand => "隔离检查不注册自启"; public string? ReadCommand() => null; public void WriteCommand(string? command) => throw new InvalidOperationException(); }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SystemParametersInfo(uint action, uint size, ref HighContrast value, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, IntPtr wp, string parameter, uint flags, uint timeout, out IntPtr result);
}
