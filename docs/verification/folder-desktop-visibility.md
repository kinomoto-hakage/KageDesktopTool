# 桌面空白双击与全体显隐验收

工单 07 覆盖故事 100–117。2026-11-20 用户确认人工检查完成，Folder 显隐阶段验收通过，工单已关闭。

## 完整检查包

- 候选源码为 `1d2c695f750b127f954df00178d825ca579fc047`，以 06 号工单验收提交 `7f87b1c` 为实施基点。打包及执行检查时工作区干净。
- 本机为 Windows 11 26H2、构建 26300.9974、用户会话 7。实测单屏 2560×1600、工作区 2560×1528，Folder 窗口为 144 DPI（150%）。
- [完整检查包 EXE](../../.scratch/manual-review/visibility-07-delivery/KageDesktopTool.exe) 的 SHA256 为 `2D346986542EAAF73F35A4527A23A7BD1DE8538D91449E1553D4ABC49874B275`。保留同目录全部文件。[包内清单](../../.scratch/manual-review/visibility-07-delivery/manual-review.json)记录 806 个文件的摘要。含清单的 807 个文件的完整包 SHA256 为 `F75822ED060A313E299E31EB85BA4ECCF50FA6F3888393627DF1A0654C334472`。[同包审计](../../.scratch/check-runs/visibility-07-final-audit.json)列出 DLL、资源、检查清单、受测命令和进程身份。

## 验证结果

| 检查 | 已确认 |
| --- | --- |
| [完整业务检查](../../.scratch/check-runs/ticket07-business.txt) | 103 项通过，覆盖旧配置默认开关、保存失败、零 Folder、布局忙碌、重复请求、显示环境修复和会话重启。同一工作区业务实现延续至最终候选。 |
| [最终候选 CI](../../.scratch/check-runs/ticket07-ci-final.txt) | 57 项隔离业务检查、仓库约束、Windows 构建和执行器／恢复契约通过。编译为零错误、零警告。 |
| [`desktop-visibility`](../../.scratch/check-runs/20261120T205118-828ffaf5/desktop-visibility/1/显隐检查.txt) | 真实 Explorer 空白处的两次鼠标输入，验证超时、修饰键、框选及普通应用输入。普通与毛玻璃 Folder 头身同时隐藏，原区域可命中 Explorer；托盘恢复时保留其他应用前台，内容、选择、滚动和正式布局保留。实际点击设置、托盘与新建入口，检验样式草稿和移动保护、取消新建、成功新建、设置保存失败及部分窗口失败后的回退。 |
| [`desktop-visibility-recovery`](../../.scratch/check-runs/20261120T205118-828ffaf5/desktop-visibility-recovery/1/显隐检查.txt) | Explorer 中断及重建时保持主动隐藏。重建后命中新桌面列表 HWND，实际鼠标双击恢复展示。 |

两项 Windows 检查使用同一个包并在同一会话串行完成。[正式运行记录](../../.scratch/check-runs/20261120T205118-828ffaf5/run.json)保留退出码和入口参数。两个进程均已核对退出，恢复清单均为 `Restored`，隔离夹具已清理，Explorer 位置、桌面和光标已恢复。

## 审查和独立重试

- 规范审查补齐真实设置、托盘、新建入口及恢复时无遮挡的截图确认，并统一了鼠标消息分类。规格审查促成按每次松手独立确认命中，并为两次核验设置等待上限。解除显示失败后可重试，软件会区分结果与已经写入的文件。关闭双击开关后若窗口恢复失败，会尝试恢复原开关。
- [`20261120T202255-28ed3bfa`](../../.scratch/check-runs/20261120T202255-28ed3bfa/run.json)保留无效夹具透明度导致的准备失败。随后 [`20261120T202550-134b2e55`](../../.scratch/check-runs/20261120T202550-134b2e55/run.json)证实全局 UI Automation 点位查询可能返回透明视口。识别改为确认实际 Explorer 列表后，对该列表做 MSAA 命中查询。[Microsoft 列表控件命中说明](https://learn.microsoft.com/en-us/windows/win32/winauto/list-view-control)
- [`20261120T202744-7b0a37a9`](../../.scratch/check-runs/20261120T202744-7b0a37a9/run.json)在 Explorer 中断时卡于已有的桌面捕获释放锁。见[线程栈](../../.scratch/check-runs/20261120T202744-7b0a37a9/desktop-visibility-recovery/1/isolated-stacks.txt)和[补充恢复记录](../../.scratch/check-runs/20261120T202744-7b0a37a9/desktop-visibility-recovery/1/manual-recovery.json)。最终实现会在主动隐藏时释放毛玻璃捕获，并在显示时恢复材质。[单独的捕获锁问题](../../.scratch/desktop-backdrop-capture-lock/issues/01-explorer-recovery-stall.md)继续跟踪其他恢复路径。
- [`20261120T203327-be5cb3f6`](../../.scratch/check-runs/20261120T203327-be5cb3f6/run.json)保留首次重建后双击未恢复的失败。[`20261120T203513-cb0598f4`](../../.scratch/check-runs/20261120T203513-cb0598f4/run.json)遇到旧实例的整屏透明视口挡住夹具放置。[`20261120T204340-560290c7`](../../.scratch/check-runs/20261120T204340-560290c7/run.json)保留真实设置控件在准备后改变落点的失败。后续按实际桌面命中选择空闲区域，等新宿主可用后验证，并固定设置控件的实点。[恢复探针](../../.scratch/check-runs/20261120T204528-a16ba479/run.json)及[最终完整包](../../.scratch/check-runs/20261120T205118-828ffaf5/run.json)分别独立通过。

## 用户验收与复查

以下步骤供后续复查。先从托盘退出旧实例，再双击[完整检查包 EXE](../../.scratch/manual-review/visibility-07-delivery/KageDesktopTool.exe)。人工包沿用当前用户状态。可使用一个普通 Folder 和一个毛玻璃 Folder 观察头身、内容滚动及展开状态。

1. 在屏幕真实空白处物理左键双击两次，确认先隐藏再恢复。双击桌面图标，以及在空白处拖框或按住 Ctrl、Alt、Shift 双击，确认显隐保持。
2. 主动隐藏后试用 `Win+D` 两次、切换应用、锁屏再解锁，确认仍隐藏。通过托盘显示，然后重启检查包，确认默认恢复显示。关闭双击开关后复查托盘仍可显隐。
3. 打开 Folder 的右键菜单、改名输入或样式草稿，尝试显隐，确认输入和草稿保留。可在安全的测试 Folder 中尝试正在缩放或拖放时触发显隐，随后完成或取消原操作，确认不会补执行显隐。

用户已确认阶段人工检查完成。上文的工程证据按原运行记录保留。其他 DPI、实际多屏、混合 DPI、热插拔及其他显示环境组合仍无独立验证记录。便签尚未实现，Folder 显隐与便签互不影响的场景随便签接入验收。统一任务预览缓存随统一任务接入验证。

检查结束可从托盘退出此包，再运行原完整包。自动检查使用独立临时工作区，正式用户实例与文件留在原路径。
