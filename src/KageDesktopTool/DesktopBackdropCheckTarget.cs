using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Kage.Desktop;

// 独立进程的真实后方窗口；只处理本次隔离目录内的颜色／关闭命令，不接收输入。
internal static class DesktopBackdropCheckTarget
{
    internal sealed record Command(string Token, int ParentProcessId, long ParentStartedTicks,
        int X, int Y, int Width, int Height, double Scale, string Phase);
    internal static int Run(string commandPath)
    {
        var path = Path.GetFullPath(commandPath);
        var directory = Path.GetDirectoryName(path)!;
        var temporaryRoot = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!directory.StartsWith(temporaryRoot, StringComparison.OrdinalIgnoreCase)
            || !Path.GetFileName(directory).StartsWith("Kage-transparent-input-", StringComparison.Ordinal)
            || Path.GetFileName(path) != "backdrop-command.json") return 2;
        var command = Read();
        if (!Guid.TryParseExact(command.Token, "N", out _) || command.Scale <= 0 || command.Width <= 0 || command.Height <= 0) return 2;
        using var parent = Process.GetProcessById(command.ParentProcessId);
        if (parent.StartTime.ToUniversalTime().Ticks != command.ParentStartedTicks) return 2;
        var app = new Application { ShutdownMode = ShutdownMode.OnLastWindowClose };
        var window = new Window { Title = "Kage 独立背景夹具 " + command.Token, WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
            Width = command.Width / command.Scale, Height = command.Height / command.Scale, Background = Blue() };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        var exit = 0;
        window.Loaded += (_, _) =>
        {
            try
            {
                var handle = new WindowInteropHelper(window).Handle;
                var host = WindowsDesktop.Attach(handle);
                if (!WindowsDesktop.Position(handle, host, command.X, command.Y, command.Width, command.Height))
                    throw new InvalidOperationException("独立后方窗口定位失败。");
                Publish(handle, "blue"); timer.Start();
            }
            catch (Exception error) { Fail(error); }
        };
        timer.Tick += (_, _) =>
        {
            try
            {
                if (parent.HasExited) { window.Close(); return; }
                var next = Read();
                if (next.Token != command.Token) throw new InvalidDataException("独立背景命令归属变化。");
                if (next.Phase == "close") { window.Close(); return; }
                if (next.Phase != command.Phase)
                {
                    window.Background = next.Phase == "green" ? new SolidColorBrush(Color.FromRgb(8, 96, 24)) : Blue();
                    command = next;
                    Publish(new WindowInteropHelper(window).Handle, next.Phase);
                }
            }
            catch (Exception error) { Fail(error); }
        };
        window.Closed += (_, _) => timer.Stop();
        app.Run(window);
        return exit;
        Command Read() => JsonSerializer.Deserialize<Command>(File.ReadAllText(path)) ?? throw new InvalidDataException("独立背景命令缺失。");
        static SolidColorBrush Blue() => new(Color.FromRgb(8, 32, 64));
        void Publish(IntPtr handle, string phase)
        {
            using var process = Process.GetCurrentProcess();
            var statusPath = Path.Combine(directory, "backdrop-status.json");
            File.WriteAllText(statusPath + ".tmp", JsonSerializer.Serialize(new { token = command.Token, phase, handle = handle.ToInt64(), processId = process.Id,
                processStarted = process.StartTime.ToUniversalTime().ToString("o"), executable = Environment.ProcessPath }));
            File.Move(statusPath + ".tmp", statusPath, true);
        }
        void Fail(Exception error)
        {
            exit = 1;
            try
            {
                try { File.WriteAllText(Path.Combine(directory, "backdrop-error.txt"), error.ToString()); }
                catch (Exception diagnostic) { Console.Error.WriteLine(new AggregateException(error, diagnostic)); }
            }
            catch (Exception reporting) { Debug.WriteLine(new AggregateException(error, reporting)); }
            finally { app.Shutdown(); }
        }
    }
}
