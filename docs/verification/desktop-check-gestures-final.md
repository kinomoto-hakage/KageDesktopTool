# 真实输入检查手势：集成交付与验收

实施日期：2026-10-18 至 2026-10-19。

规格：[真实输入检查手势深化](../../.scratch/desktop-check-gestures/spec.md)。票据依赖：`01 → {02, 03} → 04`。集成分支：`codex/desktop-check-gestures`；实施基点：`dce1573`。

## 验证边界

仅迁移强度、强度键盘控制、捕获及系统组合四组检查的输入编排。正式产品输入、业务事务、存储格式、原生宿主与有效显示保持既有职责。记录／定向失败 adapter 只能证明输入责任与清理协议；真实 Windows 的输入、焦点、捕获、文件、系统和物理像素另由隔离实机检查证明。

局部清理是主要释放路径；异常检查必须在外层会话恢复前观察实际键鼠状态。会话优先处理剩余输入责任，随后尝试全部场景恢复步骤。真实键鼠、Shell、系统设置及 Explorer 检查始终串行。

## 实施前基线

源码 `dce1573` 的正常 Windows 权限验证通过：34 项 CI 隔离业务检查、43 项清单检查／45 个程序入口的仓库约束、PowerShell 语法、Windows Release Rebuild（0 警告、0 错误）及执行器契约。

首次沙箱执行遇到隔离临时文件的 Move／Replace 权限错误；正常权限复验全部通过。这份失败不作为产品回归结论，也不替代修改后的验收。

原始 `frosted-capture` 通过：主工作区 `.scratch/check-runs/20261018T191010-96e32feb/run.json`，受测包 `.scratch/check-runs/build-e717f776bebb4ddf9539f6f7a62bcaf0/Release/net10.0-windows10.0.19041.0/win-x64/`。受测进程已退出，恢复完成。

## 实施与最终证据

四张票据、父规格及票据计划均已 `resolved`，实施合入集成分支。最终受测代码为 `531b1dc`；后续只提交票据及验收文档，`src/` 与 `tools/` 保持该受测版本。全部 [74 条故事和 11 条轨迹](desktop-check-gestures-coverage.md)已逐条核对。

| 票据 | 验收记录 | 主工作区原始证据归档 | 文件／原始运行数 |
| --- | --- | --- | --- |
| 01 指针手势 | [01 验收](desktop-check-gestures-01.md) | `.scratch/check-runs/desktop-gestures-01-archive/` | 702／3 |
| 02 普通键与组合键 | [02 验收](desktop-check-gestures-02.md) | `.scratch/check-runs/desktop-gestures-02-archive/` | 1742／9 |
| 03 持有与捕获 | [03 验收](desktop-check-gestures-03.md) | `.scratch/check-runs/desktop-gestures-03-archive/` | 3085／13 |
| 04 组合与完整恢复 | [04 验收](desktop-check-gestures-04.md) | `.scratch/check-runs/desktop-gestures-04-archive/` | 2776／9 |
| 审查修复 | [修复验收](desktop-check-gestures-review-fixes.md) | `.scratch/check-runs/desktop-gestures-review-archive/` | 2088／10 |

各归档的 `archive-index.json` 保存原工作树与归档映射、逐文件 SHA256、原进程身份及退出核对。复制前逐份核对原运行对应的 EXE 与完整包摘要，复制后再逐文件核对；原始 `run.json` 保留原路径，通过归档中的相同相对路径查看证据。历史 red 与首轮真实夹具失败均保留，不改写为通过。

五份归档合计 10393 个源文件、44 份原运行记录，另各有一份归档索引。04 首个 red 包曾因相对输出路径落入项目目录，已逐文件搬迁到检查证据目录后核对原包摘要；原运行保持不变，`package-relocations.json` 与 `archive-index.json` 的 `packages` 给出旧位置、源包和稳定归档包的映射。

02 最终四项协议／真实键盘／强度控制／强度均通过，且受测 PDB 的 84 个源码摘要与提交源码一致。03 修正后的真实原生接收方证明局部输入释放不会擅自解除场景捕获；隐藏／销毁目标、合法菜单活跃、异常局部释放和会话优先恢复均通过。03 合入 02 后，完整 CI 与两协议再次通过。详细包、运行 ID、失败原因与硬件限制见各票验收记录。

## 最终同包验收

主工作区 `531b1dc1a28de40cd765fb2935b21e094ac9963a` 的完整 CI 通过：34 项隔离业务检查、49 项清单检查／51 个程序入口的仓库约束、PowerShell 语法、Windows Release Rebuild（0 警告、0 错误）和执行器契约。执行检查点为 `.scratch/check-runs/desktop-gestures-final-ci-531b1dc.json`。

同一完整包的 20 个检查各有独立通过结果：2 项记录协议与 18 项交互检查，包含六项手势套件、四组迁移场景及十项受影响回归。原生失败／保留／OLE、有效显示、背景生命周期、透明像素输入、Explorer、真实系统设置及节能均保留原入口和断言。最终原运行索引见[覆盖表](desktop-check-gestures-coverage.md)；[04 验收](desktop-check-gestures-04.md)保留该票交付时的历史快照。

