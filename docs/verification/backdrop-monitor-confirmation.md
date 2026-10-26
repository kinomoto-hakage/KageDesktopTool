# 背景几何暂态：独立显示器捕获确认

2026-10-25，实施票 01。**采样管线已改善；产品画面仍有确认异常，不放行完整矩阵或阶段验收。**

## 同次候选与恢复

- 源码 `b258693bb1a55bf1547ef6c4d73879ca7cd3ef51`，工作树干净；正常 Windows 权限下完整 CI 通过。受限环境的临时目录访问失败单独保留，不当作产品红色。
- 完整包在主工作区 `.scratch/manual-review/folder-upgrade-01-b258693/`；EXE SHA256 `9F4F1036E10DC73BA71237F22E9E2A29806922697207B0AF76ABB2CE8A47A965`，完整包摘要 `98A6C2A54A12924309611C92548B082876A7B7B44C3327B0965DA742AC5C051B`。
- 正式检查运行 `20261025T152639-4e0601e1`，PID 3988，自动筛查退出 0；原日志记录运行时、夹具窗口、桌面显示及输入恢复完成，隔离目录已不存在。原生进程身份核对为 `Exited`。
- 同次 monitor WGC 诊断 PID 42204，正常协作停止、退出 0，原生核对 `Exited`；停止请求进程 PID 21108 亦正常退出。调度期间持有检查会话 mutex，未启动正式应用实例。

## 采样管线的有限结果

| 场景 | 取得／保存 PNG | 平均／最大采样间隔 ms | 队列峰值／容量 |
| --- | --- | --- | --- |
| 下方展开折叠，4 轮 | 390／390 | 15.554／17.248 | 2／64 |
| 下方整体往返缩放，4 轮 | 279／279 | 15.590／30.167 | 33／64 |
| 下方分隔线往返缩放，4 轮 | 286／286 | 15.548／22.463 | 1／64 |

全部 955 个帧号连续，覆盖检查无失败，未报告本地 overflow 或采样错误。resize 的实际文件写入仍曾耗时约 531.075 ms，队列等待约 520.132 ms；独立采样线程继续取得帧，没有再同步等待该次写入。该结果证明本轮管线行为，未强制实测 overflow 或持续磁盘故障。

独立 WGC 保存 1,269 个 compositor 帧，取得数、入队数、保存数一致，本地 dropped 为 0；平均帧时差约 18.973 ms，最大 53.339 ms。WGC 没有提供绝无漏帧保证，本地 dropped=0 不能扩张成所有物理刷新均已捕获。

## 确认异常

主代理查看两套采样的场景代表帧及下列原始图。派生代表图只用于定位，不声称逐像素审阅每一原帧。

| monitor 原帧 | 观察结果 | SystemRelativeTime，100ns ticks | SHA256 |
| --- | --- | --- | --- |
| `000417.png` | 折叠后的头部位置显示旧“内容／网格”工具栏，头部标题未呈现 | 6051481374843 | `1211DC3C71713167FAC58A6CF2C5D0F3E052E94EC117E649707B84411A1DE470` |
| `000745.png` | 缩小时右侧、下侧边框未完整呈现 | 6051538276070 | `C654DB6B7DECC1A8EF12892DF261DF3451E4EB0ABEE767D9CA40C40592143FC3` |
| `000747.png` | 后续缩小帧仍缺右侧、下侧边框 | 6051538609414 | `54B92B971E4FC35ACA91F639F07D23DDD21FA42C5384E9C5EC3083E22014D6D4` |

![独立显示器合成帧中的折叠工具栏错位](../../.scratch/check-runs/folder-upgrade-start/monitor-b258-raw/000417.png)

这些异常出现在独立 `CreateForMonitor` 的 compositor 帧中，不能再仅按 GDI CopyFromScreen 跨 native 更新解释为取证伪影。精确的 WPF／原生窗口／Composition 提交原因仍待验证；父背景先改变矩形并裁剪旧 child 是源码支持的候选机制，尚不把它当作唯一根因。

本机 QPC frequency 为 10,000,000；monitor 417 的时刻落在 GDI toggle 帧 124 的采样起止之间，该 GDI 帧前后查询的前景、背景矩形均为 `(160,500,540,72)`，图中已显示正常标题。两种采集可取得不同呈现版本，进一步说明 native 矩形稳定及单套零计数不能代替独立画面复核。

