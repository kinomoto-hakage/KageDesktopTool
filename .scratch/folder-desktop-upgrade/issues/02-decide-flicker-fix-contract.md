# 确定背景闪烁修复边界与真实画面验收标准

Parent: ../map.md
Labels: wayfinder:grilling
Type: grilling
Mode: HITL
Status: open
Assignee: unassigned
Blocked by: 01

## Question

前置：[复现展开折叠与缩放时的背景闪烁并定位绘制路径](01-reproduce-backdrop-flicker.md)。

依据复现证据，怎样界定背景闪烁的修复范围，以及什么可观察结果才算修复成功？需要覆盖哪些普通／毛玻璃、透明度／强度、四向头部、展开折叠、连续缩放、DPI 与恢复组合；应怎样保留透明像素输入、鼠标捕获和 OLE 拖放？

将真实瞬时白底／文字与正常内容变化区分，明确后续实施的可验证标准和现有环境限制，不以静态截图没有文字或隐藏背景窗口当作成功。若存在多条修复路径，以已取得的事实与用户可见代价进行选择。

## Comments

2026-10-23 建图：用户确认闪烁修复优先。修复机制和完整验收组合尚未决定。
