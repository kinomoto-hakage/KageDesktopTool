using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using Kage.Workspace;
using Forms = System.Windows.Forms;

namespace Kage.Desktop;

internal static class NotesManualChecks
{
    private const string Caption = "Kage 便签人工检查";

    internal static int Run()
    {
        var package = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory)).ToUpperInvariant();
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(package)))[..16];
        var fixture = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KageDesktopTool-NotesReview", id);
        var stateDirectory = Path.Combine(fixture, "状态");
        try
        {
            using var instance = new SingleInstance(stateDirectory);
            if (!instance.IsOwner)
            {
                instance.SendSettingsAsync().GetAwaiter().GetResult();
                return 0;
            }
            return RunPanel(instance, stateDirectory, Path.Combine(fixture, "内容"));
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, Caption, MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }

    private static int RunPanel(SingleInstance instance, string stateDirectory, string content)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var icon = IconChoices.Tray("d");
        using var menu = new Forms.ContextMenuStrip();
        using var tray = new Forms.NotifyIcon { Text = Caption, Icon = icon, ContextMenuStrip = menu };
        NotesWindow? panel = null;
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
                if (!string.Equals(Path.GetFullPath(state.Root), content, StringComparison.OrdinalIgnoreCase)
                    || state.Folders.Any() || state.RetainedFolders.Any() || state.PendingCreate != null
                    || state.PendingStartup != null || state.PendingRootMigration != null)
                    throw new IOException("无法确认便签检查工作区的隔离范围。");
                var workspace = new DesktopWorkspace(store, new NoStartup());
                var initialized = await workspace.InitializeAsync(WindowsDesktop.Displays());
                if (!initialized.Succeeded) throw new IOException(initialized.Message);
                var opened = await workspace.OpenNotesAsync();
                if (!opened.Succeeded) throw new IOException(opened.Message);
                panel = new NotesWindow(workspace) { Title = Caption };
                panel.ShowPanel(activate: true);
                tray.Visible = true;
            }
            catch (Exception error)
            {
                MessageBox.Show(error.Message, Caption, MessageBoxButton.OK, MessageBoxImage.Error);
                app.Shutdown(1);
            }
        };
        void ShowPanel() => app.Dispatcher.BeginInvoke(() => panel?.ShowPanel(activate: true));
        menu.Items.Add("打开便签区", null, (_, _) => ShowPanel());
        tray.DoubleClick += (_, _) => ShowPanel();
        menu.Items.Add("退出便签检查", null, (_, _) => app.Dispatcher.BeginInvoke(new Action(async () =>
        {
            if (panel != null && !await panel.TryExitAsync(() =>
                {
                    panel.CloseForDisposal();
                    app.Shutdown();
                    return Task.CompletedTask;
                })) panel.ShowPanel(activate: true);
        })));
        instance.Listen(ShowPanel, message => app.Dispatcher.BeginInvoke(() => MessageBox.Show(message, Caption)));
        return app.Run();
    }

    private sealed class NoStartup : IStartupRegistration
    {
        public string LaunchCommand => "便签人工检查";
        public string? ReadCommand() => null;
        public void WriteCommand(string? command) => throw new NotSupportedException("便签人工检查使用隔离工作区。");
    }
}
