# 2026-10-29 23:20 接续入口

目标：继续整个 16 票实现图；当前只推进 01 的背景修复，不能越过工程／用户阶段门槛启动 02。

规格：`.scratch/folder-desktop-upgrade/spec.md`。

当前票据：`issues/01-fix-backdrop-flicker.md`；15 已完成，其他依赖状态不变。

集成分支：`codex/folder-desktop-upgrade-integration`。产品实施树 `.scratch/worktrees/folder-upgrade-01`／`codex/folder-upgrade-01-backdrop` 仍为干净冻结 `a5f94a256c58d8bbf758d4d5dd6b32b92fbcfe1d`，没有把新原型移入产品。

## 已取得的结论

详见 `docs/verification/backdrop-explorer-capture-and-topology.md`，先读此文，不重跑早期准备步骤。

- 实际 Explorer root 捕获、真实后方 DefView source 和前景棋盘排除：`222826-536247b1` 完成局部取证；完整构建 `2F00D8C67805…`，原始目录 `20261029-explorer-owned-exit/`。
- 可见同 HWND child↔owned：原版闪盖 `215721-90c1ade2/000190.png`，连续 style/owner 候选虽固定遮挡为零，完整原图确认面板整体消失。17 阶段原版 `225350-de730320/000192.png` 再次蓝盖。此路线不能接产品。
- 仅固定块为零会漏报整块前景消失；新定位扫描与完整原图证据在 `20261029-topology-grouped-review/`，四组都有大量面板缺失。UI state 原失败和收尾 Unknown 原 2 均保留，独立恢复已闭合。
- 固定 owned 加原生 DefView 输入 child：原 `376C91C8…` 的 `230633-861ea5b8` 动态来源正控失败；只增加现有产品输入层使用的 `WS_EX_TRANSPARENT` 得 `EA4A55F5ACA8F4413AC42A3AEAB27896544245C454050B856A682D2713AD6601`，`231129-79677d4e` 驱动／原型均 0；返回原包 `231316-7de0e3b9` 相同失败。14 源码仅 `Native.cs` 不同。
- 新版四轮透明背景目标切换，真实左键 8 对、右键 4 对、52 次 native 移动；清晰控件仍能完成真实键盘／菜单。723 monitor／618 raw 摘要及原色复算一致，488 交互帧固定覆盖块／左白边均零疑似，最大采样间隔 36.67 ms。只完整打开八张代表原图，不宣称全图人工通过。

上述目录均相对主工作区 `.scratch/check-runs/folder-upgrade-start/`；原始失败、原始输出和已冻结源码／完整输出均保留。

## 现场与恢复

第三批检查和 stop 进程全部原生核对 Exited；桌面恢复均 Restored。没有结束未知进程。

已恢复正式 1.1.3：

```text
PID 20572
启动 UTC 2026-10-29T15:17:13.5073603Z
EXE D:\UserFiles\Desktop\CodexWorkSpace\KageDesktopTool\releases\KageDesktopTool-win-x64-1.1.3\KageDesktopTool.exe
参数 --background
EXE SHA 9BF12472A8F7D2E40A5914539DE98CC6E7B6EBA13F8BDBA8822A3BF07B526564
DLL SHA 9AC15A87D6831FEA30E3131BC8ACF21E744FF74E4E81D17A6557E8B89CF16E07
```

恢复清单 `20261029-production-restore-batch3.json`。稳定截图 `20261029-production-restored-batch3-settled.png` 已完整打开确认六类原 Folder 返回；过早截图也保留。

下一批真实检查前，先核对上述完整身份，再经 `normal-exit-production.ps1` 正常托盘退出，不强制结束。先新建对应入口记录，Windows PowerShell 5.1／STA 执行，该脚本已有 UTF8 BOM、PMv2 与物理坐标保护。用户已明确同意退出，毋须重复询问。只读或独立编译不依赖退出。

## 下一项可验证工作

1. 以 `.scratch/prototypes/wpf-owned-transparent-child-input-exstyle/` 及其冻结 `20261029-owned-transparent-child-input-exstyle/{source,package}` 为参照，补固定 owned 路线的圆角／几何／真实 OLE 边界。现有原型仅矩形点击／拖动机制，没有产品业务转发或 OLE。
2. 冻结驱动 `run-owned-transparent-child-input-exstyle.ps1` 另有 `driver-time-boundary-supplement.json`：readback 完成严格上界与 freeze-manifest 的早期驱动摘要必须区分。新派生驱动不要又退回无依据的 receipt+1ms 上界。
3. 原型边界实测成立后，才在正式业务 seam 内深化产品宿主与单场景材质模块；不得只贴图绕过输入／OLE／恢复，也不得隐藏、冻结、临时不透明或松手才更新。
4. 最终仍需一个相同完整产品包的 CI、144×4 矩阵、热点三次、真实输入／OLE／系统／Explorer 重建及用户阶段检查。当前没有可交给用户验收的最终候选。

完整 UI、系统检查和完整 CI 均由主代理串行。旧外部 visual 根目前只读；新原型写主工作区 `.scratch/prototypes/`，每个目录自行 `.gitignore` 为 `*`。当前 subagent 有明确额度限制，重置时间 2026-10-30 00:16 本机；此时之前不重试或绕过。主代理仍可继续独立工作。
