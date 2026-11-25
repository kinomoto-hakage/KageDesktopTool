using System.Threading.Tasks;

namespace Kage.Desktop;

internal sealed partial class Runtime
{
    private bool openingNotes;
    internal NotesWindow? NotesPanel { get; private set; }
    internal NotesDesktopLayout? NotesLayout { get; private set; }

    internal async Task OpenNotesPanelAsync(bool activate)
    {
        if (Exiting || checkingExit || openingNotes || Migrating || activate && TaskEntry?.ModalAllows() == false) return;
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
            TaskEntry?.Own(NotesPanel, parent: null, dialog: false);
            if (TaskEntry is { } task)
            {
                NotesPanel.PreviewChanged += task.InvalidatePreview;
                task.TrackPanel(NotesPanel);
            }
            NotesLayout = new NotesDesktopLayout(this, NotesPanel);
            if (activate) await NotesLayout.OpenAsync(activate: true);
            else NotesLayout.Sync();
        }
        finally { openingNotes = false; }
    }
}
