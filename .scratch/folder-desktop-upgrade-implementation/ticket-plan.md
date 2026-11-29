# Folder 桌面升级实施票据计划

Status: approved
Publication: published
Tickets: published
Ticket-count: 16
Revision: 2（按用户意见从 29 张合并为 16 张）
Approved: 2026-10-24（用户回复“按此发布”）
Source: [Folder 交互、外观、桌面便签与统一任务升级实现规格](../folder-desktop-upgrade/spec.md)

## 发布结果

已按用户批准的 16 张合并方案发布，一票一文件，发布时全部为 ready-for-agent 且尚未认领。当前认领、完成及验收状态见[实施检查点](implementation-progress.md)与逐票文件。首版 29 个草案切片均有对应归属，功能、294 条用户故事及验收要求保留。此处的发布是本地 issue tracker 发布，不表示已经实现、运行产品验收或发行安装包。

本文件仅为索引及共同交接入口，各票的验收标准和前置链接以独立文件为准。按照 to-tickets 不修改父 issue 的要求，来源规格、决策地图及原决策票均按原样保留；来源规格中 Implementation-tickets 为生成规格时的快照，当前实施票发布状态以本索引及逐票文件为准。

## 逐票索引

| 编号与票据 | 直接前置 | 可观察交付 | 合并首版草案 |
| --- | --- | --- | --- |
| [01：修复背景闪烁并完成材质输入验收](issues/01-fix-backdrop-flicker.md) | 无，可立即开始 | 展开折叠、连续缩放和厚度调整在普通／毛玻璃及四向头部下画面正确，真实透明输入、OLE 与系统／Explorer 恢复保持可用。 | 01、02 |
| [02：验证统一任务的真实 Windows 可行性](issues/02-verify-unified-task-feasibility.md) | [01：修复背景闪烁并完成材质输入验收](issues/01-fix-backdrop-flicker.md) | 隔离真实原生窗口验证单一入口、空状态、对话框归属、现代任务视图预览和跨虚拟桌面，明确能否进入后续完整实现。 | 03 |
| [03：实现零间距、八向缩放与布局恢复](issues/03-geometry-resize-recovery.md) | [02：验证统一任务的真实 Windows 可行性](issues/02-verify-unified-task-feasibility.md) | Folder 可零间距紧贴、合法移动和原位展开，四边四角及厚度分隔线按固定边工作，取消、保存失败及显示变化可恢复。 | 04、05 |
| [04：实现三视图并复核统一基础外观](issues/04-views-and-base-appearance.md) | [03：实现零间距、八向缩放与布局恢复](issues/03-geometry-resize-recovery.md) | 三视图可选择、保存恢复，平铺整行均分，全文和改名不挪图标；同时交付一致面板、圆角、菜单、滚动条及窄尺寸反馈。 | 06、07 |
| [05：实现完整行吸附并交付 Folder 组合阶段](issues/05-row-snapping-and-folder-handoff.md) | [04：实现三视图并复核统一基础外观](issues/04-views-and-base-appearance.md) | 符合触发条件的高度缩放松手后选择最近合法完整行，保留固定边与连续滚动，并形成完整 Folder 阶段检查包。 | 08 |
| [06：实现分类样式窗口与命名色板](issues/06-categorized-style-dialog.md) | [05：实现完整行吸附并交付 Folder 组合阶段](issues/05-row-snapping-and-folder-handoff.md) | 分类导航、十二色、自定义输入及真实 Folder 共用草稿，应用／取消／失败与几何恢复一致。 | 09 |
| [07：实现桌面空白双击与全体显隐](issues/07-desktop-visibility-toggle.md) | [06：实现分类样式窗口与命名色板](issues/06-categorized-style-dialog.md) | 真实空白双击统一显隐 Folder，原始输入、托盘兜底、忙碌和草稿保护及会话恢复符合合同。 | 10 |
| [08：实现便签编辑、管理与可靠保存](issues/08-notes-editor-and-saving.md) | [07：实现桌面空白双击与全体显隐](issues/07-desktop-visibility-toggle.md) | 唯一便签区提供默认便签、索引、新建、原位改名及直接文本编辑，自动保存失败保护、逐条光标／滚动／撤销与重启读取一体可用。 | 11、12 |
| [09：实现图片、动画与批次导入](issues/09-note-images-and-animation.md) | [08：实现便签编辑、管理与可靠保存](issues/08-notes-editor-and-saving.md) | 受支持静态图和 GIF／WebP 动画均可从文件、拖入及剪贴板形成独立副本，与正文一致保存；批次有进度、部分成功、取消和撤销。 | 13、14 |
| [10：实现图片管理、回收站与容量反馈](issues/10-note-resources-and-capacity.md) | [09：实现图片、动画与批次导入](issues/09-note-images-and-animation.md) | 单图可真实跨应用复制、原样另存和修复；普通便签可回收恢复，永久删除不复活、安全清理，并显示真实容量和目录入口。 | 15、16、17 |
| [11：实现整体迁移、格式保护与中断恢复](issues/11-note-migration-and-format-recovery.md) | [10：实现图片管理、回收站与容量反馈](issues/10-note-resources-and-capacity.md) | Folder 和便签整体迁移可预检、核对、提交、取消及恢复；格式升级先有完整保护副本，较新格式只读，失败及中断保留数据。 | 18、19、20 |
| [12：实现便签布局收纳并交付完整便签阶段](issues/12-notes-layout-and-stage-handoff.md) | [11：实现整体迁移、格式保护与中断恢复](issues/11-note-migration-and-format-recovery.md) | 分栏与动态最小尺寸、八向缩放、共同占位、固定、书签收纳和托盘找回完整可用，保存／迁移／退出／显示恢复保护协调。 | 21、22、23 |
| [13：接入统一任务与组合预览](issues/13-unified-task-and-previews.md) | [12：实现便签布局收纳并交付完整便签阶段](issues/12-notes-layout-and-stage-handoff.md) | 实际 Folder、便签及原生对话框共用常驻统一任务，多屏组合／对话框／空状态预览正确，隐藏与收纳内容不留在系统缓存。 | 24、25 |
| [14：完成统一任务激活、退出与跨桌面恢复](issues/14-unified-task-activation-and-recovery.md) | [13：接入统一任务与组合预览](issues/13-unified-task-and-previews.md) | 任务激活、草稿及保存保护退出、虚拟桌面范围和用户覆盖均正确，系统／Explorer／锁屏／重启恢复无幽灵或重复入口。 | 26、27 |
| [15：实现关于页发行身份与离线升级日志](issues/15-about-and-offline-changelog.md) | 无，可立即开始 | 关于页离线展示有来源历史与开发／正式身份，链接、缺失／损坏和浏览器失败都有明确反馈。 | 28 |
| [16：完成候选包整体验收与统一发行](issues/16-integrated-verification-and-release.md) | [14：完成统一任务激活、退出与跨桌面恢复](issues/14-unified-task-activation-and-recovery.md)；[15：实现关于页发行身份与离线升级日志](issues/15-about-and-offline-changelog.md) | 冻结统一候选完整包，完成专项及组合回归、日志定稿、限制核对与用户整体验收，交付统一正式发行结果。 | 29 |

