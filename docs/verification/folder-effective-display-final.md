# Folder 有效显示：集成交付与双轴审查

日期：2026-10-18。

[父规格](../../.scratch/folder-effective-display/spec.md)、[票据计划](../../.scratch/folder-effective-display/ticket-plan.md)及三张票据均已 `resolved`。全部实施提交保留在集成分支 `codex/folder-effective-display`。

## 交付与验证

每个当前 WPF 窗口绑定局部 `IFolderDisplay`，统一正式状态、有效样式草稿和当前布局预览，分开表达来源、刷新目的与内容／DPI 策略。环境更新在没有活动来源时沿最近已应用意图交接；新窗口重新读取当前业务来源，旧窗口、已删除目标及退出后的请求无效。Runtime 删除重复来源选择和显示步骤编排，头部删除独立几何／预览缓存。业务事务、输入避让、原生宿主及存储格式保持原职责。

- [01 验收](folder-effective-display-01.md)：正式／有效样式、完整内容刷新、非法输入、过期、保存失败及独立 Folder。
- [02 验收](folder-effective-display-02.md)：布局、环境、DPI、真实存储暂停、提交交接、输入避让及真实目录更新。
- [03 验收](folder-effective-display-03.md)：窗口重建、旧请求、原拥有窗口失效、删除／退出，以及全部 72 条故事和 13 条轨迹的覆盖表。

最终 `b00d3d5` 的 CI 全部通过：34 项隔离业务检查、43 项仓库检查／45 个入口、PowerShell 语法、Windows Release Rebuild（0 警告、0 错误）及执行器契约。25 个必要实机检查名称均通过，包括真实 HWND、蓝绿物理像素、输入／选择／菜单／OLE、原生失败／保留／捕获／终结、系统设置／节能和 Explorer。

生产显示代码固定于 `29789e5`，对应完整包 `89A2551D…83430` 覆盖 22 项。最终 `b00d3d5` 仅补检查失败诊断及真实设置／节能分支的 `session.ShowDesktop()`；生产显示代码相同，新完整包 `D25CC6B1…2622A` 通过 system 三项并复验默认 `frosted-system`。各次运行分别记录，未将不同包冒充同一轮结果。诊断已证明旧真实设置夹具被实际 Explorer 窗口遮挡，修正没有放宽命中断言。

三票的原始包和运行已分别归档至主工作区 `.scratch/check-runs/effective-display-01-archive/`、`effective-display-02-archive/` 和 `effective-display-03-archive/`。各自 `archive-index.json` 保存源／归档路径、逐文件 SHA256、完整包摘要和进程核对；全部 3025 个源文件逐一相符。03 保留四个完整包、十二份原始运行和三十三次 attempt，包括三份历史失败；25 个必要检查的通过映射明确排除失败运行。

最终受测程序位于主工作区：

```text
D:\UserFiles\Desktop\CodexWorkSpace\KageDesktopTool\.scratch\check-runs\effective-display-03-archive\build-ff97c426aee946609d20505777855520\Release\net10.0-windows10.0.19041.0\win-x64\KageDesktopTool.exe
EXE SHA256: 17E9D84F341E2CCBB2FFFC95345B46CABF338FF595354CBD9CFA239AFBA1004F
完整包 SHA256: D25CC6B12867534BC34A894C58CED5B59BEC1363EC74E23B23EB359D68B2622A
```

所有检查进程已退出，鼠标、桌面、隔离资源、系统设置与 Explorer 现场均已恢复。最后日志确认透明注册值 1／实际 True、高对比 False、EnergySaver 0。真实环境为 Windows 11 x64、单屏 2560×1600／工作区 2560×1528、150%；多屏、混合 DPI、物理拔屏、主屏／实际缩放／分辨率切换、HDR、其他 Windows 和壁纸宿主组合未实测。

清理前再次逐文件核对三套源／归档 SHA256：共 3,025 个文件、8 个完整包、38 份原 run 和 60 次 attempt，全部摘要相符。每个原 run 均能映射到归档包，重新计算的完整包／EXE／catalog 摘要与原记录一致；全部历史检查进程身份核对为已退出，无受测包或执行器仍在运行。复核记录保存在主工作区 `.scratch/check-runs/effective-display-cleanup-verification.json`。

