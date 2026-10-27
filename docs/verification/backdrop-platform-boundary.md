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
