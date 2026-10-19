# Explorer 恢复时背景捕获锁等待导致界面检查停滞

Status: needs-triage
Type: bug
日期：2026-10-19

## 范围

在真实输入检查手势规格的受影响回归中发现。生产 `DesktopBackdropSource.cs` 与实施基点 `dce1573` 完全相同，本轮不修改产品代码；按原规格“其他新发现产品问题先单独记录再决定”独立留待评估。不能仅据本次时间相关性判断是手势重构引入。

## 已观察现象与命令

主工作区代码 `531b1dc1a28de40cd765fb2935b21e094ac9963a`，完整包 `.scratch/check-runs/build-fc5e6076d20f4896a97ac96f005a561d/Release/net10.0-windows10.0.19041.0/win-x64/`：

```powershell
./verify-release.ps1 -PackageDirectory <上述完整包> -OnlyCheck frosted-desktop-recovery
```

原运行 `20261019T223150-f1121f69`，attempt 1；PID 21412，启动 `2026-10-19T14:31:50.5635609Z`。日志停在杀掉旧 Explorer 后的恢复阶段，执行器 300 秒超时，保留进程且没有启动后续系统检查。新 Explorer PID 4892 已存在。原窗口仍能处理 WM_NULL，未见模态对话框，相关鼠标／修饰键均松开；该响应不能证明 WPF 队列或产品恢复已完成。

## 线程快照的事实

- UI 线程 `0x2d28` 在 `DesktopBackdropSource.Release` 的 `Monitor.Enter` 等待；上层依次是 `FrostedBackdrop.Dispose`、`NativeFolderHost.ReleaseBackdrop/Attach`、`FolderDisplay.Refresh`、`Runtime.RefreshDesktopSessionAsync`、`DesktopRecoveryChecks` 第 138 行。
- `syncblk` 确认对象 `0000024640ee5fa0` 由帧线程 `0x5d88` 持有。
- 持锁帧线程停在 `DesktopBackdropSource.FrameArrived` 中签名含 `Windows.Graphics.SizeInt32*` 的原生调用。可定位尺寸读取路径，但未证明 WinRT 内部具体等待原因，不把它直接归因于某个属性或驱动。
- 本次未建立可稳定复现的最小生产回归，不以碰巧通过的后续重试证明该问题已修复。

## 证据与恢复

原证据目录 `.scratch/check-runs/20261019T223150-f1121f69/frosted-desktop-recovery/1/`：`debug-r31f-21412.dmp`、`debug-r31f-stacks.txt`、`debug-r31f-locks-and-state.txt`、`debug-r31f-liveness.json`、`debug-r31f-current.png`。诊断仅使用本次已核对 PID／启动时刻／EXE 的隔离进程，未转储其他应用。

Microsoft `dotnet-dump` 10.0.750501 从仓库唯一 nuget.org 源安装到忽略目录，经 Microsoft 作者及 NuGet.org 仓库签名验证；工具命令依据 [Microsoft 官方说明](https://learn.microsoft.com/en/dotnet/core/diagnostics/dotnet-dump)。快照及工具仅保留本地，不进入 Git。

从原检查闭包的已知字段找回夹具、专属保留快捷方式及原“此电脑”位置。先逐文件备份／核对，随后只结束已确认身份的 PID 21412，恢复原 Explorer 位置、删除已备份且严格限定的临时目录及该检查快捷方式，维持恢复开始时的光标位置。`manual-recovery.json` 记录完成；原入口未记录精确入口光标，本次不声称恢复到了未知入口坐标。

原 attempt 保持 `NeedsAttention`，观测到的强制退出码 `-1` 及手动恢复指针另行补录，原文件保存在 `run-before-manual-recovery.json`。独立重试通过只能证明其新一次结果，不能把本次超时改判为通过。

## 后续评估

需要另行批准产品修复范围及真实捕获／Explorer 故障 seam。重点确认共享锁与原生调用的阻塞关系、帧和位图的所有权、最终释放及重建；不得用跳过释放、屏蔽失败或对象存活替代动态像素／输入／资源恢复验证。本轮没有施加生产修复或额外压力循环。
