using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Kage.Workspace;

namespace Kage.Desktop;

internal static class FileDrag
{
    internal static bool CanReceive => !Runtime.Current.Exiting && (!Runtime.Current.Moving || Runtime.Current.DraggingFiles)
        && !Runtime.Current.Interacting && !Runtime.Current.ApplyingFolderVisibility
        && Runtime.Current.Workspace.Snapshot is { RecoveryRequired: false, FoldersVisible: true };

    internal static MoveTarget? DropTarget(Guid folderId, int x, int y)
        => CanReceive ? Runtime.Current.Workspace.Snapshot.FolderDropTarget(folderId, x, y) : null;

    internal static Task ReceiveAsync(MoveTarget target, string[] paths) => paths.Length == 0 || !CanReceive
        ? Task.CompletedTask : Runtime.Current.MoveFilesAsync(paths, target);

    internal static void Receive(FolderHeader header)
    {
        header.AllowDrop = true;
        MoveTarget? Target(DragEventArgs e)
        {
            var point = header.PointToScreen(e.GetPosition(header));
            return DropTarget(header.FolderId, (int)Math.Round(point.X), (int)Math.Round(point.Y));
        }
        void DragOver(object sender, DragEventArgs e)
        {
            header.ReceivingFiles = Target(e) != null && e.Data.GetDataPresent(DataFormats.FileDrop);
            e.Effects = header.ReceivingFiles ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        }
        header.PreviewDragEnter += DragOver;
        header.PreviewDragOver += DragOver;
        header.PreviewDragLeave += (_, _) => header.ReceivingFiles = false;
        header.PreviewDrop += async (_, e) =>
        {
            header.ReceivingFiles = false;
            // 本程序拥有实际移动；不给外部源全局 Move 标志，避免删除跳过或失败的源。
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            if (Target(e) is { } target && e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length != 0)
                await ReceiveAsync(target, paths);
        };
    }

    internal static async Task DragAsync(FrameworkElement source, string[] paths, FolderContents? contents = null)
    {
        MoveTarget? target = null;
        string? error = null;
        var released = false;
        var escaped = false;
        string? before = null;
        var reorder = false;
        WindowsDesktop.POINT? desktopPosition = null;
        void Feedback(object sender, GiveFeedbackEventArgs e)
        {
            if (contents == null) return;
            GetCursorPos(out var cursor);
            var screen = new Point(cursor.X, cursor.Y);
            if (Runtime.Current.Workspace.Snapshot.NotesLayout?.Covers(cursor.X, cursor.Y) != true && contents.ContainsScreenPoint(screen)) contents.InsertionAt(screen, true);
            else contents.Feedback.Children.Clear();
        }
        void Continue(object sender, QueryContinueDragEventArgs e)
        {
            if (e.EscapePressed) { escaped = true; e.Action = DragAction.Cancel; e.Handled = true; return; }
            if ((e.KeyStates & DragDropKeyStates.LeftMouseButton) != 0) return;
            released = true;
            try
            {
                GetCursorPos(out var cursor);
                target = TargetAt(cursor);
                if (target?.IsDesktop == true) desktopPosition = cursor;
                var screen = new Point(cursor.X, cursor.Y);
                reorder = contents != null && target?.FolderId == contents.FolderId && contents.ContainsScreenPoint(screen);
                if (reorder) before = contents!.InsertionAt(screen, false);
            }
            catch (Exception exception) { error = exception.Message; }
            // 结束 OLE 预览而不交付原生 Drop，随后通过共用 interface 只执行一次移动。
            e.Action = DragAction.Cancel;
            e.Handled = true;
        }
        source.QueryContinueDrag += Continue;
        source.GiveFeedback += Feedback;
        Runtime.Current.DraggingFiles = true;
        try
        {
            var data = new DataObject(DataFormats.FileDrop, paths);
            data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(2)));
            _ = DragDrop.DoDragDrop(source, data, DragDropEffects.Move);
        }
        finally
        {
            source.QueryContinueDrag -= Continue; source.GiveFeedback -= Feedback;
            contents?.Feedback.Children.Clear();
            Runtime.Current.DraggingFiles = false;
        }
        if (reorder && !escaped && released)
        {
            var result = await Runtime.Current.Workspace.ReorderContentsAsync(contents!.FolderId, paths, before);
            Runtime.Current.Render();
            Runtime.Current.Complete("自定义排序", result);
            return;
        }
        if (!escaped && target?.FolderId == contents?.FolderId && contents != null) return;
        if (escaped || !released) await Runtime.Current.MoveFilesAsync(paths, MoveTarget.Directory(""), cancelled: true);
        else if (target != null) await Runtime.Current.MoveFilesAsync(paths, target, desktopPosition: desktopPosition);
        else await Runtime.Current.MoveFilesAsync(paths, MoveTarget.Directory(""), targetError: error ?? "请选择桌面空白处、Folder 或资源管理器中的实际目录内容区。");
    }

    internal static MoveTarget? TargetAtCursor()
    {
        GetCursorPos(out var point);
        return TargetAt(point);
    }

    private static MoveTarget? TargetAt(WindowsDesktop.POINT point)
    {
        var snapshot = Runtime.Current.Workspace.Snapshot;
        var window = WindowsDesktop.WindowFromPoint(point);
        foreach (var header in Runtime.Current.Headers.Values)
            if (header.OwnsInputWindow(window)) return snapshot.FolderDropTarget(header.FolderId, point.X, point.Y);
        return WindowsDesktop.ContentTargetAt(point);
    }

    [DllImport("user32.dll")] internal static extern bool GetCursorPos(out WindowsDesktop.POINT point);
}
