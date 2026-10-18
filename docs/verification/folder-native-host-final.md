# Folder 原生宿主：集成交付与双轴审查

日期：2026-10-18。

统一宿主、定向失败恢复、安全保留与资源终结已完成，三张票据及[父规格](../../.scratch/folder-native-host/spec.md)均为 `resolved`。集成分支为 `codex/folder-native-host`，保留全部实施和验收提交。

## 交付与验证

- [01 验收](folder-native-host-01.md)：生产显示意图、实时状态、输入归属、常规挂接／回退、OLE 和释放协议集中到 `NativeFolderHost`。
- [02 验收](folder-native-host-02.md)：九条中途失败的真实降级、隐藏与恢复；普通更新抑制失败背景重建，保留正式状态与内容字节。
- [03 验收及 72 条故事／故障矩阵](folder-native-host-03.md)：唯一保留、失败候选保护、自有捕获归还、旧通知身份、集合外保活及关闭／退出同步终结。

最终 CI、Windows Rebuild 与执行器契约通过。完整 16 项宿主回归对应 `a3cfb72`；最后生产修订 `19bd7b1` 的 8 项针对回归通过，包括 12 条失败／保留路径恢复后的真实 OLE；仅修改组合夹具的 `07f897e` 通过真实系统设置、节能和 Explorer 组合三项。具体提交、运行 ID、各次失败／原包重试和恢复情况均保留在上述记录中，未把不同二进制的结果拼接为同一运行。

主工作区 `.scratch/check-runs/native-host-01-archive/`、`native-host-02-archive/`、`native-host-03-archive/` 保留原始记录、确切受测包和路径／摘要映射。清理前独立核对 03 三份包，每包 802 个文件的 SHA256 全部与清单一致。最终系统组受测程序位于 `.scratch/check-runs/native-host-03-archive/package-07f897e/KageDesktopTool.exe`，EXE SHA256 为 `963E15AC7E2D3DB6C92C8840C1B8DDC3CCB0D6191C6CEA46E79ACAC57B4A9B12`。

三份实施 worktree 及其残留目录已清理，`git worktree list` 仅保留主工作区。清理过程中使用限定目录的 PowerShell 7 长路径处理，未终止其他进程或修改系统配置。所有检查进程已退出，系统设置、键鼠和隔离资源已恢复。

实测硬件为 Windows 11 x64、单屏、150% 缩放。多屏、混合 DPI、物理拔屏、主屏切换、系统缩放／分辨率切换、HDR 和其他 Windows／壁纸宿主组合未实测；通过结论仅覆盖所记录环境。

## 审查范围

固定基点：`d502691d15e403e506bd7eab71791d8723a9eaba`。受审集成提交：`d0f1f58c173486a506349deab27454c9981336b1`。

两名独立代理分别执行 Standards 与 Spec 审查，使用 `git diff d502691...d0f1f58` 及对应提交列表。规范来源包括 AGENTS、领域术语、开发与发布、issue tracker 和 Windows 验证规则，并应用 Fowler smell baseline。审查只读，未重复执行已完成的 UI／系统检查；本次收尾仅修改规格状态和交付文档，未再修改生产实现。

## Standards

文档规范违反：0。新增文本遵循中文优先与领域术语；新增检查使用 `DesktopCheckSession`、真实命中及 `Defer`／`RestoreAsync` 恢复；验收记录明确受测提交、完整包、运行证据和未覆盖环境，符合 `docs/retro/windows-verification.md`。

Fowler possible smells：0。未发现值得提出的新增设计问题；宿主将挂接、回退、OLE 与终结协议集中，显示意图与桥接类型具备实际用途。关闭路径的多阶段终结复查对应不同生命周期边界，不按重复代码报告。跳过工具已强制的项目。

## Spec

0 项确定发现。未发现缺失或部分实现的规格要求、超出已批准范围的行为，或确定的实现错误。

已核对唯一背景保留、失败候选 OLE、真实 HWND 父关系、捕获与共享引用配对、旧窗口／交互／Drop 代际、Geometry 抑制及最新草稿恢复；单 Close 同步复查、集合外强引用和退出最终复查均有对应实现。

除验收文档外，抽查了 `a3cfb72` 完整 16 项运行、`19bd7b1` 保留与故障 OLE 原始记录，以及 `07f897e` Explorer 父关系、动态像素和系统恢复记录，映射与陈述一致。确认 `19bd7b1..d0f1f58` 未再修改生产实现，已披露的硬件限制不计为遗漏。

Standards：0 项；Spec：0 项。两轴均无未解决问题。
