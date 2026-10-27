# WPF 平台呈现对照

2026-10-26。**三条最小平台路径均在原始 monitor 帧中复现白色外框缺边；没有产品通过结论。** 此程序只改变自身真实窗口的几何，没有 Folder 业务、Explorer 挂接、文件列表、Win2D 材质、真实用户输入或离屏截图。

## 条件与身份

WPF AllowsTransparency 前景保持左上物理坐标 `(160,170)`，尺寸 540×402 至 645×470，普通蓝色背景窗口位于其后。每条路径 6 轮、每轮 20 次往返尺寸请求，共 120 次；实际 native 时线均覆盖 11 个宽度，结束回到 540×402。三条路径保持相同绘图和 alpha 设置，不订阅 Rendering；步间 12 ms 仅为请求节奏，不等待像素呈现。

程序 EXE SHA256 `196A58029CF73CBE90FE9E5BC076E13227D6AABEC027582213517D77F37F9398`，DLL `1585571C311C8AC48242B8AE7249464078FF8B189D5DB3A7991F598F6DA2D7F3`，完整 5 项构建输出回读一致。其编译身份及源码、实际 WPF 组件版本／摘要分别保存在 build identity 和各原运行；编译说明中的“未启动”属于编译准备时点，实际运行以本节为准。

## 三条真实路径

| 路径 | 操作 | monitor 取得／保存 | 原图确认缺边 |
| --- | --- | --- | --- |
| native-direct | 背景、前景分别 SetWindowPos | 583／583 | `000372.png` |
| native-batch | 两个同父 HWND 的 HDWP | 358／358 | `000143.png` |
| prepared-content | Root 显式尺寸＋SizeToContent，由 WPF resize | 279／279 | `000146.png` |

主代理直接打开上表三个原始、未经裁剪的 monitor PNG，确认右侧及下侧白色描边缺失。对应 SHA256：

- direct：`02E0D9C09267096BB79801D4B48C9E68851F0AADA42F5D0AEDF7DF923D14CCBC`。
- batch：`7FB61E03DF87BF3EE24E0DA4274ACB0221B25E945619FD9749C19FB70934F63B`。
- prepared：`C5D90D376B5BA009E21A917798CF359A4595C17850BBC46E91C4C484710B67A6`。

direct 的 `000377.png` 原图描边完整，不列为异常。按邻近 native 矩形裁剪的派生图可能把完整旧帧切掉右边，不能用派生边界作最终定性。所有原始图保持不变。

每条程序均退出 0、阶段 `WindowsClosed`，仅说明自身窗口关闭；monitor 均 `CaptureStopped`、本地 dropped=0、队列排空且无错误，不解释为视觉通过。原生核对平台／monitor PID：direct 22912／19920，batch 5280／37152，prepared 14092／50436，全部为 `Exited`；没有遗留产品、平台或 monitor 进程。

## 原始证据

主工作区 `.scratch/check-runs/folder-upgrade-start/platform-presentation-archive/` 保存 1,252 个逐项 SHA256 回读一致的文件：三套完整 monitor 原图／CSV／运行、平台 timeline／运行、完整程序和源码。入口为 `archive-index.json`；每条位于 `<mode>/monitor/` 与 `<mode>/platform/`。

配对调度记录分别为同级 `platform-native-direct-20261026T182734-6eb10f23.json`、`platform-native-batch-20261026T182936-fab63cb3.json`、`platform-prepared-content-20261026T183004-5ddb3593.json`。程序自行取得同一个检查会话 mutex，三条串行运行；外部 monitor 不发送输入。

## 解释范围与下一步

这些结果说明当前所见缺边不要求产品的业务更新、Explorer 层次或文件列表参与；不证明所有 WPF 路线不可行，也没有追踪到本机 native presenter 的具体失败分支。第一方研究源码表明 layered presenter、WPF scene 与外部 HWND 几何各有发布步骤，SizeToContent 最后仍 resize；公开 API 未找到可覆盖全部通道的共同事务。

下一步先把已确认的白外框缺边收成秒级、可自动报红的受限反馈循环，再根据预测逐项验证。检测将直接读取原始图并校验摘要，保留不确定状态；任何局部零计数都不替代产品的完整画面、144 组合、输入／OLE、系统恢复或用户阶段验收。

## 2026-10-27 检测器修正与新触发闭环

