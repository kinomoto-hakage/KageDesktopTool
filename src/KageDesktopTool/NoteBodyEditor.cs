using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Kage.Workspace;

namespace Kage.Desktop;

internal sealed record NoteBodyContent(string Text, IReadOnlyList<NoteImagePlacement> Images);

internal sealed class NoteBodyEditor : RichTextBox
{
    private const string SurfaceName = "NotePictureSurface";
    private readonly Func<NoteBodyEditor, InlineUIContainer, NoteImage, NotePicture> createPicture;
    private readonly Dictionary<string, NoteImage> assets = new();
    private List<InlineUIContainer> anchors = [];

    internal NoteBodyEditor(Func<NoteBodyEditor, InlineUIContainer, NoteImage, NotePicture> createPicture)
    {
        this.createPicture = createPicture;
        var surface = new FrameworkElementFactory(typeof(Border), SurfaceName);
        var style = new Style(typeof(ContentControl));
        style.Setters.Add(new Setter(TemplateProperty, new ControlTemplate(typeof(ContentControl)) { VisualTree = surface }));
        Resources.Add(typeof(ContentControl), style);
    }

    internal string Text
    {
        get => ContentSnapshot.Text;
        set => Load(new(value, []));
    }

    internal NoteBodyContent ContentSnapshot
    {
        get
        {
            var active = new List<InlineUIContainer>();
            var content = Read(Document.ContentStart, Document.ContentEnd, active);
            anchors = active;
            return content;
        }
    }
    internal NoteBodyContent SelectedContent => Read(Selection.Start, Selection.End);
    internal string SelectedText => SelectedContent.Text;
    internal int CaretIndex => Read(Document.ContentStart, CaretPosition).Text.Length;
    internal IEnumerable<NoteImage> ProtectedImages => assets.Values;
    internal bool ContainsPicture(InlineUIContainer inline) => anchors.Contains(inline);

    internal void Load(NoteBodyContent content)
    {
        assets.Clear();
        anchors = [];
        var paragraph = new Paragraph { Margin = new(0) };
        var previous = 0;
        foreach (var placement in content.Images)
        {
            AddText(content.Text.AsSpan(previous, placement.Offset - previous));
            var inline = new InlineUIContainer(CreateAnchor(placement.Image));
            anchors.Add(inline);
            paragraph.Inlines.Add(inline);
            previous = placement.Offset;
        }
        AddText(content.Text.AsSpan(previous));
        var document = new FlowDocument(paragraph) { PagePadding = new(0), LineHeight = 28, ColumnWidth = double.PositiveInfinity };
        Document = document;
        CaretPosition = paragraph.ContentStart;

        void AddText(ReadOnlySpan<char> text)
        {
            var lines = text.ToString().Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
            for (var index = 0; index < lines.Length; index++)
            {
                if (index > 0) paragraph.Inlines.Add(new LineBreak());
                var line = lines[index];
                if (line.Length > 0) paragraph.Inlines.Add(new Run(line));
            }
        }
    }

    internal void InsertPictures(TextPointer start, TextPointer end, IReadOnlyList<NoteImage> images)
    {
        BeginChange();
        try
        {
            Selection.Select(start, end);
            Selection.Text = "";
            var cursor = CaretPosition;
            foreach (var image in images)
            {
                var inline = new InlineUIContainer(CreateAnchor(image), cursor);
                cursor = inline.ElementEnd;
            }
            Selection.Select(cursor, cursor);
        }
        finally { EndChange(); }
    }

    internal double LineTop(int line) => Document.ContentStart.GetInsertionPosition(LogicalDirection.Forward)
        .GetLineStartPosition(line)?.GetCharacterRect(LogicalDirection.Forward).Top ?? double.NaN;

    internal void PreparePictures()
    {
        foreach (var inline in anchors)
        {
            if (inline.Child is not ContentControl { IsLoaded: true } anchor) continue;
            anchor.ApplyTemplate();
            if (anchor.Template?.FindName(SurfaceName, anchor) is Border { Child: null } surface)
                surface.Child = createPicture(this, inline, assets[(string)anchor.Tag]);
        }
    }

    private ContentControl CreateAnchor(NoteImage asset)
    {
        // WPF 撤销会序列化内联控件。锚点只携带可重建的键，播放控件留在模板视觉树中。
        var key = Guid.NewGuid().ToString("N");
        assets.Add(key, asset);
        return new ContentControl { Tag = key, Focusable = false, IsTabStop = false };
    }

    internal NoteBodyContent Read(TextPointer start, TextPointer end, List<InlineUIContainer>? active = null)
    {
        var text = new StringBuilder();
        var images = new List<NoteImagePlacement>();
        var paragraphSeen = start.Paragraph != null;
        for (var cursor = start; cursor != null && cursor.CompareTo(end) < 0; cursor = cursor.GetNextContextPosition(LogicalDirection.Forward))
        {
            switch (cursor.GetPointerContext(LogicalDirection.Forward))
            {
                case TextPointerContext.Text:
                    var run = cursor.GetTextInRun(LogicalDirection.Forward);
                    text.Append(run.AsSpan(0, Math.Min(run.Length, cursor.GetOffsetToPosition(end))));
                    break;
                case TextPointerContext.ElementStart:
                    switch (cursor.GetAdjacentElement(LogicalDirection.Forward))
                    {
                        case Paragraph:
                            if (paragraphSeen) text.Append("\r\n");
                            paragraphSeen = true;
                            break;
                        case LineBreak:
                            text.Append("\r\n");
                            break;
                        case InlineUIContainer { Child: ContentControl { Tag: string key } } inline when assets.TryGetValue(key, out var image):
                            images.Add(new(text.Length, image));
                            active?.Add(inline);
                            break;
                    }
                    break;
            }
        }
        return new(text.ToString(), images);
    }
}
