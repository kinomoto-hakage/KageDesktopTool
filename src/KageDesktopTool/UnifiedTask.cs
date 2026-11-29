using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Kage.Desktop;

internal sealed partial class UnifiedTask : IDisposable
{
    internal const string Title = "KageDesktopTool";
    private readonly Runtime runtime;
    private readonly Window representative;
    private readonly HwndSource source;
    private long activity;
    private bool disposed;
    private bool shellRegistered;
    internal IntPtr Handle { get; }

    internal UnifiedTask(Runtime runtime)
    {
        this.runtime = runtime;
        pinPending = !runtime.Workspace.Snapshot.TaskOnCurrentDesktopOnly;
        var workArea = SystemParameters.WorkArea;
        // 代表使用通过先行验证的屏内全透明窗口，实际面板继续使用各自的桌面宿主。
        representative = new Window
        {
            Title = Title, Icon = Runtime.ApplicationIcon, Width = PreviewWidth, Height = PreviewHeight,
            Left = workArea.Left + 80, Top = workArea.Top, WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize, ShowActivated = false, ShowInTaskbar = true,
            AllowsTransparency = true, Opacity = 0, Background = Brushes.Transparent
        };
        representative.Closing += (_, args) => args.Cancel = !disposed;
        Handle = new WindowInteropHelper(representative).EnsureHandle();
        source = HwndSource.FromHwnd(Handle);
        source.AddHook(WindowMessage);
        try
        {
            ConfigurePreview();
            representative.Show();
            PrimeEmptyThumbnail();
            LowerRepresentative();
            StartWindowObservation();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Own(Window window, Window? parent, bool dialog, bool modal = false)
    {
        window.ShowInTaskbar = false;
        window.Owner = parent ?? representative;
        if (!dialog) return;
        if (modal) modalWindows.Add(window);
        window.Activated += (_, _) =>
        {
            dialogActivity[HandleOf(window)] = ++activity;
            InvalidatePreview();
        };
        window.IsVisibleChanged += (_, _) => InvalidatePreview();
        window.Closed += (_, _) =>
        {
            modalWindows.Remove(window);
            InvalidatePreview();
        };
    }

    internal MessageBoxResult ShowPrompt(Window? owner, string question, string title, MessageBoxButton buttons)
        => MessageBox.Show(owner ?? representative, question, title, buttons);

    private void RegisterWithShell()
    {
        WithTaskbar(taskbar => taskbar.AddTab(Handle));
        shellRegistered = true;
        InvalidatePreview(force: true);
    }

    private IntPtr WindowMessage(IntPtr hwnd, int message, IntPtr wp, IntPtr lp, ref bool handled)
    {
        if (disposed) return IntPtr.Zero;
        switch (message)
        {
            case 0x0006 when (wp.ToInt64() & 0xffff) != 0: // WM_ACTIVATE
                QueueActivation(Handle, lastPanel);
                break;
            case 0x0084: // WM_NCHITTEST
                handled = true;
                return new IntPtr(-1); // HTTRANSPARENT
            case 0x0010: // WM_CLOSE
            case 0x0112 when (wp.ToInt64() & 0xfff0) == 0xf060: // SC_CLOSE
                handled = true;
                runtime.RequestExit();
                break;
            case 0x0323: // WM_DWMSENDICONICTHUMBNAIL
            case 0x0326: // WM_DWMSENDICONICLIVEPREVIEWBITMAP
                handled = true;
                ReplyWithPreview(message, lp);
                break;
            case 0x02e0: // WM_DPICHANGED
                InvalidatePreview(force: true);
                break;
        }
        return IntPtr.Zero;
    }

    private void QueueActivation(IntPtr activated, Window? recentPanel) => representative.Dispatcher.BeginInvoke(
        DispatcherPriority.Input, new Action(() => ActivateToolWindow(activated, recentPanel)));

    private void ActivateToolWindow(IntPtr activated, Window? recentPanel)
    {
        if (disposed || runtime.Exiting || WindowsDesktop.GetForegroundWindow() != activated) return;
        try
        {
            var modal = CurrentDialog(modalOnly: true);
            if (modal != IntPtr.Zero) { ActivateWindow(modal); return; }
            if (HasRemoteModal())
            {
                BlockRemoteModal();
                WindowsDesktop.FocusDesktop();
                return;
            }
            var dialog = CurrentDialog();
            if (dialog != IntPtr.Zero && ActivateWindow(dialog)) return;
            if (ActivatePanel(recentPanel) || ActivatePanel(runtime.NotesPanel)) return;
            foreach (var folder in runtime.Workspace.Snapshot.Folders)
                if (runtime.Headers.TryGetValue(folder.Folder.Id, out var header) && ActivatePanel(header)) return;
            WindowsDesktop.FocusDesktop();
        }
        finally { LowerRepresentative(); }
    }

    private void LowerRepresentative() => WindowsDesktop.SetWindowPos(Handle, new IntPtr(1), 0, 0, 0, 0, 0x13);

    private static void WithTaskbar(Action<ITaskbarList> action)
    {
        var taskbar = (ITaskbarList)Activator.CreateInstance(Type.GetTypeFromCLSID(
            new Guid("56FDF344-FD6D-11D0-958A-006097C9A090"))!)!;
        try { taskbar.HrInit(); action(taskbar); }
        finally { Marshal.ReleaseComObject(taskbar); }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        StopWindowObservation();
        try { if (shellRegistered) WithTaskbar(taskbar => taskbar.DeleteTab(Handle)); }
        catch (COMException) { /* Explorer 可能已经退出，关闭 HWND 仍会清除入口。 */ }
        finally
        {
            if (!source.IsDisposed) source.RemoveHook(WindowMessage);
            representative.Close();
        }
    }

    [ComImport, Guid("56FDF342-FD6D-11D0-958A-006097C9A090"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList
    {
        void HrInit();
        void AddTab(IntPtr hwnd);
        void DeleteTab(IntPtr hwnd);
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);
}
