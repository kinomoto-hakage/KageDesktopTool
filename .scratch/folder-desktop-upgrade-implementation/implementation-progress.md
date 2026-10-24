# 实施检查点

开始日期：2026-10-24
基点：`28d2fac`
集成分支：`codex/folder-desktop-upgrade-integration`

## 当前任务图

以 [实施票据计划](ticket-plan.md) 及各票据的直接前置为准。01 与 15 独立推进；01 的工程验收、恢复和用户检查完成前，不启动 02，也不越过其后的依赖链。

| 票据 | 实施分支 | 状态 |
| --- | --- | --- |
| [01 背景修复](issues/01-fix-backdrop-flicker.md) | `codex/folder-upgrade-01-backdrop` | 实现中；尚无本次通过结论 |
| [15 关于页与日志](issues/15-about-and-offline-changelog.md) | `codex/folder-upgrade-15-about` | 实现中；尚无本次通过结论 |
| 02–14、16 | 尚未开始 | 保持前置约束 |

## 会话与历史现场核对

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
