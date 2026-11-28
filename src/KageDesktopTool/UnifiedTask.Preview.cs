using System;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Kage.Desktop;

internal sealed partial class UnifiedTask
{
    private const int PreviewWidth = 640;
    private const int PreviewHeight = 400;
    private static readonly Brush PreviewBackground = Brushes.WhiteSmoke;
    private long previewRevision;
    private bool previewPending, placeholderRequested, renderingPreview, clearFailed;
    private (string Caption, BitmapImage Icon)? cachedEmptyThumbnail;
    private Size thumbnailSize = new(PreviewWidth / 2, PreviewHeight / 2);
    internal Action<DrawingContext>? DrawCheckMarkers { private get; set; }
    internal Action<string, int>? ObserveDwmForCheck { private get; set; }

    private void ConfigurePreview()
    {
        var enabled = 1;
        if (DwmSetWindowAttribute(Handle, 7, ref enabled, sizeof(int)) < 0   // FORCE_ICONIC_REPRESENTATION
            || DwmSetWindowAttribute(Handle, 10, ref enabled, sizeof(int)) < 0) // HAS_ICONIC_BITMAP
            throw new InvalidOperationException("DWM 未能启用统一任务位图。");
    }

    internal void InvalidatePreview() => InvalidatePreview(force: false);

