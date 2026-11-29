using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using Microsoft.Win32;

namespace Kage.Desktop;

// 范围是临时验收条件。通过真实设置控件通知 Shell，恢复时还原值、类型和原本缺失状态。
internal sealed class DesktopScopeProbeSettings
{
    private const string Path = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private static readonly string[] Names = ["VirtualDesktopAltTabFilter", "VirtualDesktopTaskbarFilter"];
    private static readonly string[] Controls = ["SystemSettings_VirtualDesktops_AltTabFilter_ComboBox", "SystemSettings_VirtualDesktops_TaskbarFilter_ComboBox"];
    internal sealed record Saved(string Name, bool Present, object? Value, RegistryValueKind Kind);
    internal Saved[] Original { get; } = Read();
    internal Action<string[]>? BeforeFirstUiMutation { get; set; }
    internal Action? BeforeWindowMutation { get; set; }
    private readonly List<object> windows = new();
    internal object[] Windows => windows.ToArray();
    internal string[]? OriginalUi => originalUi;
    private Saved[]? expected;
    private string[]? originalUi;
    private bool touched;

    internal object Current() => Read();

    internal async Task ApplyAsync(int mode)
    {
        if (mode is not (0 or 1)) throw new ArgumentException("范围只接受全部或当前桌面");
        VerifyExpected();
        await Task.Run(() => WithSettings(window =>
        {
            if (originalUi == null)
            {
                originalUi = Controls.Select(id => Selection(Combo(window, id))).ToArray();
                BeforeFirstUiMutation?.Invoke(originalUi);
            }
            touched = true;
            try
            {
                foreach (var id in Controls)
                    Select(Combo(window, id), mode == 0 ? "在所有桌面上" : "仅限我正在使用的桌面");
            }
            finally { expected = Read(); }
        }));
    }

    internal async Task RestoreAsync()
    {
        if (!touched) return;
        VerifyExpected();
        await Task.Run(() => WithSettings(window =>
        {
            try { for (var i = 0; i < Controls.Length; i++) Select(Combo(window, Controls[i]), originalUi![i]); }
            finally { expected = Read(); }
        }));
        await Task.Delay(300);
        using (var key = Registry.CurrentUser.OpenSubKey(Path, true)!)
            foreach (var value in Original)
            {
                if (value.Present) key.SetValue(value.Name, value.Value!, value.Kind);
                else key.DeleteValue(value.Name, false);
            }
        await Task.Delay(300);
        if (!Same(Read(), Original)) throw new InvalidOperationException("系统范围原值或原缺失状态尚未恢复");
        touched = false;
    }

    private void VerifyExpected()
    {
        if (!Same(Read(), expected ?? Original))
            throw new InvalidOperationException("系统范围被其他操作改变，保留记录，不覆盖新的用户选择");
    }

    private static Saved[] Read()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Path)!;
        return Names.Select(name => key.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase)
            ? new Saved(name, true, key.GetValue(name), key.GetValueKind(name))
            : new Saved(name, false, null, RegistryValueKind.None)).ToArray();
    }

    private static bool Same(Saved[] left, Saved[] right) => left.Zip(right).All(pair => pair.First == pair.Second);

    private void WithSettings(Action<AutomationElement> action)
    {
        AutomationElement? window = SettingsWindow();
        var existed = window != null;
        var previousState = existed ? ((WindowPattern)window!.GetCurrentPattern(WindowPattern.Pattern)).Current.WindowVisualState : WindowVisualState.Normal;
        windows.Add(new { existedBefore = existed, handle = window?.Current.NativeWindowHandle,
            processId = window?.Current.ProcessId, visualState = previousState.ToString() });
        BeforeWindowMutation?.Invoke();
        if (!existed) Process.Start(new ProcessStartInfo("ms-settings:multitasking") { UseShellExecute = true });
        for (var attempt = 0; attempt < 50 && window == null; attempt++)
        {
            window = SettingsWindow();
            if (window == null) Thread.Sleep(100);
        }
        if (window == null) throw new InvalidOperationException("系统多任务处理设置窗口未出现");
        if (!existed)
        {
            windows.Add(new { createdByProbe = true, handle = window.Current.NativeWindowHandle, processId = window.Current.ProcessId,
                visualState = ((WindowPattern)window.GetCurrentPattern(WindowPattern.Pattern)).Current.WindowVisualState.ToString() });
            BeforeWindowMutation?.Invoke();
        }
        var state = (WindowPattern)window.GetCurrentPattern(WindowPattern.Pattern);
        state.SetWindowVisualState(WindowVisualState.Normal);
        try
        {
            AutomationElement? first = null;
            for (var attempt = 0; attempt < 30 && first == null; attempt++)
            {
                first = window.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, Controls[0]));
                if (first != null) break;
                var group = window.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "桌面"))
                    .Cast<AutomationElement>().FirstOrDefault(element => element.Current.ControlType == ControlType.Group);
                var expander = group?.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "EntityItemButton"));
                if (expander != null) ((ExpandCollapsePattern)expander.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
                Thread.Sleep(100);
            }
            if (first == null) throw new InvalidOperationException("真实桌面范围控件未出现");
            action(window);
        }
        finally
        {
            if (existed) state.SetWindowVisualState(previousState);
            else state.Close();
        }
    }

    private static AutomationElement? SettingsWindow() => AutomationElement.RootElement.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition)
        .Cast<AutomationElement>().FirstOrDefault(element => element.Current.Name == "设置" && element.Current.ClassName == "ApplicationFrameWindow");

    private static AutomationElement Combo(AutomationElement window, string id) => window.FindFirst(TreeScope.Descendants,
        new PropertyCondition(AutomationElement.AutomationIdProperty, id)) ?? throw new InvalidOperationException("范围控件缺失：" + id);

    private static string Selection(AutomationElement combo) => ((SelectionPattern)combo.GetCurrentPattern(SelectionPattern.Pattern)).Current.GetSelection().Single().Current.Name;

    private static void Select(AutomationElement combo, string text)
    {
        if (Selection(combo) == text) return;
        var expand = (ExpandCollapsePattern)combo.GetCurrentPattern(ExpandCollapsePattern.Pattern);
        expand.Expand();
        var item = ((ItemContainerPattern)combo.GetCurrentPattern(ItemContainerPattern.Pattern)).FindItemByProperty(null, AutomationElement.NameProperty, text)
            ?? throw new InvalidOperationException("系统范围选项缺失：" + text);
        ((SelectionItemPattern)item.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Thread.Sleep(300);
        if (Selection(combo) != text) throw new InvalidOperationException("系统范围控件未采用请求值");
        expand.Collapse();
    }
}
