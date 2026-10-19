using System.Linq;
using System.Threading.Tasks;
using Kage.Workspace;

namespace Kage.Desktop;

// 样式场景的业务完成合同；真实输入核心不判断保存、错误或正式记录。
internal static class StyleDialogChecks
{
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
