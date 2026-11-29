using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Kage.Workspace;

namespace Kage.Desktop;

internal sealed partial class FolderContents
{
    private string? renamePath;
    private TextBox? renameEditor;
    private bool renameBusy;
    private bool renameShortcut;
    internal bool Renaming => renameEditor != null;

    internal void BeginRename(string? path = null)
    {
        if (renameBusy || Runtime.Current.Exiting || Runtime.Current.Interacting || Runtime.Current.Moving) return;
        path ??= currentNamePath ?? SelectedPaths().LastOrDefault();
        var entry = snapshot?.Entries.FirstOrDefault(entry => string.Equals(entry.ActualPath, path, StringComparison.OrdinalIgnoreCase));
        if (entry == null) return;
        CancelRename();
        renamePath = entry.ActualPath;
        renameShortcut = entry.IsShortcut;
        renameEditor = new TextBox { Text = entry.DisplayName, TextWrapping = TextWrapping.Wrap,
            FontFamily = Items.FontFamily, FontSize = Items.FontSize, AcceptsReturn = false,
            Padding = new Thickness(1), MinHeight = Items.FontSize + 6 };
        renameEditor.TextChanged += (_, _) => QueueNames(false);
        renameEditor.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key == Key.Escape && !renameBusy) { e.Handled = true; CancelRename(); Items.Focus(); }
            else if (e.Key == Key.Enter && !renameBusy)
            {
                e.Handled = true;
                await SaveRenameAsync(restoreFocus: true);
            }
        };
        Items.UpdateLayout();
        UpdateNames();
        Window.GetWindow(this)?.Activate();
        renameEditor.Focus();
        renameEditor.SelectAll();
    }

    internal async Task<bool> SaveRenameAsync(bool restoreFocus = false)
    {
        if (renameBusy || Runtime.Current.Exiting) return false;
        if (renameEditor is not { } editor || renamePath is not { } previous) return true;
        var name = editor.Text;
        if (renameShortcut && (string.IsNullOrWhiteSpace(name) || name.EndsWith(' ') || name.EndsWith('.')))
        {
            editor.ToolTip = "名称不能为空，也不能以空格或句点结尾。";
            return false;
        }
        if (renameShortcut && !name.EndsWith(Path.GetExtension(previous), StringComparison.OrdinalIgnoreCase))
            name += Path.GetExtension(previous);
        renameBusy = true;
        editor.IsReadOnly = true;
        OperationResult result;
        try { result = await Runtime.Current.Workspace.RenameContentAsync(id, previous, name); }
        finally { renameBusy = false; editor.IsReadOnly = false; }
        if (!result.Succeeded)
        {
            editor.ToolTip = result.Message;
            Runtime.Current.Complete("重命名项目", result);
            return false;
        }
        RemapNamePath(previous, Path.Combine(Path.GetDirectoryName(previous)!, name));
        CancelRename();
        Runtime.Current.Render();
        if (restoreFocus) Items.Focus();
        return true;
    }

    private void CancelRename()
    {
        if (renameBusy) return;
        if (renameEditor?.Parent is Panel parent) parent.Children.Remove(renameEditor);
        renameEditor = null;
        renamePath = null;
        QueueNames(false);
    }
}
