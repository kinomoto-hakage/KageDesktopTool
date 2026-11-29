# 13: 接入统一任务与组合预览

Status: resolved
Labels:
Publication: published
Assignee: Codex（2026-11-24）
Created: 2026-10-24

**What to build:** 实际 Folder、便签及原生对话框共用常驻统一任务，多屏组合／对话框／空状态预览正确，隐藏与收纳内容不留在系统缓存。

**Blocked by:** [12：实现便签布局收纳并交付完整便签阶段](12-notes-layout-and-stage-handoff.md)。

**规格故事：** 257–268、276、282（入口）。
**交付阶段：** 统一任务内部接入。
**内部边界：** 先打通常驻入口和所有权，再接预览及失效；Win+Tab、Alt+Tab、任务栏及 Peek 各自核对，不采外部内容、不将产品预览写盘，不用先行试验冒充产品验收。

## 验收标准

- [x] 在先行验证通过的方案上接入实际全部 Folder、唯一便签、设置、样式及所属原生选择器／提示；Win+Tab、Alt+Tab 分别一个任务，不能仅任务栏分组。
- [x] 正常运行包括零 Folder、全体隐藏、便签收纳、无合法位置仍常驻任务；名称 KageDesktopTool 与应用图标稳定，不随条目改变。
- [x] 运行时最多一个普通任务栏按钮，不自动固定，尊重用户固定／取消及退出后 Windows 行为，保留托盘；辅助窗不新增任务，单关对应工具窗不退出整个工具。
- [x] 无对话框时预览当前可见工具面板及书签，多屏按实际相对位置与比例缩小、中性底，不要求文字可读，不采其他应用或桌面背景图标。
- [x] 当前虚拟桌面有可交互工具对话框时预览最近活动者，关闭或不可见后恢复组合；无可见面板时图标与简短状态，不临时显示面板或复用旧截图。
- [x] 显隐、收纳、便签切换、对话框及显示变化及时失效旧画面，无法取得符合合同新图则用状态占位，隐藏 Folder 与收纳正文不出现。
- [x] 产品不将任务预览写盘或日志；验收用隔离截图只作本次检查证据，不能据此给产品新增保存预览能力。
- [x] 真实 Win+Tab、Alt+Tab／Peek 和任务栏缩略图缓存分别观察，快速隐藏／收纳／删除后再看无旧内容，不以主动刷新调用成功代替。
- [x] 包含普通／毛玻璃、空／多面板、实际便签及原生模态窗口，记录确切包和 Shell 窗口证据；先常驻入口／归属、再组合预览的内部检查点都完成才关闭本票。
- [x] 本票结果交给激活、退出及跨虚拟桌面恢复票完成统一任务整体门槛，不复用先行候选的记录冒称实际产品已整体验收。

## 验证与交接

- [x] 先核对当前源码、工作区及前置票完成情况；必要的局部整理在本票起始完成并保留既有行为，沿共用工作区业务边界打通正式行为，不只交付存储或界面桩。
- [x] 完成适用隔离业务检查、CI 及真实 Windows 检查和代码审查；真实输入、Shell、系统恢复及完整 CI 按约定串行，使用隔离夹具，保留原失败和独立重试。
- [x] 关联源码／工作区差异、Windows 与显示环境、确切完整包及 EXE／DLL／资源／清单摘要、进程身份、命令与证据；全部数据、系统和输入恢复完成。若进程或恢复状态不明，先核对现场，不继续执行或清理。
- [x] 给后续阶段交接可复读的包身份、结果、恢复与剩余组合；内部票不代替完整阶段用户检查，便签内部能力不提前开放日常使用。
- [x] 本机真实 150% 按合同验证，其他实际环境缺口逐项说明；已确认失败或恢复未完成不作未测放行，无法满足合同则保留数据及可用版本、带证据回原决策。

## 规格与决策来源

- [Folder 交互、外观、桌面便签与统一任务升级实现规格](../../folder-desktop-upgrade/spec.md)
- [确定任务视图中 Folder 与便签区的单一任务合同](../../folder-desktop-upgrade/issues/17-decide-task-view-grouping.md#answer)
- [核对统一任务与跨虚拟桌面入口的 Windows 接入边界](../../folder-desktop-upgrade/issues/18-research-task-view-feasibility.md#answer)
- [确定桌面空白双击显隐与全体显示状态](../../folder-desktop-upgrade/issues/08-decide-desktop-toggle.md#answer)
- [确定独立桌面便签的内容模型与保存删除边界](../../folder-desktop-upgrade/issues/11-decide-note-model.md#answer)
- [用原型确定文本截图便签的编辑与桌面展示](../../folder-desktop-upgrade/issues/12-prototype-desktop-notes.md#answer)
- [确定跨功能验收门槛与实施交接顺序](../../folder-desktop-upgrade/issues/13-decide-integration-handoff.md#answer)
- [实施票据计划](../ticket-plan.md)
- [Windows 验证与交接](../../../docs/retro/windows-verification.md)

## Comments

2026-10-24 用户确认 16 张合并方案并回复“按此发布”。本票按批准的粒度及依赖发布为 ready-for-agent；发布票据不表示已经实现、运行验收或发行产品。

2026-11-24 以 `deeaeaa` 的同一冻结包完成常驻入口和组合预览两道内部检查。Windows build `26300.9974`、单屏 150% 下分别核对 Win+Tab、Alt+Tab、任务栏缩略图和 Peek。两次早期输入准备失败已保留，最终所有进程、输入及夹具恢复完成。物理多屏、混合 DPI 和完整虚拟桌面／系统恢复的验证范围见交接。本票内部工程门槛完成，第 14 号工单可接续。[验证与交接](../../../docs/verification/unified-task-and-previews.md)
