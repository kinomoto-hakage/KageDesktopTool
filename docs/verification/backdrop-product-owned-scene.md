# 产品固定 owned 前景与单场景材质

本记录属于票 01 的产品实施切片，不代表背景专项或整票验收完成。实现入口仍为正式 `IDesktopWorkspace → Runtime → FolderHeader → NativeFolderHost`，没有新增产品开关或独立原型入口。

## 首个红检查

`066bcff` 在现有 `--native-host-check` 增加首次显示的真实 HWND 断言：前景从第一次展示起就是实际 Explorer root 拥有的顶层窗口。主代理先对该提交执行完整 CI（退出 0），再冻结完整包并真实执行此入口；新增断言报红。

原始运行保存在实施树 `.scratch/check-runs/20261030T180821-5aaf9767/run.json`；完整包保存在主工作区 `.scratch/manual-review/folder-upgrade-01-owned-red-066bcff/`。原失败保留，主代理已核对检查 PID 36828 退出和会话恢复。红检查只证明旧产品仍走 child 前景，不能证明任何候选画面已通过。

## 产品路径

- `NativeFolderHost` 保持同一个 Explorer owned 前景和工作区 viewport；普通、毛玻璃和效果暂停不再把可见前景挂成材质 HWND 的 child。先定位再首显的既有普通修复保留，并用于材质首显。
- `FrostedBackdrop` 只管理真实 DefView 内的透明、无重定向、无绘制输入 child；沿原指针入口转交透明落点，沿原 `FileDrag/Workspace` 路径接收 OLE。输入 child 不承载 WPF 前景。
- `DesktopBackdropSource` 继续按真实 Explorer root 共享捕获；在有能力的平台明确关闭 `IncludeSecondaryWindows` 并回读，检查真实 root 尺寸。捕获关闭或物理矩形改变使来源失效，沿现有恢复路径重建。
- `DesktopMaterialScene` 把真实捕获按稳定工作区采样、模糊并读回独占 BGRA 帧，经容量为一的异步邮箱上传 WPF。面板尺寸变化只改变同一场景的几何和裁剪，不重建材质 HWND 或按每次面板尺寸更换纹理。工作区或强度变化会更新纹理或参数。
- `FolderSurface` 在同一 WPF 绘制场景内先画实时材质，再画现有头部／正文着色；文字、图标和控件维持清晰。着色 alpha 与模糊强度独立，零强度仍持续取得清晰实时后方画面。
- owned 前景的自身 `WM_WINDOWPOSCHANGING` 请求保持桌面层；不递归定位，不吞掉 WPF 的正常消息。创建、定位、OLE 及安全保留故障适配继续存在，退出先封闭异步邮箱，再在来源锁外关闭捕获。

## 当前验证边界

独立 Windows 编译、仓库约束和隔离业务分组由实施者运行；完整 CI、发布包、真实 UI／输入／OLE／系统及 Explorer 检查只由主代理串行运行。首次受限隔离业务运行因临时目录原子替换权限失败，原输出保留；随后仅提升该隔离命令权限，35 项业务检查通过。没有通过改动业务代码掩盖权限失败。

下一个实际入口是同一冻结产品完整包的 `--native-host-check`，随后验证遮挡层级、动态后方像素、透明输入、真实 OLE 和故障恢复。现有 failure／retention 检查中绑定旧父子结构的期待需要按新资源归属逐项迁移；不能把这些旧断言失败直接解释为新路径通过。

当前实现按每个 Folder 的稳定工作区分配 GPU／WPF 纹理；大工作区、多 Folder 的读回、内存和 UI 成本仍需实测。`IncludeSecondaryWindows` 缺少的平台尚无本切片的真实前景排除记录。本机 150%、144 组每组四轮、热点十二轮与三次独立复核、真实双向 OLE、系统／Explorer／应用重启及用户检查仍是后续门槛，不以本切片的编译或宿主断言代替。
