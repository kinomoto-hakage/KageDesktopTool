# 02：统一任务可行性未放行结论

历史记录：2026-11-13 用户已确认本文所列第 2 项有限例外，现行合同见决策 17。此文件保留原合同下的失败与恢复事实，不追改为通过；实施 02 随后完成新同包七项及恢复审计，当前状态见[最终验收结论](unified-task-feasibility-20261113.md)。下文结论保持为当时记录。

结论：**当前候选不能按现行合同进入后续完整实现**。03–14、16 继续阻塞，02 保持 claimed／needs-triage，不关闭为可行。这里没有证明所有 Windows 原生架构均不可能；已证明本次候选在必需情景下实际违反合同，需要回原决策判断下一步。

## 确认的阻断

环境：Windows `26300.9711`（26H2），单屏物理 2560×1600、工作区 2560×1528、真实 150%。

真实步骤：

1. 以真实 Folder、实际样式模态和一个 WPF 代表窗口建立隔离候选；在两个真实虚拟桌面验证固定代表与模态。
2. 取消全桌面固定，使用 Windows 原生窗口移动将代表及样式模态留在原桌面，保持新建桌面为当前桌面。
3. 在 Windows“设置 → 系统 → 多任务处理 → 桌面”的真实控件中选择“在所有桌面上”。先前单写注册表的试验未产生 Shell 范围差异，**不作为范围已经生效的证据**。
4. 从空的当前桌面按实际 Alt+Tab；物理画面确认选中 KageDesktopTool 卡片，松开后前景 HWND 正是其样式模态，桌面切回原桌面。

确切运行：[20261112T232212-863c4677](../check-runs/20261112T232212-863c4677/run.json)。关键证据：

- [实际全部桌面切换列表与选中卡片](../check-runs/20261112T232212-863c4677/unified-task-modal-desktop-probe/1/31-scope-0-alt-tab.png)
- [前后桌面与前景身份](../check-runs/20261112T232212-863c4677/unified-task-modal-desktop-probe/1/31-scope-0.json)
- [原始失败](../check-runs/20261112T232212-863c4677/unified-task-modal-desktop-probe/1/failure.json)

数据记录：当前桌面从 `1de837e6-2054-4dc2-8710-7c68e6c064a9` 变为 `6220ebaf-7e59-4d27-9aa2-6d15c23eba23`，选中工具为 true，前景／样式模态 HWND 均为 `330550`，代表 HWND 为 `1181022`，固定状态为 false。范围值 0 在控件操作后实际生效，列表同时出现其他桌面的应用，不能与先前未生效的注册表试验混淆。

