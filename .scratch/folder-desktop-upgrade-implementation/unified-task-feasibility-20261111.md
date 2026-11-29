# 02：统一任务真实 Windows 可行性检查点

状态：历史检查点。2026-11-12 曾取得[合同阻断证据](unified-task-feasibility-20261112-no-go.md)；2026-11-13 用户确认有限例外并完成新同包复验，当前以[最终验收结论](unified-task-feasibility-20261113.md)为准。旧运行不改判；不是产品统一任务接入，也不是实际便签及全部工具窗口的最终验收。

## 范围与前置

用户在工作区勾选 01 最后的阶段检查，并明确指定实施 [02](issues/02-verify-unified-task-feasibility.md)。按此认领 02，保留 01 的原未提交修改及已有通过记录，不重跑 01。当前集成分支为 `codex/folder-desktop-upgrade-integration`，起始提交 `e82e3b7163d4ab06300b0c58ec072f7fa6fc017b`。

候选只由检查参数启动：真实 `Runtime` 与隔离 `IDesktopWorkspace` 承载 Folder；单独的原生 WPF 代表窗口提供组合预览；真实设置／样式窗口和原生选择器试验 owner 归属；便签固定／收纳和保存是原生候选，未接入日常使用。正式运行路径没有新增统一任务或便签功能。

