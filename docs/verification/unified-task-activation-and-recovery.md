# 统一任务激活、安全退出与恢复

2026-11-25 在 `codex/folder-desktop-upgrade-integration` 完成第 14 号工单的工程实现和本机 Windows 检查。锁屏／解锁与用户验收待完成，统一任务阶段保持开放。[工单](../../.scratch/folder-desktop-upgrade-implementation/issues/14-unified-task-activation-and-recovery.md)

## 冻结包与环境

- 基点 `bbd7691`，激活、退出与恢复实现在 `112d896`，空任务冷启动状态缩略图在 `bb7f136`。冻结源码 `bb7f1362c72866af94f6fc64bb2f92274f806e55`。构建与正式检查入口的工作区均干净。[检查包清单](../../.scratch/manual-review/unified-task-14-bb7f136/manual-review.json)
- Windows 11 build `26300.9974`，交互会话 12，单物理屏 2560×1600，工作区 2560×1528，真实 150%（144 DPI）。[环境记录](../../.scratch/check-runs/20261125T223620-a670d684/unified-task-activation-exit/1/environment.json)
- 完整包 SHA-256 为 `762BA6E103367AE0429B177C5F6C08F0EF030A6B7A198F689E9F6EE7A8BC50DB`，EXE 为 `089F7FB409BB3E7648ED599DB83C6BF1C9C6D9720D40954FDA0831C1E5656B77`。主 DLL 为 `1388CA0ED22FEEE9DC871D585F32567E49664B696D3ED55D3045D09FF9B3E5F7`，业务 DLL 为 `71BF77EAD1AAA0FBB010C8A7E219F8BD6DA0716EFA6FD99632C059A25250577B`，检查清单为 `838EC4209161CEF87EB08D0E75D1ED5AE006D6FED3C04D6A98E5B9918380DAB8`。Windows App SDK 的 PRI、图标资源及其他文件逐一核验。[最终审计](../../.scratch/check-runs/unified-task-14-bb7f136-final-audit.json)

```powershell
./tools/windows/verify-ci.ps1
dotnet run --project tests/Kage.Workspace.Checks -c Release
./tools/windows/prepare-manual-review.ps1 -OutputDirectory .scratch/manual-review/unified-task-14-bb7f136 -UnifiedTaskStage
./verify-release.ps1 -PackageDirectory .scratch/manual-review/unified-task-14-bb7f136 -OnlyCheck <下表入口>
```

完整 CI 通过 77 项隔离业务检查、101 项检查清单与 72 个入口核对、零警告零错误的 Windows 构建及执行器、恢复和归档契约。完整业务检查 123 项通过。[CI 日志](../../.scratch/check-runs/unified-task-14-bb7f136-ci.log) · [完整业务日志](../../.scratch/check-runs/unified-task-14-bb7f136-business.log)

## 本机实测

