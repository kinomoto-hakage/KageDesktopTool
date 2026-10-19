# 真实输入检查手势：双轴审查

日期：2026-10-19。固定范围为 dce1573…76af3f8，以下保留两名独立代理的初审结论。修复与复核将在同一文档末尾追加。

## Standards

范围：`dce15732c9bf2e75dcb0f54e5fe81ca8fe1d89d0...76af3f8e32034de5485e1f346d7e00a509234a29`。只读审查，未运行输入、系统检查或测试。

### 已记录规范：1 项

- **[P3] 新评论应追加到已有评论之后。** `.scratch/desktop-check-gestures/issues/04-combined-checks-and-recovery.md:46–50` 把两条新增 `2026-10-19` 评论插在原有 `2026-10-18` 评论前。`docs/agents/issue-tracker.md:11` 明确要求评论及会话历史 “append to the bottom … under a `## Comments` heading”。请将新增两条移到旧评论后，保留原历史顺序。此项仅涉及票据维护，不是产品实现缺失。

### Fowler 判断项：1 项

- **[P3] possible Duplicated Code。** `src/KageDesktopTool/FrostedStrengthChecks.cs:157–166` 与 `src/KageDesktopTool/FrostedStrengthControlsChecks.cs:129–139` 新增的 `Apply(bool succeeds = true)` 重复同一完整流程：`var expected = dialog.Interaction.Draft; await Click(dialog.ApplyButton);`，随后以相同成功／可重试错误谓词和诊断文本等待。以后保存完成合同变化需要两处同步维护。可提取检查侧共享的样式应用等待 helper，两个场景复用；依据 `docs/ICA/03-real-input-design.md` 的等待分工，仍应让它属于业务场景检查，不能放入通用手势核心。此项是维护性判断，不是硬规范违规。

未发现其他已记录规范违规或有充分依据的 baseline smell；未将父规格关闭、最终审查落盘及工作树清理等明确待收尾步骤当作实现缺失。

合计：硬规范 1 项，判断项 1 项，均为 P3。

## Spec

范围：`git diff dce15732c9bf2e75dcb0f54e5fe81ca8fe1d89d0...76af3f8e32034de5485e1f346d7e00a509234a29`。独立只读审查；未执行测试、CI 或真实输入。

发现 **1 项**，属于部分实现的诊断合同；未发现其他需求缺失、越界行为或错误合同实现。

- **[P2] 持有／发送／释放失败未记录实际命中，Folder 目标还缺少窗口身份。** 规格故事 6 要求“失败记录包含目标、命中和手势阶段”（`.scratch/desktop-check-gestures/spec.md:40`）；决定 17 明确要求“记录目标、实际命中、窗口／控件身份、阶段及错误”（同文件 `:143`）。然而 `src/KageDesktopTool/DesktopCheckGestures.cs:173` 只输出阶段、目标描述、责任和异常，`:208` 的释放诊断同样没有实际落点或命中 HWND；Folder 的目标描述在 `:76` 甚至只有 Folder GUID 与控件类型。只有准备／复核自身抛出的部分异常携带命中信息，后续场景异常并不携带它。最终包原始证据 `.scratch/check-runs/20261019T211758-9a9d7efe/frosted-capture/1/gesture-16fc5ddad01f40f594ef3e147d0fa86d.txt:1` 可直接复核：持有回调中断后没有目标 HWND、实际落点或命中 HWND，附属截图也不能还原原生身份，因此无法按合同诊断捕获／目标变化。应由手势核心保存已验证的落点、命中及目标窗口身份，并在操作与清理失败诊断中输出；诊断采集失败仍须保留主因并继续释放。`docs/verification/desktop-check-gestures-coverage.md:33` 将故事 6 全部标记通过也需随修复重新核对。

其余核对：四组调用方确实删除输入配对／轨迹编排，复用同一核心并保留业务、捕获、像素和系统恢复职责；抽查最终原始联合恢复、捕获及组合日志和像素截图，协议证据与真实 Windows 观察区分明确。硬件、DPI、HIGH 节能和 Explorer 自然分支的声明限制不作为缺失；父规格收尾和工作树清理属于已说明的待办管理步骤。

Standards：2 项（1 项已记录规范、1 项维护性判断），最严重 P3；Spec：1 项，最严重 P2。

## 修复与复核

三项已由同一实施工作流修复并合入 `531b1dc`。两名独立代理对固定修复范围分别复核，报告如下；初审报告与原始失败证据保持不变。

### Standards 独立复核

固定范围：`git diff 76af3f8e32034de5485e1f346d7e00a509234a29...5a49fc7e221f93f50b074032574bf62a4523ca18`。已核对范围内五个提交及列明的规范源；未读取另一轴的新报告，未运行输入、CI 或测试。

