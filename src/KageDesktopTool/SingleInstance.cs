using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Kage.Desktop;

internal sealed class SingleInstance : IDisposable
{
    private readonly Mutex mutex;
    private readonly string pipe;
    private readonly CancellationTokenSource shutdown = new();
    private Task? listener;
    public bool IsOwner { get; }

    internal SingleInstance(string stateDirectory)
    {
        var identity = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
        pipe = "KageDesktopTool-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity + Path.GetFullPath(stateDirectory).ToUpperInvariant())))[..24];
        mutex = new Mutex(false, @"Global\" + pipe);
        try { IsOwner = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { IsOwner = true; }
    }

    internal Task SendSettingsAsync() => SendAsync("settings");
    internal Task SendResultAsync(Guid? id) => SendAsync("result:" + id?.ToString("N"));

    private async Task SendAsync(string request)
    {
        using var client = new NamedPipeClientStream(".", pipe, PipeDirection.Out, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await client.ConnectAsync(5000);
        // 将这次由用户启动取得的前台权限交给接收请求的现有实例。
        if (GetNamedPipeServerProcessId(client.SafePipeHandle, out var processId)) AllowSetForegroundWindow(processId);
        using var writer = new StreamWriter(client);
        await writer.WriteLineAsync(request);
        await writer.FlushAsync();
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);
    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint processId);

    internal void Listen(Action showSettings, Action<string> report, Action<Guid?>? showResult = null)
    {
        listener = Task.Run(async () =>
        {
            while (!shutdown.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(pipe, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync(shutdown.Token);
                    using var reader = new StreamReader(server);
                    var request = await reader.ReadLineAsync(shutdown.Token);
                    if (request == "settings") showSettings();
                    else if (request?.StartsWith("result:", StringComparison.Ordinal) == true)
                        (showResult ?? (_ => showSettings()))(Guid.TryParse(request[7..], out var id) ? id : null);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception e)
                {
                    report($"重复启动请求接收失败：{e.Message}");
                    break;
                }
            }
        });
    }

    public void Dispose()
    {
        shutdown.Cancel();
        listener?.GetAwaiter().GetResult();
        shutdown.Dispose();
        if (IsOwner) mutex.ReleaseMutex();
        mutex.Dispose();
    }
}
