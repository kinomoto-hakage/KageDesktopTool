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

三项均已修复；两名代理独立复核后，Standards 原项关闭 1、未解决 0，Spec 原项关闭 2、未解决 0，均无新增发现。清单恢复写入使用 TryCheckpoint 保留原错误并保证 Shutdown；归档与检查共用 mutex，Removing 期间仍登记来源完整复验，注销残留逐文件匹配删除前快照；完整预览核验脚本网络结果和初始化异常。

首个实机运行 20261020T210722-5cd2dd3d 在 Explorer 重启前的展开按钮命中断言失败，原 Failed／exit 1 保留；新清单为 FailedAndRestored，进程已退出、夹具和专属链接均不存在。检查侧改用现有 PlaceRecords 避开用户既有 Folder，仅重排隔离布局，不降低原断言。

随后 `20261020T211633-6522f5d8` 在普通窗口遮挡断言失败；隔离放置产生非零坐标，显露旧夹具把物理 Record.X/Y 当作 WPF DIP 的换算遗漏。修复仅按同一显示器 Scale 换算遮挡窗口位置，保留全部业务、命中、像素及系统断言。该次 Failed／exit 1 和 FailedAndRestored 清单保留，资源已清理。修复前组合运行 `20261020T211711-9c714864` 通过，但当时工作区含另一检查的待提交改动，不作为最终同包交付证据。


## 独立复核

# Standards 独立复核

固定范围：`59c7d8a...ffd7cdd4d9e9a424625af06f81adb4b858592f55`。

**原 P2 已关闭。** `FrostedCombinedChecks.cs:230–240` 先将 RestoreAsync 原错误加入集合，再由 TryCheckpoint 收集清单持久化错误；记录失败也汇入同一集合，Shutdown 位于 finally。`DesktopRecoveryChecks.cs:200–213` 同样先保留恢复错误，再独立处理清单与诊断写入，最终无条件 Shutdown。`DesktopRecoveryJournal.cs` 的 TryCheckpoint 不抛弃原错误。新增子进程契约以同名目录阻止真实临时文件写入，检查原异常仍位于集合首项，且清单失败后继续执行；本轮仅静态核对，未重跑。

**新增范围未发现有实质依据的 Standards 问题。** PlaceRecords 仅重排隔离存储中的活动记录，沿用现有夹具放置职责；原失败保留。归档互斥、删除快照与来源复验、预览脚本结果追踪及对应契约未引入违反已有规范的职责或命名问题；十二项 possible smell baseline 无新增发现。新增实现文档未作为倒推既有硬规范的依据。

未解决：**0**；新增：**0**。只读复核，未运行测试、CI、浏览器或真实输入，未将主任务正在进行的最终验收与收尾计为缺失。

隔离说明：读取本轮 docs diff 时，仓库验收文档包含另一轴初审的内嵌副本，工具输出意外显示了该段；未读取另一轴新报告，也未据该段形成、增补或调整本轴结论。

## 遮挡夹具 DPI 换算补充复核

固定范围：`ffd7cdd...73e734f6b2a2743a49fa8f6fddbb778b4cf8db2d`。仅修改 `DesktopRecoveryChecks.cs` 中检查用遮挡窗口的位置：与 PlaceRecords 采用同一首显示器的 Scale，将 Record 的屏幕物理坐标换算为 WPF Left／Top 所需 DIP；尺寸仍沿用已有 DIP 值。此修改与 `src/Kage.Workspace/Contracts.cs:18–19` 的坐标约定一致，职责仍限于隔离检查夹具。

本次新增 Standards 问题 **0**；原项继续关闭，未解决 **0**。只读检查，未运行测试、浏览器或真实输入，未读取另一轴报告。

## Spec 复核

固定范围：`59c7d8a...ffd7cdd4d9e9a424625af06f81adb4b858592f55`。只读代码及契约复核，未运行 CI、测试、浏览器或真实输入；最终 CI／实机仍由主任务执行，未计为缺失。

- **原 P1：已关闭。** `tools/windows/archive-check-worktree.ps1` 现在取得执行器共用的会话 mutex；Removing 且来源仍存在 `.git` 时重新核验来源身份、文件集合、摘要及原运行进程。删除前完整快照还约束所有现存文件；Git 已注销的残留也必须逐文件匹配快照，新增／变化内容会中止。`Test-VerificationTools.ps1` 增加删除前中断后新增证据拒绝、注销后新增内容拒绝及合法残留恢复契约。符合原计划“未知阻止执行或清理”与“阶段检查点……中断恢复”。

- **原 P2：已关闭。** `tools/html/preview_html.mjs` 开启 Network／Runtime 事件，核验声明的外部脚本、实际加载的模块及加载状态，记录加载失败和初始化异常后才授予完整依赖通过。`test_preview.mjs` 分别覆盖 HTTP 404、HTTP 200 但初始化异常、真实初始化成功和离线通过；离线结果仍不声明远程脚本已验证。符合原计划“区分离线／完整依赖”。

