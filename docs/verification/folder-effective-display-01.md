# Folder 有效显示：01 验收

日期：2026-10-18。票据：[01：统一正式／样式预览与内容刷新](../../.scratch/folder-effective-display/issues/01-style-display-and-content.md)。最终受测生产提交：`1e0344dbb6e2e96711810c4d9dcc7f65359b20b4`；首次接入提交：`deb37de686027c2e32f75fb5ebd40059449e3397`。

## 实现与批准 seam

每个 `FolderHeader` 绑定一个 `IFolderDisplay`，正式刷新与样式预览通过生产同一 interface 进入。`FolderDisplay` 从真实工作区读取正式快照和当前开放外观会话的 `Preview`；输入错误、有效草稿、过期回退和合并继续由工作区裁定。内部显示目标一次接收同一有效快照及来源、刷新目的，由窗口集中应用着色、几何与内容策略。

来源 `Formal`／`Appearance` 与目的 `FullRefresh`／`Preview` 分开。完整刷新即使来自草稿也更新标题、数量、提示、真实内容和适用图标；预览不枚举目录，不更新内容与图标。最近已应用记录只表示交给目标的意图，不代表真实原生效果或第二份正式状态。调用在绑定窗口的 Dispatcher 同步执行。

`Runtime.Render` 与 `PreviewAppearance` 已删除正式／样式选择和着色／几何编排；旧 `FolderHeader.Update` 已移除。布局、环境恢复及 DPI 的兼容入口仍沿原有路径，01 不改变这些未迁移合同，统一接入与交接留给 02；窗口失效和重建的最终收敛留给 03。

隔离检查链接同一生产模块，经 `IFolderDisplay` 和内部记录目标观察应用结果，使用真实 `DesktopWorkspace`、磁盘 JSON 和真实内容目录。先因缺少模块出现编译红灯，接入生产后内容／草稿检查通过；第二轮新增“草稿完整刷新不启用预览 DPI 策略”断言，先观察行为红灯，再分离来源／目的并通过。补充轨迹覆盖非法输入、真实新增内容、无额外目录枚举、保存失败与重试、取消、过期回退、后来布局／查看变化合并和多 Folder 独立性。记录目标只证明状态与内容授权，不替代实机结论。

## 最终验证

`tools/windows/verify-ci.ps1`：32 项隔离业务检查、仓库 42 项检查与 44 个入口核对、PowerShell 语法和执行器契约全部通过；Windows Release Rebuild 为 0 警告、0 错误。

以下七项由最终完整包串行执行，受测提交均为 `1e0344d`，工作区无未提交修改，各运行最终均为 `Passed`。原运行目录在本票 worktree 的 `.scratch/check-runs/`；已归档至主工作区 `.scratch/check-runs/effective-display-01-archive/`，归档索引保留原路径。

| 检查 | 最终运行 ID | 结论 |
| --- | --- | --- |
| `style-layout-feedback` | `20261018T092700-be3ab184` | 草稿跨周期瞬时回切次数为 0；预览期间真实目录新增可见；取消、URL 改名／图标、四向厚度、真实滑块、边界和展开受阻通过。 |
| `appearance` | `20261018T092725-c06ddf12` | 实际样式窗口、独立外观、调色和事务通过。 |
| `frosted-input` | `20261018T092729-e2057773` | 透明前景、真实拖动、Shell 双击、折叠和重建通过。 |
| `frosted-dpi` | `20261018T092740-37706462` | 当前单屏 150% 的真实 HWND 几何、绘制与命中通过；额外模拟 DPI 仅证明换算。 |
| `frosted-strength-controls` | `20261018T092744-f161fc97` | 真实 Tab／键盘、悬浮说明、默认值、完全透明／不透明、应用／取消／失败重试和重启通过。 |
| `layout-input` | `20261018T092805-efa2d3dd` | 未迁移布局兼容路径的真实拖动、尺寸、Esc 和捕获结束通过。 |
| `frosted-system` 默认模式 | `20261018T092810-31e7861e` | 受控环境事实经真实 Runtime／HWND，最新草稿、保存失败、15 次暂停／恢复与重启通过；每次旧背景销毁，恢复记录完成。 |

最终完整包原位置：`.scratch/worktrees/effective-display-01/.scratch/check-runs/build-156dbbaed3bd4ca198449c327eea3131/Release/net10.0-windows10.0.19041.0/win-x64/`。

