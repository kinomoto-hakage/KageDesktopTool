using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using Kage.Workspace;

namespace Kage.Desktop;

// 仅检查首次显示的原生位置；真实画面、随机启动及连续采样仍须独立验收。
internal static class PlainStartupPositionChecks
{
    internal static int Run()
    {
        using var session = new DesktopCheckSession("plain-startup-position");
        var evidence = DesktopCheckSession.EvidenceFor("plain-startup-position");
        var log = Path.Combine(evidence, "启动定位.txt");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Runtime? runtime = null; FolderHeader? header = null; NativeTrace? trace = null;
        var errors = new List<string>(); var exit = 2; var recoveryCompleted = false;
        NativeRectangle? expected = null; NativeRectangle? fixture = null;
        session.KeepDirectoryWhile(() => !recoveryCompleted, "启动定位检查尚未确认全部窗口、运行时及桌面恢复。");
        session.Defer(() => runtime?.Dispose());
        session.Defer(() => header?.Close());
        session.Defer(() => trace?.Dispose());
        app.Startup += async (_, _) =>
        {
            try
            {
                File.WriteAllText(log, "普通前景首次显示的原生位置；不代表物理画面通过。\n");
                var displays = WindowsDesktop.Displays();
                IDesktopWorkspace workspace = new DesktopWorkspace(new JsonWorkspaceStore(Path.Combine(session.DirectoryPath, "状态")), new NoStartup());
                Require((await workspace.InitializeAsync(displays)).Succeeded, "隔离工作区初始化");
                Require((await workspace.SelectRootAsync(Path.Combine(session.DirectoryPath, "内容"))).Succeeded, "隔离内容目录初始化");
                session.ShowDesktop();
                runtime = new Runtime(workspace);
                Require(workspace.Snapshot.Folders.Count == 0 && runtime.Headers.Count == 0, "初始工作区没有可抢先显示的 Folder");
                Require((await workspace.CreateFolderAsync("首次显示定位夹具")).Succeeded, "通过正式工作区创建 Folder");
                var edit = workspace.BeginAppearance(workspace.Snapshot.Folders.Single().Folder.Id)
                    ?? throw new InvalidOperationException("无法建立隔离样式事务。");
                Require(edit.SetOpacity(0).Succeeded && (await workspace.ApplyAppearanceAsync(edit)).Succeeded, "通过正式事务保存完全透明普通样式");
                Require(runtime.Headers.Count == 0, "首次显示前没有被定时刷新抢先创建");
                var folder = workspace.Snapshot.Folders.Single();
                Require(folder.Visible && !folder.Folder.Frosted && folder.Folder.Opacity == 0, "夹具确为可见普通透明 Folder");
                var panel = FolderGeometry.For(folder.Folder, folder.DisplayScale);
                var area = displays.Single(d => panel.X >= d.X && panel.Y >= d.Y
                    && (long)panel.X + panel.Width <= (long)d.X + d.Width && (long)panel.Y + panel.Height <= (long)d.Y + d.Height);
                Require(area.Width > 600 && area.Height > 400, "实际工作区容纳非目标初始位置夹具");
                expected = new(area.X, area.Y, area.X + area.Width, area.Y + area.Height);

                // 保留 Runtime.Render 的 new → EnsureHandle → Headers.Add 次序，
                // 只在 HWND 创建时安装本实例的只读观察者；显示仍由下方正式 Render 完成。
                header = new FolderHeader(folder);
                trace = new NativeTrace();
                var created = header; var observations = trace;
                created.SourceInitialized += (_, _) => observations.Attach(created.Handle);
                new WindowInteropHelper(header).EnsureHandle();
                runtime.Headers.Add(folder.Folder.Id, header);
                Require(trace.Attached && !header.IsVisible && !WindowsDesktop.IsWindowVisible(header.Handle), "已在从未显示的真实前景安装观察者");

                trace.Stage = "fixture";
                Require(SetWindowPos(header.Handle, IntPtr.Zero, area.X + 111, area.Y + 137, 480, 240, 0x10 | 0x4 | 0x200),
                    "只定位尚未显示的自有 HWND，不添加显示或隐藏指令");
                Require(WindowsDesktop.GetWindowRect(header.Handle, out var initial), "读取非目标初始原生位置");
                fixture = NativeRectangle.From(initial);
                Require(fixture != expected && !header.IsVisible && !WindowsDesktop.IsWindowVisible(header.Handle), "非目标位置已实际成立且前景仍未显示");
                Require(trace.FixtureChangeObserved, "观察者已取得本次真实隐藏定位的 CHANGED 正控");

                trace.Stage = "display";
                runtime.Render();
                trace.Stage = "after-display";
                Require(!trace.Overflow && trace.ReadFailures == 0, "原生观察有界完整且矩形查询无失败");
                var shown = trace.Snapshot().Where(item => item.Stage == "display" && item.Message == 0x47 && (item.Flags & 0x40) != 0).ToArray();
                Require(shown.Length != 0 && shown.Any(item => item.Visible && item.StyleVisible), "观察到本次首次显示的实际 SHOWWINDOW/CHANGED 结果");
                Require(WindowsDesktop.GetWindowRect(header.Handle, out var final), "读取显示后的实际原生矩形");
                var wrong = trace.Snapshot().Where(item => item.Stage == "display" && item.Message == 0x47
                    && item.Visible && item.Bounds != expected).ToArray();
                var correct = header.IsVisible && header.NativeHost.Attached && !header.FrostedVisible
                    && WindowsDesktop.IsWindowVisible(header.Handle) && NativeRectangle.From(final) == expected
                    && wrong.Length == 0 && shown[0].Bounds == expected && shown[0].Visible && shown[0].StyleVisible;
                exit = correct ? 0 : 1;
                File.AppendAllText(log, correct
                    ? "通过：首次原生可见位置及显示期间全部可见 CHANGED 均为目标工作区包络。\n"
                    : $"失败：首次显示或显示期间曾在非目标原生位置可见；异常 CHANGED={wrong.Length}。\n");
            }
            catch (Exception error) { errors.Add(error.ToString()); exit = 2; }
            finally
            {
                try
                {
                    // hook 先移除，再逐项关闭独占窗口、运行时并恢复桌面／输入。
                    try { await session.RestoreAsync(); recoveryCompleted = true; }
                    catch (Exception error) { errors.Add("恢复失败：" + error); exit = 2; }
                    try
                    {
                        File.WriteAllText(Path.Combine(evidence, "native-first-show.json"), JsonSerializer.Serialize(new
                        {
                            source = "正式 IDesktopWorkspace / Runtime.Render / FolderHeader；自有隐藏 HWND 的非目标初始位置夹具",
                            scope = "只证明首次显示顺序风险；不证明 DWM 实际提交、随机启动闪帧根因或整票视觉通过",
                            os = Environment.OSVersion.ToString(), processId = Environment.ProcessId,
                            qpcFrequency = Stopwatch.Frequency, expected, fixture, exitCode = exit, recoveryCompleted,
                            attached = trace?.Attached == true, overflow = trace?.Overflow, readFailures = trace?.ReadFailures,
                            events = trace?.Snapshot(), errors
                        }, new JsonSerializerOptions { WriteIndented = true }));
                        File.AppendAllText(log, string.Join("\n", errors) + $"\n退出={exit}；恢复完成={recoveryCompleted}。\n");
                    }
                    catch { exit = 2; }
                }
                finally { app.Shutdown(); }
            }
        };
        app.Run();
        return exit;

        void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
            File.AppendAllText(log, "通过：" + message + "\n");
        }
    }

    private readonly record struct NativeRectangle(int Left, int Top, int Right, int Bottom)
    {
        internal static NativeRectangle From(WindowsDesktop.RECT value) => new(value.Left, value.Top, value.Right, value.Bottom);
    }

    private readonly record struct Observation(long Qpc, string Stage, int Message, long WParam, long LParam,
        uint Flags, int RequestedX, int RequestedY, int RequestedWidth, int RequestedHeight,
        bool BoundsRead, NativeRectangle Bounds, bool Visible, bool StyleVisible, long Parent, uint Dpi);

    private sealed class NativeTrace : IDisposable
    {
        private readonly Observation[] events = new Observation[2048];
        private HwndSource? source;
        private int count;
        internal string Stage { get; set; } = "created";
        internal bool Attached { get; private set; }
        internal bool Overflow { get; private set; }
        internal int ReadFailures { get; private set; }
        internal bool FixtureChangeObserved => events.Take(count).Any(item => item.Stage == "fixture" && item.Message == 0x47 && item.BoundsRead && !item.Visible);

        internal void Attach(IntPtr window)
        {
            if (Attached) throw new InvalidOperationException("首次显示观察者重复安装。");
            source = HwndSource.FromHwnd(window) ?? throw new InvalidOperationException("自有前景没有 HwndSource。");
            source.AddHook(Hook);
            Attached = true;
        }

        private IntPtr Hook(IntPtr window, int message, IntPtr wp, IntPtr lp, ref bool handled)
        {
            if (message is not (0x18 or 0x46 or 0x47)) return IntPtr.Zero;
            if (count == events.Length) { Overflow = true; return IntPtr.Zero; }
            try
            {
                var position = message is 0x46 or 0x47 ? Marshal.PtrToStructure<WindowPosition>(lp) : default;
                var read = WindowsDesktop.GetWindowRect(window, out var bounds);
                if (!read) ReadFailures++;
                events[count++] = new(Stopwatch.GetTimestamp(), Stage, message, wp.ToInt64(), lp.ToInt64(), position.Flags,
                    position.X, position.Y, position.Width, position.Height, read, NativeRectangle.From(bounds),
                    WindowsDesktop.IsWindowVisible(window), (WindowsDesktop.GetWindowLongPtr(window, -16).ToInt64() & 0x10000000) != 0,
                    WindowsDesktop.GetParent(window).ToInt64(), WindowsDesktop.GetDpiForWindow(window));
            }
            catch { ReadFailures++; }
            // 不消费消息，不触发布局、输入、显示、等待、写盘或任何重定位。
            return IntPtr.Zero;
        }

        internal Observation[] Snapshot() => events.Take(count).ToArray();
        public void Dispose()
        {
            if (source == null) return;
            source.RemoveHook(Hook);
            source = null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPosition
    {
        internal IntPtr Window, InsertAfter;
        internal int X, Y, Width, Height;
        internal uint Flags;
    }

    private sealed class NoStartup : IStartupRegistration
    {
        public string LaunchCommand => "隔离检查不注册自启";
        public string? ReadCommand() => null;
        public void WriteCommand(string? command) => throw new InvalidOperationException();
    }

    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