    internal void InvalidatePreview(bool force)
    {
        if (disposed) return;
        // 已提交的空任务图不含面板或对话框。同一状态重复通知时保留它，避免 Shell 取到短暂空缓存。
        if (!force && !previewPending && !clearFailed && cachedEmptyThumbnail is { } cached && CurrentEmptyThumbnail() == cached) return;
        previewRevision++;
        if (previewPending)
        {
            placeholderRequested |= force;
            return;
        }
        // 立即丢弃旧图。合并同一轮布局变化，只在 Shell 提前请求占位时再刷新一次。
        previewPending = true;
        ClearShellPreview();
        representative.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            previewPending = false;
            if (disposed) return;
            if (placeholderRequested || cachedEmptyThumbnail is { } pending && CurrentEmptyThumbnail() != pending)
            {
                placeholderRequested = false;
                ClearShellPreview();
            }
            PrimeEmptyThumbnail();
            PrimeDialogThumbnail();
        });
    }

    private void PrimeEmptyThumbnail()
    {
        var empty = CurrentEmptyThumbnail();
        if (empty is not { } status || clearFailed || empty == cachedEmptyThumbnail) return;
        // 主动提交可能暂时不被 DWM 接受，请求到达时仍按实际尺寸提供安全状态图。
        if (RenderAndSubmit(StatusPreview(status.Caption), thumbnailSize, thumbnail: true)) cachedEmptyThumbnail = status;
    }

    private (string Caption, BitmapImage Icon)? CurrentEmptyThumbnail() =>
        runtime.Exiting || runtime.NotesPlacementPending || CurrentDialog() != IntPtr.Zero || runtime.Headers.Values.Any(IsShownFolder)
        || IsShown(runtime.NotesPanel) || IsShown(runtime.NotesLayout?.Bookmark) ? null : (EmptyStatus(), Runtime.ApplicationIcon);

    private void PrimeDialogThumbnail()
    {
        if (runtime.Exiting || clearFailed || renderingPreview || runtime.NotesPlacementPending) return;
        var dialog = CurrentDialog(modalOnly: true);
        // WPF 模态完成布局后主动交付当前图。Windows 也可能暂未请求刚失效的缩略图。
        if (dialog == IntPtr.Zero || dialog != CurrentDialog() || HwndSource.FromHwnd(dialog)?.RootVisual is not Window) return;
        var revision = previewRevision;
        renderingPreview = true;
        try
        {
            var preview = RenderCurrentPreview();
            if (preview != null && revision == previewRevision && dialog == CurrentDialog(modalOnly: true))
                _ = RenderAndSubmit(preview, thumbnailSize, thumbnail: true, revision: revision, dialog: dialog);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or COMException)
        { /* 模态窗口可能退出，在 Shell 下一次请求时按当前状态处理。 */ }
        finally { renderingPreview = false; }
    }

    private void ClearShellPreview()
    {
        cachedEmptyThumbnail = null;
        var result = DwmInvalidateIconicBitmaps(Handle);
        ObserveDwmForCheck?.Invoke("失效", result);
        var failed = result < 0;
        if (failed && !clearFailed)
            runtime.Dispatch(() => runtime.ReportStatus("Windows 暂未刷新统一任务预览，程序会重试。"));
        clearFailed = failed;
    }

    private void ReplyWithPreview(int message, IntPtr dimensions)
    {
        var thumbnail = message == 0x0323;
        if (!GetClientRect(Handle, out var client)) return;
        var width = thumbnail ? (int)((dimensions.ToInt64() >> 16) & 0xffff) : client.Right;
        var height = thumbnail ? (int)(dimensions.ToInt64() & 0xffff) : client.Bottom;
        var size = Fit(PreviewWidth, PreviewHeight, new Rect(0, 0, Math.Clamp(width, 1, PreviewWidth), Math.Clamp(height, 1, PreviewHeight))).Size;
        var output = new Size(Math.Max(1, Math.Floor(size.Width)), Math.Max(1, Math.Floor(size.Height)));
        if (thumbnail && width > 0 && height > 0) thumbnailSize = output;
        var revision = previewRevision;
        var empty = CurrentEmptyThumbnail();
        if (empty == null) cachedEmptyThumbnail = null;
        DrawingVisual? preview = empty is { } status ? StatusPreview(status.Caption) : null;
        if (preview == null && !previewPending && !clearFailed && !renderingPreview && !runtime.Exiting && !runtime.NotesPlacementPending)
            preview = TryRenderCurrentPreview();
        if (preview != null && revision == previewRevision && RenderAndSubmit(preview, output, thumbnail))
        {
            if (thumbnail) cachedEmptyThumbnail = empty;
            return;
        }
        if (thumbnail) cachedEmptyThumbnail = null;
        placeholderRequested |= previewPending;
        if (!RenderAndSubmit(StatusPreview("预览暂不可用"), output, thumbnail))
        {
            clearFailed = true;
        }
    }

    private DrawingVisual? TryRenderCurrentPreview()
    {
        renderingPreview = true;
        try { return RenderCurrentPreview(); }
        catch (InvalidOperationException) { return null; }
        catch (ArgumentException) { return null; }
        catch (COMException) { return null; }
        finally { renderingPreview = false; }
    }

    private bool RenderAndSubmit(DrawingVisual preview, Size output, bool thumbnail, long? revision = null, IntPtr dialog = default)
    {
        var frame = new DrawingVisual();
        using (var draw = frame.RenderOpen())
        {
            draw.DrawRectangle(PreviewBackground, null, new Rect(output));
            draw.DrawRectangle(new VisualBrush(preview), null, new Rect(output));
            if (DrawCheckMarkers is { } mark)
            {
                draw.PushTransform(new ScaleTransform(output.Width / PreviewWidth, output.Height / PreviewHeight));
                mark(draw);
                draw.Pop();
            }
        }
        var bitmap = new RenderTargetBitmap((int)output.Width, (int)output.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(frame);
        if (revision.HasValue && (disposed || revision.Value != previewRevision || dialog != CurrentDialog(modalOnly: true) || dialog != CurrentDialog())) return false;
        return Submit(bitmap, thumbnail, proactive: dialog != IntPtr.Zero);
    }

    private DrawingVisual? RenderCurrentPreview()
    {
        var dialog = CurrentDialog();
        if (dialog != IntPtr.Zero)
        {
            var visual = NewCanvas(out var draw);
            using (draw)
            {
                if (HwndSource.FromHwnd(dialog)?.RootVisual is Window wpf
                    && wpf.ActualWidth > 0 && wpf.ActualHeight > 0)
                {
                    var target = Fit(wpf.ActualWidth, wpf.ActualHeight, new Rect(0, 0, PreviewWidth, PreviewHeight));
                    draw.DrawRectangle(new VisualBrush(wpf), null, target);
                }
                else if (CaptureNativeDialog(dialog) is { } image)
                    draw.DrawImage(image, Fit(image.PixelWidth, image.PixelHeight, new Rect(0, 0, PreviewWidth, PreviewHeight)));
                else return null;
            }
            return dialog == CurrentDialog() ? visual : null;
        }
        var desktop = WindowsDesktop.RenderingViewport();
        var targetArea = Fit(desktop.Width, desktop.Height, new Rect(0, 0, PreviewWidth, PreviewHeight));
        var scale = targetArea.Width / desktop.Width;
        var combined = NewCanvas(out var composition);
        var count = 0;
        using (composition)
        {
            composition.PushClip(new RectangleGeometry(targetArea));
            foreach (var item in runtime.Workspace.Snapshot.Folders)
            {
                if (!item.Visible || !runtime.Headers.TryGetValue(item.Folder.Id, out var folder) || !IsShownFolder(folder)) continue;
                if (!folder.TryGetVisibleBounds(out var bounds)) return null;
                DrawFolder(composition, folder, ToPreview(bounds));
                count++;
            }
            var notes = runtime.Workspace.Snapshot.NotesLayout;
            if (notes?.Panel != null && !AppendPanel(runtime.NotesPanel)) return null;
            if (notes?.Bookmark != null && !AppendPanel(runtime.NotesLayout?.Bookmark)) return null;
            composition.Pop();
        }
        return count > 0 ? combined : StatusPreview(EmptyStatus());

        Rect ToPreview(WindowsDesktop.RECT bounds) => new(
            targetArea.X + (bounds.Left - desktop.X) * scale, targetArea.Y + (bounds.Top - desktop.Y) * scale,
            (bounds.Right - bounds.Left) * scale, (bounds.Bottom - bounds.Top) * scale);

        bool AppendPanel(Window? window)
        {
            if (!IsShown(window)) return true;
            if (window!.Content is not FrameworkElement surface || surface.ActualWidth <= 0 || surface.ActualHeight <= 0
                || !WindowsDesktop.GetWindowRect(HandleOf(window), out var bounds)
                || bounds.Right <= bounds.Left || bounds.Bottom <= bounds.Top) return false;
            composition.DrawRectangle(new VisualBrush(surface), null, ToPreview(bounds));
            count++;
            return true;
        }
    }

    private static void DrawFolder(DrawingContext draw, FolderHeader folder, Rect target)
    {
        var surface = folder.Surface;
        // 重新绘制工具自身的着色和前景，毛玻璃的实时桌面纹理不进入预览。
        var background = new FolderSurface { Width = surface.ActualWidth, Height = surface.ActualHeight };
        background.Apply(folder.Record);
        var size = new Size(surface.ActualWidth, surface.ActualHeight);
        background.Measure(size);
        background.Arrange(new Rect(size));
        draw.DrawRectangle(new VisualBrush(background), null, target);
        if (surface.Child != null) draw.DrawRectangle(new VisualBrush(surface.Child), null, target);
    }

    private string EmptyStatus()
    {
        var snapshot = runtime.Workspace.Snapshot;
        var folders = snapshot.Folders.Count == 0 ? "无 Folder" : !snapshot.FoldersVisible ? "Folder 已隐藏" : "无可见 Folder";
        return snapshot.NotesLayout is { Pinned: false } ? folders + " · 便签已收纳" : folders;
    }

    private static DrawingVisual StatusPreview(string status)
    {
        var visual = NewCanvas(out var draw);
        using (draw)
        {
            draw.DrawImage(Runtime.ApplicationIcon, new Rect((PreviewWidth - 72) / 2, 105, 72, 72));
            var label = new FormattedText(status, CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                new Typeface("Microsoft YaHei UI"), 23, Brushes.DimGray, 1);
            draw.DrawText(label, new Point((PreviewWidth - label.Width) / 2, 198));
        }
        return visual;
    }

    private static DrawingVisual NewCanvas(out DrawingContext draw)
    {
        var visual = new DrawingVisual();
        draw = visual.RenderOpen();
        draw.DrawRectangle(PreviewBackground, null, new Rect(0, 0, PreviewWidth, PreviewHeight));
        return visual;
    }

    private static Rect Fit(double width, double height, Rect area)
    {
        var scale = Math.Min(area.Width / width, area.Height / height);
        var fitted = new Size(width * scale, height * scale);
        return new Rect(area.X + (area.Width - fitted.Width) / 2, area.Y + (area.Height - fitted.Height) / 2, fitted.Width, fitted.Height);
    }

    private static BitmapSource? CaptureNativeDialog(IntPtr hwnd)
    {
        if (!WindowsDesktop.GetWindowRect(hwnd, out var bounds)) return null;
        var width = bounds.Right - bounds.Left;
        var height = bounds.Bottom - bounds.Top;
        if (width is <= 0 or > 4096 || height is <= 0 or > 4096) return null;
        var bitmap = AllocateBitmap(width, height, out var pixels);
        if (bitmap == IntPtr.Zero) return null;
        try
        {
            var dc = CreateCompatibleDC(IntPtr.Zero);
            if (dc == IntPtr.Zero) return null;
            try
            {
                var previous = SelectObject(dc, bitmap);
                if (previous == IntPtr.Zero || previous == new IntPtr(-1)) return null;
                try
                {
                    if (!PrintWindow(hwnd, dc, 2) || !GdiFlush()) return null;
                }
                finally { SelectObject(dc, previous); }
            }
            finally { DeleteDC(dc); }
            var stride = width * 4;
            // 有些原生窗口报告绘制成功但返回空黑位图。
            for (var y = 0; y < height; y += Math.Max(1, height / 16))
            for (var x = 0; x < width; x += Math.Max(1, width / 16))
                if ((Marshal.ReadInt32(pixels, y * stride + x * 4) & 0xffffff) != 0)
                    return BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, stride * height, stride);
            return null;
        }
        finally { DeleteObject(bitmap); }
    }

    private bool Submit(BitmapSource sourceBitmap, bool thumbnail, bool proactive)
    {
        var stride = sourceBitmap.PixelWidth * 4;
        var bitmap = AllocateBitmap(sourceBitmap.PixelWidth, sourceBitmap.PixelHeight, out var pixels);
        if (bitmap == IntPtr.Zero) return false;
        try
        {
            sourceBitmap.CopyPixels(Int32Rect.Empty, pixels, stride * sourceBitmap.PixelHeight, stride);
            var result = thumbnail ? DwmSetIconicThumbnail(Handle, bitmap, 0)
                : DwmSetIconicLivePreviewBitmap(Handle, bitmap, IntPtr.Zero, 0);
            ObserveDwmForCheck?.Invoke($"{(proactive ? "主动" : "")}{(thumbnail ? "缩略图" : "实时预览")} {sourceBitmap.PixelWidth}×{sourceBitmap.PixelHeight}", result);
            return result >= 0;
        }
        finally { DeleteObject(bitmap); }
    }

    private static IntPtr AllocateBitmap(int width, int height, out IntPtr pixels)
    {
        var info = new BitmapInfo { Size = 40, Width = width, Height = -height, Planes = 1, BitsPerPixel = 32 };
        return CreateDIBSection(IntPtr.Zero, ref info, 0, out pixels, IntPtr.Zero, 0);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        internal uint Size;
        internal int Width, Height;
        internal ushort Planes, BitsPerPixel;
        internal uint Compression, ImageSize;
        internal int HorizontalResolution, VerticalResolution;
        internal uint ColorsUsed, ColorsImportant;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("dwmapi.dll")]
    private static extern int DwmInvalidateIconicBitmaps(IntPtr hwnd);
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetIconicThumbnail(IntPtr hwnd, IntPtr bitmap, uint flags);
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetIconicLivePreviewBitmap(IntPtr hwnd, IntPtr bitmap, IntPtr offset, uint flags);
    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hwnd, out WindowsDesktop.RECT bounds);
    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr dc, IntPtr bitmap);
    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint usage, out IntPtr pixels, IntPtr section, uint offset);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")]
    private static extern bool GdiFlush();
}