## 原始证据与后续动作

- GDI 原始证据：实施树 `.scratch/check-runs/20261025T152639-4e0601e1/frosted-geometry-smoke/1/`；逐场景 `frames.csv`、`gestures.csv`、全部 PNG 与 `capture-summary.json` 未覆盖。
- monitor 原始运行、CSV、全部 PNG 已复制至主工作区 `.scratch/check-runs/folder-upgrade-start/monitor-b258-raw/`，逐项回读核对 1,272 个文件，见 `archive-index.json`；`prototype-source/` 保存诊断源码和构建身份。该程序为仓库外诊断工具，不属于候选产品包。
- 调度记录：`.scratch/check-runs/folder-upgrade-start/monitor-smoke-20261025T152635-3b5b960b.json`。场景对齐的副本及逐帧来源 CSV 位于 `monitor-b258-scene-review/input/`，派生图位于同目录的 `sheets/`。
- 下一步仅验证一次 WPF 布局准备的最小改动，以同样 monitor／GDI 捕获证伪；若失败保留该候选的独立红色，不叠加隐藏、冻结、额外 alpha、固定等待或阻断输入。后续机制方案按实际失败继续定位。

完整 144 组合、热点三次独立复核、最终同包系统与输入恢复及用户阶段验收均未完成，票 01 保持 `claimed`，不启动依赖它的票 02。

## 最小布局候选的独立否证

候选 `de42d1607bf6a4cd49631f9641e2e4e44dca0f53` 仅在目标 WPF 属性完成后、NativeHost.Display 前增加一次 `if (IsVisible) UpdateLayout()`。完整 CI 通过，独立完整包位于主工作区 `.scratch/manual-review/folder-upgrade-01-de42d16/`；EXE SHA256 为 `4C69E23F09FBE1378360C85FC8858FE0BE510F5412FDD0B15E1A8804F2872206`，完整包摘要 `0F1ACF2E6F42F03D448B0FDB6177A03681F8EE15CC7B290DB4493A60CB8A2703`。

同样四轮 smoke 运行 `20261025T153408-6de898b6`，GDI 保存 951 帧，逐场景取得数、保存数和连续帧号一致；独立 monitor 捕获保存 1,126 帧，本地 dropped=0、队列排空、没有记录错误。检查 PID 37900、monitor PID 29772 均正常退出，原生核对 `Exited`，输入、桌面显示、夹具窗口及隔离目录恢复完成。

主代理直接复核原始 monitor `000203.png`，仍在折叠位置显示旧“内容／网格”；SHA256 与上一候选的 monitor `000417.png` 完全相同。原始 monitor `000638.png` 还出现右边框缺口及标题／计数重影，SHA256 `F9247E8F116DEC8E23A16AC89CC450FDEA7B7236DA7177329545F5E3AA64058F`。代表图中的 `000577.png` 经原图复核边框完整，不列为失败。

![布局候选仍出现旧工具栏](../../.scratch/check-runs/folder-upgrade-start/monitor-de42-raw/000203.png)

原始证据保存在 `.scratch/check-runs/folder-upgrade-start/monitor-de42-raw/`，1,129 个文件逐项回读核对；同目录 `archive-index.json` 保留来源及 SHA256。调度记录为 `monitor-smoke-20261025T153405-9436084c.json`，场景对齐副本和派生图在 `monitor-de42-scene-review/`。

该候选已否定“只处理 dirty layout 就足够”的假设，应独立撤回该改动并保留提交、包和失败画面。下一步按实际 owner／parent 分界验证材质模式的窗口关系及同批定位，不把调用返回、CI 通过或自动零计数作呈现同步证明。

## Owned popup 候选的有限结果

稳定源码 `531f4f4a470edfea38575789267a1dfd1069eea3`（产品改动 `cbf6b02`）将材质前景改为背景拥有的 top-level popup，两者以 HDWP 同批定位；普通透明输入的 Explorer sibling child 路径保留。完整 CI 通过，增量独立审查规范 0／规格 0。

