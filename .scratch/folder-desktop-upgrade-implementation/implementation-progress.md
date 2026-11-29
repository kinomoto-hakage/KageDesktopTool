# 实施检查点

开始日期：2026-10-24
当前重做基点：`8899d757ac25c23274eca2f902273fbb17236a56`
历史规划基点：`28d2fac`
集成分支：`codex/folder-desktop-upgrade-integration`

## 当前任务图

第 01–15 号实施票据已关闭。当前推进[第 16 号工单的候选包整体验收与统一发行](issues/16-integrated-verification-and-release.md)，最终验收记录以该票及其关联证据为准。

| 票据 | 实施分支 | 状态 |
| --- | --- | --- |
| [01 背景修复](issues/01-fix-backdrop-flicker.md) | `codex/folder-desktop-upgrade-integration` | 已关闭；`7198173` 记录阶段用户验收完成，保留原通过和失败证据 |
| [15 关于页与日志](issues/15-about-and-offline-changelog.md) | `codex/folder-upgrade-15-about` | 已 resolved；合并 c14701d，同包工程与真实检查通过，独立审查无剩余发现 |
| [02 统一任务可行性](issues/02-verify-unified-task-feasibility.md) | `codex/folder-desktop-upgrade-integration` | 已 resolved；用户确认的有限例外下，candidate24 同包七项、真实锁屏／解锁、CI、双轴审查和最终恢复审计完成，见[验收结论](unified-task-feasibility-20261113.md) |
| [03 几何、缩放与恢复](issues/03-geometry-resize-recovery.md) | `codex/folder-desktop-upgrade-integration` | 已 resolved；2026-11-15 完整95项业务、CI、双轴审查与18项同包检查完成，进程及恢复闭合，硬件未测范围和自动Win+D兼容性独立记录；见[工程验收记录](../../docs/verification/folder-geometry-resize-recovery.md) |
| [04 三视图与基础外观](issues/04-views-and-base-appearance.md) | `codex/folder-desktop-upgrade-integration` | 已 resolved；最终源码 `8d6d3d1` 的98项业务、CI、双轴审查与14项同包Windows检查完成，576帧另经目视复核，进程和恢复闭合；见[本票记录](../../docs/verification/folder-views-base-appearance.md) |
| [05 完整行吸附](issues/05-row-snapping-and-folder-handoff.md)、[06 分类样式](issues/06-categorized-style-dialog.md)、[07 全体显隐](issues/07-desktop-visibility-toggle.md)、[08 便签编辑与保存](issues/08-notes-editor-and-saving.md) | `codex/folder-desktop-upgrade-integration` | 已 resolved，各票保留验收和交接记录 |
| [09 图片、动画与批次导入](issues/09-note-images-and-animation.md) | `codex/folder-desktop-upgrade-integration` | 已 resolved。工程包 `b46aa32` 通过完整 CI、109 项业务检查和本机 150% 实窗检查，用户确认 `7ea4e62` 人工包检查完毕。首轮剪贴板恢复缺口继续留档。[验收记录](../../docs/verification/notes-images-and-animation.md) |
| [10 图片管理、回收站与容量反馈](issues/10-note-resources-and-capacity.md)、[11 迁移与格式恢复](issues/11-note-migration-and-format-recovery.md)、[12 布局与阶段交接](issues/12-notes-layout-and-stage-handoff.md)、[13 统一任务与预览](issues/13-unified-task-and-previews.md)、[14 激活、退出与恢复](issues/14-unified-task-activation-and-recovery.md) | `codex/folder-desktop-upgrade-integration` | 已关闭，各票保留验收和交接记录 |
| [16 整体验收与统一发行](issues/16-integrated-verification-and-release.md) | `codex/folder-desktop-upgrade-integration` | `6698b64` 的同包证据已归档。最新本地候选 `0acd8fa` 已编译打包，原同包门槛保留，待验收与正式发行 |

## 会话与历史现场核对

2026-11-11 从中断继续。按用户最新指示，不重跑已通过项目；只补齐未执行检查和失败点。原包、提交、摘要与原失败分别保留。当前收尾差异仅为检查代码、清单和交接文档，详见[收尾记录](backdrop-acceptance-20261111.md)。

2026-10-31 用户要求回退并重新实施 01。旧实施树只保留历史现场，不作为当前执行入口；本轮规格、源码与证据沿[回退重做记录](backdrop-restart-20261031.md)继续。以下较早记录保留为历史，不代表重做版本已通过。

