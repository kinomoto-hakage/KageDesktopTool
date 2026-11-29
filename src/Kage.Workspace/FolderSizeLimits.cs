namespace Kage.Workspace;

// 交互与配置读取使用同一尺寸合同；最大正文尺寸由真实工作区和邻居限制。
internal static class FolderSizeLimits
{
    internal const double ContentWidth = 240;
    internal const double ContentHeight = 160;
    internal const double HeaderMinimum = 42;
    internal const double HeaderMaximum = 82;
    internal const double SideMinimum = 64;
    internal const double SideMaximum = 360;

    internal static bool Valid(FolderRecord folder) => double.IsFinite(folder.HeaderWidth) && double.IsFinite(folder.BodyHeight)
        && double.IsFinite(folder.HeaderHeight) && double.IsFinite(folder.SideHeaderWidth)
        && folder.HeaderWidth >= ContentWidth && folder.BodyHeight >= ContentHeight
        && folder.HeaderHeight is >= HeaderMinimum and <= HeaderMaximum
        && folder.SideHeaderWidth is >= SideMinimum and <= SideMaximum;
}
