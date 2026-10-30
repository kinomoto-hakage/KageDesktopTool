# 单 WPF 场景的实时材质桥接

2026-10-27 取证，2026-10-28 接续整理。**仅仓库外平台原型，尚未接入产品，不构成票 01 通过。**

原型把自有普通窗口的真实 WGC 来源，经 Win2D GaussianBlurEffect、GetPixelBytes、稳定 WriteableBitmap 放入同一 WPF 场景。Panel、圆角 clip 与描边共同缩放；原生 viewport、GPU target、bitmap 和采样原点固定，图像不随 Panel Stretch。不使用 Rendering 订阅、隐藏、alpha 调整或每步像素等待。来源不是 Explorer 产品材质。

## 两轮实际结果

V1 配对 `material-live-20261027T194707-a9c29b2c` 正常关闭，蓝→绿均有新上传；纯色来源只变化两次，总共两帧，不提供连续负载证据，也无法仅凭同色物理图区分图像是否可见。原始结果及完整快照保留，不改判通过。

V2 只增强自有来源：物理 x40..160 的 8 px 黑白条纹和约 16 ms Timer 移动橙块，中心保留蓝／绿判据。配对 `material-live-20261027T200057-87603516` 正常结束：

- 来源更新 164 次，完成 145 次 capture／GPU readback／UI upload；容量 1 的交接槽无替换或结束遗留，Timer 已停止。
- 固定 645×470 纹理，绘制提交平均 0.340 ms、最大 6.553 ms；读回平均 1.594 ms、最大 3.934 ms；UI 上传平均 0.191 ms、最大 0.981 ms。仅本机小尺寸诊断，不外推全工作区、多 Folder 或最终性能。
- monitor 保存 286／286 帧，dropped=0，其中 103 帧匹配 stress QPC。主代理直接打开原始 `000105.png`／`000157.png`／`000207.png`，确认外露来源锐利条纹与 Panel 内模糊条纹不同，并看到移动模糊图案；`000230.png`／`000250.png` 确认 Panel 内更新到绿色。没有据此声称所有帧或完整外观通过。
- material 26180、monitor 36464、stop 27500 均原生核对 Exited，程序 WindowsClosed、捕获 CaptureStopped，无收尾错误，系统捕获边框保留。

## 身份与边界

V2 的 324 项输出、7 项源码摘要均回读一致。build identity `22C016D5E4D2A358171A41105CAD7B48E5F6097CC3E8CC83E035BFE6F8F86F3C`，EXE `58318C0D62BD01639A57DDAA3ED5539C53E2B5A3698678B17C8D24527A3C5FEF`，DLL `8CA6A2058FB1CD764FC800008C371A8F3A2F5BCBF8084639DBEA3E6E96E6FD45`。EXE apphost 与 V1 相同，不表示 DLL／资源相同。

原型在仓库外 `C:/Users/ZYX/.codex/visualizations/2026/10/24/01a16cf1-98b1-7c90-9573-26e09fd71e91/wpf-live-material-probe/`。V1 完整快照、两次材质原始采集及普通 smoke 共 3,040 文件已逐项核验保存主工作区 `.scratch/check-runs/folder-upgrade-start/ordinary-ed05-and-material-live-archive/`；原配对记录不变。

产品仍须证明 Explorer 捕获不采回自身、正常应用层级和键盘焦点、viewport 外原生输入／OLE、资源寿命、最终同包矩阵与恢复。此原型尚未证明完整可用的产品路线。

## 独立 owned 前景的层级机制探索

2026-10-28。另一个仓库外原型先不接材质，仅验证固定工作区 WPF 前景直接 owned 于实际 Explorer root 时，能否同时保留真实键盘输入和普通应用覆盖。A 只初始沉底；B 在自有 WM_WINDOWPOSCHANGING 中仅设置 HWND_BOTTOM、清除 NOZORDER，不吞消息、不递归定位，也不添加官方会忽略的 NOACTIVATE／NOOWNERZORDER 位。

初始覆盖夹具曾被桌面遮住，V1／V2 未进入目标交互；V3 虽已真实显示洋红窗口，但单次 Activate 返回 false，新增的 API 前置断言拒绝 Ready。各次原退出 2 保留。V4 保留该调用及诊断，只依据实际可见／非最小化／非 cloaked／自有命中／洋红像素发布 Ready，随后原有真实点击必须使 helper 获得前台，才开始前景操作。没有弱化真实输入目标与责任保护。

同一冻结 V4（build identity `33E68EE232A53FA9307B3D5E2D8ECAE90EB190A44B73795478354AC3A0504E4E`）取得以下结果：

| 配对 | 模式与结果 |
| --- | --- |
| `owned-floor-20261028T183111-9d5d9633` | A：初始覆盖成立；点击、Ctrl+A、真实 Unicode 和菜单取消后均蓝盖。收尾瞬时原生身份 Unknown 使原运行仍为 2；后来独立原生复核全部 Exited、helper 正常关窗且桌面 Restored |
| `owned-floor-20261028T183552-9f96db6a` | B：步骤退出 0，真实选择、Unicode 全选和菜单打开／Esc 完成，普通应用持续覆盖；四进程 Exited、恢复 Restored、无收尾错误 |
| `owned-floor-20261028T183847-54a87fe1` | 返回 A：正常退出 1，相同四项遮挡失败；52 帧完整保存、四进程 Exited、恢复 Restored |

