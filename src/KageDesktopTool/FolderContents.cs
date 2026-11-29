using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Shapes;
using Kage.Workspace;

namespace Kage.Desktop;

internal sealed partial class FolderContents : DockPanel
{
    internal ContentListBox Items { get; }
    private readonly TextBlock notice;
    private readonly Button view;
    private readonly TextBlock toolbarLabel;
    private readonly TextBlock emptyState;
    private readonly Guid id;
    private readonly ContentPointerInput input;
    internal ContentPointerInput PointerInput => input;
    internal Grid Viewport { get; }
    internal Canvas Feedback { get; }
    internal bool GridView => snapshot?.Folder.View != ContentView.List;
    internal bool NamesExpanded => snapshot?.Folder.View != ContentView.List;
    internal Guid FolderId => id;
    internal bool InputActive => input.Active;
    private ContextMenu? viewMenu;
    internal bool ViewMenuOpen => viewMenu?.IsOpen == true;
    internal bool OwnsCommandWindow(IntPtr window) => input.OwnsCommandWindow(window);
    private FolderSnapshot? snapshot;
    private double scale;
    private int metricsRevision = -1;
    private volatile int generation;
    private bool loading;
    private volatile bool disposed;
    internal Task IconsLoaded { get; private set; } = Task.CompletedTask;

