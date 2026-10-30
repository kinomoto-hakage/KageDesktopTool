using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Kage.Desktop;

internal static partial class FrostedGeometryChecks
{
    // 检查侧的只读有界时线。捕获期间仅保存数值快照，停止所有订阅后才序列化。
    private sealed class VisualStateTrace(FolderHeader header, Action<Exception> fail)
    {
        private const int Capacity = 8192;
        private readonly List<object> rows = new();
        private NativeFolderDisplay? intent;
        private NativeFolderBounds? viewport;
        private string phase = "before-first-round";
        private long geometrySequence, previousGeometryQpc;
        private bool active, failed, capturing;
        private int reentrantObservations;

        internal void Start()
        {
            header.Dispatcher.VerifyAccess();
            active = true;
            header.Surface.ObserveDrawing = true;
            header.NativeGeometryApplied += GeometryApplied;
            header.Surface.LayoutUpdated += LayoutUpdated;
            CompositionTarget.Rendering += Rendering;
            header.Dispatcher.Hooks.OperationCompleted += OperationCompleted;
            Capture("capture-start");
        }

        private void GeometryApplied(NativeFolderDisplay display, NativeFolderBounds bounds)
        {
            geometrySequence++; previousGeometryQpc = Stopwatch.GetTimestamp();
            intent = display; viewport = bounds;
            Capture("apply-native-geometry-end");
        }
        private void LayoutUpdated(object? sender, EventArgs args) => Capture("layout-updated");
        private void Rendering(object? sender, EventArgs args) => Capture("composition-target-rendering");
        private void OperationCompleted(object? sender, DispatcherHookEventArgs args)
        {
            if (args.Operation.Priority == DispatcherPriority.Render) Capture("dispatcher-render-priority-completed");
        }
        internal void Mark(string text) { phase = text; Capture("gesture-mark"); }

        private void Capture(string stage)
        {
            if (!active || failed) return;
            if (capturing) { reentrantObservations++; return; }
            capturing = true;
            try
            {
                if (rows.Count >= Capacity) throw new IOException("Visual 状态时线超过8192条，保留已有记录并停止检查。");
                var begin = Stopwatch.GetTimestamp();
                var surface = header.Surface;
                var drawing = VisualTreeHelper.GetDrawing(surface);
                var drawingItems = new List<object>();
                if (drawing != null) ReadDrawing(drawing, drawingItems, 0);
                var record = header.Record;
                var offset = VisualTreeHelper.GetOffset(surface);
                var dpi = VisualTreeHelper.GetDpi(header);
                var actualPanelValid = header.TryGetPanelBounds(out var actualPanel, false, false);
                var nativeValid = WindowsDesktop.GetWindowRect(header.Handle, out var native);
                var snapshot = new
                {
                    sequence = rows.Count + 1, stage, phase, qpcBegin = begin,
                    geometrySequence, previousGeometryQpc, intent, viewport,
                    business = new { record.X, record.Y, record.HeaderWidth, record.HeaderHeight,
                        record.SideHeaderWidth, record.BodyHeight, record.Expanded, direction = record.HeaderPosition.ToString(),
                        record.Opacity, record.Frosted, record.FrostedStrength },
                    surface = new { surface.Width, surface.Height, surface.ActualWidth, surface.ActualHeight,
                        renderWidth = surface.RenderSize.Width, renderHeight = surface.RenderSize.Height,
                        surface.IsMeasureValid, surface.IsArrangeValid,
                        canvasLeft = System.Windows.Controls.Canvas.GetLeft(surface), canvasTop = System.Windows.Controls.Canvas.GetTop(surface),
                        visualOffsetX = offset.X, visualOffsetY = offset.Y,
                        layoutTransform = TransformValue(surface.LayoutTransform), renderTransform = TransformValue(surface.RenderTransform),
                        publicClip = GeometryValue(surface.Clip, 0), visualClip = GeometryValue(VisualTreeHelper.GetClip(surface), 0),
                        lastOnRenderBodyEnd = surface.LastRenderStamp },
                    actualPanel = new { valid = actualPanelValid, bounds = NativeRect(actualPanel) },
                    drawing = new { present = drawing != null, bounds = drawing == null ? null : RectValue(drawing.Bounds), items = drawingItems },
                    foreground = new { handle = header.Handle.ToInt64(), valid = nativeValid, bounds = NativeRect(native),
                        parentOrOwner = WindowsDesktop.GetParent(header.Handle).ToInt64(),
                        style = WindowsDesktop.GetWindowLongPtr(header.Handle, -16).ToInt64(), dpi = WindowsDesktop.GetDpiForWindow(header.Handle),
                        region = NativeRegion(header.Handle) },
                    sourceDpi = new { dpi.DpiScaleX, dpi.DpiScaleY }, qpcEnd = Stopwatch.GetTimestamp()
                };
                rows.Add(snapshot);
            }
            catch (Exception error) { failed = true; fail(error); }
            finally { capturing = false; }
        }