三条实施分支均已完整合入集成分支，Git worktree 注册与 `codex/effective-display-01/02/03` 临时分支已移除；`codex/folder-effective-display` 与原 `codex/folder-native-host` 保留。三个实施目录均已完全移除，`git worktree list` 仅剩主工作区。主工作区归档及所有原始包／运行证据继续保留。清理后再次核验上列最终 EXE、完整包及清单，摘要仍分别为 `17E9D84F…1004F`、`D25CC6B1…2622A` 与 `E75C2D28…A2E74`。

03 删除时曾仅余空目录：只读句柄核对发现 Explorer PID `4568` 继承了此前 `frosted-combined` 检查 PID `23616` 的工作目录。为释放本任务遗留资源，先确认可恢复窗口仅“此电脑”和主树 `.scratch`，没有03目录窗口；再从主工作区沿既有 `verify-release.ps1 -OnlyCheck frosted-desktop-recovery` 协议运行上列最终归档包。该协议保存／恢复目录窗口、拒绝未完成文件操作，且执行器将受测进程工作目录设为主工作区；没有直接结束未知进程。

本次新运行 `.scratch/check-runs/20261018T134522-eb361fb8/run.json` 为 Passed／ExitCode 0，受测记录提交为 `696e4c4965cc98e7b169c62ae5469e221b88e6a7`，当时仅本交付文档有未提交修改；受测二进制仍为 `b00d3d5` 完整包，生产显示源码仍与 `29789e5` 相同。新记录保留确切 EXE／包／清单摘要、PID `36896`、启动时刻与独立证据，未改写历史 run。日志确认重启后的真实输入、托盘及双向 OLE 字节通过；结束后再次读取 Shell 窗口，原“此电脑”和 `.scratch` 均已恢复，无检查／执行器进程。随后严格解析验证03空目录位于主树 `.scratch/worktrees/` 下并成功删除，三个目录均确认不存在。

## 审查范围

固定基点：`63faf648aae94a0408d8f1cb36bf3ff4127b0d3c`。受审集成提交：`1df86d2c2076393c556a69c5c2fd8c2c24c8bba7`。两名独立代理固定使用 `git diff 63faf64...1df86d2` 及对应提交列表；之后 `8cbb0f4` 仅补归档文档，本次关闭也仅修改规格状态和交付文档。

## Standards

Standards：0 项。

已按固定范围 `63faf648...1df86d2c` 逐文件、逐 hunk 审查全部 18 个变更文件，并核对项目／全局 AGENTS、术语表、票据与领域文档规则、Windows 验证合同及有效显示架构合同。未发现需要修改的文档规范违反；完整检查十二类 Fowler smell 后，也未发现值得提出的具体问题。

生产显示 interface 与内部记录 adapter 属于已批准测试 seam；真实工作区及 Windows 验证职责仍分开。验收文档保留确切代码、完整包摘要、原始失败与恢复，并明确硬件边界。未将受控 adapter 或未实测硬件组合列为问题。

本次仅执行只读审查，未修改文件或运行桌面／系统检查。

## Spec

Spec：0 项。

固定审查 `63faf64...1df86d2`，核对完整72条故事、13条轨迹及三张票据，未发现确定的遗漏、错误实现或范围扩大。

代码符合关键合同：局部显示对象统一三来源与刷新目的；一次解析后应用同一状态；草稿完整刷新继续更新真实内容；环境／DPI 保留内容策略；无活动来源时沿最近已应用意图交接。运行时保留会话、原 owner 与刷新避让，窗口失效和 Folder 删除检查均发生在读取草稿前。新窗口重新读取当前业务草稿，旧请求不会转发；原生宿主协议未改动。Runtime 和头部删除了重复来源选择及几何缓存，满足 deletion test。

抽查原始 transition、system 三项、Explorer 恢复及故障 OLE 日志与对应 run.json：真实蓝绿物理像素、新 WPF 草稿延续、迟到请求、删除交错、实际系统设置／节能、Explorer 和文件字节断言与验收文档一致；生产包和最终夹具包分别记录，没有合并冒充单包结果。

本次仅审阅代码及已有证据，未重新运行实机检查。单屏150%以外的硬件限制已披露；父规格元数据待最终收尾，不计作产品缺失。

Standards：0 项；Spec：0 项。两轴均无未解决问题。
