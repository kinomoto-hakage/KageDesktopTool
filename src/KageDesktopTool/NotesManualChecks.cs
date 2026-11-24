using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using Kage.Workspace;

namespace Kage.Desktop;

internal static class NotesManualChecks
{
    private const string Caption = "Kage 便签人工检查";

    internal static bool InsideFixture(string fixture, string path)
    {
        try
        {
            var prefix = Path.GetFullPath(fixture) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(path).StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    internal static int Run(bool unifiedTask = false)
    {
        var package = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory)).ToUpperInvariant();
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(package)))[..16];
        var fixture = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            unifiedTask ? "KageDesktopTool-TaskReview" : "KageDesktopTool-NotesReview", id);
        var stateDirectory = Path.Combine(fixture, "状态");
        try
        {
            using var instance = new SingleInstance(stateDirectory);
            if (!instance.IsOwner)
            {
                instance.SendSettingsAsync().GetAwaiter().GetResult();
                return 0;
            }
            return RunStage(instance, fixture, stateDirectory, unifiedTask);
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, Caption, MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }

    private static int RunStage(SingleInstance instance, string fixture, string stateDirectory, bool unifiedTask)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null;
        var content = Path.Combine(fixture, "内容");
        var migrationTarget = Path.Combine(fixture, "迁移目标");
        var shell = Path.Combine(fixture, "快捷方式");
        app.Startup += async (_, _) =>
        {
            try
            {
                var store = new JsonWorkspaceStore(stateDirectory);
                if (!Directory.Exists(stateDirectory) || !Directory.EnumerateFileSystemEntries(stateDirectory).Any())
                {
                    Directory.CreateDirectory(content);
                    store.Save(new WorkspaceState { Root = content, NotificationsEnabled = false });
                }
                var state = store.Read().State;
                bool Inside(string path) => InsideFixture(fixture, path);
                if (!Inside(state.Root) || state.Folders.Any(folder => folder.ContentRoot is { } root && !Inside(root))
                    || state.RetainedFolders.Any(folder => !Inside(folder.ContentPath) || !Inside(folder.ShortcutPath))
                    || state.PendingRootMigration is { } pending && (!Inside(pending.OldRoot) || !Inside(pending.NewRoot)
                        || pending.Items.Any(item => !Inside(item.SourcePath) || !Inside(item.DestinationPath)
                            || item.ShortcutPath is { } link && !Inside(link))))
                    throw new IOException("无法确认便签检查工作区的隔离范围。");
                Directory.CreateDirectory(migrationTarget);
                Directory.CreateDirectory(shell);
                var workspace = new DesktopWorkspace(store, new NoStartup(), new WindowsFolderShell(shell));
                var initialized = await workspace.InitializeAsync(WindowsDesktop.Displays(), enableNotesLayout: true);
                if (!initialized.Succeeded && workspace.Snapshot.RootMigration == null) throw new IOException(initialized.Message);
                runtime = new Runtime(workspace, stateDirectory, enableNotes: true, isolatedStorageRoot: fixture, enableUnifiedTask: unifiedTask);
                runtime.Tray.Text = unifiedTask ? "Kage 统一任务检查" : Caption;
            }
            catch (Exception error)
            {
                MessageBox.Show(error.Message, Caption, MessageBoxButton.OK, MessageBoxImage.Error);
                app.Shutdown(1);
            }
        };
        void ShowPanel() => app.Dispatcher.BeginInvoke(new Action(async () =>
        {
            if (runtime != null) await runtime.OpenNotesPanelAsync(activate: true);
        }));
        instance.Listen(ShowPanel, message => app.Dispatcher.BeginInvoke(() => MessageBox.Show(message, Caption)));
        try { return app.Run(); }
        finally { runtime?.Dispose(); }
    }

    private sealed class NoStartup : IStartupRegistration
    {
        public string LaunchCommand => "便签人工检查";
        public string? ReadCommand() => null;
        public void WriteCommand(string? command) => throw new NotSupportedException("便签人工检查使用隔离工作区。");
    }
}