`.scratch/check-runs/desktop-gestures-final-plan.json` 为 `Passed`；`.scratch/check-runs/desktop-gestures-final-verification.json` 再次核对十五份原运行的提交、零工作区修改、完整包／EXE／清单摘要、每次启动身份及退出码均一致，全部检查进程已退出。二十个检查共二十一次 attempt，按开始／结束时刻核对没有检查执行重叠；其中一次超时和手动恢复不改判为通过。

最终受测 EXE 位于主工作区，不依赖实施工作树：

```text
D:\UserFiles\Desktop\CodexWorkSpace\KageDesktopTool\.scratch\check-runs\build-fc5e6076d20f4896a97ac96f005a561d\Release\net10.0-windows10.0.19041.0\win-x64\KageDesktopTool.exe
EXE SHA256: 80D52E926A4ECF91C5A7D890D73D2A6349BDF89AC83E7F120BA35929320C7B7E
完整包 SHA256: EE4C2F58C68EA115A7460D70D94BE45F9B25CC85EA8767C10CCAF02FF4986F25
清单 SHA256: DE5130F27A68CADD8C597328C12FDA8282DE5EBE5A8E5192B437EF0652617761
ProductVersion: 1.1.3+531b1dc1a28de40cd765fb2935b21e094ac9963a
```

真实组合保留蓝→绿的四向物理采样变化；恢复后 0%／25%／100% 的红通道标准差分别为 127.251／118.207／76.942，满足原有方向及端点差异。真实系统设置与节能记录确认最终透明注册值 1／实际 True、高对比 False、现代节能 0；相关输入均已松开，窗口、桌面、隔离资源及 Explorer 已恢复；新手势会话的精确鼠标恢复已实测。超时旧入口没有记录入口光标，本次手动恢复只维持了恢复开始时的位置，不声称恢复未知入口坐标。

## 失败与等待分工

上轮主根 `a71fd9a` 的 `20261019T210849-e7718ad8` 在应用后立即读取 JSON 时遇共享锁，保留为 `Failed`。输入处理结束不代表异步保存完成；修复在场景等待窗口成功关闭、正式记录发布或可重试错误出现，再读文件或重启，同时补齐展开／折叠的正式状态等待。未增加手势核心延迟、重放输入或削弱材质／像素断言。

旧完整包 `build-89de4209a0ab47849ecc210380904933`、原运行和 `.scratch/check-runs/desktop-gestures-final-plan-a71fd9a-failed.json` 均保留。新包通过完整二十项，未将不同二进制拼接成一次通过。04 的活动会话恢复、真实遮挡／目标失效与联合中断失败轨迹见该票验收记录。

## 独立生产路径问题

最终同包 `20261019T223150-f1121f69` 的 Explorer 恢复 attempt 1 超时。线程快照显示 UI 在未修改的 `DesktopBackdropSource.Release` 等待共享锁，持锁帧线程停在 WinRT 尺寸读取调用；本轮按原范围不修改生产代码。已备份／核验本次夹具，严格核对进程身份后仅结束该隔离检查，恢复原“此电脑”、临时目录及专属快捷方式，保留原 NeedsAttention／-1 与 `manual-recovery.json`。attempt 2 为独立新夹具且通过，随后真实设置和节能通过。

问题已[独立记录为 needs-triage](../../.scratch/desktop-backdrop-capture-lock/issues/01-explorer-recovery-stall.md)；重试通过不是该时序问题已修复的证据。诊断仅保留在本地忽略目录，生产捕获源码与本次实施基点一致。

## 适用范围与审查

实际环境为 Windows NT 10.0.26300、单屏 2560×1600／工作区 2560×1528、150%。未实测其他硬件、多显示器、混合 DPI、其他 Windows／显卡组合或外部并发物理输入。真实节能覆盖 STANDARD 的 0→1→0，HIGH 未实际触发；Explorer 本次自然恢复走有效前景保留分支，未自然触发失效前景重建，未用定向销毁冒充该自然分支的实测。

固定审查基点为 `dce15732c9bf2e75dcb0f54e5fe81ca8fe1d89d0`。初审 Standards 两项与 Spec 一项均已实现修复，见[原报告及独立复核](desktop-check-gestures-review.md)和[修复验收](desktop-check-gestures-review-fixes.md)。两名代理分别对修复范围 `76af3f8…5a49fc7` 独立只读复核；Standards 原项关闭 2、未解决 0，Spec 原项关闭 1、未解决 0，均未发现新增问题。复核未额外运行输入或测试。

## 归档与工作树清理

2026-10-19：清理前再次逐文件比较五个工作树与主工作区归档，10393 个文件全部匹配；44 份原运行记录对应的 25 个完整受测包摘要与原记录一致，原检查进程均已退出。逐个确认工作树干净、分支完整合入及归档索引未变后，已移除 `gestures-01`、`gestures-02`、`gestures-03`、`gestures-04`、`gestures-review` 五个临时工作树及对应临时分支，保留集成分支。

清理记录 `.scratch/check-runs/desktop-gestures-cleanup-verification.json` 为 `Complete`。Git 列表仅剩主工作区，五个目录均不存在；最终主工作区 EXE 与完整包摘要再次核对一致，`src/` 和 `tools/` 与受测提交 `531b1dc` 相同，真实进程视图中无遗留检查进程。首次 Git 移除 01 遇到 261 字符文件路径后中断，重新核对指定残留目录及无重解析点后用原生 PowerShell 清理；其余 Git 移除仅对本次命令启用长路径选项。未更改系统或全局 Git 配置，原始证据和失败记录均保留在主工作区。
