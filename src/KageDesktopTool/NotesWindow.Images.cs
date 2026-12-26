using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using Kage.Workspace;
using Microsoft.Win32;

namespace Kage.Desktop;

internal sealed partial class NotesWindow
{
    private const string TextLimitMessage = "每条便签正文最多 10 万字，本次输入未插入。";
    private const string NoteImageFileFilter = "支持的图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.ico;*.avif|所有文件|*.*";
    private static readonly HashSet<ICommand> FormattingCommands =
        [EditingCommands.ToggleBold, EditingCommands.ToggleItalic, EditingCommands.ToggleUnderline,
         EditingCommands.ToggleBullets, EditingCommands.ToggleNumbering, EditingCommands.AlignLeft,
         EditingCommands.AlignCenter, EditingCommands.AlignRight, EditingCommands.AlignJustify,
         EditingCommands.IncreaseFontSize, EditingCommands.DecreaseFontSize, EditingCommands.IncreaseIndentation,
         EditingCommands.DecreaseIndentation, EditingCommands.ToggleSubscript, EditingCommands.ToggleSuperscript];

    private readonly Button importImages = new() { Content = "导入图片", TabIndex = 5, Padding = new(8, 2, 8, 2) };
    private readonly Button cancelImport = new() { Content = "取消", TabIndex = 6, Visibility = Visibility.Collapsed };
    private readonly Button importDetails = new() { Content = "详情", TabIndex = 7, Visibility = Visibility.Collapsed };
    private readonly TextBlock importFeedback = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly HashSet<NotePicture> pictures = [];
    private readonly DispatcherTimer animationTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(16) };
    private CancellationTokenSource? importCancellation;
    private string? inputFeedback;
    private string? batchSummary;
    private string? batchDetails;
    private bool rejectingBody;
    private bool Importing => importCancellation != null;
    internal Button ImportImagesButton => importImages;
    internal Button CancelImageImport => cancelImport;
    internal string ImageImportStatus => importFeedback.Text;

    private void AddImageControls(DockPanel panel)
    {
        var toolbar = new DockPanel { Margin = new(12, 0, 15, 4), MinHeight = 25 };
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(importImages, Dock.Left);
        DockPanel.SetDock(cancelImport, Dock.Right);
        DockPanel.SetDock(importDetails, Dock.Right);
        importFeedback.Margin = new(8, 0, 5, 0);
        AutomationProperties.SetLiveSetting(importFeedback, AutomationLiveSetting.Polite);
        toolbar.Children.Add(importImages);
        toolbar.Children.Add(cancelImport);
        toolbar.Children.Add(importDetails);
        toolbar.Children.Add(importFeedback);
        panel.Children.Add(toolbar);
    }

    private void ConfigureImageImport()
    {
        importImages.Click += async (_, _) =>
        {
            if (!CanImport) return;
            var chooser = new OpenFileDialog { Multiselect = true, Title = "导入便签图片", Filter = NoteImageFileFilter };
            var start = Body.Selection.Start;
            var end = Body.Selection.End;
            if (InNoteDialog(() => chooser.ShowDialog(this)) == true) await ImportAsync(NoteImageInput.FromFiles(chooser.FileNames), start, end);
        };
        cancelImport.Click += (_, _) => importCancellation?.Cancel();
        importDetails.Click += (_, _) => ShowBatchDetails();
        animationTimer.Tick += (_, _) =>
        {
            if (!IsVisible || closing || CurrentEditor.Accepted.Images.Count == 0) { SuspendPictures(); return; }
            Body.PreparePictures();
            foreach (var picture in pictures.ToArray()) picture.Update(Body);
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && presentedId != Guid.Empty && CurrentEditor.Accepted.Images.Count > 0) animationTimer.Start();
            else SuspendPictures();
        };
    }

    private NotePicture CreatePicture(NoteBodyEditor box, InlineUIContainer inline, NoteImage asset)
    {
        var picture = new NotePicture(workspace, asset);
        picture.Loaded += (_, _) => { pictures.Add(picture); if (IsVisible) animationTimer.Start(); };
        picture.Unloaded += (_, _) => pictures.Remove(picture);
        ConfigurePictureMenu(box, inline, picture);
        return picture;
    }

    private void SuspendPictures()
    {
        animationTimer.Stop();
        foreach (var picture in pictures) picture.Suspend();
    }

    private void StopImageWork()
    {
        importCancellation?.Cancel();
        SuspendPictures();
    }

    private bool CanImport => !Importing && !closing && !leaving && !rejectingBody && composing.Count == 0 && !CurrentReadOnly;

    private void TrackBodyCommands(NoteBodyEditor box)
    {
        CommandManager.AddPreviewCanExecuteHandler(box, (_, e) =>
        {
            if (FormattingCommands.Contains(e.Command)) { e.CanExecute = false; e.Handled = true; return; }
            if (e.Command != ApplicationCommands.Paste) return;
            e.CanExecute = !box.IsReadOnly && !rejectingBody;
            e.Handled = true;
        });
        CommandManager.AddPreviewExecutedHandler(box, async (_, e) =>
        {
            if (e.Command != ApplicationCommands.Paste && e.Command != ApplicationCommands.Copy && e.Command != ApplicationCommands.Cut) return;
            e.Handled = true;
            try
            {
                if (e.Command == ApplicationCommands.Paste)
                {
                    if (CanImport && Clipboard.GetDataObject() is { } data)
                        await PasteAsync(data, box);
                }
                else
                {
                    var selected = box.SelectedContent;
                    if (e.Command == ApplicationCommands.Cut && selected.Images.Count > 0)
                        SetInputFeedback("所选内容包含图片，可用 Delete 移除。");
                    else if (selected.Text.Length > 0)
                    {
                        Clipboard.SetText(selected.Text);
                        if (e.Command == ApplicationCommands.Cut && !box.IsReadOnly) box.Selection.Text = "";
                    }
                }
            }
            catch (Exception error) when (error is ExternalException or IOException or InvalidDataException)
            {
                SetInputFeedback("剪贴板操作失败：" + error.Message);
            }
        });
        TextCompositionManager.AddPreviewTextInputHandler(box, (_, e) =>
        {
            if (composing.ContainsKey(box) || string.IsNullOrEmpty(e.Text) || box.IsReadOnly) return;
            if (WouldExceedTextLimit(TextWithSelectionReplaced(box, e.Text)))
            {
                e.Handled = true;
                SetInputFeedback(TextLimitMessage);
            }
        });
        box.AllowDrop = true;
        box.PreviewDragOver += (_, e) =>
        {
            e.Handled = true;
            e.Effects = CanImport && NoteImageInput.HasImages(e.Data) && (e.AllowedEffects & DragDropEffects.Copy) != 0
                ? DragDropEffects.Copy : DragDropEffects.None;
        };
        box.PreviewDrop += async (_, e) =>
        {
            e.Handled = true;
            e.Effects = DragDropEffects.None;
            if (!CanImport || !NoteImageInput.HasImages(e.Data) || (e.AllowedEffects & DragDropEffects.Copy) == 0) return;
            try
            {
                var sources = NoteImageInput.FromData(e.Data);
                if (sources.Count == 0) return;
                var insertion = box.GetPositionFromPoint(e.GetPosition(box), snapToText: true) ?? box.CaretPosition;
                e.Effects = DragDropEffects.Copy;
                await ImportAsync(sources, insertion, insertion);
            }
            catch (Exception error) when (error is ExternalException or IOException or InvalidDataException)
            {
                SetInputFeedback("无法读取拖入的图片：" + error.Message);
            }
        };
    }

    private async Task PasteAsync(IDataObject data, NoteBodyEditor box)
    {
        var sources = NoteImageInput.FromData(data);
        if (sources.Count > 0)
        {
            await ImportAsync(sources, box.Selection.Start, box.Selection.End);
            return;
        }
        if (data.GetData(DataFormats.UnicodeText, true) is not string text || text.Length == 0) return;
        if (WouldExceedTextLimit(TextWithSelectionReplaced(box, text))) SetInputFeedback(TextLimitMessage);
        else
        {
            box.BeginChange();
            try
            {
                box.Selection.Text = text;
                var end = box.Selection.End;
                box.Selection.Select(end, end);
            }
            finally { box.EndChange(); }
        }
    }

    private static string TextWithSelectionReplaced(NoteBodyEditor box, string addition) =>
        box.Read(box.Document.ContentStart, box.Selection.Start).Text + addition
        + box.Read(box.Selection.End, box.Document.ContentEnd).Text;

    private bool WouldExceedTextLimit(string next) => NoteContentLimits.IncreasesTextBeyondLimit(CurrentEditor.Accepted.Text, next);

    private void RejectBodyEdit()
    {
        rejectingBody = true;
        saveTimer.Stop();
        var editor = CurrentEditor;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (!closing)
            {
                var box = editor.Box;
                if (box.CanUndo) box.Undo();
                var restored = box.ContentSnapshot;
                if (restored.Text != editor.Accepted.Text || !restored.Images.SequenceEqual(editor.Accepted.Images))
                    box.Load(editor.Accepted);
                SetInputFeedback(TextLimitMessage);
            }
            rejectingBody = false;
            if (!closing && BodyChanged) saveTimer.Start();
            if (!closing) UpdateStatus();
        }));
    }

    private async Task ImportAsync(IReadOnlyList<NoteImageInput> sources, TextPointer start, TextPointer end, bool repair = false)
    {
        if (!CanImport || sources.Count == 0) return;
        var editor = CurrentEditor;
        var removed = editor.Box.Read(start, end).Images;
        var unknown = editor.Accepted.Images.Count(entry => entry.Image.Size == 0) - removed.Count(entry => entry.Image.Size == 0);
        if (unknown > 0 && !repair)
        {
            SetInputFeedback("便签有大小未知的图片，请先修复或移除这些图片。");
            return;
        }
        var present = editor.Accepted.Images.Count - removed.Count;
        // 修复时以单图上限估算其余未知项，确保替换后的上界仍在容量内。
        var bytesUsed = editor.Accepted.Images.Sum(item => (long)item.Image.Size) - removed.Sum(item => (long)item.Image.Size)
            + (long)unknown * NoteContentLimits.ImageBytes;
        using var cancellation = new CancellationTokenSource();
        importCancellation = cancellation;
        inputFeedback = null;
        batchDetails = null;
        importImages.IsEnabled = AddNote.IsEnabled = false;
        editor.Box.IsReadOnly = rename.IsReadOnly = true;
        cancelImport.Visibility = Visibility.Visible;
        saveTimer.Stop();
        var success = new List<NoteImage>();
        var stagedImages = new List<NoteImage>();
        var failures = new List<string>();
        var processed = 0;
        var canceled = false;
        UpdateProgress();
        await edits.WaitAsync();
        try
        {
            foreach (var source in sources)
            {
                if (cancellation.IsCancellationRequested) { canceled = true; break; }
                try
                {
                    if (present + success.Count == NoteContentLimits.ImageCount)
                        throw new InvalidDataException("每条便签最多 100 处图片。");
                    var nextCount = present + success.Count + 1;
                    var currentBytes = bytesUsed;
                    var staged = await Task.Run(async () =>
                    {
                        var data = await source.Read(cancellation.Token);
                        var limit = NoteContentLimits.ImageLimit(nextCount, currentBytes + data.Length);
                        if (limit != null) throw new InvalidDataException(limit);
                        NoteContentLimits.CheckImageLength(data.Length);
                        var info = NoteImageDecoder.Validate(data, cancellation.Token);
                        return await workspace.StageNoteImageAsync(data, info, cancellation.Token, independent: repair);
                    }, cancellation.Token);
                    stagedImages.Add(staged);
                    cancellation.Token.ThrowIfCancellationRequested();
                    success.Add(staged);
                    bytesUsed += staged.Size;
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { canceled = true; break; }
                catch (Exception error) { failures.Add($"{processed + 1}. {source.Name}：{error.Message}"); }
                processed++;
                UpdateProgress();
                await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Background);
            }
            if (CurrentReadOnly && success.Count > 0)
            {
                failures.Add("工作区等待恢复，本批图片未插入正文。");
                success.Clear();
            }
            if (!closing && success.Count > 0)
            {
                editor.Box.IsReadOnly = false;
                editor.Box.InsertPictures(start, end, success);
            }
        }
        finally
        {
            await workspace.ReleaseStagedNoteImagesAsync(stagedImages);
            importCancellation = null;
            RefreshWriteAvailability();
            cancelImport.Visibility = Visibility.Collapsed;
            edits.Release();
        }
        if (closing) return;
        if (canceled)
            for (var index = processed; index < sources.Count; index++) failures.Add($"{index + 1}. {sources[index].Name}：已取消");
        batchSummary = repair ? (success.Count > 0 ? "已替换这一处图片，可撤销。" : "图片未替换。")
            : $"{(canceled ? "已取消剩余项" : "导入完成")}，已插入 {success.Count}/{sources.Count} 项";
        batchDetails = failures.Count == 0 ? null : string.Join(Environment.NewLine, failures);
        BodyEdited();
        QueueCapacityRefresh(cleanup: true);
        UpdateImportFeedback();
        editor.Box.Focus();

        void UpdateProgress()
        {
            batchSummary = repair ? "正在修复图片…" : $"图片导入 {processed}/{sources.Count}";
            UpdateImportFeedback();
        }
    }

    private void SetInputFeedback(string message)
    {
        inputFeedback = message;
        UpdateImportFeedback();
    }

    private void UpdateImportFeedback()
    {
        importFeedback.Text = inputFeedback ?? batchSummary ?? "";
        importFeedback.ToolTip = inputFeedback ?? batchSummary;
        importDetails.Visibility = batchDetails == null ? Visibility.Collapsed : Visibility.Visible;
        UIElementAutomationPeer.FromElement(importFeedback)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void ShowBatchDetails()
    {
        var results = new TextBox { IsReadOnly = true, Text = batchDetails, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new(12), BorderThickness = new(0) };
        var dialog = new Window { Owner = this, Title = batchSummary, Content = results, Width = 530, Height = 290,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        dialog.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) dialog.Close(); };
        InNoteDialog(() => ToolWindows.ShowModal(dialog));
    }
}