主代理打开 A 原始 `000016.png`／`000019.png` 确认洋红覆盖到蓝盖的变化；独立复核也打开反向 A `000020.png` 确认蓝盖。B 的全部 50 PNG 摘要匹配 CSV；交互区 26 帧的 24 个完整不同 SHA 已逐张打开，未确认闪盖，重叠块 `[575,680)×[245,520)` 始终精确 RGB 177/41/131。**这些交互采样平均间隔 51.20 ms、最大 143.33 ms，不能排除一帧暂态，也不是产品层级通过。** 结果仅支持继续组合动态来源的材质与层级原型。

反向 A 的另一次采集器启动在原型启动前失败于 Snapshot 原子替换 AccessDenied；原 `183711-5d0f38e9` 保留 2，拒绝归属未证实。已独立核对 monitor 退出、原型未启动、桌面恢复，并归档 startup-error 文件。历史调度还曾把额外恢复审计 JSON 当作运行记录，`183223-39da0c2f` 未启动 UI 即失败；驱动已按确切运行文件名筛选，真实待恢复／Alive／Unknown 门槛保持。

已有非激活 carrier 的替代路线仍有输入硬边界：透明 Composition 根不等于输入孔洞，[HTTRANSPARENT](https://learn.microsoft.com/en-us/windows/win32/inputdev/wm-nchittest) 只明确搜索同线程底窗；[SetWindowRgn](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowrgn) 同时裁剪绘制区域。未将这些方案写成可用回退，未修改产品材质路径或推进票 02。

## 动态材质与层级的组合原型

2026-10-28 取证，2026-10-29 接续独立复核。新构建 `3FCDDE37CA32D1B1011DA68F71C302063434219F2D442D1BC37930CF9B76E361` 把固定 645×470 图像、Panel 几何和清晰控件放在同一 WPF 场景，原生 viewport 为工作区。自有 source 固定在右侧 `(1100,170,685,510)`，条纹与两个橙块持续变化；**来源在面板旁边，不是真实后方或 Explorer**。本构建未改产品。

- A `owned-material-20261028T203821-fba97dc3` 正常退出 1：实际点击、Ctrl+A、文字、菜单取消及来源蓝绿后都覆盖普通应用；206 次读回、203 次上传，monitor 306／306、丢帧 0。原图 063 确认初始洋红覆盖，180 确认后来的蓝盖。
- B `owned-material-20261028T204206-5fe7e49f` 步骤退出 0：六轮内部几何往返及真实键盘／菜单完成，199 次读回、197 次上传，来源有请求后新绿色帧；容量 1 槽无待处理引用，timer 已停止。两帧在交接前被后来的帧替换，原始计数保留；不是采集器丢帧。monitor 300／300、丢帧 0。
- 两次均四进程 Exited、原 foreground／source／helper HWND 失效、桌面 Restored，无收尾错误。source 与 foreground 属于同一原型进程。关闭结论依赖冻结 Dispose 正常返回、原始零错误及退出审计，没有伪造资源关闭布尔。

B 全部 300 PNG 已新算 SHA 并匹配 CSV。Stage01–07 内 218 帧的严格重叠块 `[575,680)×[245,520)` 全为精确洋红，平均间隔 20.0874 ms、最大 51.9032 ms，不能覆盖帧间空隙。独立完整打开 20 张 B 原图，覆盖多档几何、反向、选择、文字与蓝绿；这批抽样未确认额外白底、旧裁剪或分离的白边。225／226 保留可见的菜单关闭淡出，未将该可见层抹去。完整不同 SHA 有 274 个，**没有宣称逐张人工视觉通过**。

复核脚本、逐帧字段、打开清单及限制位于主工作区 `.scratch/check-runs/folder-upgrade-start/20261029-combo-review/`。raw ROI 只到 x1000，source 本体从 x1100 开始；不能声称这些图直接展示 source 本体。物理面板蓝绿、source 自有更新及捕获／上传日志共同提供本原型的有限证据。

下一步仍先验证真实 Explorer root 捕获与自身排除，以及同一个已创建 WPF HWND 的 child↔owned 转换。Runtime 先 EnsureHandle、后显示投影，创建前设置 Owner 的小实验不足以覆盖产品。两项独立原型目前仅准备，未取得真实通过；大 bitmap 成本、Panel 外 OLE、最终同包矩阵／恢复和用户阶段检查继续保留。

2026-10-29 晚间接续：实际 Explorer root 的动态来源与前景排除已完成局部真实取证；可见 child↔owned 往返确认蓝盖与整块前景消失，不能接入产品。固定 owned 加 DefView 输入 child 的透明点击／拖动机制取得单变量红→绿→红，业务及 OLE 仍未验证。最新构建、原始帧、恢复和明确限制见[Explorer 捕获与拓扑边界](backdrop-explorer-capture-and-topology.md)，以上“仅准备”是早期检查点状态，不是当前结论。