初版右边线搜索超出夹具范围，把窗外 Codex 页面白竖线误判为自身边框。`232855-49fc0ea8` 的原图 `000216.png`、`235432-460ab172` 的 `000110.png` 实际缺边；初版两套全段均返回 0，这两个结论无效，旧 verdict 原样保留。前者白列 x769、后者 x773，均超出自身最大右界 x764。三套新旧采集的 960 个文件已逐项摘要核验，保存于主工作区 `platform-detector-false-negative-archive/`；工具旧版本与旧 verdict 保存于 `DEBUG-tools/v2-before-contour/`。

修正脚本 `replay-platform-outline.ps1` SHA256 为 `CAB3023964A23C0F0CA8465DBC161A4987C20778A42E0A2402FF7D4A61CE6F50`。现在从自身连续顶白线定位末端，在末端 −2 至 +14 像素且不超过 x764 的范围寻找符合圆角的右白线，不使用相邻 native 矩形裁切原图。它只支持固定 150%、7 DIP 圆角、1 DIP 白描边和蓝色平台背景，保留遮挡／条件不足的退出码 2，不能检测任意主题，也不能排除刻意同色同线形遮挡。

主代理独立回放两张误判帧均为 `MissingRightEdge / exit 1`，历史完整 `000377.png` 仍为 0。历史三套全段分别检出 11／23／14 张缺边，新 direct／batch 全段分别 12／21 张；被浏览器遮挡的一套 140 帧仍全部为不确定。重复回放签名一致；完整回放约 1–2.5 秒。离线回放只证明分类，不替代新触发。

新触发命令（从主工作区执行）：

```powershell
& './.scratch/check-runs/folder-upgrade-start/run-platform-presentation.ps1' -Mode native-batch -AssertOutline
exit $LASTEXITCODE
```

本次连续两次执行均真实报红，约 10 秒完成触发、monitor 采样、正常收尾、原生进程退出核对和本次原图判定：

| 运行 | 本次症状判定 | 进程与恢复 |
| --- | --- | --- |
| `20261027T180447-604c12bf` | 188 帧，22 张缺边，0 张不确定，exit 1 | 平台 53612、monitor 15412 均 Exited，无收尾错误 |
| `20261027T180515-2b6f6981` | 187 帧，24 张缺边，0 张不确定，exit 1 | 平台 9596、monitor 42412 均 Exited，无收尾错误 |

主代理直接打开首轮未经裁剪的 `000096.png`，确认右边及下边描边缺失，SHA256 `B15EAC7113BD67F2E31DD31BEC1D80BAD32F83A6CF9538AC5F8EAC820BA1584E`。两次完整配对记录及 `DEBUG-fdu-outline-live-*.json` 保存于主工作区 `.scratch/check-runs/folder-upgrade-start/`。平台源码和完整输出仍为 v2 Ready 握手版本，DLL 为 `26F661E9A70AFACD80D332D7F5B11595A0F5C2186BE20922F7F1A88177FA6A82`；握手只在 stress 前准备自有窗口可见性，不使用 TOPMOST、不改变他方窗口或在 stress 中补抢层级。

反馈环已能连续命中本次异常。下一步先逐项删减平台绘制元素；该闭环只用于排除因素，票 01 及产品画面合同仍未通过。

## 同日逐项最小化及待验证假设

以下每轮只再删一项，其他已删项目保持删去，均使用新的真实采集、相同的圆角白框检测器；程序和 monitor 正常退出，无不确定帧。所有尺寸请求仍为 6×20 次往返。

| 运行 | 本轮进一步删减 | 原图分析／缺边 |
| --- | --- | --- |
| `180845-347094b7` | 文字、内部分隔线和行定义 | 186／19 |
| `181053-322e2f79` | SizeChanged 额外 clip | 186／25 |
| `181242-cddbafd8` | 背景几何变化，蓝背景固定最大矩形 | 151／13 |
| `181452-5e576223` | 前景 owner 关系 | 136／9 |
| `181506-579055f8` | 根元素着色，保留透明根 | 145／15 |
| `181521-f2148192` | SWP_NOCOPYBITS 标志 | 147／14 |
| `181541-ceae7a8a` | HDWP 批次，改独立 SetWindowPos | 146／5 |

主代理直接复核删文字、删 clip、固定背景及最终 direct 的未经裁剪坏帧，均为同类右边／下边白描边缺失。最后一轮原图 `000131.png` SHA256 为 `8F71EBFADC981AA884873B23F8F78769F94875BB3F63E773B349ED372765D8B8`。固定背景时全部 native 样本均为 `(140,150)-(825,660)`。最后两轮的一部分异常帧具有相同 PNG 摘要，表示实际捕获画面一致，不是根据不同 native 矩形派生裁切得出的缺边。

