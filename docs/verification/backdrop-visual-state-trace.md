# 正式几何检查的 Visual 状态取证

本轮保留 `4bd5b52` 的绘制、裁剪、同步布局和原生定位行为，**只补诊断，不宣称修复**。该基线的独立 monitor `monitor-smoke-20261030T193702-816b9b32/000632.png` 已确认缺顶／右边；原图、完整包及失败结论继续保留。

复用正式入口 `frosted-geometry-smoke`／`--frosted-geometry-check --smoke`。无需额外产品配置；每个场景结束后在原证据目录保存 `visual-state.json`。完整 CI、完整包和真实 Windows 执行仍由主代理串行负责。

## 观察点与字段

- `apply-native-geometry-end`：正式 `ApplyNativeGeometry` 函数末尾，即尺寸与 Canvas 位移写入、可见布局协调之后；此时宿主后续的输入 child 定位未必已经发生。同一显示意图可能产生多个观察点，`geometrySequence` 是观察边界序号。
- `layout-updated`：实际 WPF 布局事件，只读获取当前状态。
- `composition-target-rendering`：WPF Rendering 事件，**不是 DWM 提交或物理呈现回调**。
- `dispatcher-render-priority-completed`：Dispatcher 中 Render 优先级操作执行完成，可能包括材质上传；**不能据此认定新 Drawing 已提交或呈现**。
- `gesture-mark`：沿用原轮次起始、反向、结束标记；QPC 与原 `gestures.csv`、`frames.csv` 和独立 monitor 对齐。

每条记录含本次业务几何、最近原生显示意图／viewport、实际 RenderSize、布局有效性、Canvas 位置、VisualOffset、LayoutTransform／RenderTransform、公开 Clip 与实际 Visual clip、`VisualTreeHelper.GetDrawing` 的实际 Bounds／几何／描边、前景 HWND 的实际 RECT／owner／style／DPI，以及只读 native region 查询结果。

`lastOnRenderBodyEnd` 只记录已执行的 OnRender 函数体末尾序号、QPC、尺寸、展开状态和材质采样坐标。该时间先于调用方关闭 DrawingContext，**不是 Context 关闭、DWM 提交或物理显示的证明**。GetDrawing 可能仍是上一轮 retained Drawing，UI 模型也可能比物理画面早一两帧；必须结合阶段和独立 monitor 时间判断，不能把正常时延直接当作根因，也不能因此豁免已确认坏帧。

native region 使用临时 HRGN 调用 `GetWindowRgn`／`GetRgnBox`，立即在 finally 中 DeleteObject，不修改窗口 region。GetWindowRgn 返回 0 时仅记录“未取得自定义 region”，不直接推断查询失败或存在全窗口裁剪。

## 有界与失败边界

每场景最多 8192 条快照；Drawing／Geometry 递归也有深度和项数上限。超过上限、快照读取或临时对象释放失败会保留已有记录并使检查失败，不静默截断。采集期间仅存数值和不可变记录，停止订阅后才序列化；记录 `qpcBegin/qpcEnd` 以评估观察开销，不写生产日志，不等待 GPU／DWM，不运行消息泵，不改变采样门槛。

未运行正式几何检查时，不订阅原生几何观察点，也不采集 OnRender stamp。正常产品的材质更新、输入、透明度、绘制路径和持久化均保持基线行为。该诊断数据只用于区分托管状态错配与后续像素提交问题，不自动授予视觉通过。
