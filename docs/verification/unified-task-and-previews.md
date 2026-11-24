# 统一任务与组合预览验证

2026-11-24 完成第 13 号工单的常驻入口、窗口归属、组合预览和缓存工程检查。实际窗口使用正式 Runtime、Folder 桌面宿主、便签布局和对话框。检查数据、快捷方式、真实 Shell 截图和诊断均在隔离范围内。

## 环境和冻结包

- Windows 11 build `26300.9974`，会话 11，单物理屏 2560×1600，真实 150%，工作区 2560×1528。
- 源码 `deeaeaa672ad474e5e640e3b9d36603a238c3f1e`，构建及运行时工作区干净。[逐文件包清单](../../.scratch/manual-review/unified-task-13-deeaeaa/manual-review.json) · [隔离阶段启动器](../../.scratch/manual-review/unified-task-13-deeaeaa/打开统一任务阶段检查.cmd)
- 完整包 SHA-256 为 `942737BA25E8F7B39D29C7AA88FC590CF1434290DE89AD2C2A3A462DDB8E8CB4`。EXE 为 `B47486BE42DFC3BCA850AF6758EF318891608C9FDBA3B1B1B4332C194F5E4853`，主 DLL 为 `ACD88C01C5C2D77D66751860B69A4DCC2728844973A055655660E32E73ED5171`，检查清单为 `2127FCDF3024232119ED706C23C6C8933A25589A5DABCD437643F5BF8DF3BD0B`。业务 DLL、Windows App SDK 的 PRI、应用图标和构建身份摘要一并记录。[最终审计](../../.scratch/check-runs/unified-task-13-final-audit.json)

```powershell
./tools/windows/verify-ci.ps1
./tools/windows/prepare-manual-review.ps1 -OutputDirectory .scratch/manual-review/unified-task-13-deeaeaa -UnifiedTaskStage
./verify-release.ps1 -PackageDirectory .scratch/manual-review/unified-task-13-deeaeaa -OnlyCheck unified-task-entry -TimeoutSeconds 240
./verify-release.ps1 -PackageDirectory .scratch/manual-review/unified-task-13-deeaeaa -OnlyCheck unified-task-previews -TimeoutSeconds 240
```

最终完整 CI 通过 76 项业务检查、检查清单的 96 项检查和 72 个入口核对、零警告零错误的 Windows 构建以及执行器和恢复契约。[CI 日志](../../.scratch/check-runs/unified-task-13-deeaeaa-ci.log)

## 真实 Shell 检查

| 检查点 | 运行身份 | 目视和窗口证据 |
| --- | --- | --- |
| 常驻入口和所有权 | PID `36604`，启动 `2026-11-24T12:52:35.7934129Z` | 零窗口、设置、设置原生确认、模态样式和原生调色盘的 Win+Tab 与 Alt+Tab 每个画面均只有一个 KageDesktopTool 卡片。零窗口同时有一个普通任务栏按钮和图标状态图。原生提示与调色盘属于对应工具窗，关闭后工具窗和代表仍在。关闭设置保留代表。 [运行记录](../../.scratch/check-runs/20261124T205235-eed26ebf/run.json) · [两种切换界面汇总](../../.scratch/check-runs/20261124T205235-eed26ebf/unified-task-entry/1/contact.png) |
| 正式组合与缓存 | PID `27884`，启动 `2026-11-24T12:53:04.7969075Z` | Win+Tab 和 Alt+Tab 显示普通 Folder、毛玻璃 Folder 和实际便签的组合。便签文件选择器显示时预览切到该窗口，关闭后恢复组合。每个场景均为一个统一任务。 [运行记录](../../.scratch/check-runs/20261124T205304-284e7024/run.json) · [两种切换界面汇总](../../.scratch/check-runs/20261124T205304-284e7024/unified-task-previews/1/contact-switchers.png) |

