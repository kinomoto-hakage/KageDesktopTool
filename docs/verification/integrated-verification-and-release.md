# 第 16 号工单整体验收记录

工单正在验收。2026-11-28 用户要求依原工单完成全部项目，现已恢复最终同包验收。旧候选的通过和失败记录按各自的包身份保留。[工单](../../.scratch/folder-desktop-upgrade-implementation/issues/16-integrated-verification-and-release.md)

## 完整候选 `610e9ac`

源码 `610e9ac0bcaf575fa2aeef16644ea4135aec7c1b`。Windows 11 x64，交互会话 15，单屏 2560×1600，实际 144 DPI（150%）。完整包 SHA-256 为 `2D8C31440CFD7F2C3407C4A465C759A0988E5978CAD8491EF6841ED78B37D68D`，ZIP 为 `DCF8F337CFF8B7673E31077B704D3E727691F1D24B92EE3C48CC9E338AF530EE`。[摘要及组件清单](../../.scratch/check-runs/integrated-release-16/official06-package.json)

| 范围 | 实际结果 | 原始证据 |
| --- | --- | --- |
| 完整 CI、业务与包体 | 通过完整 CI、123 项隔离业务和 ZIP 校验 | [CI](../../.scratch/check-runs/integrated-release-16/official06-ci.log) · [业务](../../.scratch/check-runs/integrated-release-16/official06-business.log) · [解压](../../.scratch/check-runs/integrated-release-16/official06-archive-detail.txt) |
| 毛玻璃及普通 Folder 恢复 | 用户分别按实体 Win+D。Explorer、展开折叠、拖动、缩放、托盘和双向 OLE 均通过。两次退出 0，清单为 `Completed` | [毛玻璃](../../.scratch/check-runs/20261128T102216-f0d9822f/run.json) · [普通](../../.scratch/check-runs/20261128T102334-ac388e06/run.json) |
| 锁屏、用户解锁及托盘 | 收到同会话 WTS 7／8。锁屏前后 Win+Tab 和 Alt+Tab 画面各有一个统一任务，保留记录并恢复托盘，原进程和夹具清除。原执行器按取证约定退出 2 | [运行](../../.scratch/check-runs/20261128T102524-86f011ba/run.json) · [恢复](../../.scratch/check-runs/integrated-release-16/official06-lock-inspection.json) · [画面](../../.scratch/check-runs/integrated-release-16/official06-lock-visual-comparison.png) |
| 空任务冷启动及显隐 | 六次首先打开 Alt+Tab，初帧、稳定帧均显示 B 图标与「无 Folder」。隐藏后使用状态图，恢复后显示真实 Folder。便签切换、收纳、隐藏和删除的已核对画面未见旧便签残留 | [冷启动](../../.scratch/check-runs/integrated-release-16/official06-cold-offline-review.png) · [Alt+Tab](../../.scratch/check-runs/integrated-release-16/official06-previews-alt-offline-review.png) · [Win+Tab](../../.scratch/check-runs/integrated-release-16/official06-previews-win-offline-review.png) · [任务栏和 Peek](../../.scratch/check-runs/integrated-release-16/official06-preview-peek-offline-review.png) |
| 激活、退出及范围恢复 | 取证显示模态获焦、保存失败阻止退出、无草稿后释放任务。虚拟桌面集合与原范围恢复。Explorer 后托盘恢复，独立新进程恢复隔离记录和内容。保留原退出 2 | [批次](../../.scratch/check-runs/integrated-release-16/official06-shell-batch.log) · [激活与退出](../../.scratch/check-runs/integrated-release-16/official06-activation-offline-review.png) · [虚拟桌面及恢复](../../.scratch/check-runs/integrated-release-16/official06-virtual-recovery-offline-review.png) |
| 容量阈值 | 首次显示提醒后，观察器遇到原子保存期间的共享占用。仅对此失败用例独立重试，实际分配 `1,083,179,008` 字节，便签显示达到 1 GiB 且允许保存。通过 UI Automation 新建后实读两条便签，进程退出 0 并清除隔离目录 | [首次运行](../../.scratch/check-runs/integrated-release-16/official06-capacity-new-check-first.json) · [重试](../../.scratch/check-runs/integrated-release-16/official06-capacity-new-check.json) |
| 样式窗口预览 | 一次 Alt+Tab 样式卡为黑图，同阶段 Win+Tab 正常，保留该包的失败 | [原始运行](../../.scratch/check-runs/20261128T102826-7f5879a8/run.json) · [Alt+Tab 画面](../../.scratch/check-runs/integrated-release-16/official06-entry-alt-offline-review.png) |

