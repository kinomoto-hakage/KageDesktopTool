# Folder 有效显示：02 验收

日期：2026-10-18。票据：[02：统一布局预览并保持提交交接](../../.scratch/folder-effective-display/issues/02-layout-and-transition.md)。受测生产提交：`154413fee5f38c7595135ca57fa50e45575fcbc9`，已包含集成分支的 `563e247`。03 的窗口重建、旧请求隔离与完整系统组合仍待交付。

## 生产接入与状态轨迹

`IFolderDisplay` 统一正式／有效样式／当前布局三种来源，以及完整刷新、预览、环境重试／重建、DPI 重投影五种目的。`Runtime` 继续持有当前布局会话和原始拥有窗口，通过 `CurrentLayoutForDisplay` 确认当前拥有关系；同会话其他 Folder 读取各自快照，目标不必等于拥有窗口。`Preview` 不再直接应用几何，环境入口不再挑选样式来源，头部删除了独立几何缓存、预览缓存和 `RefreshFrostedEnvironment` 兼容入口。

环境与 DPI 请求重新读取活动来源，没有活动来源时沿最近已交付的有效状态；结束会话不清该记录。获准完整刷新才交接新正式状态与真实内容。内容、图标及 DPI 策略单独表达：完整刷新更新真实内容；预览与效果恢复复用内容和图标；DPI 重投影仅在既有允许条件且缩放确实变化时更新图标。实际显示成功返回后才更新最近记录，不把意图当作真实 HWND 或效果状态。

同一生产 interface 的记录目标轨迹使用真实 `DesktopWorkspace`、外观／布局事务、JSON 存储和内容目录，覆盖三来源、非法输入、过期、后来布局合并、保存失败／重试／成功、当前会话提交中、结束后的环境交接、完整刷新避让及 DPI 策略。布局提交用外部存储边界暂停，确认正式快照与磁盘仍为旧值时环境恢复继续读取真实当前布局，不以提前手动结束会话替代提交中状态。记录目标只证明显示决策与内容授权。

原有拖动、缩放、Esc、松开、丢捕获、同步重入和至多一次完成逻辑保持原入口；工作区事务、合法放置、持久化、计时器和原生宿主协议均未修改。当前拥有窗口被替换或原生失效时的完整身份收敛由 03 验证并补齐。

## 隔离检查与 Windows 构建

`tools/windows/verify-ci.ps1` 通过：33 项隔离业务检查，43 项仓库检查／45 个入口核对，PowerShell 语法与执行器契约通过；Windows Release Rebuild 为 0 警告、0 错误。恢复时首次在受限沙箱直接执行业务检查遭遇临时 JSON 原子替换权限错误；正常权限复验全部通过，没有将沙箱错误判为产品故障。

中断接手时本工作树有七份未提交修改和旧 `build-2e2175e5fc94484dbbf10eb873736e87` 构建目录，无原 `run.json`，没有仍在运行的检查进程；修改全部保留后继续补齐轨迹与真实验收。旧构建作为历史产物保留，不能当作本次代码已通过的证据。

## 真实串行验收

全部检查由 `verify-release.ps1` 对同一完整包运行，原始 `run.json` 保存提交、工作区修改、EXE／完整包／清单摘要、PID、启动时刻、退出码和证据。以下表格中的运行均对应受测提交 `154413f`；前十项工作区干净，末两项只多出本验收文档草稿，没有生产修改。

| 检查 | 运行 ID | 结论 |
| --- | --- | --- |
| `effective-display-transition` | `20261018T130353-6376fc7f` | 真实鼠标拖动、松开并进入存储提交；暂停提交时效果关闭／恢复保持当前几何；真实蓝绿背景像素跟随；样式会话结束后窄交接无瞬时回切；内容输入避让与后续正式位置／新增目录内容交接通过。 |
| `layout-input` | `20261018T130419-d1aa7afb` | 真实自由拖动、最近空位、分隔线、Esc、丢捕获、保存失败与重启通过。 |
| `frosted-capture` | `20261018T130424-323013e9` | 真实原生透明捕获、捕获转移、效果暂停销毁捕获窗口、系统取消和松开均沿既有提交，反馈至多一次。 |
| `style-layout-feedback` | `20261018T130430-28b20021` | 样式跨两个轮询周期回切次数为 0；预览期间真实新增内容可见；四向厚度与尺寸边界通过。 |
| `frosted-system` 默认模式 | `20261018T130454-04ac99dd` | 受控环境事实经真实 Runtime／HWND，最新草稿、保存失败和 15 次暂停／恢复通过。 |
| `display-dpi` | `20261018T130457-c4da7fa1` | 当前实机布局、度量和物理几何通过；额外注入仅证明换算。 |
| `frosted-dpi` | `20261018T130501-91b0391f` | 当前单屏 150% 真实绘制、几何、命中与毛玻璃路径通过。 |
| `frosted-content` | `20261018T130504-f3df1c93` | 真实双击、选择、多选、滚动、原生菜单、改名与删除、Shell图像以及文件字节保护通过。 |
| `frosted-ole` | `20261018T130614-bf89fbef` | 真实 OLE、透明背景输入和实际文件移入／移出通过。 |
| `native-host-retention` | `20261018T130637-99f138a9` | 统一环境入口仍保留唯一背景、故障恢复、删除与退出终结保护。 |
| `native-host-failure` | `20261018T130644-d2c74ffd` | 创建、挂接、定位故障及当前预览恢复、捕获和真实后方像素通过。 |
| `native-host-failure-ole` | `20261018T130714-c7ade3d7` | 原生失败／降级与真实 OLE 组合通过。 |