## 领取与阶段门槛

- 初始 frontier 为[01：修复背景闪烁并完成材质输入验收](issues/01-fix-backdrop-flicker.md)和[15：实现关于页发行身份与离线升级日志](issues/15-about-and-offline-changelog.md)，默认优先背景修复。ready-for-agent 表示规格可执行，只有直接前置及所含用户验收门槛均完成才能开始受阻票。
- 背景修复和统一任务真实可行性仍是大规模依赖实现前的两项门槛；关于页可独立提前推进，不强行等待便签或统一任务。
- 阶段用户检查集中在背景、Folder 组合、样式、显隐、完整便签、完整统一任务和最终整体验收；内部票不逐张要求用户日常试用。工程通过但用户未检查时保持待用户验收，不越过依赖该确认的交付门槛。
- 便签编辑、图片导入、资源生命周期、迁移兼容和完整布局收纳五票全部闭合前，仅使用隔离工作区／检查包验证，不开放日常可用便签。
- 每张较大合并票按自身内部检查点连续实现、验证并完整关闭，不为内部步骤另增实施票；必要局部整理先完成，不能只交付中间层就宣称整票完成。
- 最终整合票通过传递依赖覆盖全部前置，所有必需门槛满足才统一正式发行；阶段检查包不是公开 Release。

## 共同验证与接手

- 使用已确认的共用工作区业务边界及真实 Windows 两层验证；每票包含适用业务检查、CI、真实行为、代码审查和恢复，原决策票最终 Answer 不因合并而缩减。
- 从首个候选包开始记录源码、工作区差异、Windows／显示环境、完整包及组件／清单摘要、进程身份、命令、结果和证据；最终包不拼接不同代码／资源的通过。
- 完整 CI 与真实桌面检查按仓库约定串行，使用隔离数据；原进程或恢复状态不明时先核对，不继续执行或清理。原失败、超时、输入未启动和独立重试分别保留。
- 本机真实 150% 必测；其他因缺环境未测的组合逐项披露，已确认失败、数据或输入异常、恢复不完不能以未测放行。
- 门槛失败暂停受影响链，保留数据与可用版本；实现缺陷在对应票修复，须变产品合同则带证据回原决策，不静默降级或强制用户配置。
- 真实检查和人工包交接遵循[Windows 验证与交接](../../docs/retro/windows-verification.md)，完整包与原始证据留主工作区，用户得到确切路径。
- 接手只需先读当前票、来源规格对应故事、直接前置的结果及原决策 Answer，再按需要读取代码；没有在本次发布中启动产品实现或桌面试验。

## Comments

2026-10-24 首版 29 张草案提交审阅；用户认为过多，要求适当合并，修订为 16 张并核对全部旧切片归属及依赖。
2026-10-24 用户回复“按此发布”，现逐票发布为 ready-for-agent。父规格、地图及全部决策票保持原样；实施和验收完成情况由后续各票记录。