此段键盘选择与前后身份读取之间没有调用应用侧的桌面切换 API；进入夹具桌面是选择前已完成的测试前置。原生 Shell 因用户从“全部桌面”选择远端任务而切换。它仍与[现行合同第 8／11 条](../folder-desktop-upgrade/issues/17-decide-task-view-grouping.md#answer)的严格“不为激活任务跳到其他桌面”要求冲突，不能自行解释为例外后放行。

## 完整受测包

包：[candidate20-20261112](../manual-review/unified-task-ticket02-candidate20-20261112/)，必须保留完整目录。构建身份与逐文件摘要：[manual-review.json](../manual-review/unified-task-ticket02-candidate20-20261112/manual-review.json)。构建时提交 `7e1d9cfef52ecb64a593e3db68f73a31dd4961fa` 加其记录的工作区修改；最终源码提交另由 Git 收尾记录，不能将元数据中的构建提交改写为后来提交。

| 项目 | SHA256 |
| --- | --- |
| 整包（执行器算法） | `8EB5B3B452503F8219D2B0DAFE9159A6E0F6CE090DDEB0DF41C859F508DA5840` |
| EXE | `0A5BC2E482D1F08D17109258A783C972221D6CC80BD8064FA9FB7796718109BC` |
| 主 DLL | `B7B5A141E41C47F597D1828CD4E711F0DAD863FE565978A2C9976A25666BAEFF` |
| 业务 DLL | `C635AAD229F8A557122072DA47209B846558953EE320DDBAB2B115053400D565` |
| 检查清单 | `3A526EA0B3CCD4DE8818A6154E44F84F96E7844D238932F8F6AB1C73C31BB9C9` |

资源及其余依赖的摘要以整包清单为准。EXE 是 apphost，不能仅凭 EXE 相同合并不同候选的记录。

## 已恢复的现场

- 原 PID `37700` 已由原生查询确认退出；随机夹具目录已不存在；[会话恢复](../check-runs/20261112T232212-863c4677/unified-task-modal-desktop-probe/1/recovery.json)记录输入责任为空、无剩余可见夹具、无恢复错误。
- [持久系统恢复清单](../check-runs/20261112T232212-863c4677/unified-task-modal-desktop-probe/1/scope-recovery.json)为 `Restored`。真实设置控件恢复“仅限我正在使用的桌面”，两项注册表值恢复原本不存在，而不是强行写成默认 1。
- [桌面集合恢复](../check-runs/20261112T232212-863c4677/unified-task-modal-desktop-probe/1/modal-desktops-restored.json)：唯一新增桌面已移除，当前及集合恢复原 GUID。独立 `inspect-recovery.ps1` 与原生进程查询再次核对。
- 没有强制终止此次候选、移动用户内容或改动正式工作区数据。较早超时的正常消息循环退出及夹具保留、原始失败继续见[历史检查点](unified-task-feasibility-20261111.md)。

## 局部能力与未覆盖项

已观测到：单一代表、空状态、普通／毛玻璃多 Folder 组合，实际设置／样式／原生颜色与文件选择器／提示的单入口，原生便签固定与收纳候选，实际任务卡片返回可交互模态，以及真实文件占用保存失败／草稿返回／明确放弃后正常退出。对应逐包记录见历史检查点；不同包结果**不拼接为最终完整通过**。

补充观测：

- [candidate17 的真实任务栏缩略图](../check-runs/20261112T224855-21e523ae/unified-task-peek-probe/1/21-visible-taskbar.png)已出现。屏外代表的 Peek 调用返回 0，但全尺寸组合仍在屏外，不能判过。
- [candidate19 屏内全透明代表的 Peek](../check-runs/20261112T230552-67c702e3/unified-task-transparent-probe/1/21-visible-peek.png)能显示组合；[实际释放原生面板后的空状态](../check-runs/20261112T230552-67c702e3/unified-task-transparent-probe/1/22-hidden-peek.png)不复用旧内容。它是另一展示位置候选的局部证据，尚未跑完所有矩阵。
- 早期无面板 Peek 夹具只改了预览模型，实际 Folder 仍可见；该版本不算真实无面板通过。19 起先 Dispose 隔离 Runtime 并等待原生视口 Finalized，才采集空状态；这证明无可见面板场景，不冒称已实现后续全体显隐功能。
- Explorer 重建早期运行 [235339-4ff189e9](../check-runs/20261111T235339-4ff189e9/run.json)在服务重新查询时收到 `E_NOTIMPL`，没有取得后续成功恢复或新进程重启通过。已补有界就绪等待及恢复检查器前缀契约，但**修正不等于成功实测**。
- 真实锁屏／解锁、成功的 Explorer＋重启恢复、最终同包全矩阵、全部实际便签与全部工具窗口、其他 Windows build／GPU、多屏／混合 DPI 均未通过本票。由于已确认合同阻断，按失败分支停止扩展，保留这些缺口；不能仅因调查完成而关闭为可行。

## 交回原决策的选项

以下均未替用户选择，也未修改既定 Answer：

1. **保持严格合同，继续研究新的入口与对话框解耦架构。** 保留“用户移动／取消固定”和“当前桌面激活不跳转”两项要求；需要新的原生候选及相同真实矩阵，不能承诺已经可行，依赖链继续阻塞。
2. **为用户显式选择远端任务接受 Windows 自身的桌面切换。** 仅在用户主动移动／取消固定后，从系统“全部桌面”列表显式选择远端任务时，允许 Windows 的默认切换；应用仍不得自行调用切换、移动对话框或绕过模态。代价是放宽原第 8 条的绝对表述。须先由用户确认合同修订，再补完剩余必测，选择此项也不等于立即放行。

未采用“永久强制固定并抢回用户移动”“重复任务”“仅按进程分组”或要求用户改全局设置等替代方式。

## 工程收尾

恢复工具针对新夹具前缀的契约已有[红色记录](../check-runs/unified-task-start-20261111/recovery-tools-red.log)与[绿色记录](../check-runs/unified-task-start-20261111/recovery-tools-green.log)，仍拒绝外来归属和近似名称。

- [完整 CI](../check-runs/unified-task-start-20261111/final-ci.log)通过：隔离业务、仓库约束、Windows 重建（0 警告／0 错误）、执行器、恢复及归档工具契约。CI 对应审查修复后的源码，不追认旧 Windows 场景。
- [双轴审查](unified-task-code-review-20261112.md)：规范轴初始 2 项、规格轴初始 1 项，均已修复并静态复核；剩余发现各 0。未重跑受已确认合同阻断影响的系统矩阵，修复不改判旧失败或补写不存在的通过。
- [最终进程审计](../check-runs/unified-task-start-20261111/final-process-audit.json)：本票 24 次检查身份均为 Exited，Alive／Unknown 均为 0。[整包再核验](../check-runs/unified-task-start-20261111/final-package-audit.json)确认 candidate20 字节未变。
- [正式实例恢复记录](../check-runs/unified-task-start-20261111/formal-session-20261112.json)：准备正常退出时原实例已在退出命令前结束，原因未观测，没有强制结束；收尾按原 EXE／DLL 摘要核对后恢复 v1.1.3，PID `32172`、启动 `2026-11-12T15:41:40.5325882Z`，原六个 Folder 窗口均已核对。

candidate20 未记录 Settings 窗口原视觉状态；其 `Restored` 只可支持已独立核对的范围值、桌面集合、输入与候选窗口，不能据此追认该窗口已原状恢复。审查后代码已保存存在性／身份／视觉状态：已有窗口恢复原状态，新开窗口正常关闭，已有其他页面不主动导航；这些改动只完成编译与静态复核，不追补旧运行证据。任务首次打开系统设置前未见可见 Settings 窗口，收尾窗口处于最小化；没有宣称还原未记录的页面历史。

源码候选快照见 `d12aa9a`，其中包含 candidate20 的相关源码；构建包元信息仍保留实际构建时的 `7e1d9cf` 与工作区修改。审查修复及本收尾另行提交，原包、原失败和依赖阻塞均保留。工程通过不能消除产品合同阻断。
