using System;
using System.IO;
using System.Linq;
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
    internal bool Renaming => renameEditor != null;

    internal void BeginRename(string? path = null)
    {
        if (renameBusy || Runtime.Current.Interacting || Runtime.Current.Moving) return;
        path ??= currentNamePath ?? SelectedPaths().LastOrDefault();
        var entry = snapshot?.Entries.FirstOrDefault(entry => string.Equals(entry.ActualPath, path, StringComparison.OrdinalIgnoreCase));
        if (entry == null) return;
        CancelRename();
        renamePath = entry.ActualPath;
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
                var editor = renameEditor!;
                var previous = renamePath!;
                renameBusy = true;
                editor.IsReadOnly = true;
                try
                {
                    var name = editor.Text;
                    if (entry.IsShortcut && (string.IsNullOrWhiteSpace(name) || name.EndsWith(' ') || name.EndsWith('.')))
                    { editor.ToolTip = "名称不能为空，也不能以空格或句点结尾。"; return; }
                    if (entry.IsShortcut && !name.EndsWith(Path.GetExtension(previous), StringComparison.OrdinalIgnoreCase))
                        name += Path.GetExtension(previous);
                    var result = await Runtime.Current.Workspace.RenameContentAsync(id, previous, name);
                    if (result.Succeeded)
                    {
                        RemapNamePath(previous, Path.Combine(Path.GetDirectoryName(previous)!, name));
                        renameBusy = false;
                        CancelRename();
                        Runtime.Current.Render();
                        Items.Focus();
                    }
                    else
                    {
                        editor.ToolTip = result.Message;

                        Runtime.Current.Complete("重命名项目", result);
                    }
                }
                finally { renameBusy = false; editor.IsReadOnly = false; }
            }
        };
        Items.UpdateLayout();
        UpdateNames();
        Window.GetWindow(this)?.Activate();
        renameEditor.Focus();
        renameEditor.SelectAll();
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
