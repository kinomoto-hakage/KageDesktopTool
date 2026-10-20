using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace Kage.Desktop;

// 检查专用恢复清单；在影响桌面前持久化，不依赖 UI finally 或内存闭包。
internal sealed class DesktopRecoveryJournal
{
    private readonly string path;
    private readonly object identity;
    private readonly string token = Guid.NewGuid().ToString("N");
    private readonly string fixture;
    private readonly string? shortcut;
    private readonly int cursorX, cursorY;
    private string[] explorerPaths;
    private string? shortcutSha256;
    private object? systemState;

    internal DesktopRecoveryJournal(string path, string fixture, int cursorX, int cursorY, string[] explorerPaths, string? shortcut = null)
    {
        this.path = Path.GetFullPath(path); this.fixture = Path.GetFullPath(fixture);
        this.cursorX = cursorX; this.cursorY = cursorY; this.explorerPaths = explorerPaths; this.shortcut = shortcut;
        using var process = Process.GetCurrentProcess();
        identity = new { processId = process.Id, processStarted = process.StartTime.ToUniversalTime().ToString("O"), executable = Environment.ProcessPath };
        Directory.CreateDirectory(this.fixture);
        if (File.Exists(Path.Combine(this.fixture, ".kage-check-owner.json"))) throw new IOException("夹具已存在归属标识。");
        WriteAtomic(Path.Combine(this.fixture, ".kage-check-owner.json"), new { token, manifest = this.path });
        Checkpoint("Prepared");
    }

    internal void BeforeExplorerRestart(string[] paths)
    { explorerPaths = paths; Checkpoint("ExplorerRestartPlanned"); }

    internal void CaptureSystemState(object state)
    { systemState = state; Checkpoint("SystemStateCaptured"); }

    internal void ShortcutCreated(string actualPath)
    {
        if (!string.Equals(shortcut, actualPath, StringComparison.OrdinalIgnoreCase)) throw new IOException("实际快捷方式与预先登记路径不一致。");
        shortcutSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(actualPath)));
        Checkpoint("ShortcutCreated");
    }

    internal void Checkpoint(string phase) => WriteAtomic(path, new
    {
        schemaVersion = 1, kind = "desktop-recovery", token, identity, fixture,
        originalCursor = new { x = cursorX, y = cursorY }, explorerPaths,
        shortcut, shortcutSha256, systemState, phase, updated = DateTimeOffset.UtcNow
    });

    internal void RestoreCursor(Action<int, int> restore) => restore(cursorX, cursorY);

    internal bool TryCheckpoint(string phase, ICollection<Exception> errors)
    {
        try { Checkpoint(phase); return true; }
        catch (Exception error) { errors.Add(error); return false; }
    }

    private static void WriteAtomic(string destination, object value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporary = destination + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            JsonSerializer.Serialize(stream, value, new JsonSerializerOptions { WriteIndented = true });
            stream.Flush(true);
        }
        File.Move(temporary, destination, true);
    }
}