- 本次使用已批准的 `IDesktopWorkspace` 业务边界及真实 Windows 检查，不新增另一套业务测试入口。
- 完整 CI、真实输入、Shell 和系统检查串行调度；独立编译及业务隔离检查可并行。
- 主工作区历史运行 `20261019T223150-f1121f69` 保留首轮 `NeedsAttention`。本次通过 `Get-CheckProcessState` 原生核对原 PID 21412 与重试 PID 33640 均为 `Exited`；原 `manual-recovery.json` 为 `ManuallyRecovered`，夹具和专属链接均已移除、输入已释放，第二次独立运行通过。原失败不改判；生产捕获锁问题仍由其独立票据管理。
- 正式实例保持关闭。检查使用隔离工作区；完整受测包与原始证据最终保存在主工作区。

## 结果记录规则

构建、运行与恢复结论附确切包、源码／工作区差异、运行记录及证据指针。未完成的矩阵、实际环境或用户检查明确保留，不把静态截图、零异常计数、历史记录或已解决的决策票当成本次产品验收。

## 基线冻结

- 源码身份：`ebaa829`，相对产品基点 `28d2fac` 仅新增本实施检查点文档；冻结时主工作区干净。
- 完整 CI：正常 Windows 会话通过，日志为主工作区 `.scratch/check-runs/folder-upgrade-start/baseline-ci-normal.log`。受限沙箱首轮临时目录拒绝访问，原失败保存在同目录 `baseline-ci.log`，不拼作通过结果。
- 完整基线包：主工作区 `.scratch/manual-review/folder-upgrade-baseline-28d2fac/`；组件摘要与构建身份见包内 `manual-review.json`。
- EXE SHA256：`C16FE48EDCF92DA91C2B4373C8E83893DF527D4A25DEDC0D901A86615930B1E3`。只完成构建，未启动正式实例，尚无该基线的新画面检查结论。

## 2026-10-24 继续实施的检查点

- 01 分支当前 `5f98768`。正式采样检查已建立；红色运行 `20261024T161215-b485fe22` 的物理峰值帧由主代理复核，确认浅灰底与原生标题。后续 `161346-ca6d5b7e` 虽自动筛查为零，仍有白块／双外框，不放行；`161628-f0d79637` 切换前后 56 张代表帧另作独立复核，`000246.png` 有疑似窄线且跨几何采样，保留待最新候选重测。没有完整 144 组、热点及恢复的通过结论。
- 01 的原始运行与冻结包位于其工作树 `.scratch/check-runs/`；主代理派生复核图位于主工作区 `.scratch/check-runs/folder-upgrade-start/geometry-transition-review/`。较新代码不借旧候选通过。
- 15 分支当前 `eb96b9e`。其完整 CI、业务检查及独立真实关于页运行 `20261024T162249-ed178439`、同包 publish 运行 `20261024T162335-73ffa572` 已通过；首轮 `162025-19780b31` 模板布局检查失败原样保留。仍待浏览器检查早期异常的恢复边界修正、对应新包复验、双轴审查与合并，不关闭票据。
- 继续前重新核验两树全部已记录检查进程：01 原 PID 15432／26448／32620 为 Exited；15 原 PID 51632／49216 在沙箱中一度为 Unknown，正常 Windows 权限下原生查询均为 Exited，publish 原 PID 6076 为 Exited。15 日志确认本次浏览器标签、隔离窗口、剪贴板与输入恢复，无正在运行的产品实例。未修改原始结果。

## 2026-10-25 继续实施的检查点

- 恢复前在正常 Windows 权限下重新核对两树全部 17 次已记录检查进程，均为 `Exited`；没有活跃产品实例。原始失败不改判。
- 15 的审查修复 `e4e726b` 已完整合入 `c14701d`。规范轴原 P2 已关闭，复核规范 0／规格 0；完整 CI、候选 04 同包真实关于页 `20261024T204022-49fe86f1` 与包检查 `20261024T204046-63dbdf8b` 通过，浏览器清单均为 `Restored`，输入与隔离窗口恢复。票据已关闭，详见[验收记录](../../docs/verification/about-offline-history.md)及[双轴审查](../../docs/verification/about-code-review.md)。
- 15 最新完整开发包留主工作区 `.scratch/manual-review/about-15-candidate04-e4e726b/`。原始证据仍在 15 工作树，待按归档工具逐文件核验后清理；不能先删除工作树。
- 01 当前已提交 `8e04d82`，保留透明输入、共用右键手势与 OLE 检查的未提交改动。普通 alpha=0 穿透已取得真实红色，独立输入窗口的首轮可见前景／后方蓝绿／拖动已通过；还需处理有色控件路由及双定位失败后的透明输入残留。最近定向红色为 `20261024T204303-e6a40516`，原进程已退出并恢复。
- 01 的完整 144 组合、热点三次独立复核、最终同包动态背景／输入／OLE／系统恢复、代码审查及阶段用户检查仍未闭合。当前仅继续 01，不启动受阻的 02–14 或 16。
