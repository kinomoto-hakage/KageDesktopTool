using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kage.Workspace;

namespace Kage.Desktop;

internal sealed class NotePicture : StackPanel
{
    private const long RetainedDecodeBudget = 200L * 1024 * 1024;
    private static readonly SemaphoreSlim Decoding = new(1);
    // 保留正在播放的画布，加快后续帧合成。挤出缓存的图片仍按需播放。
    private static long retainedBytes;
    private readonly IDesktopWorkspace workspace;
    private readonly Image image = new() { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock placeholder = new() { Text = "图片载入中…", TextWrapping = TextWrapping.Wrap };
    private readonly Button playback = new() { Content = "暂停", HorizontalAlignment = HorizontalAlignment.Left };
    private CancellationTokenSource? visible;
    private NoteImageDecoder? decoder;
    private bool loading;
    private bool hasFrame;
    private bool failed;
    private bool paused;
    private bool finished;
    private int frame;
    private int loops;
    private int repetitions;
    private long due;
    private long remaining;
    private int previewWidth;
    internal NoteImage Asset { get; }
    internal bool Failed => failed;
    internal int DisplayedFrame => frame;
    private long DecodeBytes => (long)Asset.Info.Width * Asset.Info.Height * 4 + 2L * Asset.Size;

    internal NotePicture(IDesktopWorkspace workspace, NoteImage asset)
    {
        this.workspace = workspace;
        Asset = asset;
        Margin = new Thickness(0, 2, 0, 2);
        Fit(Math.Min(asset.Info.Width, 420));
        var surface = new Grid { ClipToBounds = true, Children = { image, placeholder } };
        Children.Add(surface);
        Focusable = true;
        AutomationProperties.SetName(this, asset.Info.Frames > 1 ? "便签动画" : "便签图片");
        if (asset.Info.Frames > 1)
        {
            Children.Add(playback);
            playback.Click += (_, _) => Toggle();
        }
        Unloaded += (_, _) => Suspend();
    }

    internal void Retry()
    {
        if (!failed) return;
        failed = false;
        placeholder.Text = "图片载入中…";
        placeholder.ToolTip = null;
        playback.IsEnabled = true;
    }

    internal void Suspend()
    {
        if (visible == null) return;
        if (!paused && due != 0) remaining = Math.Max(0, due - Stopwatch.GetTimestamp());
        due = 0;
        visible.Cancel();
        visible.Dispose();
        visible = null;
        TakeDecoder()?.Dispose();
        image.Source = null;
    }

    internal void Update(NoteBodyEditor editor)
    {
        if (!editor.IsVisible || !IsVisible || editor.ActualWidth <= 30) { Suspend(); return; }
        var width = Math.Min(Asset.Info.Width, editor.ActualWidth - editor.Padding.Left - editor.Padding.Right - 20);
        if (width >= 1 && Math.Abs(width - image.Width) > 0.5) Fit(width);
        var viewport = FindViewport();
        if (viewport == null || !TransformToAncestor(viewport).TransformBounds(new Rect(RenderSize))
            .IntersectsWith(new Rect(viewport.RenderSize))) { Suspend(); return; }
        if (loading || failed) return;
        visible ??= new CancellationTokenSource();
        var targetPixels = Math.Max(1, (int)Math.Ceiling(image.Width * VisualTreeHelper.GetDpi(this).DpiScaleX));
        if (image.Source == null || targetPixels != previewWidth)
        {
            UpdateFrame(frame, loops, targetPixels, advance: false, visible.Token);
            return;
        }
        if (paused || finished || Asset.Info.Frames == 1 || Stopwatch.GetTimestamp() < due) return;
        var nextFrame = frame + 1;
        var nextLoop = loops;
        if (nextFrame == Asset.Info.Frames)
        {
            if (repetitions >= 0 && loops >= repetitions)
            {
                finished = true;
                playback.Content = "播放";
                TakeDecoder()?.Dispose();
                return;
            }
            nextFrame = 0;
            nextLoop = repetitions < 0 ? 0 : loops + 1;
        }
        UpdateFrame(nextFrame, nextLoop, targetPixels, advance: true, visible.Token);
    }

    private ScrollContentPresenter? FindViewport()
    {
        for (DependencyObject? parent = VisualTreeHelper.GetParent(this); parent != null; parent = VisualTreeHelper.GetParent(parent))
            if (parent is ScrollContentPresenter viewport) return viewport;
        return null;
    }

    private void Fit(double width)
    {
        Width = Math.Max(failed ? 108 : Asset.Info.Frames > 1 ? 48 : 1, width);
        image.Width = width;
        image.Height = width * Asset.Info.Height / Asset.Info.Width;
    }

    private void Toggle()
    {
        if (finished)
        {
            finished = false;
            frame = loops = 0;
            hasFrame = false;
            image.Source = null;
        }
        else paused = !paused;
        if (paused)
        {
            remaining = Math.Max(0, due - Stopwatch.GetTimestamp());
            due = 0;
            TakeDecoder()?.Dispose();
        }
        else due = Stopwatch.GetTimestamp() + remaining;
        playback.Content = paused ? "播放" : "暂停";
    }

    private async void UpdateFrame(int next, int loop, int target, bool advance, CancellationToken cancellation)
    {
        loading = true;
        var active = decoder;
        var charged = active != null;
        decoder = null;
        try
        {
            await Decoding.WaitAsync(cancellation);
            (BitmapSource Bitmap, int Duration, int Repetitions) rendered;
            try
            {
                var bytes = active == null ? await workspace.ReadNoteImageAsync(Asset, cancellation) : null;
                rendered = await Task.Run(() =>
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (Asset.Info.Format == NoteImageFormat.Avif) return (NoteAvif.Render(bytes!, Asset.Info, target), 0, 0);
                    active ??= NoteImageDecoder.Open(bytes!, target);
                    return (active.Render(next, target), active.Duration(next), active.Repetitions);
                }, cancellation);
            }
            finally { Decoding.Release(); }
            cancellation.ThrowIfCancellationRequested();
            if (advance && paused) return;
            var first = !hasFrame;
            hasFrame = true;
            frame = next;
            loops = loop;
            repetitions = rendered.Repetitions;
            previewWidth = target;
            image.Source = rendered.Bitmap;
            placeholder.Visibility = Visibility.Collapsed;
            if (advance || first) remaining = rendered.Duration * Stopwatch.Frequency / 1000;
            if (!paused && (advance || first || due == 0)) due = Stopwatch.GetTimestamp() + remaining;
            if (Asset.Info.Frames > 1 && !paused && !finished && (charged || retainedBytes + DecodeBytes <= RetainedDecodeBudget))
            {
                decoder = active;
                if (!charged) retainedBytes += DecodeBytes;
                active = null;
                charged = false;
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (cancellation.IsCancellationRequested) return;
            failed = true;
            Fit(image.Width);
            placeholder.Text = "图片不可读\n右键可修复";
            placeholder.ToolTip = error.Message;
            placeholder.Visibility = Visibility.Visible;
            playback.IsEnabled = false;
        }
        finally
        {
            if (charged) retainedBytes -= DecodeBytes;
            active?.Dispose();
            loading = false;
        }
    }

    private NoteImageDecoder? TakeDecoder()
    {
        var active = decoder;
        if (active != null) retainedBytes -= DecodeBytes;
        decoder = null;
        return active;
    }
}