任务栏缩略图与 Peek 分别看右下原生卡片和左上现场大图。每次先打开含旧内容的预览，在原生缩略图仍打开时变更，随后取约 200 ms 和约 600 ms 的两帧。便签编辑区从 `8852` 换为 `7741)，收纳后正文消失且 Folder 仍在，隐藏后只剩书签，删除后紫色毛玻璃 Folder 消失且普通 Folder 保留。随后在 Win+Tab 与 Alt+Tab 的早期和稳定采样复核对应结果。采样时间从各检查步骤完成后起算，画面校验覆盖所记录帧。[任务栏缩略图汇总](../../.scratch/check-runs/20261124T205304-284e7024/unified-task-previews/1/contact-taskbar.png) · [Peek 汇总](../../.scratch/check-runs/20261124T205304-284e7024/unified-task-previews/1/contact-peek.png) · [便签切换的放大图](../../.scratch/check-runs/20261124T205304-284e7024/unified-task-previews/1/contact-switch.png)

空间不足用隔离工作区的 12×12 像素布局区域复现。实际物理屏、DPI 和 Windows 显示设置保持原值。Folder、正文和书签均无合法位置时，任务栏与 Peek 保留带图标的状态画面，结束时重新载入实际工作区尺寸。退出后独立读取真实任务栏，Kage 按钮计数为零。托盘入口沿用原运行时实现。[退出后的任务栏](../../.scratch/check-runs/unified-task-13-taskbar-after-exit.json)

组合使用可见工具窗口的物理坐标与虚拟屏幕比例，背景为中性色。毛玻璃预览重绘工具着色和前景，原生对话框使用本进程窗口自身重绘。应用持有的位图只在内存中生成和提交。Shell 失败时尝试状态图，报告通用状态并重试失效。

## 失败记录、审查与恢复

- `e9da8c9` 的首次真实检查在折叠调色区中准备输入失败。修复后，`e98ace2` 的独立检查提前绑定了尚未加载的控件视觉源，手势在按下前拒绝。两次原始记录均为退出码 1，均完成恢复。[首次失败](../../.scratch/check-runs/20261124T203716-f2403b33/run.json) · [第二次失败](../../.scratch/check-runs/20261124T204258-9af3a573/run.json)
- `1a12a35` 等待控件视觉源就绪后，在同包完成窗口归属及组合取证。最终包补齐便签切换、独立收纳与隐藏、可见时删除以及悬停着的缓存变更。所有完成取证的入口保留原 `NeedsReview`、退出码 2 和 `gatePassed=false`。本文件记录逐图核验结论。[中间组合运行](../../.scratch/check-runs/20261124T204704-cc0d50c4/run.json)
- 双轴审查发现并修复迁移窗随设置被关闭、DWM 错误后的失效重试，以及原生输入与 Shell 恢复问题。根目录迁移窗直接归代表，保留独立取消生命周期。输入检查在发送前验证目标，恢复后独立核对窗口、进程和夹具。
- 最终审计确认六个隔离 PID 都已退出，输入责任清零，窗口关闭，临时夹具已删除，无残留 Kage 进程。测试使用隔离状态和快捷方式，两个最终入口均保持系统设置与 Explorer 进程。[最终审计](../../.scratch/check-runs/unified-task-13-final-audit.json)

## 交给第 14 号工单

以冻结包身份和两个实测检查点作为统一任务接入基线。第 14 号工单继续完成激活顺序、任务关闭的安全退出、虚拟桌面范围和用户覆盖、Explorer／锁屏／重启恢复，以及统一任务阶段的用户检查。日常入口沿用已有便签阶段约束。[第 14 号工单](../../.scratch/folder-desktop-upgrade-implementation/issues/14-unified-task-activation-and-recovery.md)

本机缺少物理多屏、负坐标屏幕、混合 DPI 和拔插设备组合。其他真实 DPI、Windows 构建及 GPU 尚待验证。本轮没有操作用户固定／取消固定、切换全局任务范围或制造 DWM 服务故障。隔离空间不足场景覆盖业务布局变化，实际显示器拓扑变化的组合证据留给后续阶段。
