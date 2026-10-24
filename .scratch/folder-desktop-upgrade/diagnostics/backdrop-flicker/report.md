# 背景闪烁复现与绘制轨迹（2026-10-23）

关联票据：[复现展开折叠与缩放时的背景闪烁并定位绘制路径](../../issues/01-reproduce-backdrop-flicker.md)。

本次完成诊断取证，没有修改正式产品源码或发布修复。三种操作均有真实屏幕证据；证据已足以进入修复边界讨论，尚不足以宣布某一种修复方案通过验收。

## 现场与受测身份

- 源码提交：`a1793ee8dd87238ff06ea3030ebef90d10a8435f`，产品版本 `1.1.3`。重新核对了当前工作区，没有沿用建图时的旧基线。
- Windows 11，系统版本 `10.0.26300.0`；单显示器，工作区 `2560 × 1528` 物理像素，完整屏幕截图为 `2560 × 1600`；实际缩放 `150%`，DPI `144`。
- Explorer：PID `11244`，启动时刻 `2026-10-23T11:40:43.1181374Z`。本次未重启 Explorer，未切换系统透明、高对比度或显示设置。
- 隔离夹具：每个场景一个 Folder，没有可见内容文件，使用随机临时状态目录和内容目录，不读取正式工作区；头部宽 `360 DIP`、高 `48 DIP`，侧栏宽 `96 DIP`，展示部分高 `220 DIP`，毛玻璃强度 `50%`。
- 后方使用实际挂接桌面的深蓝窗口 `RGB(17,51,85)`，提供恒定背景；夹具的四向展开范围及尺寸预览范围避开现有 Folder。后方窗口不是离屏渲染或壁纸替代图。
- 基线矩阵：普通样式、透明毛玻璃、着色毛玻璃，分别覆盖上／下／左／右头部；每组执行点击展开折叠、整体尺寸拖动、头部分隔线拖动。普通／着色场景颜色 `#18334A`、不透明度 `.68`；透明毛玻璃不透明度 `0`。

所有运行由仓库的 `verify-release.ps1` 串行执行，沿用会话 mutex、进程身份与完整包校验。诊断入口复用正式 `Runtime`、`IDesktopWorkspace`、`FolderHeader`、`NativeFolderHost` 和 `DesktopCheckSession.Input`；实际发送 Windows 输入，不发送模拟 WPF 事件。

诊断包不是正式发布包。`package-baseline`、`package-probe`、`package-peak` 编译原样产品源码，另设隔离入口；`package-early` 仅将 `FrostedBackdrop.cs` 换成明确标记的临时诊断副本，增加阶段探针和可切换绘制拦截。副本差异见 [early-probe.diff](early-probe.diff)，正式源文件保持原样。

四个完整包都保留在本目录，各 `336` 个文件。逐文件 SHA256、完整包 SHA256、EXE／DLL 身份及八次运行的 PID、启动时刻、提交和退出码集中在 [evidence-index.json](evidence-index.json)。每个原始 `run.json` 还保存检查清单摘要和启动命令。

| 完整包 | DLL SHA256 前 16 位 | 完整包 SHA256 前 16 位 |
| --- | --- | --- |
| `package-baseline` | `5B6CB67A1E2DBC86` | `1E19240344EC94BB` |
| `package-probe` | `32FC1AEA41E65DB9` | `34C12C1F6C779CD5` |
| `package-peak` | `A34A7A0A57362723` | `B0AEB92D6BF55A67` |
| `package-early` | `50C9619AAD056EE2` | `7B2108AB210FC1E5` |

四包 EXE 的 SHA256 都是 `6C4D070061AA58E7449E9873EE9A57788FEAFFE31B3BC1790FA167AD998E8628`。EXE 是 apphost；不能用这个相同摘要将不同诊断 DLL 当作同一构建。源码记录见 [baseline-source-manifest.json](baseline-source-manifest.json)、[peak-source-manifest.json](peak-source-manifest.json)、[early-source-manifest.json](early-source-manifest.json)；对应入口快照和完整包均保留。

## 直接可观察结果

