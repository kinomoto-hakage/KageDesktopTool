using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using Kage.Workspace;

namespace Kage.Desktop;

internal static class GeometryRestartChecks
{
    internal static int Run(string? fixture = null)
    {
        var child = fixture != null;
        using var session = new DesktopCheckSession("geometry-restart");
        if (child)
        {
            fixture = Path.GetFullPath(fixture!);
            var temporary = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!fixture.StartsWith(temporary, StringComparison.OrdinalIgnoreCase)
                || !Path.GetFileName(fixture).StartsWith("Kage-geometry-restart-", StringComparison.Ordinal)
                || !File.Exists(Path.Combine(fixture, "重启夹具.json"))) throw new IOException("重启夹具归属无效。");
        }
        fixture ??= session.DirectoryPath;
        var evidence = DesktopCheckSession.EvidenceFor("geometry-restart");
        var log = Path.Combine(evidence, child ? "新进程恢复.txt" : "重启父进程.txt");
        File.WriteAllText(log, $"真实新进程几何恢复；子进程={child}\n");
        var exe = Environment.ProcessPath!;
        File.WriteAllText(Path.Combine(evidence, child ? "child-identity.json" : "parent-identity.json"), JsonSerializer.Serialize(new
        {
            processId = Environment.ProcessId, processStarted = Process.GetCurrentProcess().StartTime.ToUniversalTime(),
            executable = exe, sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(exe))),
            dllSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "KageDesktopTool.dll"))))
        }));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null; var exit = 1;
        Process? restartChild = null;
        session.Defer(() => runtime?.Dispose());
        session.Defer(async () =>
        {
            if (restartChild == null) return;
            var reported = false;
            while (true)
            {
                try { await restartChild.WaitForExitAsync(); break; }
                catch (Exception error)
                {
                    if (!reported)
                    {
                        try { File.WriteAllText(Path.Combine(evidence, "restart-needs-attention.json"), JsonSerializer.Serialize(new
                        { status = "NeedsAttention", processId = restartChild.Id, error = error.ToString() })); }
                        catch { /* 身份证据写入失败仍保留父检查、夹具及会话互斥。 */ }
                        reported = true;
                    }
                    await Task.Delay(1000);
                }
            }
            restartChild.Dispose();
        });
        app.Startup += async (_, _) =>
        {
            try
            {
                var displays = WindowsDesktop.Displays();
                var disk = new JsonWorkspaceStore(Path.Combine(fixture, "状态"));
                if (!child)
                {
                    var root = Path.Combine(fixture, "内容");
                    var records = (from direction in Enum.GetValues<HeaderPosition>() from expanded in new[] { false, true }
                        select new FolderRecord(Guid.NewGuid(), $"{direction}-{expanded}", HeaderWidth: 240, BodyHeight: 180,
                            Expanded: expanded, HeaderPosition: direction, ViewMode: ContentView.Tile, TileIconSize: 96)).ToArray();
                    var area = displays.OrderByDescending(d => (long)d.Width * d.Height).First();
                    records = DesktopCheckSession.PlaceRecords(records, area, Rect.Empty, spacing: 30);
                    foreach (var record in records) Directory.CreateDirectory(Path.Combine(root, record.Name));
                    disk.Save(new WorkspaceState { Root = root, Folders = records });
                    File.WriteAllText(Path.Combine(fixture, "重启夹具.json"), JsonSerializer.Serialize(new { owner = Environment.ProcessId, root }));
                }
                var expected = disk.Read().State.Folders;
                IDesktopWorkspace workspace = new DesktopWorkspace(disk, new NoStartup());
                Require((await workspace.InitializeAsync(displays)).Succeeded, "加载真实持久化状态");
                runtime = new Runtime(workspace);
                if (!child) session.ShowDesktop();
                foreach (var record in expected)
                {
                    if (!child)
                    {
                        var resize = workspace.BeginLayout(record.Id)!;
                        Require(resize.ResizeEdgesBy(ResizeEdges.Left | ResizeEdges.Top, -4, -4), "父进程提交固定对角的新几何");
                        Require((await workspace.CommitLayoutAsync(resize)).Succeeded, "父进程完整保存位置与尺寸");
                        runtime.Render();
                    }
                    else
                    {
                        var header = runtime.Headers[record.Id];
                        await header.Contents.IconsLoaded;
                        var current = workspace.Snapshot.Folders.Single(f => f.Folder.Id == record.Id);
                        var bounds = FolderGeometry.For(record, current.DisplayScale);
                        var actual = header.VisibleBounds;
                        Require(current.Folder == record && actual.Left == bounds.X && actual.Top == bounds.Y
                            && actual.Right == bounds.X + bounds.Width && actual.Bottom == bounds.Y + bounds.Height,
                            $"新进程恢复正式数据及真实边界：{record.Name}");
                        if (record.Expanded)
                        {
                            await session.Input.ClickAsync(DesktopInputTarget.For(runtime, header, header.ExpandButton));
                            await DesktopCheckSession.WaitAsync(() => !header.Record.Expanded, "新进程折叠按钮未响应");
                            await session.Input.ClickAsync(DesktopInputTarget.For(runtime, header, header.ExpandButton));
                            await DesktopCheckSession.WaitAsync(() => header.Record.Expanded, "新进程重新展开未响应");
                            Require(header.Record == record, "重启后真实按钮仍保持原锚点及尺寸");
                        }
                    }
                }
                if (!child)
                {
                    runtime.Dispose(); runtime = null;
                    var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
                    start.ArgumentList.Add("--geometry-restart-child-check"); start.ArgumentList.Add(fixture);
                    var process = restartChild = Process.Start(start) ?? throw new IOException("重启子进程未启动。");
                    File.WriteAllText(Path.Combine(evidence, "child-start.json"), JsonSerializer.Serialize(new
                    { processId = process.Id, processStarted = process.StartTime.ToUniversalTime(), executable = exe }));
                    await process.WaitForExitAsync();
                    Require(process.Id != Environment.ProcessId && process.ExitCode == 0, "不同 PID 的同包新进程恢复与输入通过且已退出");
                }
                exit = 0;
            }
            catch (Exception error) { File.AppendAllText(log, "失败：" + error + "\n"); }
            finally
            {
                try { await session.RestoreAsync(); File.AppendAllText(log, "输入、窗口与桌面恢复完成。\n"); }
                catch (Exception error) { exit = 1; File.AppendAllText(log, "恢复失败：" + error + "\n"); }
                app.Shutdown();
            }
        };
        app.Run(); return exit;
        void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); File.AppendAllText(log, "通过：" + message + "\n"); }
    }

    private sealed class NoStartup : IStartupRegistration
    {
        public string LaunchCommand => "几何重启隔离检查不注册自启";
        public string? ReadCommand() => null;
        public void WriteCommand(string? command) => throw new InvalidOperationException();
    }
}
