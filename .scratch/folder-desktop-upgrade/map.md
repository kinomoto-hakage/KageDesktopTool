# Folder 交互、外观与桌面便签升级决策地图

Labels: wayfinder:map
Status: resolved
Created: 2026-10-23

## Destination

为本次 Folder 交互与外观升级、桌面双击显隐、升级日志、独立桌面便签及任务视图中的单一 KageDesktopTool 任务形成可实施的决策记录：各功能的交互、边界、兼容与验收规则均已明确，足以进入实现规格与实施票据编排。
地图完成表示实施前的决策已经收敛，不表示产品已经实现或通过验收。

## Notes

- 2026-10-24 已根据全部最终 Answer 发布[Folder 交互、外观、桌面便签与统一任务升级实现规格](spec.md)，标为 ready-for-agent；测试边界沿用已确认的交接合同。地图与决策票继续保持 resolved，本次规格发布不表示产品已实现或验收通过，实施票据尚未生成。
- 2026-10-24 用户再次明确本阶段只推进计划，暂不检查基础外观效果。代理误判后提前产生的基础外观提交 `eeb9247` 先保留，在计划完成并实施对应票据时再复查、调整和验收；当前不继续扩展实现或要求用户试包。现有改动、外观合同与后续复核安排统一由本地图的[确定原型风格的 Folder 基础外观与既有改动复核合同](issues/14-decide-base-appearance.md)维护；该票在规划阶段只明确合同，再交给实施交接决策票编排后续实施。历史工程检查通过不等于用户已验收或对应实施票据已完成。
- 用户已确认本轮先建立完整决策地图，最初九项诉求及后续新增规划均纳入范围。背景闪烁优先；样式窗口先做原型；独立便签先确定领域与交互边界。各项已确认范围只记录在对应子票的 Comments，不在地图重复规格。
- 按 `mattpocock-skills:wayfinder` 推进；本轮仅建图，不人工解决子票，research 票可由研究代理完成。后续每个会话最多解决一张非 research 票。
- 每轮读取本地图后，按[本地 tracker 的 Wayfinding operations](../../docs/agents/issue-tracker.md#wayfinding-operations)扫描子票。`Status: open` 且 `Assignee: unassigned`、全部 `Blocked by` 已 resolved 的票据构成 frontier，按文件编号选择。认领时先保存 `Status: claimed` 和真实 Assignee；解决时在票据 Comments 追加结论记录、填写 Answer、设为 resolved，再只给本地图增加摘要链接。
- 本地 Markdown tracker 没有原生依赖图，使用 `Parent`、`Blocked by` 和 `Type`；`Labels` 只允许 wayfinder 标签，不使用 ready-for-agent 等实施分流标签。先建票，再连依赖；地图不维护未关闭票据清单。
- grilling 会话同时使用 `mattpocock-skills:grilling` 与 `mattpocock-skills:domain-modeling`；prototype 会话使用 `mattpocock-skills:prototype` 并等待用户实际反馈；research 使用 `mattpocock-skills:research`。事实由代理查证，产品决定由用户作答，不将推荐方案默认为已确认。
- 使用[领域术语](../../GLOSSARY.md)。已确认的新术语及时写入词汇表；计划中的能力与现有产品能力分清。开发过程文本使用中文，专业术语保留原文。
- 桌面复现、验证和交接遵循[Windows 验证与交接](../../docs/retro/windows-verification.md)：真实 Explorer 会话串行执行，使用隔离夹具、确切二进制和本次证据；不以模拟输入消息、离屏画面或静态推断代替真实表现。建图没有运行桌面验收。
- 当前只读基线为提交 `8f389cb`。背景标题的源码位置仅为线索，不是已确认的闪烁根因。后续会话重新核对源码、工作区和进程状态。
- 历史版本研究成果保存在独立 `research/folder-desktop-changelog-20261023` 分支，推送但不开 PR、不合入主线；研究票提供上下文入口。其余产品决定不能随研究结论一并关闭。

## Decisions so far

- [核对统一任务与跨虚拟桌面入口的 Windows 接入边界](issues/18-research-task-view-feasibility.md#answer)：已核对任务栏身份／窗口归属、自定义预览及公开虚拟桌面 API 的保证范围；整体任务视图表现仍需真实验证，固定研究分支与未知边界见票据。
- [核对历史版本与发布来源以建立升级日志依据](issues/09-research-release-history.md)：已取得三个正式版本的第一方依据，区分缺失证据与未发布历史；研究成果和固定分支提交见票据。
- [复现展开折叠与缩放时的背景闪烁并定位绘制路径](issues/01-reproduce-backdrop-flicker.md)：三类操作均已取得真实白底／标题证据，定位到默认原生绘制与几何更新分段；包身份、恢复及未测限制见票据。
- [确定背景闪烁修复边界与真实画面验收标准](issues/02-decide-flicker-fix-contract.md)：用户已确认修复合同，覆盖瞬时画面、体验保持、分层矩阵与真实输入／恢复；环境限制及发布衔接见票据。
- [确定零间距紧贴与移动缩放展开的碰撞规则](issues/04-decide-touching-placement.md#answer)：已确认零间距占位、移动／缩放／展开碰撞与布局恢复合同；展开受阻原地保持折叠，完整规则及后续衔接见票据。
- [确定四边四角缩放与四向头部的交互合同](issues/03-decide-edge-resizing.md#answer)：已确认八向缩放、头部厚度分隔线、内侧命中及提交／取消合同，并完成与碰撞规则的衔接；完整行／列吸附留给后续决策票。
- [用原型确定平铺与网格列表的展示区别](issues/05-prototype-tile-view.md#answer)：用户选择 C「整行均分」，以最小宽度确定列数后均分可用宽度、名称最多三行；四档尺寸、稳定行步长与独立原型分支见票据。
- [确定松手后完整行吸附与尺寸冲突优先级](issues/06-decide-row-size-snapping.md#answer)：已确认仅外边界缩放改变展开高度后松手吸附，选择最近合法完整行容量、同距取小；几何约束优先，滚动、DPI 与提交边界见票据。
- [用原型确定样式窗口布局与中文命名色板](issues/07-prototype-style-dialog.md#answer)：用户确认 B「分类导航」、12 色名称与色值及排序、可缩放窗口与预览自适应、自定义颜色入口和反馈；完整合同与固定原型快照见票据。
- [确定桌面空白双击显隐与全体显示状态](issues/08-decide-desktop-toggle.md#answer)：已确认跨屏统一的会话显隐、默认桌面空白双击与托盘兜底；仅影响 Folder、不联动便签，操作保护、布局恢复及失败边界见票据。
- [确定升级日志内容组织与设置中的仓库入口](issues/10-decide-changelog-settings.md#answer)：已确认“关于”中的离线历史、构建身份与未发布边界、默认阅读及外链反馈；内容来源、维护与异常合同见票据。
- [确定独立桌面便签的内容模型与保存删除边界](issues/11-decide-note-model.md#answer)：已确认唯一左右分栏便签区、固定／侧边收纳、共同防重叠及内容保存／删除恢复合同；完整边界与后续原型、存储和迁移决策入口见票据。
- [用原型确定文本截图便签的编辑与桌面展示](issues/12-prototype-desktop-notes.md#answer)：用户确认修订版 C「便笺索引」、右键管理／标题双击改名及外框缩放保持列表宽；布局、反馈、键盘与验收交接及固定原型快照见票据。
- [确定原型风格的 Folder 基础外观与既有改动复核合同](issues/14-decide-base-appearance.md#answer)：已确认共用一体面板、头部分层、正文／滚动条及字体适配合同；材质与几何衔接、已有改动在计划完成后的复核和用户检查要求见票据。

- [确定便签图片存储、容量与清理边界](issues/15-decide-note-storage-capacity.md#answer)：已确认图片／动画与容量、保存及清理合同，新增容量可视化和目录入口；系统剪贴板同时提供完整动图与静态兼容表示，完整边界及后续迁移／验收衔接见票据。
- [确定便签数据迁移、备份与版本兼容](issues/16-decide-note-migration-backup.md#answer)：已确认整体根迁移、失败恢复、内部格式升级保护及兼容合同；便签区数据导入／导出与手动备份恢复已排除，完整边界及实施衔接见票据。
- [确定任务视图中 Folder 与便签区的单一任务合同](issues/17-decide-task-view-grouping.md#answer)：已确认 Win+Tab／Alt+Tab 单一入口及预览、激活、退出和虚拟桌面合同；真实可行性为后续实施先行门槛，失败回到决策；2026-11-13 用户确认仅显式选择已移动远端任务时允许 Shell 原生切换，其他保护不放宽，完整规则见票据。
- [确定跨功能验收门槛与实施交接顺序](issues/13-decide-integration-handoff.md#answer)：已确认背景与统一任务先行门槛、按功能分阶段交付和统一发布、组合验收及环境缺口、确切包证据和失败处理；全部规划决策收束，后续进入实现规格与实施票据编排。

## Not yet specified

暂无。2026-10-24 用户确认最终交接合同，全部子票均已 resolved，实施前决策已收束；后续交接入口见[确定跨功能验收门槛与实施交接顺序](issues/13-decide-integration-handoff.md#answer)。地图完成不表示产品已实现或通过验收。

## Out of scope

- 便签区整体数据导入／导出、手动便签备份恢复及合并：用户在[确定便签数据迁移、备份与版本兼容](issues/16-decide-note-migration-backup.md)讨论中明确取消此类功能；内部迁移恢复与升级保护仍在该票范围内。
- 本轮直接修改产品、发布安装包或完成全部功能的实现；本地图当前仅规划，手动复现任务也只为决策提供证据。
- 自动检查更新、自动下载与安装更新；用户已确认本次升级日志不包含自动更新功能。
