using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Kage.Workspace;

namespace Kage.Desktop;

// 样式场景的业务完成合同；真实输入核心不判断保存、错误或正式记录。
internal static class StyleDialogChecks
{
    internal static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) yield return match;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Descendants<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    internal static async Task SelectCategoryAsync(IDesktopCheckGestures input, Runtime runtime, StyleDialog dialog, TabItem category)
    {
        if (dialog.Categories.SelectedItem != category)
            await input.ClickAsync(DesktopInputTarget.For(runtime, dialog, category));
        await DesktopCheckSession.WaitAsync(() => category.IsSelected, "真实输入尚未选中样式分类。");
        dialog.UpdateLayout();
    }

    internal static async Task ApplyAsync(IDesktopCheckGestures input, Runtime runtime, StyleDialog dialog,
        IDesktopWorkspace workspace, bool succeeds = true)
    {
        var expected = dialog.Interaction.Draft;
        await input.ClickAsync(DesktopInputTarget.For(runtime, dialog, dialog.ApplyButton));
        await DesktopCheckSession.WaitAsync(() => succeeds
            ? !dialog.IsVisible && dialog.Interaction.Closed
                && workspace.Snapshot.Folders.Single(f => f.Folder.Id == expected.Id).Folder == expected
            : dialog.IsVisible && !dialog.Interaction.Closed && dialog.ApplyButton.IsEnabled && dialog.Error.Text.Length != 0,
            succeeds ? "真实应用尚未完成保存、发布正式记录并关闭样式窗口。" : "真实保存故障尚未显示可重试错误。");
    }
}