主工作区完整包 `.scratch/manual-review/folder-upgrade-01-531f4f4/` 的 EXE SHA256 `168B2E706D7A39B8E45D356875F8A555449B77A0024261C6249C5CF2997F83AB`，完整包摘要 `5DC3A9FCB85A7DEA81BC356B11B5CF76EC7D02BD963A792C5E9F7FA853149594`，806 项摘要已回读一致。

同次 smoke `20261025T203024-fa14b6ff` 保存 GDI 925 帧（toggle 381／resize 270／divider 274），三个场景平均间隔约 15.6 ms，最大分别为 29.097／31.985／25.297 ms；覆盖失败、overflow 与记录错误均为零。独立 monitor 保存 1,607 帧，取得／保存一致、队列排空、没有本地 dropped 或错误。检查 PID 12624、monitor PID 49860 均正常退出并原生确认 `Exited`，原日志记录窗口、桌面与输入恢复完成。

主代理复核 monitor toggle 的 8 张量化代表帧，本轮未再观察到旧工具栏；这不是全部热点通过。直接打开原始 resize `001135.png`，右侧及下侧边框仍缺失（SHA256 `14ECDC7FF1B6E5DD00A022E71D06B2516A7EC88B1B284B33A89C91F220D71FF7`）；divider `001362.png` 底边仍缺失（SHA256 `68922B7E3256E382FC21CF0466A07DDA94BC5D5E210D12FF91DA378A2EB19FDC`）。因此本候选仍未达到画面合同。

![Owned popup 候选缩小时仍缺边](../../.scratch/check-runs/folder-upgrade-start/monitor-531-raw/001135.png)

`001135` 的合成时刻为 6233778867836（100ns ticks），邻近 GDI 111 查询到原生矩形从 `(160,129,603,443)` 变为 `(160,136,592,436)`；`001362` 时刻 6233817602034，邻近 GDI 45 前后均为 `(160,140,540,432)`。仍需区分 WPF 布局裁剪与旧像素提交，不能仅凭查询时尺寸稳定判定像素正确。原始 `001281.png` 经解码统计为全蓝且不含其他像素，不列为缺边证据；代表图仅用于定位，定性以原图及明确时线为准。

monitor 全部 1,610 个原始文件逐项回读核对后保存主工作区 `.scratch/check-runs/folder-upgrade-start/monitor-531-raw/`，调度记录为 `monitor-smoke-20261025T203007-b76724d6.json`。场景对齐副本及来源 CSV 在 `monitor-531-scene-review/input/`。下一单变量验证将圆角 clip 从 SizeChanged 回调移至布局裁剪阶段；普通应用激活后的层级、完整矩阵及最终同包恢复仍待实测。

## 布局裁剪候选与像素提交时线

候选 `581a5fb`（产品单变量 `79b18d2`）完整 CI 通过，独立包位于 `.scratch/manual-review/folder-upgrade-01-581a5fb/`。完整包摘要 `D902910E9C19A48B1CC3BF185B6F698C39FFFA68462428C7F70AB4E0E735E769`，EXE `771C067B69ADFE126C868A9460CD6D5CFA54DED0DECB675FCB7BC5559E2CF3F3`；806 项回读一致。

运行 `20261025T204231-e76b1b94` 保存 GDI 1,983 帧、monitor 1,196 帧，取得数与保存数一致，无 coverage、overflow 或记录错误。检查 PID 2512、monitor PID 44120 均原生确认 `Exited`，原日志记录窗口、桌面与输入恢复完成。仍确认以下异常：

| monitor 原帧 | 现象 | SHA256 |
| --- | --- | --- |
| `000208.png` | 折叠位置再次显示旧内容工具栏 | `86439CADCFE73752ED9D80B11235A4CDC94A3BB92FC55AD78497E79FA39A99B0` |
| `000659.png` | 右侧与下侧缺边 | `F92E53A446B4B23767A254AA3CB8878F4C3763FE1FDC2E3D4772B2F0079E6D14` |
| `001068.png` | 底边缺失 | `12234080FF8B429E15BB13219D20E393269F83E83F35FFF9ABA82BA6633E96D2` |

