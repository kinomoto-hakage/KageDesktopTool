# 便签布局、收纳与阶段交接

第 12 号工单基点为 `587608f`，实现起点为 `7ccc0b0`，最终候选为 `8d92db2bf1f0f867581eb42c575194010e5303e0`。冻结包与最终运行记录均来自干净工作区。用户于 2026-11-24 确认本票检查完成。 [实施工单](../../.scratch/folder-desktop-upgrade-implementation/issues/12-notes-layout-and-stage-handoff.md)

## 冻结包与环境

Windows 11 26H2 构建 `26300.9974`，交互会话 `10`，单屏 `2560×1600`，工作区 `2560×1528`。便签 HWND 实测为 144 DPI（150%）。完整检查包位于 `.scratch/manual-review/notes-12-8d92db2/`，逐文件清单含 816 项。 [逐文件清单](../../.scratch/manual-review/notes-12-8d92db2/manual-review.json)

| 文件或包 | SHA256 |
| --- | --- |
| 完整包 | `661B75189127E9FF9FF0AC7382BFD9F2A776AFB796020BD033535F509560A8B0` |
| `KageDesktopTool.exe` | `01625C90369CFB2FFAF5EF55CC624F68C0B057471FF574B58354D68BF8CCD3A5` |
| `KageDesktopTool.dll` | `27CCB242266A0D490D3E1878A96A898D422731EC6EAACADB421A8F1B6EA26843` |
| `Kage.Workspace.dll` | `8F78955AD2A6C1A480DDB8CD116CC7BC5DA739532FAE5FE74DFBC9049767E8F7` |
| `checks.json` | `CFAECF7BBBE94CF654BDD4414DB0B66D219DF1473A12BE474E0A65D7C526F609` |

## 工程检查

- 完整 CI 通过。76 项隔离业务检查、Windows Release 重建、仓库约束及验证工具契约通过，编译为零警告、零错误。全量业务共 122 项通过。新增检查覆盖分隔线与外框独立、保存失败回退、八向物理边界、隐藏 Folder 仍占位、同屏书签召唤、重启恢复以及暂时无位后的自动重试。 [CI 日志](../../.scratch/check-runs/notes-12-8d92db2-ci/ci.log) · [全量业务日志](../../.scratch/check-runs/notes-12-8d92db2-ci/business.log)
- 规范审查的两项问题已处理。释放捕获前，实窗检查会确认捕获归属和 HWND 边界确实变化。人工模式在真实迁移或另选目录前验证目标仍在夹具内。
- 规格审查的四项初审问题及一项复核路径已处理。新建 Folder 使用剩余空位，标题栏左侧空白可以拖动，人工包约束迁移目标。显示恢复暂停编辑写入，保留草稿并停止套用旧坐标，现有临时展开遇到无位时保留展开意图及提示，空间恢复后按原尺寸重试。

| 检查 | 结果与证据 |
| --- | --- |
| 便签布局 | PID 40652，退出 0。核对 720×500 DIP 初始外框、470×320 DIP 最小外框、固定列表宽、长标题和长文、分隔线键盘档位与 UI Automation 范围、收纳失败保留正文、书签拖动及悬浮、普通窗口可覆盖、编辑中保持展开、键盘收纳及书签方向键、托盘找回。 [运行记录](../../.scratch/check-runs/20261123T215211-a4d56442/run.json) · [最小尺寸截图](../../.scratch/check-runs/20261123T215211-a4d56442/notes-layout/1/01-最小外框.png) |
| 正文编辑 | PID 16712，退出 0。真实中文 IME、标题、保存失败、不同条目的编辑现场及进程重启通过。第一次因普通窗口遮挡被拒绝输入，结束后通过同包恢复运行重试。外层 Shell 显示桌面操作结束后核对原前景窗口的最小化状态已恢复。 [运行记录](../../.scratch/check-runs/20261123T215233-266376d3/run.json) · [显示现场恢复](../../.scratch/check-runs/20261123T215233-266376d3/desktop-exposure-recovery.json) |
| 图片与动画 | PID 35504，退出 0。真实文件选择器、剪贴板及 OLE 拖入通过。OLE 检查核对正文实际命中，并等待目标接受复制后才松开。还核对容量上限、动画、撤销、导入中阻止收回及退出、收纳状态下的进程重启与原图。 [运行记录](../../.scratch/check-runs/20261123T215050-720b0227/run.json) · [检查日志](../../.scratch/check-runs/20261123T215050-720b0227/notes-images/1/编辑检查.txt) |
| 回收站、资源和迁移 | PID 16628、43632，均退出 0。核对坏图修复、回收恢复、永久删除和资源清理、最小尺寸容量入口、独立进程读取原图与位图、实际 Explorer 目录入口、真实设置迁移后的光标、滚动与撤销。 [运行记录](../../.scratch/check-runs/20261123T215050-720b0227/run.json) |
| Folder 布局与显隐回归 | PID 8656、43332，均退出 0。实窗布局事务回归覆盖接触停止、实际边界、捕获取消、保存失败回退，桌面显隐回归覆盖入口、占位和恢复。便签、书签与隐藏 Folder 的同屏共同占位由隔离业务联验。 [布局事务](../../.scratch/check-runs/20261123T215634-d98d94cd/run.json) · [桌面显隐](../../.scratch/check-runs/20261123T215645-10b7a47c/run.json) |

