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
