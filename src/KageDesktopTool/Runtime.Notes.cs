using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using Kage.Workspace;

namespace Kage.Desktop;

internal sealed partial class Runtime
{
    private bool openingNotes;
    internal NotesWindow? NotesPanel { get; private set; }
    internal NotesDesktopLayout? NotesLayout { get; private set; }

    internal bool CoveredByNotes(int x, int y)
    {
        return Covers(NotesPanel) || Covers(NotesLayout?.Bookmark);

        bool Covers(Window? surface)
        {
            if (surface is not { IsVisible: true } || surface.WindowState == WindowState.Minimized) return false;
            var hwnd = new WindowInteropHelper(surface).Handle;
            if (!WindowsDesktop.IsWindowVisible(hwnd) || !WindowsDesktop.GetWindowRect(hwnd, out var bounds)
                || x < bounds.Left || x >= bounds.Right || y < bounds.Top || y >= bounds.Bottom) return false;
            return isOnCurrentDesktop(hwnd) ?? (WindowsDesktop.WindowFromPoint(new() { X = x, Y = y }) == hwnd);
        }
    }

    internal async Task OpenNotesPanelAsync(bool activate)
    {
        if (Exiting || activate && !ModalAllows() || checkingExit || openingNotes || Migrating) return;
        if (NotesLayout is { } existing)
        {
            if (activate) await existing.OpenAsync(activate: true);
            else existing.Sync();
            return;
        }
        openingNotes = true;
        try
        {
            var result = await Workspace.OpenNotesAsync();
            if (Exiting || Migrating) return;
            if (!result.Succeeded)
            {
                Complete("打开便签区", result);
                return;
            }
            var layout = await Workspace.EnableNotesLayoutAsync();
            if (Exiting || Migrating) return;
            if (!layout.Succeeded)
            {
                Complete("加载便签布局", layout);
                return;
            }
            NotesPanel = new NotesWindow(Workspace);
            NotesLayout = new NotesDesktopLayout(this, NotesPanel);
            if (activate) await NotesLayout.OpenAsync(activate: true);
            else
            {
                NotesLayout.Sync();
                if (Workspace.Snapshot.NotesLayout is { Panel: null, Bookmark: null, Notice: { } notice })
                    Complete("加载便签布局", new OperationResult(Outcome.Failed, notice));
            }
        }
        finally { openingNotes = false; }
    }
}