完整 CI 与真实输入串行。独立复核确认五份最终运行记录与完整包摘要一致，16 次受检进程均已退出，日志中记录路径的 13 个隔离夹具均已清理。原剪贴板由编辑、图片和资源场景的恢复代码在 UI 存活时核对，实际 Explorer 窗口只关闭本次打开的夹具窗口。 [最终复核](../../.scratch/check-runs/notes-12-8d92db2-ci/final-audit.json)

早期键盘失败显示，缺少扩展键标志的测试注入会触发小键盘的 Shift 行为。修正注入后实际收到 Shift+左并保存 24 DIP 的变化。早期 OLE 失败保留记录，最终包在拖入预览阶段保护便签并以实际复制就绪作为手势释放条件。补充的全量 Folder 几何实窗检查曾触及执行器的 160 秒上限，进程随后结束，日志核对输入、窗口、桌面与光标已恢复。该运行保留超时记录，当前候选的定向事务回归独立通过。 [键盘首轮](../../.scratch/check-runs/20261123T210720-464714b7/run.json) · [OLE 原包重试](../../.scratch/check-runs/20261123T214438-e2bda49f/run.json) · [几何超时记录](../../.scratch/check-runs/20261123T214019-ef433bb7/run.json)

```powershell
./tools/windows/verify-ci.ps1
dotnet run --project tests/Kage.Workspace.Checks -c Release --no-build
./tools/windows/prepare-manual-review.ps1 -NotesStage -OutputDirectory .scratch/manual-review/notes-12-8d92db2
./verify-release.ps1 -PackageDirectory .scratch/manual-review/notes-12-8d92db2 -Suite notes-internal -FromCheck notes-images -TimeoutSeconds 180
./verify-release.ps1 -PackageDirectory .scratch/manual-review/notes-12-8d92db2 -OnlyCheck notes-layout -TimeoutSeconds 120
./verify-release.ps1 -PackageDirectory .scratch/manual-review/notes-12-8d92db2 -Resume 20261123T215233-266376d3 -TimeoutSeconds 150
./verify-release.ps1 -PackageDirectory .scratch/manual-review/notes-12-8d92db2 -OnlyCheck geometry-transactions -TimeoutSeconds 120
./verify-release.ps1 -PackageDirectory .scratch/manual-review/notes-12-8d92db2 -OnlyCheck desktop-visibility -TimeoutSeconds 150
```

## 用户验收

2026-11-24 用户确认本票检查完成并勾选剩余验收项，第 12 号工单关闭。用户验收以票据勾选为准。下方保留检查步骤及工程实测的覆盖范围。

若日常实例仍在运行，先从托盘正常退出。双击阶段启动器，保留整个检查包。检查数据存放在 `%LOCALAPPDATA%\KageDesktopTool-NotesReview\87769F8BAE75A2CE`，可用其中的「迁移目标」演练迁移。结束时从「Kage 便签人工检查」托盘菜单退出，随后可再次运行日常实例。 [阶段启动器](../../.scratch/manual-review/notes-12-8d92db2/打开便签阶段检查.cmd) · [包内说明](../../.scratch/manual-review/notes-12-8d92db2/人工检查说明.txt)

1. 检查长标题、长文和多图在最小尺寸下的显示与独立滚动，试用标题栏空白、外框各方向、分隔线和 Esc。
2. 收纳后用鼠标及纯键盘打开书签，切换左右侧并上下移动。从托盘找回后检查相同便签，再退出重启检查固定状态、书签与当前便签。
3. 用隔离 Folder 检查零间距、隐藏仍占位、同屏没有空位及腾出空间后的找回。打开普通应用和使用 Win+D 时检查桌面层级。
4. 用实际读屏核对 Tab 顺序、分隔线范围、书签和保存反馈。也可联验图片导入、回收与永久删除、迁移后继续编辑。

本机工程检查覆盖单屏 150% 和 WPF 自动化语义。实际读屏语音、其他 DPI、多屏和混合 DPI、物理拔屏、全部角边的物理 Esc、其他 Windows 构建缺少独立工程实测记录。第 10、11 号工单的跟踪状态及剩余检查仍见各自记录，其中包括实际跨 1 GiB 的容量提醒、常用第三方应用的 WebP 原图接收和硬件组合。日常便签入口继续按阶段门槛管理。 [资源验收](notes-resources-and-capacity.md) · [迁移验收](notes-migration-and-format-recovery.md)