    internal FolderContents(Guid id)
    {
        this.id = id;
        Margin = new Thickness(10);
        var toolbar = new DockPanel { MinHeight = 38 };
        view = FolderVisualStyle.Action("查看 ▾", "查看方式、图标尺寸和排序");
        view.VerticalAlignment = VerticalAlignment.Center;
        view.Click += (_, _) => ShowViewMenu();
        SetDock(view, Dock.Right);
        toolbar.Children.Add(view);
        toolbarLabel = new TextBlock { Text = "内容", VerticalAlignment = VerticalAlignment.Center };
        toolbar.Children.Add(toolbarLabel);
        SetDock(toolbar, Dock.Top);
        Children.Add(toolbar);
        notice = new TextBlock { Foreground = Brushes.WhiteSmoke, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3, 0, 3, 5), FontSize = 11 };
        SetDock(notice, Dock.Top);
        Children.Add(notice);
        Items = new ContentListBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0), SelectionMode = SelectionMode.Extended, Foreground = Brushes.White, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        ScrollViewer.SetHorizontalScrollBarVisibility(Items, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(Items, ScrollBarVisibility.Auto);
        ScrollViewer.SetCanContentScroll(Items, false);
        ContentScrollStyle.Apply(Items);
        Viewport = new Grid { ClipToBounds = true, Background = Brushes.Transparent };
        Viewport.ColumnDefinitions.Add(new ColumnDefinition());
        // 保留既有空白选择沟槽；滚动条仍占自己的标准操作宽度。
        Viewport.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });

        Feedback = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
        Grid.SetColumnSpan(Feedback, 2);
        Viewport.Children.Add(Items);
        emptyState = new TextBlock { Text = "此文件夹为空", IsHitTestVisible = false, Margin = new Thickness(6),
            TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        Viewport.Children.Add(emptyState);
        Viewport.Children.Add(Feedback);
        Children.Add(Viewport);
        input = new ContentPointerInput(this);
        InitializeNames();
        Runtime.Current.Selection.Register(this);
        Items.PreviewKeyDown += (_, e) =>
        {
            if (Renaming) return;
            if (e.Key == Key.F2) { BeginRename(); e.Handled = true; return; }
            if (ContentListBox.IsSelectionKey(e.Key)
                || e.Key == Key.A && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
                Runtime.Current.Selection.Claim(this);
        };
        Items.ContextMenuOpening += (_, e) =>
        {
            if (FolderHeader.FindParent<ListBoxItem>(e.OriginalSource as DependencyObject) != null) e.Handled = true;
        };
    }

    internal void Update(FolderSnapshot folder, double currentScale)
    {
        var font = NativeViewMetrics.ForScale(currentScale);
        var foreground = FolderVisualStyle.ForegroundFor(folder.Folder);
        FolderVisualStyle.ApplyFont(Items, font, foreground);
        FolderVisualStyle.ApplyFont(view, font, foreground);
        foreach (var text in new[] { notice, toolbarLabel, emptyState })
            FolderVisualStyle.ApplyFont(text, font, foreground);
        foreach (ListBoxItem item in Items.Items)
        { FolderVisualStyle.ApplyFont((TextBlock)((Grid)item.Content).Children[1], font, foreground); item.Foreground = foreground; }
        notice.Text = folder.Notice ?? "";
        emptyState.Visibility = folder.Notice == null && folder.Entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        notice.Visibility = folder.Notice == null ? Visibility.Collapsed : Visibility.Visible;
        view.Content = folder.Folder.View switch { ContentView.Grid => "网格 ▾", ContentView.List => "列表 ▾", _ => "平铺 ▾" };
        var rebuild = snapshot == null || folder.Folder.View != snapshot.Folder.View || currentScale != scale
            || folder.Folder.ListIconSize != snapshot.Folder.ListIconSize || folder.Folder.GridIconSize != snapshot.Folder.GridIconSize
            || folder.Folder.TileIconSize != snapshot.Folder.TileIconSize
            || metricsRevision != NativeViewMetrics.Revision || !folder.Entries.SequenceEqual(snapshot.Entries);
        var previousEntries = snapshot?.Entries;
        snapshot = folder;
        scale = currentScale;
        if (rebuild)
        {
            generation++;
            BuildItems(folder, previousEntries);
            metricsRevision = NativeViewMetrics.Revision;
        }
        // 定期刷新也核对 Shell 覆盖／关联变化，布局输入不走此入口。
        QueueNames(false);
        if (!loading) IconsLoaded = LoadIconsAsync();
    }

    private void BuildItems(FolderSnapshot folder, System.Collections.Generic.IReadOnlyList<ContentEntry>? previousEntries)
    {
        CancelRename();
        var grid = folder.Folder.View == ContentView.Grid;
        var tile = folder.Folder.View == ContentView.Tile;
        // 全文新增滚动范围时不能因滚动条出现而减少列数。
        ScrollViewer.SetVerticalScrollBarVisibility(Items, ScrollBarVisibility.Visible);
        var metrics = NativeViewMetrics.ForScale(scale);
        var iconSize = folder.Folder.IconSize;
        // 系统标题字体参与名称度量；系统桌面网格不再作为各档的共同下限。
        // 行高落在完整物理像素上，避免 150% 等 DPI 舍入后第三行放不下。
        var lineHeight = metrics.LineHeight(scale);
        var gridWidth = Math.Ceiling(Math.Max(iconSize + 32, metrics.FontSize * 6 + iconSize / 2.0));
        var iconRow = iconSize + 6 + iconSize / 8.0;
        var rowHeight = metrics.ContentRowHeight(folder.Folder.View, iconSize, scale);
        var factory = new FrameworkElementFactory(typeof(ContentGridPanel));
        factory.SetValue(ContentGridPanel.ViewProperty, folder.Folder.View);
        factory.SetValue(ContentGridPanel.IconSizeProperty, iconSize);
        factory.SetValue(ContentGridPanel.RowSpacingProperty, ContentGridPanel.RowGap(folder.Folder.View, scale));
        factory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        Items.ItemsPanel = new ItemsPanelTemplate(factory);
        var selected = Items.SelectedItems.Cast<ListBoxItem>().Select(item => (string)item.Tag).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var previousByPath = (previousEntries ?? []).ToDictionary(entry => entry.ActualPath, StringComparer.OrdinalIgnoreCase);
        var currentByPath = folder.Entries.ToDictionary(entry => entry.ActualPath, StringComparer.OrdinalIgnoreCase);
        bool SameIdentity(ContentEntry left, ContentEntry right) => left.Identity == null || right.Identity == null || left.Identity == right.Identity;
        var preserved = selected.Where(path => currentByPath.TryGetValue(path, out var current)
            && previousByPath.TryGetValue(path, out var previous) && SameIdentity(previous, current)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = (previousEntries ?? []).Where(entry => entry.Identity != null
            && (!currentByPath.TryGetValue(entry.ActualPath, out var current) || !SameIdentity(entry, current))).GroupBy(entry => entry.Identity);
        foreach (var group in missing)
        {
            var removed = group.ToArray();
            if (removed.Length != 1 || !selected.Contains(removed[0].ActualPath)) continue;
            var candidates = folder.Entries.Where(entry => entry.Identity == group.Key
                && (!previousByPath.TryGetValue(entry.ActualPath, out var previous) || !SameIdentity(entry, previous))).ToArray();
            if (candidates.Length == 1)
            {
                preserved.Add(candidates[0].ActualPath);
                RemapNamePath(removed[0].ActualPath, candidates[0].ActualPath);
            }
        }
        var offset = ContentPointerInput.Descendant<ScrollViewer>(Items)?.VerticalOffset ?? 0;
        rebuildingNames = true;
        Items.Items.Clear();
        foreach (var entry in folder.Entries)
        {
            var image = new Image { Width = iconSize, Height = iconSize, HorizontalAlignment = grid ? HorizontalAlignment.Center : HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            var text = new TextBlock { Text = entry.DisplayName, Foreground = Items.Foreground, FontFamily = new FontFamily(metrics.FontFamily), FontSize = metrics.FontSize,
                FontStyle = metrics.Italic ? FontStyles.Italic : FontStyles.Normal, FontWeight = metrics.Bold ? FontWeights.Bold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = grid ? TextAlignment.Center : TextAlignment.Left, VerticalAlignment = grid ? VerticalAlignment.Top : VerticalAlignment.Center, TextWrapping = grid || tile ? TextWrapping.Wrap : TextWrapping.NoWrap };
            FolderVisualStyle.ApplyFont(text, metrics, Items.Foreground);
            var cell = new Grid();
            if (grid)
            {
                cell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(iconRow) });
                cell.RowDefinitions.Add(new RowDefinition());
                Grid.SetRow(text, 1);
                text.Margin = new Thickness(3, 0, 3, 0);
                text.LineHeight = lineHeight;
                text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                text.Height = lineHeight * 3;
            }
            else
            {
                cell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(iconSize + 8) });
                cell.ColumnDefinitions.Add(new ColumnDefinition());
                Grid.SetColumn(text, 1);
            }
            if (tile)
            {
                text.LineHeight = lineHeight;
                text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                text.Height = lineHeight * 3;
            }
            cell.Children.Add(image);
            cell.Children.Add(text);
            Items.Items.Add(new ListBoxItem { Tag = entry.ActualPath, Content = cell, Width = grid ? gridWidth : double.NaN, Height = rowHeight, BorderThickness = new Thickness(1 / scale), Margin = new Thickness(0), Padding = tile ? new Thickness(6 - 1 / scale) : new Thickness(2, 0, 2, 0), HorizontalAlignment = grid ? HorizontalAlignment.Left : HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, ToolTip = entry.ActualPath, IsSelected = preserved.Contains(entry.ActualPath) });
        }
        rebuildingNames = false;
        QueueNames(false, offset);
    }

    private async Task LoadIconsAsync()
    {
        loading = true;
        try
        {
            do
            {
                var currentGeneration = generation;
                var small = snapshot!.Folder.IconSize <= 32;
                var iconPixels = (int)Math.Ceiling(snapshot.Folder.IconSize * scale);
                var items = Items.Items.Cast<ListBoxItem>().ToArray();
                var paths = items.Select(item => (string)item.Tag).ToArray();
                var icons = await Task.Run(() => paths.TakeWhile(_ => !disposed && currentGeneration == generation).Select(path =>
                {
                    try { return (Source: ShellIcons.ForFile(path, small, iconPixels), Error: (string?)null); }
                    catch (Exception e) { return (Source: (ImageSource?)null, Error: e.Message); }
                }).ToArray());
                if (disposed) return;
                if (currentGeneration != generation) continue;
                for (var i = 0; i < items.Length; i++)
                {
                    ((Image)((Grid)items[i].Content).Children[0]).Source = icons[i].Source;
                    items[i].ToolTip = paths[i] + (icons[i].Source == null ? "\n图标读取失败：" + (icons[i].Error ?? "Windows Shell 未返回图标。") : "");
                }
                break;
            } while (!disposed);
        }
        finally { loading = false; }
    }

    private void ShowViewMenu()
    {
        if (snapshot == null || Runtime.Current.Interacting || Runtime.Current.Moving) return;
        var folder = snapshot.Folder;
        var menu = new ContextMenu();
        void Option(ItemsControl parent, string label, bool selected, ContentView mode, int size, ContentSortKey sort, bool descending, bool reapplySort = false)
        {
            var item = new MenuItem { Header = label, IsCheckable = true, IsChecked = selected };
            item.Click += async (_, _) =>
            {
                var result = await Runtime.Current.Workspace.SetContentViewAsync(id, mode, size, sort, descending, reapplySort);
                Runtime.Current.Render();
                Runtime.Current.Complete("查看与排序", result);
            };
            parent.Items.Add(item);
        }
        Option(menu, "网格", folder.View == ContentView.Grid, ContentView.Grid, folder.GridIconSize, folder.SortKey, folder.SortDescending);
        Option(menu, "列表", folder.View == ContentView.List, ContentView.List, folder.ListIconSize, folder.SortKey, folder.SortDescending);
        Option(menu, "平铺", folder.View == ContentView.Tile, ContentView.Tile, folder.TileIconSize, folder.SortKey, folder.SortDescending);
        var sizes = new MenuItem { Header = "图标尺寸" };
        var currentSize = folder.IconSize;
        foreach (var (label, size) in new[] { ("小", ContentIconSize.Small), ("中", ContentIconSize.Medium), ("大", ContentIconSize.Large), ("超大", ContentIconSize.ExtraLarge) })
            Option(sizes, $"{label} · {(int)size}", currentSize == (int)size, folder.View, (int)size, folder.SortKey, folder.SortDescending);
        menu.Items.Add(sizes);
        var sorting = new MenuItem { Header = "排序" };
        foreach (var (label, key) in new[] { ("名称", ContentSortKey.Name), ("修改日期", ContentSortKey.Modified), ("大小", ContentSortKey.Size), ("自定义", ContentSortKey.Custom) })
            Option(sorting, label, folder.SortKey == key, folder.View, currentSize, key, folder.SortDescending, reapplySort: true);
        sorting.Items.Add(new Separator());
        Option(sorting, "升序", !folder.SortDescending, folder.View, currentSize, folder.SortKey, false, reapplySort: true);
        Option(sorting, "降序", folder.SortDescending, folder.View, currentSize, folder.SortKey, true, reapplySort: true);
        menu.Items.Add(sorting);
        menu.PlacementTarget = view;
        viewMenu = menu;
        menu.Closed += (_, _) => { if (viewMenu == menu) viewMenu = null; };
        menu.IsOpen = true;
    }

    internal string[] SelectedPaths() => Items.Items.Cast<ListBoxItem>().Where(item => item.IsSelected).Select(item => (string)item.Tag).ToArray();
    internal Rect BoundsOf(ListBoxItem item) => new(item.TranslatePoint(new Point(), Viewport), new Size(item.ActualWidth, item.ActualHeight));
    internal bool ContainsScreenPoint(Point screen) => new Rect(new Point(), Viewport.RenderSize).Contains(Viewport.PointFromScreen(screen));
    internal string? InsertionAt(Point screen, bool show)
    {
        var point = Viewport.PointFromScreen(screen);
        var items = Items.Items.Cast<ListBoxItem>().ToArray();
        var index = Array.FindIndex(items, item =>
        {
            var bounds = BoundsOf(item);
            return GridView ? point.Y < bounds.Top || point.Y <= bounds.Bottom && point.X < bounds.Left + bounds.Width / 2
                : point.Y < bounds.Top + bounds.Height / 2;
        });
        if (show)
        {
            Feedback.Children.Clear();
            var anchor = index < 0 ? items.LastOrDefault() : items[index];
            if (anchor != null)
            {
                var rect = BoundsOf(anchor);
                var line = new Rectangle { Fill = Brushes.DeepSkyBlue, Width = GridView ? 3 : rect.Width, Height = GridView ? rect.Height : 3 };
                Canvas.SetLeft(line, GridView && index < 0 ? rect.Right : rect.Left);
                Canvas.SetTop(line, !GridView && index < 0 ? rect.Bottom : rect.Top);
                Feedback.Children.Add(line);
            }
        }
        return index < 0 ? null : (string)items[index].Tag;
    }

    internal void ClearSelection()
    {
        CancelRename();
        input.ClearSelection();
        Items.ResetSelection();
        currentNamePath = null;
        nameHistory.Clear();
        revealName = false;
        QueueNames(false);
    }

    internal void Dispose()
    {
        CancelRename();
        Runtime.Current.Selection.Unregister(this);
        input.Dispose(); disposed = true; generation++;
    }
}