| 入口 | 观察结果与记录 |
| --- | --- |
| `unified-task-activation-exit` | 点击实际 Win+Tab 卡片时，空任务回到桌面，打开的设置优先于最近面板，样式模态获得前景，最近便签与 Folder 各自获得输入。Folder 的前景和键盘焦点均为原 HWND，折叠不变。便签光标、布局和输入保留。独占便签文件时，点击实际关闭按钮保留输入与样式草稿。解除占用后显示退出确认，实点「否」保留草稿。关闭样式后再次从 Win+Tab 关闭，保存便签、退出整个工具并移除任务栏入口。[运行记录](../../.scratch/check-runs/20261125T223620-a670d684/run.json) · [Folder 焦点](../../.scratch/check-runs/20261125T223620-a670d684/unified-task-activation-exit/1/02b-Folder激活后.json) |
| `unified-task-entry` | 零面板、设置、设置原生提示、样式及原生调色盘在各次 Win+Tab、Alt+Tab 采集均只有一个卡片。关闭设置或选择器保留统一任务。向代表提交关闭消息时，待处理的 Folder 删除对话框保留，未关闭程序。[运行记录](../../.scratch/check-runs/20261125T223551-8d367468/run.json) · [两次冷启动截图](../../.scratch/check-runs/unified-task-14-bb7f136-empty-alt-tab.png) |
| `unified-task-previews` | 普通与毛玻璃 Folder 同实际便签组合，打开原生文件选择器时切换预览，关闭后恢复组合。分开查看 Win+Tab、Alt+Tab、任务栏缩略图和 Peek。便签切换、收纳、隐藏 Folder 及删除后，取样画面已更新。无合法位置时显示图标与状态。取样仅代表记录的早期和稳定帧。[运行记录](../../.scratch/check-runs/20261125T223708-f65836e6/run.json) · [任务栏与 Peek 汇总](../../.scratch/check-runs/20261125T223708-f65836e6/unified-task-previews/1/contact-cache.png) |
| `unified-task-desktops` | 新建第二桌面时，默认固定的同一个代表仍可见。取消固定后范围选择保存，运行时未抢回。删除隔离桌面后回到原桌面并保留应用。[运行记录](../../.scratch/check-runs/20261125T223835-1379f819/run.json) |
| `unified-task-modal-desktops` | 固定时激活现有样式模态，桌面 GUID 不变。取消固定并移动任务后，远端模态阻塞设置入口并提示。当前范围下，隔离桌面无法选中远端任务。全部范围下，实际 Alt+Tab 只有一个 Kage 卡片，显式选中后由 Shell 切到远端，并交给原模态窗口。应用侧没有调用桌面切换或移动 API。验收临时修改的两项范围恢复为原缺失状态，隔离桌面已移除。[运行记录](../../.scratch/check-runs/20261125T223852-599d820a/run.json) · [当前／全部范围截图](../../.scratch/check-runs/20261125T223852-599d820a/unified-task-modal-desktops/1/contact-scope.png) |
| `unified-task-recovery` | Explorer 暂不可用期间保留记录和托盘意图。恢复后复用同一个代表 HWND，沿用 Shell 固定状态，保留 Folder 会话隐藏和便签收纳。原进程退出后，由同一完整包启动子进程，Folder 全体显示，便签保留已保存的正文和收纳状态，Folder 字节与样式保留。检查同时取得托盘、Win+Tab 和 Alt+Tab 的现场证据。[运行记录](../../.scratch/check-runs/20261125T223917-cc7c7ca5/run.json) · [Explorer 恢复清单](../../.scratch/check-runs/20261125T223917-cc7c7ca5/unified-task-recovery/1/explorer/recovery.json) · [重启子进程身份](../../.scratch/check-runs/20261125T223917-cc7c7ca5/unified-task-recovery/1/restart-process.json) |
| `display-dpi`、`frosted-dpi` | 普通与毛玻璃实际窗口的目标、HWND 和 WPF DPI 均为 144。向真实控制窗口投递显示通知后，核对了拖动取消、原生度量更新、头部物理命中、拖动保存和缩放。额外 125%／200% 测试使用注入度量。[普通运行](../../.scratch/check-runs/20261125T224943-3bfb6aa3/run.json) · [毛玻璃运行](../../.scratch/check-runs/20261125T224951-286c7ba6/run.json) |
| `move-progress`、`root-migration` | 同包补查文件移动结果和迁移保护的独立实际窗口。统一关闭的忙碌窗口覆盖 Folder 操作对话框，迁移或文件移动中再次点任务视图关闭仍需结合人工验收逐项确认。[文件移动](../../.scratch/check-runs/20261125T224119-1847756f/run.json) · [根目录迁移](../../.scratch/check-runs/20261125T224129-6b394eca/run.json) |