遵循 [统一任务最终合同](../folder-desktop-upgrade/issues/17-decide-task-view-grouping.md#answer)与[研究矩阵](../folder-desktop-upgrade/research/task-view-feasibility.md)。不能从进程数、任务栏分组、窗口样式或 DWM 返回值推断现代 Shell 结果。

## 环境与证据语义

本机 Windows build `26300.9711`，系统显示版本 `26H2`；物理屏幕 2560×1600，工作区 2560×1528，真实 150%。多屏、混合 DPI、其他真实 DPI／Windows build／GPU 未测。

每次运行由 `verify-release.ps1` 串行取得会话 mutex，记录完整包、清单、EXE、提交、工作区差异、PID、启动时刻、命令与独立证据目录。包位于主工作区 `.scratch/manual-review/unified-task-ticket02-candidateNN-20261111/`，逐文件摘要见各包 `manual-review.json`。EXE 是 apphost，多个候选的 EXE 摘要可以相同；不能据此混用不同 DLL／资源／清单。

诊断入口采集完成返回 **2**，意为等待画面复核，执行器会保留 `Failed`／`NeedsAttention`，**不能解释为整票通过**。`result.json` 等显式保留 `gatePassed=false`。真实任务视图的 UIA 树未必提供任务卡片，JSON 仅为可访问元素；实际数量须以本次物理画面独立复核，不用自建 Alt+Tab 枚举算法冒充 Shell。

## 已取得的局部观测

下表是各自完整包的局部观测，不能拼接成最终同包全矩阵通过。

| 运行 | 候选 | 观测与边界 |
| --- | --- | --- |
| [224604-9e19d934](../check-runs/20261111T224604-9e19d934/run.json) | 01 | 0／1／多个普通 Folder 的 Win+Tab／Alt+Tab 取证；毛玻璃夹具接入断言失败，已恢复，不判为产品毛玻璃失败 |
| [224822-0f5bc182](../check-runs/20261111T224822-0f5bc182/run.json) | 02 | 普通／毛玻璃、空状态和真实设置保持单入口；早期组合裁剪不完整，不能当作最终组合预览通过 |
| [225557-14433a5d](../check-runs/20261111T225557-14433a5d/run.json) | 04 | 真实创建第二桌面，内部 Shell 窗口固定后在第二桌面观察到一个入口，取消固定不自动抢回；已恢复原桌面集合。尚未覆盖两种全局范围及用户移动矩阵 |
| [225901-ae980626](../check-runs/20261111T225901-ae980626/run.json) | 04 | 实际 Win+Tab 中可同时看到两个普通／毛玻璃 Folder 的组合；隐藏后改为空状态。仍不是实际全体显隐功能验收 |
| [230725-6b9e0ad0](../check-runs/20261111T230725-6b9e0ad0/run.json) | 06 | 真实 Win+Tab 关闭送达代表的 `WM_SYSCOMMAND/SC_CLOSE`，但模态期间 WPF `Closing` 未触发；候选须在原生消息入口协调退出 |
| [232105-6cce0cbf](../check-runs/20261111T232105-6cce0cbf/run.json) | 10 | 真实便签固定／收纳候选、实际样式、原生颜色／文件选择器与提示完成采集；已复核代表名称和单入口。实际任务卡片激活返回最上层可交互样式模态，owner 仍被禁用 |
| [233619-89208adf](../check-runs/20261111T233619-89208adf/run.json) | 11 | 真实文件占用保存失败保留旧内容与程序；草稿“返回”保留输入；明确放弃后保存候选文字并正常关闭。各分支一次，恢复清单无待释放输入或可见夹具；实际便签业务仍未接入 |

后续候选组合预览重绘工具前景及中性着色，不携带毛玻璃背景采样，以免混入后方应用或桌面图标。双角标只用于隔离实验，依据真实屏幕确定本候选卡片，定位有歧义时拒绝点击其他应用。

## 原失败与恢复

- [225257-407d0e15](../check-runs/20261111T225257-407d0e15/run.json)：临时工具窗口返回空桌面 GUID，桌面已创建却不能由该查询识别。未用快捷键猜测删除目标。核对原进程退出后，按原集合与唯一新增 GUID 还原；[独立恢复记录](../check-runs/20261111T225257-407d0e15/unified-task-desktop-probe/1/manual-recovery.json)及恢复源码保留。改为只读真实桌面身份，并按 GUID 校验边界恢复。
- 05／07／08 的颜色输入准备失败：Alt+Tab 采样选中其他应用后遮挡样式。不得当成选择器不可行。10 号候选改为实际选择本候选任务卡片，核对前景 HWND 后再发送真实输入，随后完成原生模态采集。
- [232227-d824e4b1](../check-runs/20261111T232227-d824e4b1/run.json)：草稿返回取证超时。核对 PID／启动时刻／EXE／代表 HWND 后，仅以 `WM_QUIT` 正常结束隔离消息循环，未强杀其他进程。输入与窗口恢复已核对；残留夹具逐文件复制并核对 SHA256 后移除临时目录，[独立恢复记录与保留数据](../check-runs/20261111T232227-d824e4b1/unified-task-close-probe/1/manual-recovery.json)保留。11 号候选改为明确点击确认窗口按钮，独立复测完成三个关闭分支。原超时不改判。

## 尚未闭合的门槛

- 任务栏缩略图／Peek：屏外、透明代表的悬停未取得预览。已核对 `EnableAeroPeek=1`，没有改变全局设置；仍在用实际光标／命中与其他应用悬停、初始最小化代表对照查归属。没有以 API 成功或任务栏一个按钮写为通过。
- 两种系统当前／全部桌面范围、移动任务、取消固定后跨桌面、桌面增删及其他桌面的模态保护尚需完整同包核对。当前内部 COM 固定仅是本机试验结果，没有公开 Windows 兼容性合同。
- Explorer 重建、托盘实际可见、新进程读取相同隔离数据的检查已接入，尚待执行与复核；真实锁屏／解锁尚未执行。
- 最终同包覆盖、完整 CI、双轴代码审查和本次全部进程／系统／输入恢复审计尚需收尾。03–14、16 保持阻塞；不因调查或候选代码完成关闭为可行。

## 复跑入口

```powershell
./verify-release.ps1 -PackageDirectory <确切完整包> -OnlyCheck unified-task-probe
./verify-release.ps1 -PackageDirectory <同一完整包> -OnlyCheck unified-task-dialog-probe
./verify-release.ps1 -PackageDirectory <同一完整包> -OnlyCheck unified-task-close-probe
./verify-release.ps1 -PackageDirectory <同一完整包> -OnlyCheck unified-task-desktop-probe
./verify-release.ps1 -PackageDirectory <同一完整包> -OnlyCheck unified-task-peek-probe
./verify-release.ps1 -PackageDirectory <同一完整包> -OnlyCheck unified-task-transparent-probe
./verify-release.ps1 -PackageDirectory <同一完整包> -OnlyCheck unified-task-minimized-probe
./verify-release.ps1 -PackageDirectory <同一完整包> -OnlyCheck unified-task-recovery-probe
```

恢复状态未知时先读原 `run.json`、`recovery.json`／`manual-recovery.json` 并核对原生进程身份，不继续输入或清理。诊断返回 2 只表示取证结束；须逐项复核，不能直接把整组运行视为验收通过。

## 原生事实来源

- [DwmSetIconicThumbnail](https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/nf-dwmapi-dwmseticonicthumbnail)：公开缩略图 API 和资源生命周期；未承诺本机现代 Shell 的全部表现。
- [IVirtualDesktopManager](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nn-shobjidl_core-ivirtualdesktopmanager)：公开查询／移动接口，不包含全桌面固定。
- [Microsoft TypeAgent 的 WindowsVirtualDesktopService](https://github.com/microsoft/TypeAgent/blob/main/dotnet/autoShell/Services/WindowsVirtualDesktopService.cs)：本次内部 Shell 候选核对的接口来源；这是源代码参考，**不是 Windows 的公开稳定性保证**。
