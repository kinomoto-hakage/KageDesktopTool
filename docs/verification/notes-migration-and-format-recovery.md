# 便签整体迁移、格式保护与中断恢复

第 11 号工单基点为 `92fc0e2`。实现提交为 `0ec3ab0`，冻结候选为 `3cd53207333a6c4ee92470b0ed2966e4669c674c`。候选打包及实窗检查时工作区干净。便签仍通过内部检查入口使用，完整便签阶段的用户验收归第 12 号工单。 [实施工单](../../.scratch/folder-desktop-upgrade-implementation/issues/11-note-migration-and-format-recovery.md)

## 冻结包与环境

Windows NT `10.0.26300.0`，交互会话 `10`，单显示器 `2560 × 1600`，工作区 `2560 × 1528`，便签实窗 DPI `144`（150%）。包目录为 `.scratch/manual-review/notes-11-3cd5320/`，开发构建。逐文件验收清单记录了 815 项摘要，包括资源、DLL 和检查清单。 [逐文件清单](../../.scratch/manual-review/notes-11-3cd5320/manual-review.json)

| 文件或包 | SHA256 |
| --- | --- |
| 完整包 | `43EE61E83B9F6D0B42590F34743C5F077E01E2C47689BBCFF702669A8388ECB2` |
| `KageDesktopTool.exe` | `642CC67A9462C1D36F2BDB59EE616FB8347B76EC0E4A1A7ECE93FA0F9ECEAD4B` |
| `KageDesktopTool.dll` | `8534503A557F7F34849C1A5F752CD66B101A656B86139176A2BA74FCEEAB0FEC` |
| `Kage.Workspace.dll` | `8986559C6EC6892BECAD57BF9827FB58F033E6EC506EE2C372521F3B87936640` |
| `checks.json` | `8941E23E362463E65A99DD4D303E56401EA61D7367049897CF2342AD8709C410` |

## 验证结果

| 检查 | 结果与证据 |
| --- | --- |
| 仓库 CI | 72 项 CI 业务检查通过，Release 重建 0 警告、0 错误，仓库和 Windows 执行器契约通过。 [CI 日志](../../.scratch/check-runs/notes-11-verified-3cd5320/ci.log) |
| 全量隔离业务 | 118 项通过，包含跨盘、进程中断后显式恢复、提交后使用新根并提示残留、源变化、损坏隔离、旧索引防复活，以及新进程核对后清理格式保护副本。 [业务日志](../../.scratch/check-runs/notes-11-verified-3cd5320/business.log) |
| 便签与 Folder 跨盘 | 用冻结包的工作区组件将隔离数据从 C 盘迁入 D 盘，核对 Folder 和便签身份、正文及 291 字节 GIF 摘要。另用真实文件占用阻断升级保护预检，确认原索引摘要不变，解除占用后保存成功。 [跨盘与占用记录](../../.scratch/check-runs/notes-11-verified-3cd5320/note-cross-volume.json) |
| `notes-migration` | `20261123T190620-d82bad37`，PID 22872，退出 0。真实设置入口提交后保留当前便签、光标及滚动，真实 Ctrl+Z 和 Ctrl+Y 有效。永久删除并清理原图、迁移根目录后，两个独立进程实读完整三帧 GIF 和 `32×32` 位图。核对两处 Explorer 目录入口及剪贴板、输入、光标恢复。 [运行记录](../../.scratch/check-runs/20261123T190620-d82bad37/run.json) · [实窗明细](../../.scratch/check-runs/20261123T190620-d82bad37/notes-migration/1/编辑检查.txt) |
| `root-migration` | `20261123T190650-9c290592`，PID 47556，退出 0。实际设置迁移、进度、取消及保留快捷方式目标恢复通过。 [运行记录](../../.scratch/check-runs/20261123T190650-9c290592/run.json) |
| `migration-recovery` | `20261123T190656-1a8ec30b`，PID 2324，退出 0。实际恢复入口、失败重试、Explorer 定位与原文件及快捷方式核对通过。 [运行记录](../../.scratch/check-runs/20261123T190656-1a8ec30b/run.json) |

完整 CI 与实窗检查串行执行。原生进程查询确认上述三个实窗进程及前次失败进程均已退出。实验使用隔离数据，便签场景实读确认原剪贴板恢复并复核入口光标，Explorer 仅关闭夹具打开的窗口。 [进程审计](../../.scratch/check-runs/notes-11-verified-3cd5320/process-audit.json)

```powershell
./tools/windows/verify-ci.ps1
dotnet run --project tests/Kage.Workspace.Checks -c Release --no-build
./verify-release.ps1 -PackageDirectory .scratch/manual-review/notes-11-3cd5320 -OnlyCheck notes-migration
./verify-release.ps1 -PackageDirectory .scratch/manual-review/notes-11-3cd5320 -OnlyCheck root-migration
./verify-release.ps1 -PackageDirectory .scratch/manual-review/notes-11-3cd5320 -OnlyCheck migration-recovery
```

首轮全量使用工作区同卷临时目录，跨盘文件检查退出 1。改用 C 盘用户临时目录与 D 盘工作区后另跑全量，跨盘项目实际执行。首轮实窗 `20261123T190223-d75a35d0` 在迁移前编辑夹具的焦点断言失败，应用已恢复剪贴板与光标。修正后从新提交重新打包，再用新运行 ID 验证。补充跨盘夹具首轮通过数据断言后残留一个含隐藏归属文件的目录，已核对归属并清理，独立重试的两边夹具均已移除。 [首轮业务日志](../../.scratch/check-runs/notes-11-final-08eccbff/business.log) · [首轮实窗记录](../../.scratch/check-runs/20261123T190223-d75a35d0/run.json) · [跨盘重试记录](../../.scratch/check-runs/notes-11-verified-3cd5320/note-cross-volume.json)

## 格式兼容与阶段边界

格式保护在实际跨格式保存时创建。重启后核对升级身份、原图和删除日志，并完成原子保存核对后才清理对应保护副本。现用图片缺失时保留副本，恢复图片后重试可清理。运行中断或转换结果无法确认时保留现场并暂停写入。容量包括仍保留的副本。

在独立 PowerShell 进程实际加载 1.1.3 已发布包中的 `Kage.Workspace.dll`，使用隔离状态。该组件面对格式 42 的主状态会加载旧 `.bak`，显式恢复会写回格式 1，同格式保存会丢弃它不认识的 `NotesArea` 字段。该检查针对已发布的存储组件，未以旧 EXE 打开实际用户工作区。新版保护只适用于新版程序。 [历史组件实测](../../.scratch/check-runs/notes-11-legacy-12101a7f0cc643e78c23f3f0db62943d/legacy.json)

实窗覆盖本机单屏 150%。其他 DPI、多屏和混合 DPI、其他 Windows 构建、真实磁盘耗尽、物理拔盘、网络共享和断电级中断仍缺对应环境的实测。两独立接收进程验证了 GIF 原图与兼容位图，WebP 和常用第三方接收应用留待阶段组合。便签书签、合法占位与收纳／展开由后续布局实现沿同一迁移入口联验。 [阶段交接工单](../../.scratch/folder-desktop-upgrade-implementation/issues/12-notes-layout-and-stage-handoff.md)
