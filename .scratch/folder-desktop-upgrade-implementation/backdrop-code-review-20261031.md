# 背景票 01 双轴审查（2026-10-31）

固定基点：`8899d757ac25c23274eca2f902273fbb17236a56`。初审提交：`f320b8e2f8eb402d3d064d76c7ca35c9d838efec`。按 `mattpocock-skills:code-review` 由两个全新上下文的只读子代理独立审查；没有由审查代理执行桌面输入或系统检查。

## Standards

1. **P2，明确规范违反。** 新增 `BackdropFrameChecks.cs` 直接通过 `WindowsDesktopInputAdapter.Move` 停靠鼠标；`docs/retro/windows-verification.md` 要求新检查以 `session.Input` 表达悬停等手势。该路径绕过统一准备、现场校验与诊断。应为夹具留白创建 `DesktopInputTarget` 并使用 `HoverAsync`。
2. **P3，启发式 Mysterious Name。** `NativeFolderHost.FallBack` 已接收普通输入面所需的 `needsWindow`，形参仍叫 `frosted`；其真实语义已不限于毛玻璃。建议重命名，不代表已证实运行故障。

其他差异未发现可证实的明确规范违反或值得单列的 baseline smell。新增说明、注释与提交信息符合尽量使用中文的要求。

## Spec

1. **P2，已证实的检查入口缺口。** 背景合同要求“核对实际文件／快捷方式、源与目标路径和字节完整性”。`backdrop-plain-ole` 复用的 `FileMoveChecks` 没有保存及比较 `.lnk` 自身的字节，快捷方式损坏或被替换仍可能通过。需要在首次拖动前读取原始字节，并在每段实际移动后比较目的文件、检查源消失及目标保留。

未发现可确认的原生 owner／parent 保护、普通透明输入／OLE 产品实现或样式切换新缺陷，亦未发现范围扩张。最终同包矩阵、恢复和用户验收仍待执行，不以静态审查代替。

初审合计：Standards 2 项（最高 P2），Spec 1 项（最高 P2）；两轴保持独立。

## 修正与复核

- 已将留白停靠改为真实背景 HWND 校验的 `DesktopInputTarget`，统一使用 `session.Input.HoverAsync`。
- 回退形参改为 `requestedBackdrop`，覆盖材质与透明输入面。
- 真实 `.lnk` 在 Explorer → Folder → 另一 Folder → Explorer 以及桌面往返各段比较初始字节、源消失与指向目标原始字节；画面矩阵也比较快捷方式原始字节。
- 修正包的普通透明 OLE [20261031T091208-f3987dd2](../check-runs/20261031T091208-f3987dd2/run.json)、毛玻璃 OLE [20261031T091234-de6a2e97](../check-runs/20261031T091234-de6a2e97/run.json)及画面初验 [20261031T091259-21b651a1](../check-runs/20261031T091259-21b651a1/run.json)通过；等待两轴静态复核及最终同包验收。

`50c6619` 静态复核：Standards 原两项关闭、剩余 0；Spec 原一项关闭、剩余 0。随后真实连续帧又发现呈现同步缺陷，已进入共同呈现、稳定视口和捕获修正；这些新改动需要重新双轴审查，旧零发现结论不能覆盖新差异。像素反证及确切运行见[重做记录](backdrop-restart-20261031.md)。

## 2026-11-04 续作复核

稳定视口及共同呈现至 `ca6fc16` 已由新的 Standards／Spec 两代理从原基点独立复核，两轴均为 0 项。随后旧改名入口增加真实目标保护；对该差异的复核发现清理路径的 P2：若 `RestoreAsync` 抛异常，后续窗口关闭、Runtime 释放、桌面恢复及 Shutdown 会被跳过。`8cd6223` 将清理分项登记到 `Defer` 并在最终 `finally` 关闭消息循环，问题已闭合。

本次又由两个全新上下文的只读代理核对 `8899d757...HEAD` 与待提交差异，并对后续夹具修正分别复核。代理未运行桌面检查或发送输入。

### Standards

0 项：明确规范违反 0，值得单列的判断性 smell 0。恢复动作遵循共用会话的逐项聚合；样式夹具改用 `ShowDesktop()`，四向夹具的样式输入核对真实目标和前景、应用复用 `StyleDialogChecks.ApplyAsync`，符合 `docs/retro/windows-verification.md`。

### Spec

0 项：成功应用等待除草稿关闭外，还核对窗口关闭及正式记录等于预期；故障保存继续要求正式记录不变、错误可见及重试成功。原有几何、视口、选择、滚动和恢复断言未弱化。静态审查不替代尚待完成的同包矩阵、系统恢复和用户检查。

本轮合计：Standards 0 项，Spec 0 项；两轴无剩余严重度项。

## 2026-11-05 原生首按与内容键盘复核

最终 03 包真实回归在 Esc 后的首个尺寸按下失败。对此增量由两个新的只读上下文审查，基点仍为 `8899d757`，重点核对 `e2bd35b` 之后的差异。

### Standards

曾指出新增跨 Folder 滚动场景先清空选择，会弱化其后的旧外部清除断言。已将新增场景移到旧断言之后，保留原非空前提；剩余 0 项。原生首按复用既有布局输入，内容点击显式激活和专项会话输入均未发现未闭合规范问题。

### Spec

曾指出原生首按拦截滚动 Thumb 会跳过原 WPF `Selection.Claim`。已在滚动分支捕获前补回，新增真实跨 Folder 滚动验证并保留当前 Folder 滚动不清选择的旧断言；剩余 0 项。内容逻辑焦点与实际前台分离的红色记录已用于修复内容键盘输入，头部不抢前台的合同继续保留。

新 `backdrop-scroll-selection` 只覆盖键盘、点击、当前及跨 Folder 滚动选择；原完整 `--selection-only` 后续流程仍可独立运行，其桌面空白定位失败不改判。最终包运行仍待完成，静态零发现不作为通过证据。
