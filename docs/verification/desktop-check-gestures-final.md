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

01–03 已合入集成分支，当前提交 `0dd6079`；04 组合迁移与完整矩阵仍在实施。本文当前不表示整份规格已完成。

| 票据 | 验收记录 | 主工作区原始证据归档 | 文件／原始运行数 |
| --- | --- | --- | --- |
| 01 指针手势 | [01 验收](desktop-check-gestures-01.md) | `.scratch/check-runs/desktop-gestures-01-archive/` | 702／3 |
| 02 普通键与组合键 | [02 验收](desktop-check-gestures-02.md) | `.scratch/check-runs/desktop-gestures-02-archive/` | 1742／9 |
| 03 持有与捕获 | [03 验收](desktop-check-gestures-03.md) | `.scratch/check-runs/desktop-gestures-03-archive/` | 3085／13 |

各归档的 `archive-index.json` 保存原工作树与归档映射、逐文件 SHA256、原进程身份及退出核对。复制前逐份核对原运行对应的 EXE 与完整包摘要，复制后再逐文件核对；原始 `run.json` 保留原路径，通过归档中的相同相对路径查看证据。历史 red 与首轮真实夹具失败均保留，不改写为通过。

02 最终四项协议／真实键盘／强度控制／强度均通过，且受测 PDB 的 84 个源码摘要与提交源码一致。03 修正后的真实原生接收方证明局部输入释放不会擅自解除场景捕获；隐藏／销毁目标、合法菜单活跃、异常局部释放和会话优先恢复均通过。03 合入 02 后，完整 CI 与两协议再次通过。详细包、运行 ID、失败原因与硬件限制见各票验收记录。
