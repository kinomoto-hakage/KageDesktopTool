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