```text
EXE SHA256: 92DA628E0596FBCCBA3333D9AB9F4814083A207000BF8394D483151AE1699DFB
完整包 SHA256: 5B4BF4AF66AF8C4261745BF58955522A000A566089BB2C66DD46CB078E43682E
清单 SHA256: 1FDEDCDDF4AA146D093BAA8DE4FE33BA8C57E72A499D1CA02F2C71BC3CF525D2
```

apphost EXE 在两代包中摘要相同；完整包摘要不同，不能仅用 EXE 摘要证明受测产品代码相同。

## 首版证据与失败保留

`deb37de` 的首版完整包在 `.scratch/worktrees/effective-display-01/.scratch/check-runs/package-01/Release/net10.0-windows10.0.19041.0/win-x64/`，完整包 SHA256 为 `EF3A6A10E2504F415F1ED2A61BC712D656CAE3191A229197B9FD270F1313742D`。首版七项最终通过的运行依次为 `20261018T092317-e49a32ef`、`20261018T092445-ed1b2444`、`20261018T092449-5ad5a888`、`20261018T092501-a33eb873`、`20261018T092505-981b09b3`、`20261018T092526-261f292f`、`20261018T092531-733a8c44`。

首版 `style-layout-feedback` 的第一次尝试中，URL 改名断言失败，后续真实输入命中被 HWND `264424` 遮挡；`content-hit-failure.png` 显示 Codex 主窗口位于前景。原提交与原包不变，使用 `-Resume 20261018T092317-e49a32ef` 后第二次尝试全过；失败截图、日志和通过尝试均保留。没有放宽断言，也没有将其宣称为产品修复。最终策略修正后的新包另行完成上述七项全部检查，首版结果不冒充最终代码证据。

## 恢复与边界

全部执行器和检查进程均已退出；各夹具完成自身鼠标、桌面、隔离窗口、内容与临时资源清理，强度和系统轨迹明确记录恢复完成，无报告恢复失败。默认环境检查未修改真实系统设置或重启 Explorer。主工作区归档已保留两代完整包、十四份原始运行记录、首次失败截图及全部证据，并复核完整包摘要。

真实环境为 Windows 11 x64（10.0.26300）、单屏 2560×1600、工作区 2560×1528、150%。真实多显示器、混合 DPI、物理拔屏、主屏／系统缩放切换、HDR、其他 Windows 版本及第三方动态壁纸组合未实测；模拟 DPI 与记录目标不扩大这些结论。本票只交付 01，三来源、提交交接、原生失败组合与完整系统／Explorer 组合由 02、03 继续完成。

## 主工作区归档复核

2026-10-18 09:31（Asia/Shanghai），集成分支已快进至 `307f90c80b62a12593425464f8918cd3b70811f8`。归档根目录为 `D:\UserFiles\Desktop\CodexWorkSpace\KageDesktopTool\.scratch\check-runs\effective-display-01-archive\`，其中：

- `packages/first/`：首版完整包；`Read-CheckPackageStamp` 为 `EF3A6A10E2504F415F1ED2A61BC712D656CAE3191A229197B9FD270F1313742D`。
- `packages/final/`：最终完整包；`Read-CheckPackageStamp` 为 `5B4BF4AF66AF8C4261745BF58955522A000A566089BB2C66DD46CB078E43682E`。
- `runs/<运行 ID>/`：上述十四个完整运行目录，保留首次失败与第二次通过的全部证据；原始 `run.json` 保持字节不变，仍记录原执行路径。
- `effective-display-01-handoff.json`：原交接文件的原样副本。
- `archive-index.json`：原路径到归档路径的映射、749 个文件的 SHA256 与字节数、两代包的复核结果及十五次尝试的进程身份核验。

749 个文件均逐一核对源文件与归档文件 SHA256 一致。两代归档完整包分别与所属七份 `run.json` 的 `packageSha256`、EXE `sha256`、清单 `catalogSha256` 一致；两包 EXE 均为 `92DA628E0596FBCCBA3333D9AB9F4814083A207000BF8394D483151AE1699DFB`，`checks.json` 均为 `1FDEDCDDF4AA146D093BAA8DE4FE33BA8C57E72A499D1CA02F2C71BC3CF525D2`。

归档时使用记录中的 PID、启动时刻与 EXE 路径复核十五次尝试，均无存活检查进程；另以 `Win32_Process` 确认没有仍从本票 worktree 运行的产品进程或 `verify-release.ps1` 执行器。归档阶段没有重新运行桌面检查，也没有改写原运行记录。原 worktree 暂时保留，后续清理不影响上述主工作区证据。