## 仅补查的预览修复

- 独立诊断构建里的「已有 Folder 后冷启动」初帧及稳定帧均显示可见 Folder，未复现审查指出的时序风险。修订在显示刷新结束后补核对缓存，并让恢复检查按稳定 Folder ID 沿用合法重建后的 HWND。[实图与踪迹](../../.scratch/check-runs/20261128T151358-3b4b3cbb/run.json)
- 样式修订在模态完成布局后主动提交当时的缩略图。只补查关闭设置原生提示再打开样式的过渡，实拍 Win+Tab 与 Alt+Tab 都显示样式窗口。实际 DWM 先拒绝未经请求的 `320×200`，收到 `286×179` 请求后可提交。独立图审仍保持原运行的退出码 2。复审后将主动提交限于同一可见模态，并在位图生成后校验版本与窗口。此后的代码以编译核对留证，未重复已通过的实窗。[针对性运行](../../.scratch/check-runs/20261128T151730-08d87942/run.json) · [双界面实图](../../.scratch/check-runs/integrated-release-16/style-preview-targeted-repair-comparison.png) · [DWM 官方接口说明](https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/nf-dwmapi-dwmseticonicthumbnail)

## 已通过记录与正式门槛

背景完整 144 组各四轮、热点三次独立复核合计 37,890 帧，属于 `97f2e9f`。便签、三视图、平铺双向 OLE、显隐及 384 次行吸附缩放有 `3c49453` 的原始通过记录。只读库存标记 73 个入口已有其他候选的原始通过，另有同包实体检查及图审入口。保留各包及来源，尚无一个含最新修订、符合原约定的完整包完成全部组合。DPI 100%／125%／200%、物理多屏、混合 DPI、主屏切换、负坐标屏、物理热拔插及其他 Windows／显卡／HDR 组合仍缺真实环境。最终用户整体验收尚未执行。[旧背景审计](../../.scratch/check-runs/integrated-release-16/official03-backdrop-audit.json) · [吸附原运行](../../.scratch/check-runs/20261127T220040-c0233d31/run.json) · [分类库存](../../.scratch/check-runs/integrated-release-16/official06-coverage-state.json)

