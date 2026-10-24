using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Kage.Workspace;

namespace Kage.Desktop;

internal static class AboutSettingsChecks
{
    internal static int Run(bool recoveryProbe = false)
    {
        if (recoveryProbe)
            Console.SetError(new StreamWriter(Console.OpenStandardError(), new System.Text.UTF8Encoding(false)) { AutoFlush = true });
        using var session = new DesktopCheckSession("about-settings", recoveryProbe ? new NoInput() : null);
        var evidence = DesktopCheckSession.EvidenceFor("about-settings");
        var log = Path.Combine(evidence, "关于页.txt");
        File.WriteAllText(log, "关于页确切包、隔离身份夹具与真实 Windows 输入检查\n");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var originalForeground = GetForegroundWindow();
        if (!recoveryProbe)
            session.Defer(() => { if (originalForeground != IntPtr.Zero && WindowsDesktop.IsWindow(originalForeground)) SetForegroundWindow(originalForeground); });
        Runtime? runtime = null;
        SettingsWindow? settings = null;
        var exit = 1;
        var errors = new List<Exception>();
        if (recoveryProbe)
            app.DispatcherUnhandledException += (_, failure) =>
            {
                Console.Error.WriteLine("Startup 异常逃逸：" + failure.Exception);
                exit = 17; failure.Handled = true; app.Shutdown();
            };
        session.Defer(() => runtime?.Dispose());
        session.Defer(() => settings?.Close());
        app.Startup += async (_, _) =>
        {
            try
            {
                if (recoveryProbe)
                {
                    session.Defer(() => File.WriteAllText(Path.Combine(evidence, "probe-restored.txt"), "失败后仍继续其余恢复"));
                    session.Defer(() => throw new IOException("指定恢复失败"));
                    File.Delete(log);
                    Directory.CreateDirectory(log);
                    throw new IOException("指定场景主因");
                }
                var originalClipboard = Clipboard.GetDataObject();
                session.Defer(() => { if (originalClipboard == null) Clipboard.Clear(); else Clipboard.SetDataObject(originalClipboard, true); });
                var version = typeof(Program).Assembly.GetName().Version!.ToString(3);
                var actual = ReleaseHistory.Load(AppContext.BaseDirectory, version);
                Require(actual.ReadError == null && actual.BuildLabel != "构建信息不完整", "确切包的构建身份与离线历史均可读");
                Require(actual.Releases.Select(item => item.Version).TakeLast(3).SequenceEqual(["1.1.3", "1.1.1", "1.1.0"]), "三项已核实历史按日期降序");
                Require(actual.Releases.Single(item => item.Version == "1.1.3").KnownIssues.Any(line => line.Contains("未通过")), "1.1.3 保留历史交互失败");
                File.AppendAllText(log, "环境：" + Environment.OSVersion + "；" + string.Join("；", WindowsDesktop.Displays()) + "\n");
                IDesktopWorkspace workspace = new DesktopWorkspace(new JsonWorkspaceStore(Path.Combine(session.DirectoryPath, "状态")), new NoStartup());
                Require((await workspace.InitializeAsync(WindowsDesktop.Displays())).Succeeded, "隔离工作区初始化");
                runtime = new Runtime(workspace, Path.Combine(session.DirectoryPath, "操作结果"));
                var links = new LinkBoundary();
                await Show(null);
                Require(VisualTreeHelper.GetDpi(settings!).DpiScaleX == 1.5, "当前真实显示比例为 150%");
                Require(Texts().Any(text => text.Contains(actual.BuildLabel)) && Rows().Single(row => Equals(row.Tag, actual.DefaultExpanded)).IsExpanded,
                    "实际包的关于页身份和默认展开一致");
                Require(Buttons().Any(button => Equals(button.Content, "GitHub 仓库")), "仓库入口位于同一关于页");

                var first = Rows().First();
                var firstHeader = (TextBlock)first.Header;
                await session.Input.ClickAsync(Target(firstHeader));
                var expanded = first.IsExpanded;
                await session.Input.KeyAsync(Target(firstHeader), 0x20);
                Require(first.IsExpanded != expanded, "真实空格键切换版本折叠");
                foreach (var row in Rows()) row.IsExpanded = true;
                settings!.UpdateLayout();
                var body = Descendants<TextBox>(first).First(text => text.Text.Length > 25);
                await session.Input.ClickAsync(Target(body));
                await session.Input.KeyAsync(Target(body), 0x41, 0x11);
                await session.Input.KeyAsync(Target(body), 0x43, 0x11);
                Require(Clipboard.ContainsText() && Clipboard.GetText() == body.Text, "真实 Ctrl+A/C 将正文复制到系统剪贴板");

                settings.Width = 620; settings.Height = 400;
                await Task.Delay(200);
                var scroll = ((Grid)settings.Content).Children.OfType<ScrollViewer>().Single();
                scroll.ScrollToVerticalOffset(420);
                await Task.Delay(200);
                var offset = scroll.VerticalOffset;
                Require(offset > 100 && scroll.ScrollableWidth == 0, "150% 小窗口整页纵向滚动且无横向溢出");
                await Select("通用");
                await Select("关于");
                Require(Math.Abs(scroll.VerticalOffset - offset) < 1 && Rows().All(row => row.IsExpanded), "分类往返保留展开状态与阅读位置");
                await Capture("开发关于页-150%-小窗口.png");
                settings.Close();
                await Show(null);
                Require(Rows().Count(row => row.IsExpanded) == 1 && Rows().Single(row => row.IsExpanded).Tag as string == actual.DefaultExpanded,
                    "关闭重开恢复默认展开，不持久化阅读状态");

                var repoButton = Buttons().Single(button => Equals(button.Content, "GitHub 仓库"));
                await session.Input.ClickAsync(Target(repoButton));
                Require(links.Opened == ReleaseHistory.RepositoryUrl, "真实按钮将正确仓库 URL 交给浏览器边界");
                links.OpenFails = true;
                await session.Input.KeyAsync(Target(repoButton), 0x20);
                Require(Texts().Contains("无法打开浏览器，请复制链接后手动访问"), "浏览器启动故障在链接原处显示");
                var copy = ((WrapPanel)repoButton.Parent).Children.OfType<Button>().Single(button => Equals(button.Content, "复制链接"));
                await session.Input.ClickAsync(Target(copy));
                Require(Clipboard.GetText() == ReleaseHistory.RepositoryUrl, "仓库复制链接写入真实系统剪贴板");
                links.CopyFails = true;
                await session.Input.ClickAsync(Target(copy));
                Require(Texts().Contains("无法复制链接，请稍后重试"), "复制失败在链接原处显示");
                links.OpenFails = links.CopyFails = false;
                var release = Rows().First(row => !Equals(row.Tag, "未发布"));
                release.IsExpanded = true;
                settings.UpdateLayout();
                await Task.Delay(150);
                var releaseButton = Descendants<Button>(release).Single(button => Equals(button.Content, "查看该版本发布说明"));
                await session.Input.ClickAsync(Target(releaseButton));
                Require(links.Opened == ReleaseHistory.RepositoryUrl + "/releases/tag/v" + release.Tag, "正式版链接对应本版 Release");

                var package = Path.Combine(session.DirectoryPath, "包夹具"); Directory.CreateDirectory(package);
                File.Copy(Path.Combine(AppContext.BaseDirectory, "release-history.json"), Path.Combine(package, "release-history.json"));
                WriteIdentity("Official", version);
                await Show(package);
                Require(Texts().Any(text => text.Contains("正式构建")) && Rows().Single(row => Equals(row.Tag, version)).Header is TextBlock current
                    && current.Text.Contains("当前版本"), "正式身份且条目匹配时标当前版本");
                Require(Rows().All(row => !Equals(row.Tag, "未发布")), "正式包仅展示已发布历史");
                await Capture("正式身份夹具.png");
                File.Delete(Path.Combine(package, "build-info.json"));
                await Show(package);
                Require(Texts().Any(text => text.Contains("构建信息不完整")) && Rows().Count() == 3, "身份缺失保留历史且不标当前");
                WriteIdentity("Official", version);
                var historyPath = Path.Combine(package, "release-history.json");
                var history = File.ReadAllText(historyPath);
                // 删除对应版本后仍有真实历史；不制造不存在的正式版本。
                using (var document = System.Text.Json.JsonDocument.Parse(history))
                {
                    var historical = document.RootElement.GetProperty("releases").EnumerateArray()
                        .Where(entry => entry.GetProperty("version").GetString() != version).Select(entry => entry.Clone()).ToArray();
                    File.WriteAllText(historyPath, System.Text.Json.JsonSerializer.Serialize(new { schemaVersion = 1, releases = historical }));
                }
                await Show(package);
                Require(Texts().Contains("当前版本的升级日志尚未收录") && Rows().All(row => !((TextBlock)row.Header).Text.Contains("当前版本")), "正式未收录不会冒标别版");
                foreach (var damaged in new[] { "{", "{\"schemaVersion\":1,\"releases\":[null]}" })
                {
                    File.WriteAllText(historyPath, damaged);
                    await Show(package);
                    Require(Texts().Contains("升级日志暂时无法读取") && Buttons().Any(button => Equals(button.Content, "GitHub 仓库")), "坏日志仅显示局部失败且保留仓库");
                }
                File.Delete(historyPath);
                await Show(package);
                Require(Texts().Contains("升级日志暂时无法读取"), "缺失日志仅显示局部失败");
                await Select("通用");
                Require(Descendants<CheckBox>(settings!).Any(box => Equals(box.Content, "登录 Windows 后自动运行") && box.IsVisible), "坏日志不阻止其他设置");
                await Capture("坏日志后其他设置.png");
                settings.Topmost = false;
                await DefaultBrowser(failBeforeAddress: true);
                await DefaultBrowser();
                settings.Activate();
                exit = 0;

                void WriteIdentity(string channel, string identityVersion) => File.WriteAllText(Path.Combine(package, "build-info.json"),
                    System.Text.Json.JsonSerializer.Serialize(new { schemaVersion = 1, channel, version = identityVersion }));

                async Task Show(string? directory)
                {
                    settings?.Close();
                    settings = new SettingsWindow(runtime, directory, links) { Topmost = true };
                    settings.Show(); settings.Activate();
                    await Select("关于");
                }
                async Task Select(string title)
                {
                    var item = Descendants<ListBoxItem>(settings!).Single(item => Equals(item.Content, title));
                    await session.Input.ClickAsync(Target(item));
                    await Task.Delay(150);
                }
                DesktopInputTarget Target(FrameworkElement element) => DesktopInputTarget.For(runtime, settings!, element);
                IEnumerable<Expander> Rows() => Descendants<Expander>(settings!).Where(row => row.Tag is string);
                IEnumerable<Button> Buttons() => Descendants<Button>(settings!).Where(button => button.IsVisible);
                IEnumerable<string> Texts() => Descendants<TextBox>(settings!).Where(text => text.IsVisible).Select(text => text.Text)
                    .Concat(Descendants<TextBlock>(settings!).Where(text => text.IsVisible).Select(text => text.Text));
                async Task Capture(string name)
                {
                    var visible = Descendants<ListBoxItem>(settings!).Single(item => Equals(item.Content, "关于"));
                    await DesktopCheckSession.InputPointAsync(runtime, settings!, visible, new Point(20, 20));
                    DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, name));
                }
                async Task DefaultBrowser(bool failBeforeAddress = false)
                {
                    // 唯一片段用于确认且只关闭本次新打开的标签，绝不按窗口结束用户浏览器。
                    var marker = "kage-about-check-" + Guid.NewGuid().ToString("N");
                    var url = ReleaseHistory.RepositoryUrl + "#" + marker;
                    var recoveryPath = Path.Combine(evidence, "browser-recovery-" + marker + ".json");
                    var browser = IntPtr.Zero;
                    DesktopInputTarget? target = null;
                    var pending = false;
                    // 在启动前登记：前台等待、首次地址栏读取和断言失败也必须进入同一恢复路径。
                    session.Defer(RestoreBrowser);
                    Exception? failure = null;
                    try
                    {
                        Checkpoint("Opening");
                        pending = true;
                        new WindowsAboutLinks().Open(url);
                        await DesktopCheckSession.WaitAsync(() =>
                        {
                            var active = GetForegroundWindow();
                            GetWindowThreadProcessId(active, out var processId);
                            if (active == IntPtr.Zero || processId == Environment.ProcessId) return false;
                            using var process = Process.GetProcessById((int)processId);
                            return new[] { "msedge", "chrome", "firefox", "brave", "opera", "vivaldi", "iexplore" }.Contains(process.ProcessName, StringComparer.OrdinalIgnoreCase);
                        }, "默认浏览器没有成为前台；保留实际失败，不发送关闭命令", attempts: 80, delay: 100);
                        browser = GetForegroundWindow();
                        target = new DesktopInputTarget(settings.Dispatcher, "本次默认浏览器标签", Prepare, Point, Verify);
                        Checkpoint("BrowserBound");
                        await Task.Delay(500);
                        if (failBeforeAddress) throw new EarlyBrowserFailure();
                        await Address();
                        Require(IsOwnedAddress(), "真实默认浏览器地址栏显示本次仓库链接，不声称网页加载成功");
                        DesktopCheckSession.SaveScreenshot(Path.Combine(evidence, "默认浏览器真实链接.png"));
                    }
                    catch (Exception error) { failure = error; }
                    try { await RestoreBrowser(); }
                    catch (Exception recovery)
                    {
                        if (failure != null) throw new AggregateException("浏览器检查与恢复均失败。", failure, recovery);
                        throw;
                    }
                    if (failBeforeAddress && failure is EarlyBrowserFailure)
                        Require(!pending, "首次地址栏读取前的故障仍关闭本次标签并完成恢复");
                    else if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();

                    bool IsOwnedAddress() => Clipboard.ContainsText() && Clipboard.GetText().Contains(marker, StringComparison.Ordinal)
                        && Clipboard.GetText().StartsWith(ReleaseHistory.RepositoryUrl, StringComparison.Ordinal);

                    async Task RestoreBrowser()
                    {
                        if (!pending) return;
                        try
                        {
                            if (browser == IntPtr.Zero || target == null)
                                throw new InvalidOperationException("未确认本次浏览器窗口，拒绝关闭未知标签。");
                            await Address();
                            if (!IsOwnedAddress()) throw new InvalidOperationException("浏览器当前标签已变化，拒绝关闭未知标签。");
                            await session.Input.KeyAsync(target, 0x57, 0x11);
                            await Task.Delay(200);
                            if (WindowsDesktop.IsWindow(browser) && GetForegroundWindow() == browser)
                            {
                                await Address();
                                if (IsOwnedAddress()) throw new InvalidOperationException("本次浏览器标签关闭后仍可见，恢复未完成。");
                            }
                            pending = false;
                            Checkpoint("Restored");
                            File.AppendAllText(log, "恢复完成：已关闭仅属于本次检查的唯一片段标签。\n");
                        }
                        catch (Exception error)
                        {
                            try { Checkpoint("NeedsAttention", error.Message); }
                            catch (Exception checkpoint) { throw new AggregateException("浏览器恢复及状态记录均失败。", error, checkpoint); }
                            throw;
                        }
                    }

                    void Checkpoint(string phase, string? reason = null)
                    {
                        var temporary = recoveryPath + ".tmp";
                        File.WriteAllText(temporary, System.Text.Json.JsonSerializer.Serialize(new
                        {
                            phase, reason, marker, url, browser = browser.ToInt64(), failBeforeAddress,
                            processId = Environment.ProcessId, updated = DateTime.UtcNow
                        }));
                        File.Move(temporary, recoveryPath, true);
                    }
                    Task<System.Windows.Point> Prepare() { Verify(); return Task.FromResult(Point()); }
                    System.Windows.Point Point()
                    {
                        Verify();
                        if (!WindowsDesktop.GetCursorPos(out var cursor)) throw new IOException("浏览器输入无法读取光标。");
                        return new(cursor.X, cursor.Y);
                    }
                    void Verify()
                    { if (!WindowsDesktop.IsWindow(browser) || GetForegroundWindow() != browser) throw new InvalidOperationException("默认浏览器焦点已变化，拒绝发送键盘。"); }
                    async Task Address()
                    {
                        await session.Input.KeyAsync(target!, 0x4C, 0x11);
                        await session.Input.KeyAsync(target!, 0x43, 0x11);
                    }
                }
            }
            catch (Exception error)
            {
                exit = 1;
                errors.Add(error);
                TryLog("失败：" + error + "\n");
            }
            finally
            {
                try
                {
                    try { await session.RestoreAsync(); }
                    catch (Exception error) { exit = 1; errors.Add(error); }
                    TryLog(errors.Count == 0 ? "恢复完成：隔离窗口、剪贴板与输入责任已恢复。\n"
                        : "检查／恢复错误：" + new AggregateException(errors) + "\n");
                    if (errors.Count != 0)
                    {
                        exit = 1;
                        // 证据文件不可写时，仍保留原始、恢复与诊断错误，不依赖同一文件报告。
                        try { Console.Error.WriteLine(new AggregateException("关于页检查或恢复失败。", errors)); }
                        catch (Exception reporting)
                        { Debug.WriteLine(new AggregateException("标准错误报告也失败。", errors.Append(reporting))); }
                    }
                }
                finally { app.Shutdown(); }
            }
        };
        app.Run(); return exit;
        void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); File.AppendAllText(log, "通过：" + message + "\n"); }
        void TryLog(string message)
        {
            try { File.AppendAllText(log, message); }
            catch (Exception diagnostic) { exit = 1; errors.Add(diagnostic); }
        }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject element) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
        {
            var child = VisualTreeHelper.GetChild(element, i);
            if (child is T typed) yield return typed;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }

    private sealed class NoStartup : IStartupRegistration
    { public string LaunchCommand => "隔离关于页检查"; public string? ReadCommand() => null; public void WriteCommand(string? command) { } }

    private sealed class EarlyBrowserFailure : IOException
    { internal EarlyBrowserFailure() : base("指定首次地址栏读取前的检查故障") { } }

    // 故障子进程只验证恢复与诊断；不发送真实输入或改变入口前景。
    private sealed class NoInput : IDesktopInputAdapter
    {
        public bool IsDown(DesktopInputCode code) => false;
        public void Move(Point point) { }
        public void Send(DesktopInputCode code, bool down) => throw new InvalidOperationException("恢复探针禁止真实输入。");
        public Task PauseAsync(int milliseconds) => Task.CompletedTask;
    }

    private sealed class LinkBoundary : IAboutLinks
    {
        internal bool OpenFails, CopyFails;
        internal string? Opened;
        public void Open(string url) { if (OpenFails) throw new IOException("指定浏览器启动故障"); Opened = url; }
        public void Copy(string url) { if (CopyFails) throw new IOException("指定剪贴板故障"); Clipboard.SetText(url); }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
}