        private static object? GeometryValue(Geometry? geometry, int depth)
        {
            if (geometry == null) return null;
            if (depth > 6) throw new InvalidOperationException("Visual 几何快照超过深度上限。");
            var values = new Dictionary<string, object?>
            {
                ["kind"] = geometry.GetType().Name, ["bounds"] = RectValue(geometry.Bounds),
                ["transform"] = TransformValue(geometry.Transform)
            };
            if (geometry is RectangleGeometry rectangle)
            { values["radiusX"] = rectangle.RadiusX; values["radiusY"] = rectangle.RadiusY; }
            if (geometry is CombinedGeometry combined)
            {
                values["mode"] = combined.GeometryCombineMode.ToString();
                values["first"] = GeometryValue(combined.Geometry1, depth + 1);
                values["second"] = GeometryValue(combined.Geometry2, depth + 1);
            }
            if (geometry is GeometryGroup group)
            {
                if (group.Children.Count > 32) throw new InvalidOperationException("Visual 几何分组超过32项。");
                var children = new List<object?>();
                foreach (var child in group.Children) children.Add(GeometryValue(child, depth + 1));
                values["children"] = children;
            }
            return values;
        }

        private static void ReadDrawing(Drawing drawing, List<object> items, int depth)
        {
            if (depth > 8 || items.Count >= 64) throw new InvalidOperationException("实际 Drawing 快照超过深度或64项上限。");
            var values = new Dictionary<string, object?>
            { ["kind"] = drawing.GetType().Name, ["bounds"] = RectValue(drawing.Bounds), ["depth"] = depth };
            if (drawing is GeometryDrawing geometry)
            { values["geometry"] = GeometryValue(geometry.Geometry, 0); values["penThickness"] = geometry.Pen?.Thickness; }
            if (drawing is DrawingGroup group)
            {
                values["clip"] = GeometryValue(group.ClipGeometry, 0);
                values["transform"] = TransformValue(group.Transform); values["opacity"] = group.Opacity;
                items.Add(values);
                foreach (var child in group.Children) ReadDrawing(child, items, depth + 1);
            }
            else items.Add(values);
        }

        private static object RectValue(Rect rect) => rect.IsEmpty
            ? new { empty = true, x = 0d, y = 0d, width = 0d, height = 0d }
            : new { empty = false, x = rect.X, y = rect.Y, width = rect.Width, height = rect.Height };
        private static object NativeRect(WindowsDesktop.RECT rect) => new
        { x = rect.Left, y = rect.Top, width = rect.Right - rect.Left, height = rect.Bottom - rect.Top };
        private static string? TransformValue(Transform? transform) => transform?.Value.ToString(CultureInfo.InvariantCulture);

        private static object NativeRegion(IntPtr window)
        {
            var region = CreateRectRgn(0, 0, 0, 0);
            if (region == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法创建只读 region 查询夹具。");
            try
            {
                var result = GetWindowRgn(window, region);
                var error = Marshal.GetLastWin32Error();
                var box = default(WindowsDesktop.RECT);
                var boxResult = result == 0 ? 0 : GetRgnBox(region, out box);
                return new { result, lastError = error, boxResult, bounds = result == 0 ? null : NativeRect(box),
                    meaning = result == 0 ? "没有取得自定义region；可能无自定义region，不据此推断失败" : "只读自定义region边界" };
            }
            finally
            {
                if (!DeleteObject(region)) throw new Win32Exception(Marshal.GetLastWin32Error(), "只读 region 查询夹具释放失败。");
            }
        }

        internal void Stop()
        {
            if (!active) return;
            Capture("capture-stop"); active = false;
            header.NativeGeometryApplied -= GeometryApplied;
            header.Surface.LayoutUpdated -= LayoutUpdated;
            CompositionTarget.Rendering -= Rendering;
            header.Dispatcher.Hooks.OperationCompleted -= OperationCompleted;
            header.Surface.ObserveDrawing = false;
        }

        internal void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(new
        {
            schemaVersion = 1, capacity = Capacity, count = rows.Count, failed, reentrantObservations,
            qpcFrequency = Stopwatch.Frequency,
            scope = "托管Visual/Clip/实际retained Drawing与native region只读时线；不是DWM提交、物理帧或视觉通过证明。",
            timing = "qpcBegin/qpcEnd限定采集耗时；OnRender stamp仅函数体末尾；Rendering及Render优先级操作完成不等于呈现。UI模型可能先于物理画面。",
            rows
        }, JsonOptions));

        [DllImport("gdi32.dll", SetLastError = true)] private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
        [DllImport("user32.dll", SetLastError = true)] private static extern int GetWindowRgn(IntPtr window, IntPtr region);
        [DllImport("gdi32.dll", SetLastError = true)] private static extern int GetRgnBox(IntPtr region, out WindowsDesktop.RECT bounds);
        [DllImport("gdi32.dll", SetLastError = true)] private static extern bool DeleteObject(IntPtr region);
    }
}
