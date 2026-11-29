# 复现展开折叠与缩放时的背景闪烁并定位绘制路径

Parent: ../map.md
Labels: wayfinder:task
Type: task
Mode: AFK
Status: resolved
Assignee: Codex（当前会话，2026-10-23）
Blocked by: none

## Question

取得足以决定修复范围的真实证据：在隔离 Folder 中复现点击展开／折叠、拖动整个 Folder 尺寸及头部尺寸时的白底和“Kage 毛玻璃背景”文字闪烁，记录受影响的样式、四向头部、DPI、具体输入与窗口绘制轨迹。哪些操作稳定触发，最早发生问题的窗口或更新环节是什么？

静态入口包括 [FrostedBackdrop.cs](../../../src/KageDesktopTool/FrostedBackdrop.cs)、[NativeFolderHost.cs](../../../src/KageDesktopTool/NativeFolderHost.cs)和[FolderHeader.cs](../../../src/KageDesktopTool/FolderHeader.cs)。源码中的 STATIC 背景窗口标题与用户描述一致；默认绘制／擦底和 Composition 更新不同步目前只是待验证假设，不能仅删掉标题便宣称修复。

本任务只产出复现与定位证据、受测代码和完整包身份、现场恢复结果及剩余不确定性，用于解除后续修复边界决策的阻塞，不直接交付修复。遵守 Windows 验证与交接约定；若需诊断技能，使用 `mattpocock-skills:diagnosing-bugs`。

## Comments

2026-10-23 建图：用户报告并要求解决上述三类闪烁，本地图将其作为优先项。本轮只读盘点已找到标题来源，未运行复现或确认根因。

2026-10-23 Codex 认领并完成 AFK 取证：正常 Windows 会话完整 CI 通过；八次串行诊断均保留完整包、进程身份、屏幕帧与恢复记录。三类操作均取得用户描述的白底／背景标题画面；已将像素判据漏报窄条、组合对照的一次输入失败及实际硬件限制写入报告。用户明确确认正式实例由其主动退出并要求保持关闭，现场按此恢复。未修改产品源码，也未选择或交付修复方案。

## Answer

真实单屏 `150%` DPI 环境已复现展开／折叠、整体尺寸拖动及头部分隔线拖动的异常。透明毛玻璃最容易暴露浅灰白底和 `Kage 毛玻璃背景` 黑字；着色毛玻璃也捕获到背景标题，不能以颜色覆盖视为解决。无探针矩阵在下／左／右头部的点击场景捕获异常；其他未捕获组合只记录为未捕获。完整触发输入、四向矩阵、峰值帧、原始消息轨迹与包身份见[背景闪烁复现与绘制轨迹](../diagnostics/backdrop-flicker/report.md)。

最早实测到的更新分段是 `FolderHeader.ApplyGeometry` 设置 WPF `Width / Height` 后，前景 HWND 尺寸已经变化而背景仍保留旧几何。随后 `FrostedBackdrop.Position` 在背景显式定位前调用要求重绘的 `SetWindowRgn`，实际触发旧矩形上的默认擦底；`STATIC` 的默认绘制路径提供了浅灰白底和窗口标题。当前帧绘制调用返回不代表 GPU／DWM 展示同步完成，尚未分离各几何阶段和 Composition 提交的贡献。

仅拦截擦底或绘制都仍复现；从首次显示起同时抑制两者的诊断对照减少了原生白底／标题，但仍见几何暂态，且一次对照因真实尺寸交互未启动而失败，独立重试才完整完成。因此已有事实足以决定修复范围，却不支持“删掉标题”或某个消息拦截方案已经修复产品的结论。

八个诊断进程均确认退出，随机夹具目录均已清理，光标／输入／窗口恢复已记录，完整包摘要重新核对一致；正式配置的五次前后摘要一致，Explorer 未重启。实际覆盖仅为单屏 `150%`、强度 `50%` 和两档着色，OLE、系统恢复、多屏及其他 DPI 仍需后续验收合同明确。

本任务已完成复现与定位，解除[确定背景闪烁修复边界与真实画面验收标准](02-decide-flicker-fix-contract.md)的前置阻塞。本会话不解决该 HITL 票据。
