using System;
using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Windows.Graphics.DirectX;

namespace Kage.Desktop;

// 一个真实 root 捕获由多个 Folder 共享；每个材质只管理自身强度、工作区纹理与 UI 投递。
// GPU 回调不等待 Dispatcher。邮箱最多保留一张已完成的独占 BGRA 帧，关闭先封口再释放来源。
internal sealed class DesktopMaterialScene : IDisposable
{
    private sealed record Upload(byte[] Pixels, NativeFolderBounds Bounds, long Revision);
    private readonly NativeFolderBridge bridge;
    private readonly DesktopBackdropSource source;
    private readonly Action<CanvasBitmap> renderer;
    private readonly object mailbox = new();
    private CanvasRenderTarget? target;
    private GaussianBlurEffect? blur;
    private NativeFolderBounds? viewport;
    private WriteableBitmap? pixels;
    private DispatcherOperation? pending;
    private Upload? latest;
    private long revision;
    private bool queued;
    private volatile bool disposed;
    private volatile bool failed;

    internal DesktopMaterialScene(IntPtr root, NativeFolderBridge bridge)
    {
        this.bridge = bridge;
        source = DesktopBackdropSource.Acquire(root);
        renderer = Draw;
        try
        {
            blur = new GaussianBlurEffect { BorderMode = EffectBorderMode.Hard };
            source.Register(renderer);
        }
        catch { source.Release(renderer); blur?.Dispose(); throw; }
    }

    internal bool Position(NativeFolderBounds bounds, double scale, int strength)
    {
        if (disposed || failed || source.Failed) return false;
        try
        {
            lock (source.Sync)
            {
                var changed = false;
                if (viewport != bounds)
                {
                    target?.Dispose();
                    target = new CanvasRenderTarget(source.Canvas, bounds.Width, bounds.Height, 96,
                        DirectXPixelFormat.B8G8R8A8UIntNormalized, CanvasAlphaMode.Premultiplied);
                    viewport = bounds; revision++;
                    changed = true;
                }
                // 150% 下 32 是已有强度 50% 的实测基准，零强度仍持续捕获清晰背景。
                var blurScale = (float)Math.Min(scale / 1.5, 250d / 96);
                var amount = (strength <= 50 ? 32f * strength / 50 : 32f + 64f * (strength - 50) / 50) * blurScale;
                if (blur!.BlurAmount != amount) { blur.BlurAmount = amount; revision++; changed = true; }
                if (changed) source.RenderCurrent(renderer);
            }
            return !failed;
        }
        catch (Exception) { failed = true; return false; }
    }

    private void Draw(CanvasBitmap bitmap)
    {
        if (disposed || failed || target == null || blur == null || viewport is not { } bounds) return;
        try
        {
            if (!WindowsDesktop.GetWindowRect(source.Root, out var root))
                throw new InvalidOperationException("真实背景 root 已失效。");
            var x = bounds.X - root.Left; var y = bounds.Y - root.Top;
            if (x < 0 || y < 0 || (long)x + bounds.Width > bitmap.SizeInPixels.Width
                || (long)y + bounds.Height > bitmap.SizeInPixels.Height)
                throw new InvalidOperationException("材质工作区不在当前真实背景范围内。");
            blur.Source = bitmap;
            try
            {
                using var drawing = target.CreateDrawingSession();
                drawing.Clear(new Windows.UI.Color { A = 255 });
                drawing.DrawImage(blur, new Vector2(-x, -y));
            }
            finally { blur.Source = null; }
            var upload = new Upload(target.GetPixelBytes(), bounds, revision);
            lock (mailbox)
            {
                if (disposed) return;
                latest = upload;
                if (queued) return;
                queued = true;
                pending = bridge.Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(UploadLatest));
            }
        }
        catch (Exception) { failed = true; }
    }

    private void UploadLatest()
    {
        Upload? upload;
        lock (mailbox) { upload = latest; latest = null; pending = null; queued = false; }
        if (disposed || failed || source.Failed || upload == null || upload.Revision != revision) return;
        try
        {
            if (pixels == null || pixels.PixelWidth != upload.Bounds.Width || pixels.PixelHeight != upload.Bounds.Height)
                pixels = new WriteableBitmap(upload.Bounds.Width, upload.Bounds.Height, 96, 96, PixelFormats.Pbgra32, null);
            pixels.WritePixels(new Int32Rect(0, 0, upload.Bounds.Width, upload.Bounds.Height), upload.Pixels, checked(upload.Bounds.Width * 4), 0);
            bridge.SetMaterial(pixels, upload.Bounds);
        }
        catch (Exception) { failed = true; }
    }

    public void Dispose()
    {
        lock (mailbox)
        {
            if (disposed) return;
            disposed = true; latest = null; queued = false;
            pending?.Abort(); pending = null;
        }
        // 不在 source.Sync 内等待 WGC session 关闭；回调只投递异步 UI，不形成互锁。
        source.Release(renderer);
        target?.Dispose(); target = null;
        blur?.Dispose(); blur = null;
        pixels = null; bridge.SetMaterial(null, null);
    }
}
