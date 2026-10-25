using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Kage.Desktop;

// 不建立窗口或发送输入；以实际存活子进程检查隔离现场的保留和退出后清理。
internal static class DesktopCheckDirectoryChecks
{
    private sealed record Command(string Token, int ParentId, long ParentStartedTicks, string Phase);

    internal static int Run(bool unknownQuery = false)
    {
        Console.SetError(new StreamWriter(Console.OpenStandardError(), new System.Text.UTF8Encoding(false)) { AutoFlush = true });
        return CheckAsync(unknownQuery).GetAwaiter().GetResult();
    }

    private static async Task<int> CheckAsync(bool unknownQuery)
    {
        var evidence = DesktopCheckSession.EvidenceFor("directory-retention");
        var session = new DesktopCheckSession("directory-retention", new NoInput());
        var commandPath = Path.Combine(session.DirectoryPath, "retention-command.json");
        var readyPath = Path.Combine(session.DirectoryPath, "retention-ready.json");
        var restoredPath = Path.Combine(evidence, "remaining-restore.txt");
        using var parent = Process.GetCurrentProcess();
        var command = new Command(Guid.NewGuid().ToString("N"), parent.Id, parent.StartTime.ToUniversalTime().Ticks, "hold");
        using var child = new Process { StartInfo = new ProcessStartInfo(Environment.ProcessPath!)
            { UseShellExecute = false, CreateNoWindow = true, ArgumentList = { "--directory-retention-target-check", commandPath } } };
        var started = false;
        var queryUnavailable = false;
        var exit = 1;
        try
        {
            session.KeepDirectoryWhile(() => queryUnavailable ? throw new IOException("指定辅助进程身份查询失败。") : started && !child.HasExited,
                "保留现场检查的子进程尚未确认退出");
            Write("hold");
            if (!child.Start()) throw new IOException("保留现场检查的子进程未启动。");
            started = true;
            await DesktopCheckSession.WaitAsync(() => File.Exists(readyPath) || child.HasExited, "无窗口子进程没有就绪", 100, 20);
            Require(!child.HasExited && File.Exists(readyPath), "实际子进程保持存活");
            File.Copy(readyPath, Path.Combine(evidence, "child-process.json"), true);
            session.Defer(() => File.WriteAllText(restoredPath, "关闭超时后仍继续其余恢复"));
            session.Defer(async () =>
            {
                Write("close");
                if (!await Task.Run(() => child.WaitForExit(80)))
                    throw new TimeoutException("指定辅助进程关闭超时，仍需保留隔离现场。");
            });
            Exception? restoration = null;
            try { await session.RestoreAsync(); }
            catch (Exception error) { restoration = error; }
            Require(restoration?.ToString().Contains("指定辅助进程关闭超时", StringComparison.Ordinal) == true,
                "原始恢复超时仍保留在聚合错误中");
            Require(File.Exists(restoredPath), "超时后仍执行其余恢复步骤");
            Require(!child.HasExited, "Dispose 前子进程仍存活，不能提前清理");
            queryUnavailable = unknownQuery;
            session.Dispose();
            Require(Directory.Exists(session.DirectoryPath) && File.Exists(commandPath),
                unknownQuery ? "身份查询失败时仍保留隔离目录及关闭命令" : "存活辅助进程的隔离目录及关闭命令均保留");
            Write("release");
            Require(await Task.Run(() => child.WaitForExit(3000)) && child.ExitCode == 0, "确认辅助进程正常退出");
            queryUnavailable = false;
            session.Dispose();
            Require(!Directory.Exists(session.DirectoryPath), "确认退出后才能清理隔离目录");
            exit = 0;
        }
        catch (Exception error)
        {
            File.WriteAllText(Path.Combine(evidence, "failure.txt"), error.ToString());
            Console.Error.WriteLine(error);
        }
        finally
        {
            queryUnavailable = false;
            // 红色版本可能已经错误地删除命令。只恢复本次有 token 的目录以正常释放自有子进程。
            if (started && !child.HasExited)
            {
                Directory.CreateDirectory(session.DirectoryPath);
                Write("release");
                if (!await Task.Run(() => child.WaitForExit(3000)))
                    throw new InvalidOperationException("检查辅助进程仍未退出，保留隔离目录及身份。");
            }
            File.WriteAllText(Path.Combine(evidence, "result.json"), JsonSerializer.Serialize(new
            {
                status = exit == 0 ? "Passed" : "Failed", exitCode = exit, processId = started ? child.Id : 0,
                processStarted = started ? child.StartTime.ToUniversalTime().ToString("o") : null,
                executable = Environment.ProcessPath, childExited = !started || child.HasExited,
                directory = session.DirectoryPath, directoryExists = Directory.Exists(session.DirectoryPath)
            }));
            if ((!started || child.HasExited) && Directory.Exists(session.DirectoryPath)) session.Dispose();
        }
        return exit;

        void Write(string phase)
        {
            command = command with { Phase = phase };
            File.WriteAllText(commandPath + ".tmp", JsonSerializer.Serialize(command));
            File.Move(commandPath + ".tmp", commandPath, true);
        }
        void Require(bool condition, string detail)
        {
            if (!condition) throw new InvalidOperationException(detail);
            File.AppendAllText(Path.Combine(evidence, "retention.txt"), "通过：" + detail + "\n");
        }
    }

    internal static int Target(string commandPath)
    {
        var path = Path.GetFullPath(commandPath);
        var directory = Path.GetDirectoryName(path)!;
        var temporary = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!directory.StartsWith(temporary, StringComparison.OrdinalIgnoreCase)
            || !Path.GetFileName(directory).StartsWith("Kage-directory-retention-", StringComparison.Ordinal)
            || Path.GetFileName(path) != "retention-command.json") return 2;
        var command = Read();
        if (!Guid.TryParseExact(command.Token, "N", out _)) return 2;
        using var parent = Process.GetProcessById(command.ParentId);
        using var process = Process.GetCurrentProcess();
        if (parent.StartTime.ToUniversalTime().Ticks != command.ParentStartedTicks) return 2;
        File.WriteAllText(Path.Combine(directory, "retention-ready.json"), JsonSerializer.Serialize(new
        {
            processId = process.Id, processStarted = process.StartTime.ToUniversalTime().ToString("o"),
            executable = Environment.ProcessPath, token = command.Token
        }));
        while (!parent.HasExited)
        {
            if (File.Exists(path))
            {
                try
                {
                    var next = Read();
                    if (next.Token != command.Token) return 2;
                    if (next.Phase == "release") return 0;
                }
                catch (IOException) { }
            }
            Thread.Sleep(10);
        }
        return 0;
        Command Read() => JsonSerializer.Deserialize<Command>(File.ReadAllText(path)) ?? throw new InvalidDataException("保留现场命令缺失。");
    }

    private sealed class NoInput : IDesktopInputAdapter
    {
        public bool IsDown(DesktopInputCode code) => false;
        public void Move(Point point) { }
        public void Send(DesktopInputCode code, bool down) => throw new InvalidOperationException("目录保留检查禁止输入。");
        public Task PauseAsync(int milliseconds) => Task.CompletedTask;
    }
}
