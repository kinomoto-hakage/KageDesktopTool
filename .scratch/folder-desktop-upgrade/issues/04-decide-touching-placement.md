# 确定零间距紧贴与移动缩放展开的碰撞规则

Parent: ../map.md
Labels: wayfinder:grilling
Type: grilling
Mode: HITL
Status: open
Assignee: unassigned
Blocked by: none

## Question

以什么边界判断两个 Folder 可以紧贴但不重叠？圆角、阴影、透明留白与缩放命中区域应怎样处理？在拖动、缩放、四向展开、恢复旧布局和屏幕变化时碰到邻居，选择限制当前操作、寻找其他位置、保持原状态还是移动其他 Folder，优先级和失败反馈是什么？

当前 HeaderLayout 强制保留 12 DIP 间隔。明确零间隔目标的屏幕坐标／DPI 舍入语义、工作区边界规则、折叠与展开占位，以及旧布局是否主动整理，不能把改小单个常量视为完整行为决定。

## Comments

2026-10-23 Q5 已确认：按实际可见外边框允许间距为零，同时始终不重叠；阴影、透明留白和缩放命中区域不能强制产生肉眼可见间隔。邻居处理与圆角视觉细节未决定。
