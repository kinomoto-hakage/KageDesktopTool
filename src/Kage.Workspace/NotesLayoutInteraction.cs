using System.Text.Json.Serialization;

namespace Kage.Workspace;

public enum NotesSide { Left, Right }
public enum NotesLayoutGesture { Move, Resize, Divider, Bookmark }

public sealed record NotesDisplay(string? DeviceName, int X, int Y)
{
    internal static NotesDisplay For(DisplayArea area)
        => new(area.DeviceName, area.MonitorBounds?.X ?? area.X, area.MonitorBounds?.Y ?? area.Y);

    internal DisplayArea? Find(IReadOnlyList<DisplayArea> displays)
        => DeviceName == null
            ? displays.FirstOrDefault(area => (area.MonitorBounds?.X ?? area.X) == X && (area.MonitorBounds?.Y ?? area.Y) == Y)
            : displays.FirstOrDefault(area => string.Equals(area.DeviceName, DeviceName, StringComparison.OrdinalIgnoreCase));
}

public sealed record NotesLayoutState(
    [property: JsonRequired] bool Pinned, [property: JsonRequired] NotesDisplay? Display,
    [property: JsonRequired] int X, [property: JsonRequired] int Y,
    [property: JsonRequired] double Width, [property: JsonRequired] double Height, [property: JsonRequired] double ListWidth,
    [property: JsonRequired] NotesSide? Side, [property: JsonRequired] int BookmarkY)
{
    internal bool Valid => double.IsFinite(Width) && double.IsFinite(Height) && double.IsFinite(ListWidth)
        && ListWidth >= NotesLayoutMetrics.ListMinimum && Height >= NotesLayoutMetrics.HeightMinimum
        && Width + 1e-9 >= NotesLayoutMetrics.MinimumWidth(ListWidth)
        && (Side == null ? Pinned : Enum.IsDefined(Side.Value));
}

public static class NotesLayoutMetrics
{
    public const double ListMinimum = 160;
    public const double BodyMinimum = 280;
    public const double DividerWidth = 12;
    public const double BorderWidth = 1;
    public const double HeightMinimum = 320;
    public const double BookmarkWidth = 36;
    public const double BookmarkHeight = 108;

    public static double MinimumWidth(double listWidth)
        => Math.Max(470, listWidth + BodyMinimum + DividerWidth + 2 * BorderWidth);
    public static double MaximumListWidth(double width) => width - BodyMinimum - DividerWidth - 2 * BorderWidth;

    internal static DisplayBounds Bounds(int x, int y, double width, double height, DisplayArea area)
        => new(x, y, FolderGeometry.Pixels(width, area.Scale), FolderGeometry.Pixels(height, area.Scale));
}

public sealed record NotesPlacement(DisplayBounds Bounds, DisplayArea Display, double Width, double Height, double ListWidth);
public sealed record NotesLayoutSnapshot(bool Pinned, NotesSide? Side, NotesPlacement? Panel, NotesPlacement? Bookmark, string? Notice = null)
{
    public bool Covers(int x, int y) => Panel?.Bounds.ContainsPoint(x, y) == true || Bookmark?.Bounds.ContainsPoint(x, y) == true;

    internal IEnumerable<DisplayBounds> Occupied
    {
        get
        {
            if (Panel != null) yield return Panel.Bounds;
            if (Bookmark != null) yield return Bookmark.Bounds;
        }
    }
}

// 输入预览只处理已发布的物理边界，鼠标移动期间不访问存储。
public sealed class NotesLayoutInteraction
{
    private readonly ResizeEdges edges;
    internal NotesPlacement Original { get; }
    internal NotesLayoutGesture Gesture { get; }
    internal DisplayArea[] Displays { get; }
    internal DisplayBounds[] Obstacles { get; }
    internal DisplayArea? DropDisplay { get; private set; }
    public NotesPlacement Preview { get; private set; }
    public bool Closed { get; private set; }

    internal NotesLayoutInteraction(NotesLayoutGesture gesture, ResizeEdges edges, NotesPlacement original,
        DisplayArea[] displays, DisplayBounds[] obstacles)
    {
        Gesture = gesture;
        this.edges = edges;
        Original = Preview = original;
        DropDisplay = original.Display;
        Displays = displays;
        Obstacles = obstacles;
    }

    public void Cancel() => Closed = true;

    public void SetListWidth(double width)
    {
        if (Closed || Gesture != NotesLayoutGesture.Divider || double.IsNaN(width)) return;
        Preview = Preview with { ListWidth = Math.Clamp(width, NotesLayoutMetrics.ListMinimum, NotesLayoutMetrics.MaximumListWidth(Preview.Width)) };
    }

    public void Update(int dx, int dy, int pointerX = 0, int pointerY = 0)
    {
        if (Closed) return;
        var bounds = Preview.Bounds;
        switch (Gesture)
        {
            case NotesLayoutGesture.Move:
                DropDisplay = Displays.FirstOrDefault(area => area.ContainsPointer(pointerX, pointerY));
                var display = DropDisplay ?? Preview.Display;
                Preview = Preview with { Display = display, Bounds = NotesLayoutMetrics.Bounds(bounds.X + dx, bounds.Y + dy, Preview.Width, Preview.Height, display) };
                break;
            case NotesLayoutGesture.Bookmark:
                var placed = NearestPlacement.OnScreen(bounds with { Y = bounds.Y + dy }, Preview.Display, Obstacles, lockHorizontal: true);
                if (placed != null) Preview = Preview with { Bounds = placed };
                break;
            case NotesLayoutGesture.Divider:
                SetListWidth(Preview.ListWidth + dx / Preview.Display.Scale);
                break;
            case NotesLayoutGesture.Resize:
                Resize(dx, dy);
                break;
        }
    }

    private void Resize(int dx, int dy)
    {
        var area = Preview.Display;
        var left = (edges & ResizeEdges.Left) != 0;
        var top = (edges & ResizeEdges.Top) != 0;
        dx = (edges & (ResizeEdges.Left | ResizeEdges.Right)) == 0 ? 0 : Math.Clamp(dx, -area.Width, area.Width);
        dy = (edges & (ResizeEdges.Top | ResizeEdges.Bottom)) == 0 ? 0 : Math.Clamp(dy, -area.Height, area.Height);
        var minWidth = FolderGeometry.Pixels(NotesLayoutMetrics.MinimumWidth(Preview.ListWidth), area.Scale);
        var minHeight = FolderGeometry.Pixels(NotesLayoutMetrics.HeightMinimum, area.Scale);
        var bounds = NearestPlacement.ResizeAlongPath(Preview.Bounds, dx, dy, (current, x, y) =>
        {
            var next = new DisplayBounds(current.X + (left ? x : 0), current.Y + (top ? y : 0),
                current.Width + (left ? -x : x), current.Height + (top ? -y : y));
            return next.Width >= minWidth && next.Height >= minHeight && NearestPlacement.Fits(next, area, Obstacles) ? next : null;
        });
        Preview = Preview with
        {
            Bounds = bounds,
            Width = bounds.Width == Original.Bounds.Width ? Original.Width : bounds.Width / area.Scale,
            Height = bounds.Height == Original.Bounds.Height ? Original.Height : bounds.Height / area.Scale
        };
    }
}
