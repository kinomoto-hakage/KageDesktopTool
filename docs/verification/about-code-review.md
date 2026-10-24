# 关于页双轴审查与修复

审查范围：`28d2fac...3876114`，票据 15。以下保留两轴结果，未把代码审查通过等同于升级全链或正式发行完成。

## Standards 原报告：1 项，最高 P2

`AboutSettingsChecks.cs` 恢复成功后追加日志，写入失败进入 catch 后再次写同一路径；证据目录不可写时第二次仍抛，跳过 `app.Shutdown()` 并从 `async void Startup` 逃逸。恢复本身失败时也可能丢失原错误。违反 `docs/ICA/03-real-input-design.md` 关于保留原始／清理错误的要求，以及 `docs/retro/windows-verification.md` 关于聚合恢复错误的要求。

## Spec 原报告：0 项

本次审查未报告票据 15 的缺失、越界或错误实现。最终升级整合、用户检查及其他票据不在本次关闭范围内。

## 修复与故障验证

- 场景错误、恢复错误与诊断写入错误分别加入同一错误集合；日志不可写时改向标准错误报告完整聚合，`Shutdown` 放入无条件 `finally`。会话继续尝试其余恢复。
- 故障模式复用正式 about-settings 检查入口和已批准输入 adapter，使用无输入 adapter；真实将日志路径替换为同名目录，同时注入场景主因及恢复错误，不操作浏览器、剪贴板或真实鼠标。
- 红色证据：实施工作树 `.scratch/check-runs/about-probe-red-utf8/`，原逻辑退出 17、发生 Startup 逃逸，场景及恢复主因未保留。更早一份默认编码诊断保留在 `about-probe-red/`，不取代可读红色证据。
- 绿色证据：`.scratch/check-runs/about-probe-green/`，修复后按检查失败正常退出 1，`stderr.txt` 同时保留场景、恢复与实际日志 I/O 错误；`probe-restored.txt` 证明失败后仍继续其余恢复，未发生 Startup 逃逸。`result.json` 为 `Passed`，`probe-process.json` 记录已退出 PID 49980；原失败不改判。
- 两次构建均零警告／错误，源差异分别保存在证据目录 `source.diff`；复现包装脚本为 `.scratch/check-runs/run-about-probe.ps1`。这些隔离故障结论不替代真实关于页验收。
- 同步修正发布文档的默认开发身份及显式正式打包命令，并移除验收文档末尾空行。

## 复验状态

原两轴已独立复核修复增量 `3876114...e4e726b`：原 Standards P2 关闭，新增硬规范问题 0、possible smell 0；Spec 增量发现 0。候选 04 对应完整 CI 通过，同包真实关于页 `20261024T204022-49fe86f1` 和包体检查 `20261024T204046-63dbdf8b` 通过，原进程均已退出并完成恢复。2026-10-25 核对后关闭票据 15，后续全升级组合及用户验收不在本独立票关闭范围。

上述原始故障目录、差异、脚本与运行记录现已逐文件核验，稳定归档根为主工作区 `.scratch/check-runs/folder-upgrade-15-archive/`；正文中的工作树证据相对路径可在该归档根下读取。`archive-index.json` 保存原路径及对应归档完整包，不修改旧失败状态。