| 操作 | 实际证据 | 结论 |
| --- | --- | --- |
| 点击展开／折叠 | [下方头部整块白底与标题](../../../check-runs/20261023T203918-19d6a65d/backdrop-flicker/1/frosted-transparent-Bottom-toggle-anomaly-39.png) | 完全透明毛玻璃明确复现用户描述；底部场景在多次独立运行中重复捕获。 |
| 拖动整个 Folder 尺寸 | [下方白色横带](../../../check-runs/20261023T204505-2f281c13/backdrop-flicker/1/frosted-transparent-Bottom-resize-peak-336.png) | 毛玻璃底边短暂露出浅灰白色原生背景，并伴有前景区域错位。 |
| 拖动头部分隔线 | [顶部白条与标题](../../../check-runs/20261023T204505-2f281c13/backdrop-flicker/1/frosted-transparent-Bottom-divider-peak-282.png) | 毛玻璃顶部短暂出现 `Kage 毛玻璃背景` 黑字，证实不是单纯正常名称重排。 |
| 着色毛玻璃展开／折叠 | [着色覆盖下的标题](../../../check-runs/20261023T204505-2f281c13/backdrop-flicker/1/frosted-tinted-Bottom-toggle-peak-49.png) | `.68` 着色只能减弱白色，标题仍可透出；严格白色阈值会漏报。 |
| 普通样式对照 | [整体尺寸变化的分段画面](../../../check-runs/20261023T204505-2f281c13/backdrop-flicker/1/plain-Bottom-resize-peak-86.png) | 本次未捕获原生白底／背景标题，但有几何更新的短暂分段；不能把普通样式概括为所有视觉表现都正常。 |

无探针的原样源码基线中，透明毛玻璃的下／左／右头部展开折叠分别捕获 `2 / 1 / 1` 个大片白色异常帧，每个方向点击 `4` 次；上方头部这轮没有捕获到大片白帧。这些是帧数，不是触发次数。未捕获的组合不能解释为不存在问题。

屏幕抓取由独立线程执行，不等待 UI 空闲；原始 CSV 保存每帧开始／结束时刻、实际窗口边界和像素统计。大多数相邻采样间隔约 `15.5 ms`，部分运行存在约 `31 ms` 的间隔；它不是无丢帧的视频，也不是 GPU 提交时刻。不能从单个异常帧推导精确持续时间。

初始判据是在窗口中部采样列内，接近白色像素占比超过 `12%`。后续增加了着色后的亮区占比，并保留每段操作的最亮帧。整体尺寸和分隔线的窄条异常低于面积阈值，已由峰值 PNG 人工确认；这些场景的 `anomalousFrames: 0` 不代表画面正常。现有自动判据足以重复捕获展开折叠问题，尚不能直接用作三种操作的完整验收门槛。

## 重复运行与单变量对照

退出码约定：`1` 是诊断捕获到大片亮区的红色信号；`0` 仅表示本次自动阈值没有触发；`2` 是夹具／恢复问题。执行器保留原始失败状态，没有将复现失败改判为正式验收通过。

| 运行记录 | 条件 | 结果 |
| --- | --- | --- |
| [无探针基线矩阵](../../../check-runs/20261023T203918-19d6a65d/run.json) | 三种样式 × 四向头部 × 三种操作，各 `4` 次 | 退出 `1`；下／左／右透明毛玻璃点击捕获异常。 |
| [原样转发消息](../../../check-runs/20261023T204256-c48ca768/run.json) | 透明、下方头部，各操作 `12` 次 | 退出 `1`；点击捕获 `4` 个大片白帧，记录前后景绘制消息。 |
| [保留最亮帧的样式对照](../../../check-runs/20261023T204505-2f281c13/run.json) | 三种样式、下方头部，各操作 `8` 次 | 退出 `1`；取得三类操作及着色后的实际证据。 |
| [仅拦截擦底](../../../check-runs/20261023T204627-5310ceb4/run.json) | 同一 `package-peak`，透明、下方，各操作 `12` 次 | 退出 `1`；点击仍捕获 `4` 个大片白帧。 |
| [仅拦截绘制](../../../check-runs/20261023T204715-d345aae0/run.json) | 同一 `package-peak`，透明、下方，各操作 `12` 次 | 退出 `1`；点击仍捕获 `3` 个大片白帧。 |
| [阶段探针原样对照](../../../check-runs/20261023T205047-335ab887/run.json) | `package-early`，正常绘制，各操作 `12` 次 | 退出 `1`；点击仍捕获 `2` 个大片白帧，取得精确阶段次序。 |
| [首次显示起抑制原生绘制](../../../check-runs/20261023T205120-5e0c4826/run.json) | 同一 `package-early`，同时抑制原生擦底与绘制 | 点击 `12` 次未捕获大片白帧；后续真实尺寸按下未启动交互，退出 `2`。保留为失败，不能当作成功修复。 |
| [相同条件独立复核](../../../check-runs/20261023T205217-dcb4cd9a/run.json) | 与上轮相同，各操作 `12` 次 | 完成所有输入并退出 `0`；未捕获白底／标题，峰值图亦未见原生白条。尚未覆盖完整产品验收。 |