- **新增范围：无 Spec 发现。** `TryCheckpoint` 保留既有恢复错误，调用侧聚合诊断并以 finally 保证 Shutdown；恢复场景通过现有 PlaceRecords 仅重新排列隔离状态，继续保留原命中断言及失败记录。均属于已批准恢复／真实验收范围，未修改生产捕获实现。

原项关闭 2 项；新增 0 项；未解决 0 项。本结论为静态审查，不替代执行结果。

追加复核：`ffd7cdd...73e734f6b2a2743a49fa8f6fddbb778b4cf8db2d` 仅将检查侧遮挡窗口的物理坐标除以夹具所用首个显示器 Scale，转换为 WPF DIP；宽高继续使用既有 WPF 尺寸。与前述 PlaceRecords 的显示器选择一致，未改变产品代码或验收断言，无新合同缺陷。未运行检查或浏览器；最终同包执行由主任务完成。未解决仍为 0 项。

## 最终验证与交付

五项改进均已完成，分支为 `codex/windows-verification-retro`。最终受测提交 `73e734f6b2a2743a49fa8f6fddbb778b4cf8db2d`；后续收尾只更新文档及计划，源码和工具保持该版本。上一轮用户要求的架构页面更新一并保存。

本机运行 `tools/windows/verify-ci.ps1` 全部通过：34 项隔离业务检查、49 项检查清单／51 个入口约束、HTML 的 25 个本地链接、PowerShell 语法、Windows Release Rebuild（0 警告、0 错误）、执行器契约及新增工具契约。日志：`.scratch/check-runs/windows-retro-ci/ci-73e734f.log`。GitHub 工作流已接入 Python 3.13，远端工作流未在本次发布或触发。

| 最终同包检查 | 运行 ID | 结果／恢复清单 |
| --- | --- | --- |
| frosted-desktop-recovery | `20261020T211906-6c71b456` | Passed／exit 0；Completed |
| frosted-combined | `20261020T211959-074bb44b` | Passed／exit 0；Restored |

两次检查串行、启动时工作区均干净；完整包、EXE 与清单摘要相同。最终审计 `.scratch/check-runs/windows-retro-final-verification.json` 为 Passed，重新读取真实完整包摘要，原生核对本次全部检查进程已退出、夹具与专属链接均已清理。组合清单保留原透明／高对比度设置，日志确认恢复后透明值 1／实际 True、高对比 False、现代节能 0；动态物理像素及 0／25／100% 强度断言通过。入口光标由检查在恢复步骤中还原。

```text
EXE: .scratch/check-runs/build-d9e192bcd15041f585adb60fa6bd96dd/Release/net10.0-windows10.0.19041.0/win-x64/KageDesktopTool.exe
EXE SHA256: 5BECFEF1A9E2D98EEAA4284EBCA473C5EB6A5C712DF88564B0CB3E00E26E460A
完整包 SHA256: 64127F6662AA88B48EFC20637C437E2B8D848F08B879638666A3CC987D2AD7A7
清单 SHA256: DE5130F27A68CADD8C597328C12FDA8282DE5EBE5A8E5192B437EF0652617761
```

新增隔离契约证明：受限／空查询为 Unknown 且停止执行；PID 复用不误认原进程；真实子进程无 finally 退出后清单仍可读取；清单写入发生真实 I/O 错误时保留原恢复错误并继续外层清理；归属不符拒绝；复制恢复、未合入、越界、重解析点、损坏归档、新证据、脏工作树、长路径、移除前／注销后中断及幂等清理均覆盖。清理取得与真实检查相同的会话 mutex，注销后仅移除与删除前完整快照匹配的残留。

浏览器工具的四项本机 HTTP 契约见 `.scratch/check-runs/preview-fixture-c9d066f7-5cb7-496c-9117-d2630f4371df/contracts.json`：完整模式脚本 404 和初始化异常分别正确 Failed，脚本实际初始化 Passed，离线模式单独 Passed；均核对实际 390×800 视口且原 HTML 不变。

实际架构页完整 CDN 预览为 `.scratch/check-runs/retro-preview/preview-151448c7-dbbb-460f-be24-d1f84e21fa0a/preview.json`：1440×1200、Passed，所有外部脚本／模块加载成功、无初始化异常，Mermaid 已绘制。离线 390×1600 正文预览另存 `preview-67c68ad7-97fe-46f4-9d3c-c77ccdf1b8dd/preview.json`，不代替完整依赖结论。

Standards 初审 1 项与 Spec 初审 2 项均修复并独立复核；最终额外 DPI 换算也分别复核，未解决均为 0。Standards 复核如实记录曾在文档 diff 中看到已归档的另一轴初审片段，未读取另一轴新复核报告，结论基于源码独立形成。两轴原报告及原失败均保留。

实际桌面环境为 Windows NT 10.0.26300、单屏 2560×1600、150% 缩放。未扩大为多屏、混合 DPI 或其他硬件结论；浏览器窄屏通过 CDP 模拟视口，不能作为真实桌面 DPI 结论。生产 `DesktopBackdropSource.cs` 与本轮基点相同，既有独立捕获锁停滞票据继续 needs-triage，本轮未修复或声称消除该问题。工具用法见[验证工具](../retro/verification-tools.md)。
