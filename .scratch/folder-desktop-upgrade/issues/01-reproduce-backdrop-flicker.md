# 复现展开折叠与缩放时的背景闪烁并定位绘制路径

Parent: ../map.md
Labels: wayfinder:task
Type: task
Mode: AFK
Status: open
Assignee: unassigned
Blocked by: none

## Question

取得足以决定修复范围的真实证据：在隔离 Folder 中复现点击展开／折叠、拖动整个 Folder 尺寸及头部尺寸时的白底和“Kage 毛玻璃背景”文字闪烁，记录受影响的样式、四向头部、DPI、具体输入与窗口绘制轨迹。哪些操作稳定触发，最早发生问题的窗口或更新环节是什么？

静态入口包括 [FrostedBackdrop.cs](../../../src/KageDesktopTool/FrostedBackdrop.cs)、[NativeFolderHost.cs](../../../src/KageDesktopTool/NativeFolderHost.cs)和[FolderHeader.cs](../../../src/KageDesktopTool/FolderHeader.cs)。源码中的 STATIC 背景窗口标题与用户描述一致；默认绘制／擦底和 Composition 更新不同步目前只是待验证假设，不能仅删掉标题便宣称修复。

本任务只产出复现与定位证据、受测代码和完整包身份、现场恢复结果及剩余不确定性，用于解除后续修复边界决策的阻塞，不直接交付修复。遵守 Windows 验证与交接约定；若需诊断技能，使用 `mattpocock-skills:diagnosing-bugs`。

## Comments

2026-10-23 建图：用户报告并要求解决上述三类闪烁，本地图将其作为优先项。本轮只读盘点已找到标题来源，未运行复现或确认根因。
