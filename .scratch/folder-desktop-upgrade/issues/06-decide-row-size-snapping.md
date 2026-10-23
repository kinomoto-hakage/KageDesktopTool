# 确定松手后完整行吸附与尺寸冲突优先级

Parent: ../map.md
Labels: wayfinder:grilling
Type: grilling
Mode: HITL
Status: open
Assignee: unassigned
Blocked by: 03, 04, 05

## Question

前置：[确定四边四角缩放与四向头部的交互合同](03-decide-edge-resizing.md)、[确定零间距紧贴与移动缩放展开的碰撞规则](04-decide-touching-placement.md)、[用原型确定平铺与网格列表的展示区别](05-prototype-tile-view.md)。

根据已确定的三种视图、四档图标与八向缩放合同，鼠标释放后怎样选出恰好容纳完整行的合法 Folder 尺寸？只吸附正文高度还是宽度也对齐完整列；选择最近、向内或向外取整时是否保留拖动方向，哪些边或头部锚点固定？

明确文字、工具栏、提示、内边距和滚动条的参与方式，以及空目录、只有一项、内容少于视口、滚动中、临时全文与四向头部的表现。邻居／工作区不足、最小尺寸、DPI 舍入及保存失败时的优先级是什么？切换视图、图标大小、字体、显示器或重启是否再次吸附，还是仅鼠标释放触发？

## Comments

2026-10-23 Q4 已确认：拖动连续变化，鼠标释放时按当前视图与图标大小对齐完整行；是否同时对齐列留待本票。名称临时展开仍在内部滚动，不引起 Folder 自动变大。