后挂钩的两组单消息对照都不能单独证明某条消息是唯一原因：初始显示已经留下的原生内容没有被清除。首次显示起的组合对照加强了“原生默认绘制提供异常内容”的因果证据；一次输入失败的原因仍未确定，不能忽略该结果或将组合拦截直接作为产品方案。

组合拦截的[点击峰值帧](../../../check-runs/20261023T205217-dcb4cd9a/backdrop-flicker/1/frosted-transparent-Bottom-toggle-peak-86.png)仍有前景内容错位和区域漏出。消除原生浅灰底／标题不能等同于消除所有几何暂态；窗口边界读取和屏幕抓取之间也可能跨越一次几何变化，该帧不能精确归因于某个 DWM 提交。

## 最早观测到的异常更新环节

原样源码与阶段探针共同给出的链路为：

1. [FolderHeader.cs](../../../../src/KageDesktopTool/FolderHeader.cs) 的 `ApplyGeometry` 先设置 WPF `Width / Height`，之后才调用 `NativeHost.Display`。
2. [NativeFolderHost.cs](../../../../src/KageDesktopTool/NativeFolderHost.cs) 先更新背景，再定位前景；但上一步的 WPF 设置已可能触发一次前景原生尺寸更新。
3. [FrostedBackdrop.cs](../../../../src/KageDesktopTool/FrostedBackdrop.cs) 中，绘制当前 swap chain 内容和设置 `visual.Size` 后，对仍处于旧几何的 HWND 调用 `SetWindowRgn(..., true)`，然后才执行背景 `SetWindowPos`。
4. 原生 `STATIC` 的 `WM_ERASEBKGND / WM_PAINT` 未被该类处理，最后进入 `CallWindowProc(previousProcedure, ...)`。真实背景 DC 在观测点呈 `0x00F0F0F0`，与屏幕白条一致；静态窗口标题与实际黑字完全一致。

一段直接记录于[阶段消息 CSV](../../../check-runs/20261023T205047-335ab887/backdrop-flicker/1/frosted-transparent-Bottom-messages.csv)的展开轨迹如下，时间是该进程统一单调时钟的毫秒值：

| 时刻 | 更新／消息 | 现场 |
| --- | --- | --- |
| `1327.173` | 前景 `WM_WINDOWPOSCHANGED` | 前景已经从高 `72` 扩成 `402`，位置仍在 `y=470`；背景此时仍是高 `72`。这是本轨迹最早确认的前后景不一致。 |
| `1333.384 → 1334.104` | `render-current-start → end` | CPU 侧当前帧绘制调用已经返回；不代表 GPU 或 DWM 已完成展示。 |
| `1334.193` | `visual-size-start` | 提交 Composition visual 尺寸。 |
| `1334.314` | `set-region-start` | 更新仍在旧位置／旧 HWND 尺寸的背景裁剪区，并要求重绘。 |
| `1336.524 → 1336.687` | 背景 `WM_ERASEBKGND` | 旧矩形 `(100,470,540,72)`，默认过程返回 `1`，背景 DC 是浅灰白。该消息发生在显式背景定位之前。 |
| `1337.222` | `set-position-start` | 开始显式定位背景。 |
| `1339.379` | 背景 `WM_WINDOWPOSCHANGED` | 背景转到 `(100,140,540,402)`。 |
| `1339.775` | 前景再次定位 | 前景才随背景移动到新位置。 |
| `1342.501 → 1342.914` | 背景 `WM_PAINT` | 默认绘制过程仍在参与更新。 |

