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

三项已交同一实施工作流修复，独立复核待完成；初审报告与原始失败证据保持不变。
