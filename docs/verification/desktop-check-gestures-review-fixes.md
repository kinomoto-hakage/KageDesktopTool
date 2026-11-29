# 真实输入手势审查修复验收

日期：2026-10-19。修复基点：`76af3f8`；修复分支：`codex/desktop-check-gestures-review`。

## 三项修复

1. **Spec P2：失败诊断身份不完整。** 手势核心保存发送前已验证的物理落点、实际命中 HWND 与窗口／控件身份；Folder 描述补充目标 HWND。操作、释放与释放消息处理失败时另行只读采集当前鼠标落点、实际命中 HWND、目标存活／视觉源与当前捕获 HWND，明确区分已验证信息和新现场。目标内的 WPF 投影字段标为“目标窗口内落点控件”，不把底层目标控件说成外部遮挡窗口的前景控件。采集不激活窗口、不等待稳定命中、不重建或重新点击旧目标；目标销毁后记录原 HWND、当前零句柄及真实新命中。采集失败记为未知，并与原始操作和释放错误聚合；其余释放及会话优先恢复继续尝试。对应故事 6、30、39、48、54 与决定 17。
2. **Standards P3：评论顺序。** 票据 04 的已有 2026-10-18 评论排在两条 2026-10-19 新评论之前，保留追加的历史顺序。
3. **Standards 判断 P3：重复 Apply 等待。** 两个强度场景复用 `StyleDialogChecks.ApplyAsync`，保留真实点击、成功保存并关闭、正式记录相等、保存失败的可重试错误与按钮可用等业务谓词。helper 属于样式场景检查，通用手势核心不承担业务等待。

范围仅涉及检查代码和票据；没有修改正式产品输入、窗口宿主、捕获语义或存储。

## Red → green

所有下列原始记录位于修复工作树的 `.scratch/check-runs/<运行 ID>/run.json`；原 Failed、原包和原始审查报告均保留。

- 协议 red：`20261019T213431-a8262eab`。基点核心加诊断字段断言后，`desktop-gestures-protocol` 因发送失败没有已验证落点／命中身份而失败。首个最小修复 green：`20261019T213541-ae807951`。
- 真实 Folder red：`20261019T213756-631ab8fb`。旧核心配新增捕获诊断断言，真实移动与局部释放成功，但目标 HWND、已验证命中及移动后现场合同未满足。日志结尾为“恢复完成”。未改写该次 Failed；不是产品捕获失效。
- 新增协议轨迹经同一手势 interface 验证：持有后落点／命中改变，操作与释放各留独立现场；现场采集、操作及释放同时失败时保留三类错误，待清理责任不丢失，后续会话先释放再恢复资源，不重新准备旧目标。这些只证明协议，不代表 Windows 收到输入。
- 新增真实窗口轨迹经同一 interface 验证：捕获转移后中断仍保留接收 HWND，局部释放不解除场景捕获；目标销毁后中断保留旧身份和当前零句柄，实际左键已在会话兜底之前释放。真实 Folder 中断诊断还独立核对 Win32 鼠标坐标、WindowFromPoint、原生捕获 HWND 与移动距离。

## 本次执行

完整 `tools/windows/verify-ci.ps1` 通过：隔离业务检查、仓库约束、Windows Rebuild（0 warning／0 error）、执行器契约。日志为 `.scratch/check-runs/review-final-ci.log`。CI 的唯一绝对 BaseOutputPath 为：

```text
D:/UserFiles/Desktop/CodexWorkSpace/KageDesktopTool/.scratch/worktrees/gestures-review/.scratch/check-runs/build-1994504718104112a5162e8e96956f4b/
```

该完整包的定向通过记录：

| 检查 | 运行 ID | 观察 |
| --- | --- | --- |
| desktop-gestures-protocol | `20261019T221711-54c896cf` | 新旧诊断、错误聚合、输入责任及恢复合同 |
| desktop-held-gestures | `20261019T221718-c9acfe8b` | 真实捕获转移、目标销毁及局部释放诊断 |
| frosted-capture | `20261019T221735-c5005c4e` | 真实 Folder HWND、已验证落点及移动后现场 |
| frosted-strength | `20261019T221749-8dfa58cc` | 共享 Apply 的成功／失败重试、动态像素、强度与连续拖动 |
| frosted-strength-controls | `20261019T221853-589330ad` | 共享 Apply、真实 Tab／键盘、默认值、失败重试、重启与独立 Folder |

最后将诊断中的“命中控件”澄清为“目标窗口内落点控件”，并在真实 capture 断言该标签。除标签及对应断言外，上述受测代码未再改变。最终包使用新的唯一绝对 BaseOutputPath，原包没有覆盖：

```text
D:/UserFiles/Desktop/CodexWorkSpace/KageDesktopTool/.scratch/worktrees/gestures-review/.scratch/check-runs/review-final-label-20261019T2219/Release/net10.0-windows10.0.19041.0/win-x64/
```

- 最终 Rebuild：0 warning／0 error；日志 `.scratch/check-runs/review-final-label-build.log`。
- 最终包 `desktop-gestures-protocol`：`20261019T222004-e5eb2c41`，Passed。
- 最终包 `frosted-capture`：`20261019T222013-049b5ae0`，Passed，真实日志包含投影控件新标签及实际 HWND／落点／捕获身份。
- 最终 DLL SHA256：`DC93110036933B0DE34881C9C586D371E83F93F68B38114C91AA90396557123A`。
- 最终完整包摘要：`1D718319F37C132E8B05339BAAAA8F42DB486B7A09209F7DDBE3A79E060CEC4D`；清单摘要及每次 PID／启动时刻／退出结果见原始 `run.json`。仅 apphost EXE 的相同摘要不作为代码相同的证明。

上述真实检查与 CI 执行器契约串行执行。接手时已核对 red 检查进程退出及恢复日志；存活的 dotnet 12388 是 VS Code 项目系统 BuildHost，不是验收执行器。每个 green 记录均为 Passed／退出码 0，真实检查日志确认鼠标、临时窗口与资源恢复。验证仍限本机当前交互式 Windows、硬件和 DPI；全量最终同包复验由集成分支合回后另行记录，不把本轮定向结果扩大为全部系统／多屏组合通过。

## 主工作区最终复验

修复合回为 `531b1dc`，主工作区重新完整 CI 并以唯一同包完成二十个检查的独立通过结果（十五份原运行／二十一次 attempt，保留一次生产路径超时及手动恢复）。新协议、真实 held／capture 诊断及两个共享 Apply 场景均通过。当前包、完整摘要、逐项原运行与未修复生产路径风险见[最终交付](desktop-check-gestures-final.md)；故事 6 由最新覆盖索引 D 的真实 Folder 日志取证。代码未在最终复验后修改。