剩余仅透明 WPF Window、透明 Grid 与单个圆角 Border、实际 native 缩放；蓝色窗口、120 步时线、握手、mutex 和正常收尾为测量／安全边界，保留这些边界不作业务依赖判断。外框及缩放不能删除，否则不再触发或观察本次缺边。平台已无产品业务、Explorer、Win2D、文本、额外 clip、owner 或背景同步缩放要求。

首三套（两次 full 红色及删文字）的 905 文件保存 `platform-feedback-red-20261027-archive/`，后六套的 1,530 文件保存 `platform-minimization-20261027-archive/`，均逐项摘要核验。v2–v6 源码、各自完整构建输出与 identity 在仓库外的 `DEBUG-minimize-*/` 保留；配对记录保存确切完整构建 identity，默认 EXE apphost 摘要相同不代表 DLL 相同。

主代理在实验前向用户展示如下排序和预测，尚不把任何一项写作根因：

1. 原生窗口 resize 先于新 WPF 像素，裁掉旧的较大画面。预测：原生 viewport 固定、只改变内部真实框尺寸，缺边应消失，且物理白框必须仍连续展示多个尺寸。
2. Border 保留绘制中的几何更新滞后。预测：仅替换为直接绘制同样圆角框，保持原生 resize，缺边应消失。
3. Windows resize 自动重绘参与暂态。预测：仅改变公开重绘标志应能改善画面，且必须以实际屏幕尺寸持续变化排除冻结造成的假 0；先核对公开语义再试。

先测试第一项。平台局部 0 只有同时满足真实物理尺寸变化与完整原图复核才可作为该预测的结果，仍不是产品验收。

## 固定 viewport 的可重复差异与其余反证

同一 v7 构建（DLL `F28DCF94401183B4020C99AB24CA218F2211EF016032CC562E721328F352E7F5`）只切换 `--viewport`：

| 运行 | viewport | 原图／缺边 | 实际变化 |
| --- | --- | --- | --- |
| `181825-a0ae1318` | fixed | 101／0，0 不确定 | native 始终 645×470，根布局及物理白框均 11 尺寸；扩大 51、缩小 48 次可见变化，11 次方向反转 |
| `181847-87bc54fc` | resize | 148／8，0 不确定 | 原生 resize 恢复后再次缺边 |
| `181903-4a9375ca` | fixed | 103／0，0 不确定 | 物理扩大 49、缩小 51 次可见变化，11 次方向反转 |

fixed 仍为真实可见 WPF 圆角框，每步改变内部 Grid 尺寸；不使用隐藏、alpha 改变、新等待或 Rendering 订阅。主代理直接查看首轮最小／最大原图 `000102.png`／`000094.png`，描边完整。物理连续性摘要为 `DEBUG-h1-physical-continuity-summary.json`。这些结果支持 native 边界变化参与缺边，不等于动态命中某个 WPF native 失败分支。

H3 仅增 `SWP_NOREDRAW` 的 `182150-9d8e53ea` 仍在 140 帧中检出 13 张缺边，不能作为修复。H2 仅替换为 FrameworkElement.OnRender 画同样框的 `182402-eac5c970` 仍在 143 帧中检出 7 张缺边，说明缺边不限于 Border；检测门槛未改。两者均正常退出并有独立原生进程审计。

恢复文字、内部结构、SizeChanged clip、owner、根 tint、背景跟随 resize 和原 HDWP 后，同一 v9 构建只切换 viewport：fixed `182423-078435bb` 在 116 帧中 0 缺边／0 不确定、物理白框仍有 11 尺寸；resize `182500-b0db8418` 在 188 帧中 23 张缺边。主代理直接复核 fixed 的大小原图 `000105.png`／`000114.png`。这仍是纯色平台背景，不能证明产品双通道材质几何一致。

H1 前三份运行、H3、v2–v7 静态源码／完整输出共 1,019 文件，已逐项核验保存 `platform-h1-h3-20261027-archive/`。其他运行继续保留原始目录和独立配对身份。

产品只固定前景会继续被材质父 client／HRGN 裁切；共同固定两 HWND 也没有将材质 visual.Size 与 WPF scene 统一为一次发布。单 WPF 场景的材质候选另有捕获归属、包络外输入／OLE和激活层级问题，尚未证明可用，不直接合入产品。当前仅继续更小的 H1 细化预测：**若旧 scene 未按目标尺寸准备，原生 resize 前显式设置根目标尺寸并 Measure／Arrange／UpdateLayout 应能消除缺边**。该预测已先向用户说明；保留原 native resize，不增加等待、隐藏或不透明度。此前仅 UpdateLayout 没有先给根目标尺寸，不作为本次预测的反证或通过。