统一任务的取证入口保留 `NeedsReview`、退出码 2 和 `gatePassed=false`。表中的结论依据实际图像、窗口记录和恢复复核。最终审计关联每次命令、PID、进程启动时刻及完整包摘要，并核对原虚拟桌面、范围值、Explorer 遮挡窗、隔离临时目录和重启子进程。[最终审计](../../.scratch/check-runs/unified-task-14-bb7f136-final-audit.json)

## 失败记录与复测

- 早期候选分别发现卡片定位容差、原生确认框识别、Shell 直接激活最近辅助窗、原生 Folder 指针跟踪问题。最后一次旧候选已完成产品退出，检查器的鼠标手势恢复发生竞争，原进程退出、夹具清除和按键松开随后独立核对，遗留任务视图已关闭。该次入口光标无记录。冻结包重新采集入口光标并完成独立流程。[旧运行](../../.scratch/check-runs/20261125T221926-706f38be/run.json) · [Shell 手工恢复](../../.scratch/check-runs/20261125T221926-706f38be/unified-task-activation-exit/1/manual-shell-restoration.json)
- `112d896` 两次冷启动的 Alt+Tab 空任务画面为黑图。`bb7f136` 在已无可见自有内容时预置安全状态图，两个独立冷启动采样显示图标与状态。其间一次调色盘输入被其他应用窗口遮挡且在按下前停止，恢复完成后同包独立重试通过。[旧画面](../../.scratch/check-runs/unified-task-14-empty-alt-tab.png) · [遮挡失败](../../.scratch/check-runs/20261125T223521-0278161a/run.json)
- 普通与毛玻璃 DPI 检查原先在显示通知后的物理命中处停止。第 13 号冻结包在同一会话复现。诊断确认真实落点被 Explorer 的「此电脑」窗口遮挡，仍未在该处发送拖动。临时最小化已核对的单个窗口后，同一最终包的普通、毛玻璃检查均通过。窗口随后恢复到同一矩形。诊断代码已移除，原始失败保留。[基线对照](../../.scratch/check-runs/20261125T224102-55200220/run.json) · [命中诊断](../../.scratch/check-runs/20261125T224440-79927ec5/run.json) · [窗口恢复记录](../../.scratch/check-runs/unified-task-14-dpi-window-recovery.json)

## 双轴代码审查

- 规范轴的四项问题分别涉及任务卡片实时核对、UI 内恢复、真实退出确认输入、受限 PID 的证据。实现复核实时角标并用真实鼠标选择确认项，恢复等待最后一个手势结束并只执行一次。受限 PID 依照同一尝试的人工恢复记录逐项匹配身份。副作用方法也已改为明确的取消请求命名。
- 规格轴的四项问题分别涉及改名失败保留、取消固定与 Explorer 竞态、远端模态提示和正式范围验证。失败改名保留窗口及输入，Explorer 复用 HWND 并沿用 Shell 选择，当前与远端阻塞采用即时托盘反馈。正式范围、远端模态、例外切换和恢复均已实际运行。

## 人工交接

从托盘正常退出现有 Kage 实例后，双击阶段启动器。使用隔离便签和测试 Folder，在 Win+Tab 核对激活、返回样式草稿与确认放弃退出。可在隔离的「迁移目标」目录复查文件移动或迁移期间的关闭保护。检查结束从阶段托盘正常退出，检查数据位于包清单记录的隔离状态目录。[打开统一任务阶段检查](../../.scratch/manual-review/unified-task-14-bb7f136/打开统一任务阶段检查.cmd) · [包内恢复说明](../../.scratch/manual-review/unified-task-14-bb7f136/人工检查说明.txt)

锁屏／解锁需要用户在场。物理多屏、负坐标、混合 DPI、其他实际缩放比例、显示器断开重接、其他 Windows build 与 GPU 尚未验证。当前范围和全部桌面的测试在核对后恢复系统选项，应用沿用 Windows 的固定选择。用户确认与待补场景完成后才更新此阶段的验收状态。
