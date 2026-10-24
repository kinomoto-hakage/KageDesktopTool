# 核对统一任务与跨虚拟桌面入口的 Windows 接入边界

Parent: ../map.md
Labels: wayfinder:research
Type: research
Mode: AFK
Status: resolved
Assignee: /root/task_view_research
Blocked by: none

## Question

依据 Microsoft 官方文档及当前只读源码，核对 Win+Tab／Alt+Tab 中统一任务、辅助对话框归属、无常驻任务栏按钮、可见面板组合预览和跨 Windows 虚拟桌面共用入口的公开支持范围与限制。

区分任务栏分组与任务切换枚举、自定义缩略图与实际任务视图行为、公开接口与未公开 Shell 接口、产品目标与未经实测的假设。提出实施前必须验证的最小真实 Windows 场景，不能用文档或窗口属性推断已验证产品表现，不替用户更改交互选择，不编写产品或验证原型代码。

研究使用 research 技能，由后台研究代理认领；单份中文 Markdown 成果保存在独立 `research/folder-task-view-20261024` 分支，推送但不开 PR、不合入主线。在本票记录分支、固定提交、成果路径及摘要，供交互决策引用。

## Comments

2026-10-24 用户在[确定任务视图中 Folder 与便签区的单一任务合同](17-decide-task-view-grouping.md)第一轮确认 Q1–Q6。涉及的 Windows 接入事实需要外部第一方资料，故单独建立研究前置；其结论只解决事实问题，不自动关闭交互决策或实施交接。

### 2026-10-24 研究解决记录

已按 research 技能核对 Microsoft Learn、Microsoft Support 与 Microsoft 开发者第一方文章，并只读核对当前 HEAD `eeb9247e2a377dada20e3d19e0374b9327e7ea64` 的相关源码。未进行真实桌面操作、原型或产品修改。研究结论区分公开 API 事实、候选推断及未验证行为：现有组成 API 不等于已经证明现代 Win+Tab／Alt+Tab 整体目标可实现；公开 IVirtualDesktopManager 无全桌面固定方法也不等于已证明所有其他途径不可能。

成果从远端 main `06ae917790501eb599a9bd8600cfd8853b5f8a77` 建立独立研究分支，仅增加一份 Markdown，未带入本地未发布产品历史或其他工作区改动。已推送并以 `git ls-remote` 确认远端分支固定提交；远端 main、本地主工作区分支和 HEAD 保持原值，未开 PR 或合并。

## Answer

- 成果：[统一任务与跨虚拟桌面入口的 Windows 接入边界](../research/task-view-feasibility.md)。包括逐项第一方来源、当前源码上下文、明确未知及最小真实 Windows 验证矩阵。
- 研究分支：[统一任务 Windows 接入研究](https://github.com/kinomoto-hakage/KageDesktopTool/tree/research/folder-task-view-20261024)；固定提交：`fbfaf8be113b71552b044b94dc34ed216902e54a`；[固定研究文档](https://github.com/kinomoto-hakage/KageDesktopTool/blob/fbfaf8be113b71552b044b94dc34ed216902e54a/.scratch/folder-desktop-upgrade/research/task-view-feasibility.md)。
- 可复读上下文：`git show fbfaf8be113b71552b044b94dc34ed216902e54a:.scratch/folder-desktop-upgrade/research/task-view-feasibility.md`。本地同路径副本便于规划阅读；研究分支不合入主线。
- **已证边界**：AppUserModelID 是任务栏应用身份与分组能力；WS_EX_TOOLWINDOW 同时排除任务栏和 Alt+Tab；ShowInTaskbar=true 同时创建任务栏与 Alt+Tab 入口；DeleteTab 只承诺删除任务栏项；DWM 允许自定义缩略图／Peek，但现代 Win+Tab 的具体采用方式仍需实测。详见成果各项官方来源。
- **虚拟桌面边界**：公开 IVirtualDesktopManager 只有取窗口桌面 ID、判断当前桌面、移动指定顶层窗口三种方法；无全桌面固定方法。不能默认其能完成跨桌面统一入口，也不能据此断言不可实现；用户 Shell 固定及其他候选仍需原生验证。Windows Alt+Tab 的当前／全部桌面范围会影响代表窗口计数，不能按桌面复制入口后忽略全桌面模式的重复。
- **待产品决定**：明确“无常驻任务栏按钮”指不自动固定还是运行时也无按钮；对话框在另一桌面时的激活规则；是否接受用户手动 Shell 配置，以及无法满足目标时怎样回到决策。研究只提供事实，不代替用户选择。
- **未测限制**：没有运行统一入口、组合预览、虚拟桌面固定或任何真实窗口接入实验，没有确认所报逐 Folder 任务的具体 HWND 根因，没有使用未公开接口或承诺其兼容性。研究票完成仅解除外部事实调查前置；[确定任务视图中 Folder 与便签区的单一任务合同](17-decide-task-view-grouping.md)仍须完成 HITL 交互决策，随后再由实施交接编排真实验证。
