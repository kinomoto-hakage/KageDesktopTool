using System.Threading.Tasks;

namespace Kage.Desktop;

internal sealed partial class Runtime
{
    private bool openingNotes;
    internal NotesWindow? NotesPanel { get; private set; }

    private async Task OpenNotesPanelAsync(bool activate)
    {
        if (Exiting || openingNotes || Migrating) return;
        if (NotesPanel is { } existing)
        {
            existing.ShowPanel(activate);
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
            NotesPanel = new NotesWindow(Workspace);
            NotesPanel.ShowPanel(activate);
        }
        finally { openingNotes = false; }
    }
}
