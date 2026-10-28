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
