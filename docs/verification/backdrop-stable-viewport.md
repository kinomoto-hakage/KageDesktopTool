# 稳定原生视口的产品验证

2026-10-27。票 01 仍在实施，本文不是产品通过结论。平台依据和原始反证见[呈现对照](backdrop-platform-boundary.md)，普通窗口层级的恢复包见[层级复测](backdrop-activation-zorder.md)。

## 范围

先仅对实际普通显示路径区分稳定原生 viewport 与业务可见 Panel；包括材质暂不可用时的普通回退。业务 Panel 坐标、尺寸、四向头部、布局／样式状态保持原边界。普通 alpha=0 输入 sibling、HRGN 和 OLE 责任仍只覆盖 Panel。材质实际启用时保留既有父子路径，当前仍存在缺边，不能借普通样式的检查通过关闭整票。

原生视口采用显示工作区，Surface 在无绘制包络内实时定位和缩放；同屏操作不以原生窗口逐步缩小裁切旧场景。视口之外的真实点击／滚轮／菜单／OLE、跨 Folder 输入、资源成本和显示环境改变均须另测。Window 的大矩形不能继续当业务 Panel，检查不能通过缩小采样区域或删去旧断言语义来求绿。

## 实现前红色检查

检查提交 `d17c54541e99e563781726b78de2a8519070acc2` 仅增加真实宿主断言，产品仍为父子恢复路径。完整 CI 已通过，主工作区日志为 `.scratch/check-runs/folder-upgrade-start/ordinary-viewport-red-d17c545-ci.log`。

完整红包 `.scratch/manual-review/folder-upgrade-01-viewport-red-d17c545-normal/`，806 项逐一回读。EXE SHA256 `6F38AA602CF1F195D69EBAD26D846738B6500804BCCD42A5F355F9B1078A105E`、DLL `1F52EFB18191B16CB0AA9C8D2FF5E20103412495FA3DE4249016DC08E5FEFACF`、完整包 `6E134F2C382EC7B64A95343DA433B67992FC7E444E87664AEBFFEB77ADF9B85B`。受限环境首轮 publish 的 NU1301／NU1900 网络拒绝失败保留在独立目录，未覆盖或混入正常权限完整包。

真实 `native-host` 运行 `20261027T183528-5968c194` 退出 1，明确失败于“普通前景使用稳定工作区包络，业务面板不再等于原生窗口尺寸”；此前真实 Explorer 挂接与输入归属断言均通过。原日志 `native-host/1/01-host.txt` 没有恢复失败记录，PID 7080 正常 Windows 权限原生核对为 Exited。原 run 保留 NeedsAttention／Failed，不用新源码 Resume 改判。

这项结构检查保护视口／Panel 边界；真实缺边回归仍须使用连续物理画面验证，不能只凭该断言变绿宣称修复。当前产品实现与新包实测待完成。

## 普通原型与同包初验

原型产品提交 `3be088a`，同步文档后的冻结提交 `32b7271`。Window.Content 改为无绘制 Canvas，Surface 按业务 Panel 实时定位／缩放；实际普通路径的 native HWND 采用显示工作区包络，材质实际启用时仍走原父子路径。输入 sibling 和 HRGN 保持 Panel 大小。采样线程只读 UI 复制的不可变 Panel 观测，逐帧 CSV 同时保留原生矩形、Panel 前后矩形、累计变化包络与各观测 QPC；不以业务记录代替实际可视树位置。

完整 CI 与 806 项完整包构建通过。包 `.scratch/manual-review/folder-upgrade-01-ordinary-viewport-32b7271/`，EXE `9DBA9177CD797E6FFA08F67FF6501791C2A5D0EF34E32D3872DF75DFAE3EF0B5`、DLL `C9EBD1B95EDBA1084284573C17576338C4D41150AD8322611E5BBD128BA8BCCD`、完整包 `97FF429DCE22C1321677FF768FA3263B28472362F2184BBCF14B573E71A924AE`。

| 同包运行 | 结果 |
| --- | --- |
| `193858-6c2d58a8` native-host | 稳定工作区 viewport、实际 Panel、材质切换与资源关闭通过 |
| `193917-d9be64df` transparent-input-external | 真实透明头部／正文输入、Ctrl+A、框选、菜单／滚轮及独立后方蓝→绿通过 |
| `194031-e0ebd4fe` transparent-ole | 透明空白落点、Folder 间、Explorer 与实际桌面双向 OLE，文件／快捷方式／目录、落点、冲突／取消及字节通过 |
| `194440-9a039b59` transparent-input-failures | 创建／定位故障后恢复、双定位失败释放捕获且无残留透明输入层通过 |

上述 ID 均以 `20261027T` 为日期前缀。四主进程 14124／44432／22128／33336 原生核对 Exited，外部背景进程 44904 独立记录 exitConfirmed，恢复日志完成。原始 15 文件逐项核验保存主工作区 `ordinary-viewport-32b7271-initial-archive/`，同级 `ordinary-viewport-32b7271-first-checks.json` 绑定源码及相同包摘要。这些是原型初验，不能拼成下一包的最终通过。

## 普通专用画面及遮挡检查

检查扩展 `ed05eac` 仅增加 `--plain` 的 smoke／zorder 入口，产品实现未变；旧完整 144 矩阵、热点和默认毛玻璃语义保持。新包 `.scratch/manual-review/folder-upgrade-01-ordinary-ed05eac/` 的完整 CI 通过，EXE `3E4D093C0FADCEC9845ED04FF271715DE23CE9BB60BE3489DEA0E1D16B65164C`。

- `20261027T195248-b80a8407` 的 plain-host-zorder 通过：普通应用在实际点击、Ctrl+A、正式改名输入／取消后保持覆盖，文件字节保持，PID 19288 已退出，输入／窗口恢复。
- `20261027T195422-1bdda0af` 三场 Bottom、100% 透明、每场四轮，GDI 分别 378／270／268 帧，全部 coverageComplete，无队列溢出；独立 monitor 配对 `monitor-smoke-20261027T195420-800cbfa1` 保存 1,021 帧、dropped=0。两进程 23416／8576 正常退出、会话恢复。
- GDI 全部 916 PNG 恰有 31 个不同完整文件 SHA，独立代理逐张打开全部 31 原图，覆盖全部不同图像内容。按首 GDI qpcStart 至末 qpcCaptured 匹配的 monitor 交互区共 800 帧，同样 31 个不同完整 SHA，独立打开复核且逐项核验全部 1,021 原始 PNG 的 CSV 摘要。有限交互样本未确认旧工具栏、缺边或分隔线残影；contact sheet 仅供定位，未按邻近 native 几何裁切定性。

**运行整体仍未视觉通过。** 初始化 monitor `000078.png` 的面板偏右下，SHA256 `7880275819F0860E8D7A1997DD4722FF01927DA6E89B6E1D16F0901AE751432E`，比首 GDI 早 504.9669 ms；`000079.png` 位置已正确。078 的 1,873 个非蓝像素平移 `(-342,-342)` 后与 079 对应像素逐 ARGB 一致，说明是整体位置暂态。此生命周期问题单独保留，不能因为不在交互窗口内就忽略，也不能冒称是交互缩放失败。当前先建立自动启动偏移反馈，再检验默认 native 位置暴露、WPF 显示缓存与 DPI 三项预测。

本节仍不覆盖四向／透明度完整矩阵、三次热点、最终同包系统恢复或阶段用户检查；材质原有缺边也仍未修复。