2026-11-28 用户确认保留最终完整包的同包验收门槛，暂缓发行。工单继续待验收，已经通过的原始记录保留。本轮未发布 GitHub Release 或版本标签。[当前公开发行](https://github.com/kinomoto-hakage/KageDesktopTool/releases/tag/v1.1.3)

## 本地候选 `e1efa01`

源码 `e1efa010d8ea95efb8cb998b8679a50ce35bd91e`。Windows x64 自包含候选和逐文件摘要已生成，打包期间没有启动已通过的检查入口。完整包 SHA-256 为 `DE768C839A84244C0BD79ACBF77A22A0ECB4C0A638C728FD4E474E4080010E58`，ZIP 为 `2E033B9E82C8169131920A3C5575D8C5C80FDE3522056AB6B40510C2DF8126D3`。本包仍待同包验收及用户整体验收。[候选 ZIP](../../releases/ticket-16-e1efa01/KageDesktopTool-win-x64-1.2.0.zip) · [包身份](../../.scratch/check-runs/integrated-release-16/official07-package.json) · [编译与打包](../../.scratch/check-runs/integrated-release-16/official07-build-and-package.log) · [原进程恢复核对](../../.scratch/check-runs/integrated-release-16/reviewed-shell-runs-20261128.json)

2026-11-28 随包检查清单、完整目录和 ZIP 重新计算的摘要均与冻结记录一致。ZIP 在含空格的临时目录解压后，逐文件校验及自包含运行检查通过。源码与工作区变化仅涉及验收记录。完整 CI 首轮在沙箱的文件原子替换阶段报设备对象错误，正常 Windows 权限下独立运行通过，构建为 0 警告、0 错误。[摘要复核](../../.scratch/check-runs/integrated-release-16/official07-identity-recheck.json) · [解压核对](../../.scratch/check-runs/integrated-release-16/official07-archive-detail.txt) · [沙箱原运行](../../.scratch/check-runs/integrated-release-16/official07-ci.log) · [正常环境 CI](../../.scratch/check-runs/integrated-release-16/official07-ci-native.log)

另在正常 Windows 权限下运行未按分组筛选的业务检查，123 项通过，包含不同卷上的真实迁移、较新工作区格式保护及永久删除防复活。[全量业务日志](../../.scratch/check-runs/integrated-release-16/official07-business.log)

## 审查发现与定向核对

- 原实现的便签改名与恢复锁定实窗复现，已选中另一条便签时仍保留前一条的标题编辑框。初次修复验证确认锁定期间仍保留原便签和标题草稿，解锁后发送 Enter 前未核对编辑框焦点，原条目落盘尚待重试。原失败、IME 和光标恢复记录保留。[原实现](../../.scratch/check-runs/20261128T155343-a8d8f5f1/run.json) · [修复初次核对](../../.scratch/check-runs/20261128T202000-fae05641/run.json)
- 跨进程已读回完整 GIF 与对应静态帧。追加的 WebP 用例在等待粘贴落盘时超时，原步骤未核对默认便签正文焦点，复试会先显式核对。原剪贴板已写回并实读。[原运行](../../.scratch/check-runs/20261128T202150-03c25e54/run.json)
- 独立诊断构建的已有 Folder 冷启动中，逐图核对 Alt+Tab 初帧和 Win+Tab 稳定帧都显示保存的 Folder，样式窗口在两个界面中均显示有效内容。采集器原退出码 2 及恢复记录保留，各图只证明该诊断构建。[取证与恢复](../../.scratch/check-runs/20261128T202311-4e1656b9/run.json)

## 本地候选 `e1c434c`

源码 `e1c434c4432c72d94a95d0fcf7738d02e4adbaaf`。与前一候选相比，包含便签草稿保护和上述验收用例。版本为 `1.2.0`，Windows x64 自包含。完整包 SHA-256 为 `1AD46EC5C95A2ADAF29F85C5AFA18274C5C34BE3506AC9188CDC793F31016325`，ZIP SHA-256 为 `A1F3279F61813B4ADE3D1859061925437294FDBA709BD808C82926AF5405B79F`。打开 ZIP 的逐文件校验和包内运行时自检通过。实窗组合回归和用户验收仍待执行。[最新候选 ZIP](../../releases/ticket-16-e1c434c/KageDesktopTool-win-x64-1.2.0.zip) · [包与组件身份](../../.scratch/check-runs/integrated-release-16/official08-package.json) · [解压记录](../../.scratch/check-runs/integrated-release-16/official08-archive-detail.txt)

冻结提交的完整 CI 与 123 项不筛选业务检查通过，包含跨卷根迁移。对上述确切包运行 `publish` 入口，退出码 0。四次诊断各自保留包摘要、原进程身份、退出码及夹具清理与桌面恢复证明。下一批从 `notes-editor`、`notes-resources` 和 `unified-task-activation-exit` 实窗开始，后续继续背景 144 组和热点三次独立复核、全部组合与实体恢复。[完整 CI](../../.scratch/check-runs/integrated-release-16/official08-ci-native.log) · [全量业务](../../.scratch/check-runs/integrated-release-16/official08-business.log) · [同包自检](../../.scratch/check-runs/20261128T203312-b90e530b/run.json) · [诊断恢复核对](../../.scratch/check-runs/integrated-release-16/recovery-title-targeted-recovery-audit.json)

## 2026-11-29 同包取证 `6698b64`

源码 `6698b649cd78d7d29baf233cc0ca522e4aaaa493`，整包 SHA-256 为 `F4B9B1279BACA22439B2BAB4C4505CB89C5777DB8383FF6A4E824C5F2B7B22A5`。真实环境为 Windows 11 x64 `26300.9974`、单屏 2560×1600、150%（144 DPI）。[包与组件身份](../../.scratch/check-runs/integrated-release-16/official10-package.json)

| 验收范围 | 本包记录 |
| --- | --- |
| CI、业务和包 | 完整 CI、123 项隔离业务、ZIP 内 812 个文件的校验和运行时自检通过。[CI](../../.scratch/check-runs/integrated-release-16/official10-ci-native.log) · [业务](../../.scratch/check-runs/integrated-release-16/official10-business.log) · [ZIP 校验](../../.scratch/check-runs/integrated-release-16/official10-archive-detail.txt) |
| 背景及通用实窗 | 144 组各四轮，热点六组各十二轮、独立三次，共 792 轮和 37,890 帧，自动筛查未标记异常。核对了连续几何变化帧及三次原着色热点。67 项通用检查退出 0，各原进程已核对退出。[背景审计](../../.scratch/check-runs/integrated-release-16/official10-backdrop-audit.json) · [代表帧](../../.scratch/check-runs/integrated-release-16/official10-matrix-transition-core.png) · [三个原着色热点](../../.scratch/check-runs/integrated-release-16/official10-hotspot-transition.png) · [67 项原运行索引](../../.scratch/check-runs/integrated-release-16/official10-sweep-audit.json) |
| 实体 Win+D、Explorer 与锁屏 | 普通组和毛玻璃独立复试均退出 0，确认宽高落盘、Explorer 恢复与双向 OLE。单屏 150% 下纵拖 120 个物理像素，预览正文高度从 260 增至 340 DIP，松手按完整行吸附到 288 DIP。锁屏和用户亲自解锁均记录到 WTS 通知，逐图确认前后均只有一个统一任务，记录及系统恢复已核对。[普通组](../../.scratch/check-runs/20261129T121346-a8cc384a/run.json) · [毛玻璃首轮失败和复试](../../.scratch/check-runs/20261129T120852-9e8f14b3/run.json) · [锁屏复试与恢复](../../.scratch/check-runs/20261129T121713-b4af623d/run.json) · [锁屏前后实图](../../.scratch/check-runs/integrated-release-16/official10-lock-comparison.png) |
| 便签 | 工作区恢复锁定前后的草稿保留、恢复后写回原便签并重启读取，以及 WebP 原始动画和静态帧独立进程接收均通过。实际占用 1,085,407,232 字节后，提醒出现并能新建、保存。首次读盘争用及恢复另留证。[编辑](../../.scratch/check-runs/20261129T124955-ab705b69/run.json) · [图片资源](../../.scratch/check-runs/20261129T125137-6eeb35dc/run.json) · [容量复试](../../.scratch/check-runs/integrated-release-16/official10-capacity-new-check-retry.json) · [容量首轮恢复](../../.scratch/check-runs/integrated-release-16/official10-capacity-first-restoration.json) |
| Shell 发行阻塞 | `unified-task-entry` 的设置 Win+Tab 有内容，Alt+Tab 为黑卡。完整组合取证曾被其他应用遮挡，Explorer 恢复取证两次在原托盘定位处失败。原截图、失败和恢复记录保留。[设置黑图](../../.scratch/check-runs/integrated-release-16/official10-shell-entry-visual-0.png) · [完整组合原运行](../../.scratch/check-runs/20261129T133643-1f271fd1/run.json) · [恢复首轮与复试](../../.scratch/check-runs/integrated-release-16/official10-shell-final.log) |

为设置等可见 WPF 工具窗口补充主动缩略图提交，保留代际和窗口身份复核。诊断构建拍到正常设置 Alt+Tab 初帧、稳定帧和 Win+Tab，已核对诊断包中的便签收纳、隐藏、删除与 Peek 画面。基线诊断也有一次正常画面，原始黑卡按间歇性实证保留。托盘诊断采用稳定的实际按钮定位，完成 Explorer 恢复和同包独立进程重启取证。各诊断构建均使用各自摘要。[设置对照](../../.scratch/check-runs/integrated-release-16/settings-modeless-preview-ab.png) · [设置非模态初帧](../../.scratch/check-runs/integrated-release-16/settings-final-shell-cold.png) · [预览完整诊断](../../.scratch/check-runs/20261129T135311-a0384549/run.json) · [托盘与重启诊断](../../.scratch/check-runs/20261129T135121-3cf3b7c8/run.json) · [DWM 缩略图接口](https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/nf-dwmapi-dwmseticonicthumbnail)

## 最新本地候选 `0acd8fa`

源码 `0acd8fa9532cbacb37fa06002b392369f3f74304`。设置预览及检查收尾修订已提交。随包离线日志、发行说明稿及硬件限制已核对，拟发行日期为 2026-11-29，实际正式发布日期仍待发行时确认。已编译并打包 Windows x64 自包含候选，整包 SHA-256 为 `28896CD6F3E08D7EA0A0E28E55001F9EDA1B62E6EB856E70987471B5E0AD92BE`，ZIP SHA-256 为 `351E056D2A4239C54BC7514120EA2019D906B438649154606B187BCC2009BD88`。[本地 ZIP](../../releases/ticket-16-0acd8fa/KageDesktopTool-win-x64-1.2.0.zip) · [包身份与组件摘要](../../.scratch/check-runs/integrated-release-16/official11-package.json) · [编译打包](../../.scratch/check-runs/integrated-release-16/official11-build-and-package.log) · [发行说明稿](../release-notes/v1.2.0.md)

用户要求保留已通过结果，专项也无需再做。新包仅进行了编译、打包和身份核对。旧候选及诊断结果仍归原包身份。原工单的最终同包回归及用户整体验收门槛继续保留，正式发行暂缓。
