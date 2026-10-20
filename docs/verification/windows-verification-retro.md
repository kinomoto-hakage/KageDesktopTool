# Windows 验证环境改进：审查与验收

日期：2026-10-20。基点：e5ff9ed；初审实现：59c7d8a。范围见 .scratch/windows-verification-retro/plan.md。

## 独立初审

# Standards 审查

固定范围：`e5ff9ed9b88811f2ba09fecbecf8a065f7015e4f...59c7d8a08fb85c10b96945e094baa0e68e94dd84`。

- **[P2] 恢复失败处理不能先执行可能再次失败的清单写入** — `src/KageDesktopTool/FrostedCombinedChecks.cs:235`（同类路径：`src/KageDesktopTool/DesktopRecoveryChecks.cs:200`）。新增的 `catch` 先调用 `journal.Checkpoint("NeedsAttention")`，之后才记录 `session.RestoreAsync()` 的原错误。若证据目录因磁盘、权限或占用而不可写，第二次写入会再次抛出，跳过原恢复错误的记录，并从 `async void` Startup 逃逸。Explorer 检查在 `app.Shutdown()` 之前直接写检查点，也会让同类 I/O 失败阻止正常退出。**硬规范依据**：原有 `docs/ICA/03-real-input-design.md:106、152` 要求场景与清理错误均保留，不能以最后一个异常覆盖主因；基点版本 `docs/retro/windows-verification.md` 的“选择与运行”要求尝试全部恢复并报告聚合错误。应独立捕获检查点持久化失败，保留原恢复异常并汇总诊断，把 Shutdown 放入无条件 finally；不能把清单写入作为后续恢复或报告的前置条件。

规范来源已区分：新增 `docs/retro/verification-tools.md` 及本次新增恢复说明仅作实现说明，不用于倒推已有硬规范。其余已检查的命名、职责、复用与十二项 smell baseline 未发现有实质依据的新增问题；未重复报告工具已覆盖的机械规则。

结论：1 项硬规范问题（P2）；0 项 possible smell。只读静态审查，未运行测试、CI、浏览器或真实输入；未将主任务仍在进行的计划收尾及正式实机验收计为缺失。


## Spec

审查范围：`e5ff9ed9b88811f2ba09fecbecf8a065f7015e4f...59c7d8a08fb85c10b96945e094baa0e68e94dd84`，只读审查，未运行测试、CI、浏览器或实际输入。

- **[P1] 实现错误：Removing 恢复跳过仍存在来源的证据核验。** `tools/windows/archive-check-worktree.ps1:62–69,131–140`。规格 `.scratch/windows-verification-retro/plan.md:11–13` 要求“未知阻止执行或清理”及“阶段检查点……中断恢复”。保存 `Removing` 后、Git 删除前中断时，来源仍完整存在；恢复却不比较来源文件集合／摘要，只查询归档里的旧进程记录。此时新增或变化的 `.scratch/check-runs` 被 Git 忽略，`status --porcelain` 仍干净，随后 `worktree remove --force` 会删除未归档证据，也可能越过新运行的存活／未知身份。应根据来源是否仍登记且存在决定完整复核，再进入不可逆删除；仅已注销残留走残留恢复路径，并增加此中断点契约。

- **[P2] 部分实现：完整 CDN 模式可误报依赖已验证。** `tools/html/preview_html.mjs:83–85`。规格 `plan.md:15` 要求“区分离线／完整依赖”，批准合同进一步要求分别报告 CDN 完整结果。当前仅检查文档 complete 和 Mermaid SVG，随即设置 `remoteScriptsVerified=true`；外部脚本加载失败也会触发 complete。实际页面第 1 行独立加载 Tailwind 与 Mermaid，若 Tailwind CDN 失败而 Mermaid 成功，仍报告完整依赖 Passed。应记录并核验远程资源加载／失败及必需脚本初始化，失败时保留失败结论。

共 2 项，最高 P1。父计划关闭、最终 CI 与真实实机验证由主任务执行，未计为缺失；授权架构 HTML 更新及生产捕获锁问题范围均无额外发现。


## 修复与继续验证

三项均已修复，待最终独立复核。清单恢复写入使用 TryCheckpoint 保留原错误并保证 Shutdown；归档与检查共用 mutex，Removing 期间仍登记来源完整复验，注销残留逐文件匹配删除前快照；完整预览核验脚本网络结果和初始化异常。

首个实机运行 20261020T210722-5cd2dd3d 在 Explorer 重启前的展开按钮命中断言失败，原 Failed／exit 1 保留；新清单为 FailedAndRestored，进程已退出、夹具和专属链接均不存在。检查侧改用现有 PlaceRecords 避开用户既有 Folder，仅重排隔离布局，不降低原断言。
