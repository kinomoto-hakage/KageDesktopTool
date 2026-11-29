namespace Kage.Workspace;

// 界面按目标屏的实际布局提供物理像素；固定高度包含头部与全部非项目界面。
public sealed record ContentRowMetrics(int Height, int Gap, int FixedHeight);
