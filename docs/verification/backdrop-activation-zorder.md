# 材质候选激活后的普通窗口覆盖检查

2026-10-26，票 01 的候选回归检查。**已完成候选红 → 父子基线绿 → 恢复候选红的闭环，确认 C 组合改动引入激活层级回归；尚未拆分 owner／parent 与定位 Z 顺序各自的贡献。** 本结果不是背景画面通过或阶段验收。

## 候选身份与检查范围

- 源码 `feecb2e`，产品仍为 `cbf6b02` 的材质 owned popup／HDWP 方案；此次仅增加独立检查和恢复保护，未叠加几何修补。
- 完整 CI 通过，独立包 `.scratch/manual-review/folder-upgrade-01-zorder-feecb2e/` 的 806 项摘要回读一致。EXE SHA256 `18F825CF67671960718EE212C1C393DAD1CCB071A02B593A7C4DF43E19803532`，完整包 `380D278B8FBE2645C59B842D1E5AE7A47E0F6A1941F90980B44FB4CFD32D21E3`。
- 单项运行 `20261026T181028-ce615059`，检查 `native-host-zorder`。使用隔离 Folder、三个真实 UTF8 文件、真实普通 WPF 覆盖窗口、原生命中和物理屏幕像素；输入统一走 `session.Input`，没有重启 Explorer。
- 普通窗口只遮挡 Folder 右侧；左侧真实图标仍可点击。检查依次执行实际图标点击、Ctrl+A、现有头部菜单的重命名入口、Ctrl+V／Ctrl+A 及 Esc 取消。不新增 F2 等后续票据功能。

## 原始观察

交叠采样点为物理坐标 `(625,275)`。

| 阶段 | 实际命中 HWND | 物理 RGB | 结论 |
| --- | --- | --- | --- |
| 普通窗口初始覆盖 | 普通窗口 134044 | 177,41,131 | 覆盖正常 |
| 点击 Folder 左侧图标后 | 材质背景 396164 | 65,79,100 | Folder 已盖住普通窗口 |
| Folder Ctrl+A 后 | 材质背景 396164 | 64,79,101 | 层级仍不符 |
| 取消正式文字输入窗口后 | 材质背景 396164 | 64,78,100 | 层级仍不符 |

点击后前台窗口为 Folder 前景 199554，`IsKeyboardFocusWithin=true`。真实 Ctrl+A 选中全部三个文件；正式重命名窗口的文字粘贴、全选、Esc 取消均通过，原名称、目录和固定 UTF8 原始字节保持一致。键盘成功不能抵销层级失败。

![普通窗口初始覆盖](../../.scratch/check-runs/folder-upgrade-start/zorder-feec-raw/native-host-zorder/1/01-普通应用初始覆盖.png)

![点击后 Folder 覆盖普通窗口](../../.scratch/check-runs/folder-upgrade-start/zorder-feec-raw/native-host-zorder/1/02-点击Folder图标后.png)

主代理独立查看两张原始物理截图，确认上述覆盖变化。该检查只采集这些状态，不宣称逐刷新帧验证了整个激活过程。

## 恢复与对照边界

PID 30348 退出 1，原生核对为 `Exited`；已登记隔离窗口全部销毁、真实输入及左键释放、会话恢复未报错误。原始 7 个文件已逐项 SHA256 核对保存到主工作区 `.scratch/check-runs/folder-upgrade-start/zorder-feec-raw/`，原运行和失败状态不改判。

旧检查覆盖初始普通窗口遮挡和 Win+D，不能证明“部分遮挡时再点击／聚焦”原本正确。下一步将相同新检查的少量 native 观察封装在检查器内，在当前工作树以显式提交恢复 C 前 `ea4a72e` 的父子材质路径，冻结独立完整包作对照，再恢复候选文件。两包不拼接通过记录，历史基线不冒充当前候选。

对照过程在实施树 `.scratch/check-runs/zorder-baseline-state.json` 记录阶段、源码、包、运行和期望产品文件摘要。若中断，先核对此状态及原进程；不能把实验中的基线当成已修复产品，也不能在未取得基线结果前将候选失败归为 C 引入的回归。

## 同一检查的完整对照