因此，目前可以确认的定位是：**原生背景默认绘制提供白底与标题，而几何／裁剪／Composition 展示更新存在分段窗口，使其有机会暴露。** 最早已观测到的几何分段在 WPF 前景 `Width / Height` 更新；背景内部又在显式定位前发生要求重绘的裁剪区更新。不能将这些事实简化成“只删窗口标题就修复”，也没有证据证明只等待一次 swap chain 绘制便能解决。

尚未分离的因素包括：前景先更新、裁剪区要求重绘、背景定位以及 Composition 提交间的各自贡献；本次没有逐个改变这些几何变量，也没有记录 GPU／DWM 提交轨迹。修复方案选择仍属于后续 HITL 票据。

## 可重复入口

下面的命令已实际运行，对应“阶段探针原样对照”，约半分钟完成三种操作。需要正常 Windows 用户会话，并保持鼠标空闲；使用本次冻结的完整包，不要覆盖包内容。

```powershell
pwsh -NoProfile -File .scratch/folder-desktop-upgrade/diagnostics/backdrop-flicker/run-experiment.ps1 -PackageName package-early -Mode observe -Cycles 12 -Large
```

实际输出摘要：`检查失败：backdrop-flicker，ExitCode=1。`；点击场景 `580` 帧、`2` 个大片白色异常帧；日志记录恢复完成。这是红色复现结果。

独立核对证据与恢复状态：

```powershell
pwsh -NoProfile -File .scratch/folder-desktop-upgrade/diagnostics/backdrop-flicker/collect-evidence.ps1
```

如需重建，使用新的唯一输出目录并保持本次四个完整包不变。`BackdropFlicker.csproj` 默认编译原样产品背景；只有显式指定 `-p:EarlyProbe=true` 才使用 `ProbeBackdrop.cs.txt`。探针和所有拦截仅属于本目录的诊断程序，不进入正式项目或正式检查清单。

## 验证与恢复

- 按仓库要求先运行完整 CI。沙箱内业务夹具发生临时目录写入拒绝；在正常 Windows 环境重新运行 `tools/windows/verify-ci.ps1` 完整通过：业务隔离检查、仓库约束、Windows Rebuild（零警告／错误）、执行器与恢复工具契约。完整日志为 [ci-normal-session.log](ci-normal-session.log)。沙箱失败没有当成产品缺陷。
- 八次检查进程均通过原生 PID／启动时刻／路径核对后确认退出；八个随机隔离目录均已删除；每轮日志记录窗口销毁、光标恢复、左键及输入责任释放。首次组合对照失败也完成恢复，没有被改判通过。
- 带现场快照的五次运行确认正式 `workspace.json` 摘要始终为 `AAD070E82874BB2EA0C6DBC4DA3383B39714DE647C1F50D6F480B0793DE86D05`；Explorer PID／启动时刻保持一致。前几轮没有事前摘要，不能补写为已经测量。
- 开始时的正式实例 PID `2896` 后来退出；已用原生查询确认退出。用户明确答复“是我退出的，保持关闭”，因此没有重新启动正式实例。
- 所有完整包和证据保留在当前主工作区，未删除历史证据、未动系统恢复配置；`src/`、`tools/` 和正式检查清单无修改。

## 交给下一项决定的限制

- 本次实际硬件仅为单屏 `150%`；未实测其他 DPI、多屏、混合 DPI、拔屏或 Explorer 重建。矩阵中未捕获白帧的方向不构成通过结论。
- 强度仅测 `50%`；透明度选取 `0` 与 `.68`。强度两端、完全不透明、多 Folder 同时操作和系统降级组合仍需后续定义覆盖范围。
- 没有验证诊断拦截方式的 OLE、拖放、全部透明像素命中、系统捕获转移、恢复或长期资源行为。一次早期对照出现尺寸输入未启动，独立复核成功，原因未定。
- 缩放和分隔线的回归判据需要检测窄条与标题，不能沿用大片亮区阈值；也不能用稳定截图替代瞬时帧序列。
- 普通样式已见短暂几何分段，是否纳入同一修复合同需要用户决定；本轮未将它当作已确认的独立产品需求。

接续票据：[确定背景闪烁修复边界与真实画面验收标准](../../issues/02-decide-flicker-fix-contract.md)。本轮不替用户作出该票据的决定。
