# 材质候选激活后的普通窗口覆盖检查

2026-10-26，票 01 的候选回归检查。**owned popup 候选点击后层级不符；是否由本次结构改动引入，仍待同场景历史基线对照。** 本结果不是背景画面通过或阶段验收。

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