相应时线在原证据各场景的 `*-layout-trace.json`。例如 `000208` 的 monitor 时刻 6240964228631 之前，LayoutUpdated 在 6240964160034 已记录 Surface、实际 Visual clip 和子控件为 360×48 DIP，Contents 不可见、原生矩形 540×72；`000659` 前的 LayoutUpdated 已记录 360×268 DIP、原生 540×402；`001068` 前亦已为 360×281.333 DIP、原生 540×422。这些记录排除相应时刻托管布局／clip 尺寸简单滞后的解释，不能证明对应像素已经提交。更早“C 本轮未见旧工具栏”仅为上一有限采样事实，不扩张成已修复该现象。

本轮新增的 `CompositionTarget.Rendering` 订阅会改变调度。WPF 的 [MediaContext 源码](https://github.com/dotnet/wpf/blob/main/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/Media/MediaContext.cs) 在 `ScheduleNextRenderOp` 将非空 Rendering 事件视为活动动画；事件本身发生于渲染之前，不是呈现完成屏障。GDI 平均间隔从约 15.6 ms 变为约 7.6–8.4 ms，不能归作产品性能改善。本轮仍有确证失败，无需以该诊断配置追求绿色；后续默认移除 Rendering 订阅，保留不驱动持续渲染的消息／布局记录。

monitor 原始 1,199 个文件已逐项回读核对并保存 `.scratch/check-runs/folder-upgrade-start/monitor-581-raw/`；调度记录为 `monitor-smoke-20261025T204228-dadd654e.json`。布局裁剪单变量应独立回撤，保留本包、提交及失败。下一实验仅以公开的每窗口 HwndTarget.RenderMode 区分 WPF 提交路径，真实画面、性能、输入及激活层级仍需各自验证，不预先承诺软件渲染即可修复。

## 每窗口软件渲染候选仍失败

候选 `8235201`（产品单变量 `c6a261d`）只在 Folder 前景的 HwndTarget 请求 `SoftwareOnly`，材质来源及 GPU 背景保持原路径；无效布局裁剪与 Rendering 订阅此前已回撤。完整 CI 通过，主工作区独立包 `.scratch/manual-review/folder-upgrade-01-8235201/` 的 806 项摘要回读一致；完整包 `2C9BC9696EEA3CEC563EE5D2A023A2CA827479011F013701B930C2378FF9103B`，EXE `06052DD0AB53E2D04BF830247B5F72D3D682A63DD82870168C4B8B68F7D77141`。

运行 `20261025T205556-b1b70a07` 保存 GDI 923 帧、独立 monitor 1,095 帧，取得／保存一致、无本地 overflow、coverage 失败或记录错误。各场景 hierarchy 的前景属性读回为 `SoftwareOnly`；这不证明此前的 `Default` 实际总在硬件渲染，也不能据模式切换归因 GPU。

主代理直接打开 monitor `000572.png`，右侧及下侧边框仍缺失，SHA256 `081141AACD15913CF99425BB5281A73E9C53F2AFA41A5CD5A6DF25E122163B7A`，合成时刻 6249075476386（100ns ticks）。`000966.png` 经原图复核边框完整，不列为失败；本轮 toggle 的 6 张代表帧未见旧工具栏，仅是该有限采样事实。本候选不能通过画面合同。

![软件渲染候选仍缺边](../../.scratch/check-runs/folder-upgrade-start/monitor-823-raw/000572.png)

检查 PID 2984、monitor PID 49420 均正常退出并原生核对 `Exited`，原日志记录窗口、桌面及输入恢复。2026-10-26 继续工作前再次确认主 PID 2984 为 `Exited`，正常权限枚举没有活跃的产品检查或 monitor 捕获进程。monitor 全部 1,098 个原始文件已逐项回读核对归档至 `.scratch/check-runs/folder-upgrade-start/monitor-823-raw/`；调度记录为 `monitor-smoke-20261025T205553-27a1f6d9.json`。

SoftwareOnly 已独立回撤为 `7664a6d`，保留候选提交、完整包与原始失败。接下来先补 popup 激活／内容聚焦后的真实普通应用遮挡回归，同时查明 WPF layered 像素与外部 native 几何发布的边界，不继续叠加未经证实的布局或绘制旗标。当前仍没有最终 144 组合、热点或阶段用户验收通过结论。
