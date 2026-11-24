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
    private bool registrationFailed;
    internal IntPtr Handle { get; }

    internal UnifiedTask(Runtime runtime)
    {
        this.runtime = runtime;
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
            LowerRepresentative();
            StartWindowObservation();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Own(Window window, Window? parent, bool dialog)
    {
        window.ShowInTaskbar = false;
        window.Owner = parent ?? representative;
        if (!dialog) return;
        window.Activated += (_, _) =>
        {
            dialogActivity[HandleOf(window)] = ++activity;
            InvalidatePreview();
        };
        window.IsVisibleChanged += (_, _) => InvalidatePreview();
        window.Closed += (_, _) =>
        {
            InvalidatePreview();
        };
    }

    internal MessageBoxResult ShowPrompt(Window? owner, string question, string title, MessageBoxButton buttons)
        => MessageBox.Show(owner ?? representative, question, title, buttons);

    internal void RegisterWithShell()
    {
        if (disposed) return;
        try
        {
            WithTaskbar(taskbar => taskbar.AddTab(Handle));
            shellRegistered = true;
            registrationFailed = false;
            InvalidatePreview();
        }
        catch (COMException)
        {
            if (!registrationFailed) runtime.ReportStatus("统一任务暂无法与任务栏重新连接，仍可从托盘操作。");
            registrationFailed = true;
        }
    }

    internal void RetryShellRegistration()
    {
        if (registrationFailed) RegisterWithShell();
        else if (clearFailed) InvalidatePreview();
    }

    private IntPtr WindowMessage(IntPtr hwnd, int message, IntPtr wp, IntPtr lp, ref bool handled)
    {
        if (disposed) return IntPtr.Zero;
        switch (message)
        {
            case 0x0006 when (wp.ToInt64() & 0xffff) != 0: // WM_ACTIVATE
                representative.Dispatcher.BeginInvoke(DispatcherPriority.Input, ActivateToolWindow);
                break;
            case 0x0084: // WM_NCHITTEST
                handled = true;
                return new IntPtr(-1); // HTTRANSPARENT
            case 0x0010: // WM_CLOSE
            case 0x0112 when (wp.ToInt64() & 0xfff0) == 0xf060: // SC_CLOSE
                handled = true;
                runtime.Dispatch(() => runtime.ReportStatus("请从托盘退出 KageDesktopTool。"));
                break;
            case 0x0323: // WM_DWMSENDICONICTHUMBNAIL
            case 0x0326: // WM_DWMSENDICONICLIVEPREVIEWBITMAP
                handled = true;
                ReplyWithPreview(message, lp);
                break;
            case 0x02e0: // WM_DPICHANGED
                InvalidatePreview();
                break;
        }
        return IntPtr.Zero;
    }

    private void ActivateToolWindow()
    {
        if (disposed || runtime.Exiting || WindowsDesktop.GetForegroundWindow() != Handle) return;
        var dialog = CurrentDialog();
        if (dialog != IntPtr.Zero) SetForegroundWindow(dialog);
        else if (IsShown(runtime.NotesPanel)) runtime.NotesPanel!.Activate();
        else if (runtime.Headers.Values.FirstOrDefault(IsShownFolder) is { } folder) folder.Activate();
        else WindowsDesktop.FocusDesktop();
        LowerRepresentative();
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