| 版本 | 源码与运行 | 点击／键盘后的交叠结果 |
| --- | --- | --- |
| 原候选 | `feecb2e`／`20261026T181028-ce615059` | 命中材质背景，普通窗口被覆盖，退出 1 |
| C 前父子路径 | `bafc213`／`20261026T182000-c56ef4f7` | 四阶段均命中普通窗口 330646，RGB 始终 177,41,131，退出 0 |
| 逐字节恢复候选 | `c8573b6`／`20261026T182539-9dcc89b6` | 初始覆盖正确；点击后命中材质背景 721544，RGB 65,79,100，后续仍错，退出 1 |

父子基线的 11 个恢复文件与 `ea4a72e` 逐字节一致；恢复候选的同一组文件与 `52cd3b0` 预期摘要逐字节一致。基线与恢复候选使用同一个可移植检查 SHA256 `C66E9640DC1D144AB874957758BA25B4B011A0EFA1363012C357204102CD702C`，所有断言保持，少量 native 观察 PInvoke 封装在检查器中。两次独立完整 CI 均通过，完整包均回读 806 项摘要。

基线 EXE `71D37366A080CC15809BBCAAFE9F20F459D7968EE2A4E2FBA1CDDBA3276B0057`，完整包 `157EE00230DF885A88B85D810214ACFF91CDFCC811A907813F54CD351A54CBC4`；恢复候选 EXE `0AC4C58498B8F24ED6CAE17D9CDFDBE331B9148E2E51E0C3AB101A13DCC52815`，完整包 `1383B105F737364F6C8E23BD21953398C869745ED1365C35640976D1BAB44E90`。包均在主工作区 `.scratch/manual-review/folder-upgrade-01-zorder-<baseline-bafc213 或 restored-c8573b6>/`。

三次真实 Ctrl+A、正式菜单文字输入／取消和原文件字节检查均正常。主代理另直接查看基线原始图，确认点击后普通窗口仍覆盖且 Folder 已有键盘焦点。基线 PID 38592、恢复候选 PID 51132 均原生确认 `Exited`，窗口、输入、隔离数据与会话恢复完成。两份原始运行各 7 个文件已分别逐项核验保存主工作区 `zorder-20261026T182000-c56ef4f7-raw/` 与 `zorder-20261026T182539-9dcc89b6-raw/`（均在 `.scratch/check-runs/folder-upgrade-start/`）。原失败不改判。

当前源码已恢复到 `c8573b6`，工作树干净，阶段记录为 `CandidateRestored`；这表示实验结束后恢复候选，不表示候选合格。C 的每次几何不再沉底与 WPF 变为独立激活窗口都可能参与回归，不能凭闭环单独指定其中一项为根因。

## 2026-10-27 永久回撤及当前包复测

上述 `CandidateRestored` 是实验结束时的历史状态。C 组合既未消除缺边，又引入激活层级回归，现已在实施树永久回撤为 `07e83f4`，11 文件与父子基线 `bafc213` 逐项摘要一致；保留透明输入、有界采样、目录保留保护和 portable 层级检查，阶段状态为 `ParentBaselineRestored`。

当前独立完整包 `.scratch/manual-review/folder-upgrade-01-parent-restored-07e83f4/` 回读 806 项摘要，EXE `FAF3EB52BB50F1495C952EBFA7E511960C3EE677CC0DE21186C286585A13EA02`、DLL `9F2FC9304DBCF3066292CB366CB4BB8366FB975D5B50459094ECD3D3C36AA07C`、完整包 `F9D9F1568B2CAC72BD0B79CBDB6C9B7F1ADA8852A4906823F10BB072C76239D5`。完整 CI 通过，日志为主工作区 `.scratch/check-runs/folder-upgrade-start/parent-restored-07e83f4-ci.log`。

同包新运行 `20261027T180648-58772f77` 通过。四阶段交叠点均命中普通窗口 198840、RGB 177,41,131；实际点击／全选后 Folder 获得键盘焦点，正式改名输入／取消及文件字节保持检查通过。主代理直接查看点击后的原始截图，确认普通窗口保持覆盖。PID 6208 在受限查询中返回 Unknown／拒绝访问，已按恢复约定在正常 Windows 权限下独立原生确认 Exited；没有将受限查询失败当作退出。输入、隔离窗口及会话恢复完成。

原始 7 文件逐项核验保存于主工作区 `zorder-parent-restored-20261027T180648-58772f77-raw/`，独立进程审计为同级 `zorder-parent-restored-20261027T180648-58772f77-process-audit.json`。这关闭了 C 引入的层级回归，尚未关闭原有缩放缺边或票 01。
