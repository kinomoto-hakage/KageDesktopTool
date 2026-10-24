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