原两项均关闭：

- **评论追加顺序：关闭。** `.scratch/desktop-check-gestures/issues/04-combined-checks-and-recovery.md:46` 保留原 18 日评论，两条 19 日评论依次位于第 48、50 行，符合 `docs/agents/issue-tracker.md:11` 的追加约定，既有内容未丢失。
- **possible Duplicated Code：关闭。** `FrostedStrengthChecks.cs:157`、`FrostedStrengthControlsChecks.cs:129` 均调用 `StyleDialogChecks.ApplyAsync`。共享实现 `src/KageDesktopTool/StyleDialogChecks.cs:13` 完整保留点击前草稿、真实点击、成功关闭并发布相等正式记录，以及失败后窗口仍开、按钮可用和错误非空的等待。以草稿自身 Id 定位同一 Folder，未削弱断言。业务谓词留在样式场景 helper，符合 `docs/ICA/03-real-input-design.md:160` 的等待分工。

新增已记录规范违规 **0 项**，新增有充分依据的 Fowler 判断项 **0 项**。十二类基线均核对：Mysterious Name 命名可辨；Duplicated Code 的原重复已集中；Feature Envy 未越过检查／产品职责；Data Clumps 已由目标与 observation 承载；Primitive Obsession 的诊断文本无需另建领域类型；Repeated Switches 无新增重复分派；Shotgun Surgery 的诊断格式集中；Divergent Change 均属输入生命周期；Speculative Generality 的观察 seam 有真实和协议调用；Message Chains 属明确场景断言；Middle Man 的局部 Apply 绑定场景上下文；Refused Bequest 无新增问题。仓库约定优先，工具强制项未重复报告。

最终索引明确保留超时 attempt 的 `NeedsAttention/-1`、手动恢复和独立重试，未将恢复改判通过；未修改的生产路径问题已独立 `needs-triage`。父规格关闭及清理属已说明的收尾。

**Standards：原项关闭 2，未解决 0；最严重级别：无。**

### Spec 独立修复复核

结论：原 P2 与故事 6 覆盖过度宣称均已关闭；未解决 0 项，未发现新增合同缺陷或越界。

固定范围：`git diff 76af3f8e32034de5485e1f346d7e00a509234a29...5a49fc7e221f93f50b074032574bf62a4523ca18`。独立只读复核源码、规格与原始记录，未运行测试、CI 或真实输入，未读取另一轴新报告。

规格故事 6 要求“失败记录包含目标、命中和手势阶段”（`.scratch/desktop-check-gestures/spec.md:40`）；决定 17 要求“记录目标、实际命中、窗口／控件身份、阶段及错误”（`:143`）。`src/KageDesktopTool/DesktopCheckGestures.cs:81` 补齐 Folder 目标 HWND，`:183`、`:186` 保存已验证观察；`:244` 分开输出已验证信息与操作／释放时的新现场。`:104` 的 WindowFromPoint 是实际 HWND 命中，`:109` 的“目标窗口内落点控件”明确为目标内投影，未混同遮挡窗口实际控件。

抽查真实 Folder 原始日志 `.scratch/check-runs/20261019T222815-2baa61e6/frosted-capture/1/gesture-1c60b7c30d3d4245bb074847a3f79755.txt:1`：已验证落点 1042,336，当前 1042,348；目标 HWND 1639254，命中 HWND 1379130；捕获由已验证 0 变为当前 1379130，持有阶段及主因完整。`docs/verification/desktop-check-gestures-coverage.md:22`、`:36` 已指向此最终证据，故事 6 的通过有对应依据。

决定 11 的主因保留（规格 `:137`）落实于核心 `:199`、`:221`、`:255`：采集失败标记未知并聚合，继续释放其余责任，未成功责任保留给会话。观察函数 `:94` 只读，不准备、激活、重建或重放目标。最终 G=`20261019T222550-99d81e4a` 的 `desktop-gestures-protocol/1/责任协议.txt:22–25` 证明协议；`desktop-held-gestures/1/真实持有.txt:12–18` 及对应原始诊断证明真实捕获转移／销毁后局部松开。主要 seam 仍为同一 IDesktopCheckGestures，adapter 结论未扩大为 Windows 结果。

531b1dc 后无源码变更。最终二十项独立通过、十五运行／二十一次尝试与保留的 NeedsAttention／-1、手动恢复及独立重试相符；旧生产锁等待已单列 needs-triage，未宣称修复。单屏、DPI、HIGH 与 Explorer 自然分支限制明确。父规格关闭和工作树清理属于根任务收尾，不计产品缺失。

Standards：原项关闭 2，未解决 0；Spec：原项关闭 1，未解决 0。未发现新增问题；两轴结论保持独立。