新增真实交接证据 `02-transition.txt` 中，提交尚未完成时实际采样点 `(462.5,383.6)` 从蓝 `RGB(0,0,139)` 变为绿 `RGB(0,100,0)`；两张真实屏幕截图经前景稳定／无遮挡核验。样式事务保存成功、会话关闭而对话框尚未关闭的窄交接，环境重建与 DPI 通知的 HWND 瞬时回切次数为 0。内容区域真实按下期间，后来正式位置已经变化，环境请求仍显示旧获准几何与原内容；松开后获准完整刷新显示新位置与真实新增内容。

受测完整包在本票工作树 `.scratch/check-runs/build-f2ede922922f43bba43fd3d5d3a893eb/Release/net10.0-windows10.0.19041.0/win-x64/`：

```text
EXE SHA256: E22748AF1ADD03F803CB68FEAB075D4FFE3B3545910BECE5FF960405AB0C6A1C
完整包 SHA256: A03BE25C81BFC36EB85B76E469A771245C0219425D89FC790FAEFDEE4BEF0134
清单 SHA256: E75C2D28CEECAF12F0A9E773FBFD0178E03699A4C683EB5F78B37A198CEA2E74
```

## 恢复与边界

十二项运行全部 `Passed`，执行器与检查进程均已退出，无实机失败或重试。新增组合夹具登记并完成存储边界释放、鼠标松开、样式关闭、运行时／背景终结及桌面恢复；其余原始日志核对未报告恢复失败，原内容字节保持。所有原始完整包及运行目录由本票工作树 `.scratch/check-runs/handoff.json` 列出，现已完成下述主工作区归档。apphost 摘要不能单独代表产品 DLL 与资源，归档同时复核完整包摘要。

实际硬件为单屏 2560×1600、工作区 2560×1528、150%。本轮环境事实控制未修改真实系统设置或重启 Explorer；真实设置／Explorer 组合由 03 收敛。多屏、混合 DPI、物理拔屏、系统缩放／分辨率切换、HDR、其他 Windows 版本及第三方动态壁纸组合未实测，记录目标与模拟度量不扩大此结论。

## 主工作区归档核验

2026-10-18 将本票 `4c987f3` 快进合入 `codex/folder-effective-display` 后，按原 `handoff.json` 复制十二个完整运行目录、两个完整构建目录及 `handoff.json`／`latest.json`。共 742 个原始文件、302,871,864 字节，每个文件的源与归档 SHA256 均一致；所有 `run.json` 保留原字节及原路径字段。归档索引逐文件记录原路径、归档路径、大小与两份摘要，并保留每次运行的原提交、完整包／EXE／清单摘要及进程身份核对结果。

确切路径（均位于主工作区，不依赖本票 worktree）：

```text
归档根目录：D:\UserFiles\Desktop\CodexWorkSpace\KageDesktopTool\.scratch\check-runs\effective-display-02-archive\
归档索引：D:\UserFiles\Desktop\CodexWorkSpace\KageDesktopTool\.scratch\check-runs\effective-display-02-archive\archive-index.json
最终受测包：D:\UserFiles\Desktop\CodexWorkSpace\KageDesktopTool\.scratch\check-runs\effective-display-02-archive\build-f2ede922922f43bba43fd3d5d3a893eb\Release\net10.0-windows10.0.19041.0\win-x64\
受测 EXE：D:\UserFiles\Desktop\CodexWorkSpace\KageDesktopTool\.scratch\check-runs\effective-display-02-archive\build-f2ede922922f43bba43fd3d5d3a893eb\Release\net10.0-windows10.0.19041.0\win-x64\KageDesktopTool.exe
中断遗留包：D:\UserFiles\Desktop\CodexWorkSpace\KageDesktopTool\.scratch\check-runs\effective-display-02-archive\build-2e2175e5fc94484dbbf10eb873736e87\Release\net10.0-windows10.0.19041.0\win-x64\
```

上表十二个运行目录均位于归档根目录下对应的运行 ID，原记录为各目录的 `run.json`。归档包通过 `Read-CheckPackageStamp` 复算，最终受测包的完整包、EXE、清单摘要与前述三项摘要以及十二份原始运行记录全部一致。中断遗留包完整包摘要为 `8E061B7AE55232DAD6FD5E3EED2B984D7A29405D90525259D93F045656BB0500`，同样核对复制一致，但没有对应运行记录，不能作为本次代码通过证据。

逐一核对十二次尝试的 PID、启动时刻及 EXE 路径，没有匹配的存活检查进程；另核对本票源包／归档包路径，没有仍在运行的检查实例。本次仅归档与核验原始证据，没有重新运行桌面检查，也没有修改生产代码或删除 worktree。
