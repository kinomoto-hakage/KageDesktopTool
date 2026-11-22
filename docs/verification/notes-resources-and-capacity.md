# 便签图片管理、回收站与容量反馈内部验收

10 号工单基点为 `6804ace`。集成分支 `codex/folder-desktop-upgrade-integration` 的实现提交是 `f3a371b`，目录入口修正在 `d6ed7e3`，随后两个提交调整了隔离检查窗口。最终包从干净的 `0d40d6e170eabba2d039b58c669cb283f073012a` 构建，便签通过内部验收和隔离人工检查入口使用。 [10 号工单](../../.scratch/folder-desktop-upgrade-implementation/issues/10-note-resources-and-capacity.md)

## 包与环境

- 完整包位于 `.scratch/manual-review/notes-10-0d40d6e/`，逐文件清单含 815 项，包括应用和工作区 DLL、原生解码库、资源及检查清单。完整包 SHA256 为 `A43AA5CDCB00334A12FBE2A4A8D381F2DE7358B09FB3D78BA6DB1F8ABB09482D`。 [逐文件清单](../../.scratch/manual-review/notes-10-0d40d6e/manual-review.json)
- EXE SHA256 为 `1E63596F82FD35366D73D94DDCE20D3C21DDA782727DF937357C535A7ABAB35B`，应用 DLL 为 `8AEF4E311CA54DBDBAFC38ADCCCAF12280ACC0E25015B66E9B2E17E6AABA2D90`，工作区 DLL 为 `DB38A9E2BF4003237DE204F2138B3A98A8A3CA20BD3C3DBD2AB36268BD71E0D5`，检查清单为 `CED5EABC20154EF1FDA4A23D07588218D0721E8CB05301F0C87C3DF53A830CEA`。 [运行记录](../../.scratch/check-runs/20261122T203633-f0b9e154/run.json)
- 本机 Windows 11 构建 26300，交互会话 9，单屏 2560 × 1600，工作区 2560 × 1528。便签 HWND 实测 144 DPI（150%）。最终资源检查命令为 `./verify-release.ps1 -PackageDirectory .scratch/manual-review/notes-10-0d40d6e -OnlyCheck notes-resources -TimeoutSeconds 150`。 [运行记录](../../.scratch/check-runs/20261122T203633-f0b9e154/run.json)

## 业务检查与代码审查

- 最终提交的完整 CI 通过，包含 66 项隔离业务检查、Windows 构建、仓库约束以及执行器、恢复和归档契约。Windows 构建为零警告零错误。最初的沙箱 CI 因归档夹具无法创建目录联接而失败，随后在允许创建联接的环境独立运行。 [最终 CI](../../.scratch/check-runs/notes-10-ci-0d40d6e.txt) · [首次失败](../../.scratch/check-runs/notes-10-ci-first.txt)
- 全量业务检查在 `f3a371b` 执行。首次夹具临时目录和目标同在 D:，跨卷移动失败，根迁移未覆盖跨卷路径。保留原输出，随后使用 C: 临时夹具分别重试两项，两项均通过。合并证据覆盖 112 项。后续提交修改桌面目录入口和实窗夹具。 [首轮全量](../../.scratch/check-runs/notes-10-business-f3a371b.txt) · [跨卷重试](../../.scratch/check-runs/notes-10-cross-volume-retry.txt)
- 规范审查后，剪贴板在覆盖前取得独立副本，恢复时重读载荷核对。接收子进程由检查等待退出，超时交给外层执行器。容量分类和值具名绑定，界面使用业务限额常量。
- 规格审查后，恢复便签按原创建顺序归位，纯文本回收站分摊共用索引的实际字节，清理排除仍被读句柄占用的文件。新增引用重新校验原图，历史重放保留原占位。可按剩余未知项的单图上限验证逐处修复。

## Windows 实窗结果

- `8690895` 的 `notes-internal` 运行中，`notes-editor` 和 `notes-images` 通过，包括正常保存、异常重启、输入法、三种导入路径和动画。后续 `0d40d6e` 只调整资源检查的窗口布局及识别，`notes-resources` 在对应冻结包独立通过。 [文本和图片运行](../../.scratch/check-runs/20261122T203109-6202853e/run.json) · [最终资源运行](../../.scratch/check-runs/20261122T203633-f0b9e154/run.json)
- 单图菜单通过真实鼠标操作，GIF 另存字节与原文件一致。移除后撤销恢复原引用，坏图通过实际文件选择器修复。真实 Delete 将当前项回收到内部回收站并转向默认，恢复后回到同一编辑器与撤销记录。再次回收后，通过系统二次确认永久删除并释放独占原图。 [资源操作日志](../../.scratch/check-runs/20261122T203633-f0b9e154/notes-resources/1/编辑检查.txt)
- 原图清理后，WPF 剪贴板与 GDI+ 解码的独立接收进程重读了与源文件摘要一致的 32 × 32 三帧 GIF，位图接收进程通过 Windows Forms 读到了 32 × 32 的蓝色末帧。两种接收模式均读取了实际载荷。 [GIF 接收结果](../../.scratch/check-runs/20261122T203633-f0b9e154/notes-resources/1/剪贴板-原图.txt) · [位图接收结果](../../.scratch/check-runs/20261122T203633-f0b9e154/notes-resources/1/剪贴板-位图.txt)
- 最小尺寸下保存状态与容量入口同时可见，容量详情可刷新。总览及资源按钮分别打开了实际便签目录，记录并关闭本次新建的 Explorer 窗口。最终核对确认主进程和两个接收进程均已退出，剪贴板和光标恢复，注入按键均已释放，隔离夹具目录已清理。 [最小尺寸截图](../../.scratch/check-runs/20261122T203633-f0b9e154/notes-resources/1/最小尺寸便签资源状态.png) · [容量截图](../../.scratch/check-runs/20261122T203633-f0b9e154/notes-resources/1/容量详情.png) · [最终恢复核对](../../.scratch/check-runs/20261122T203633-f0b9e154/final-audit.json)

## 首次失败与覆盖边界

- 首轮确认对话框出现时，第二次手势抢在第一次手势结束之前，检查中断。后来核实原进程退出、按键已释放、隔离夹具已移除，并按 GIF 指纹移除测试剪贴板内容，恢复到原本的空剪贴板。该轮未持久化入口光标坐标，无法追溯其位置。 [首轮失败](../../.scratch/check-runs/20261122T201040-0d80391f/run.json) · [剪贴板恢复](../../.scratch/check-runs/20261122T201040-0d80391f/clipboard-recovery.json)
- 默认打开动作复用了既有 Explorer 窗口。夹具移除后该窗口退回该次验收临时目录，之前的准确浏览地址未记录。改为新窗口后，预建窗口句柄仍曾被夹具误判为既有窗口。原失败保留，最终检查使用可见窗口集合并在桌面右侧放置隔离便签，两个新窗口均完成关闭。结束复核还关闭了前次独立打开、只包含临时目录的残留窗口。 [Explorer 首次核对](../../.scratch/check-runs/20261122T202248-0c2861e3/shell-recovery-audit.json) · [隔离重试记录](../../.scratch/check-runs/20261122T203109-6202853e/run.json) · [Windows Shell 目录行为](https://learn.microsoft.com/windows/win32/api/shellapi/nf-shellapi-shellexecutew)
- 独立接收器验证了 GIF 和标准静态位图。常用第三方应用、WebP 动画的外部接收、实际占用跨过 1 GiB 时的提醒，以及其他 Windows 构建、多屏、混合 DPI 和 100%／125%／200% 的物理组合仍待补充。

## 11 号工单交接

- `deleted-notes.json` 中同一数据区域的永久删除决定先可靠写入，随后才移除回收站记录并清理独占历史和原图。正文索引可以在决定已生效时暂留，重启读取时先应用独立决定。迁移、保护副本及旧保存版本恢复必须保留并使用最新决定，索引登记的删除计数也用于拒绝缺失或倒退的决定记录。
- 原图清理保留当前正文、回收站、会话内编辑及撤销／重做、暂存租用所需的文件。剪贴板已写入独立原格式数据及位图载荷。出现未知文件、目录、重解析点、未识别的数据流、内容摘要不符或文件被占用时保留相应数据，容量以实际扫描结果为准。
- 容量按便签数据区域的文件分配量分组，按文件身份去重。正常便签、回收站和会话历史分配共享原图的归属，索引中的不同类别按序列化记录的字节比例分摊。正文限额仍按每处图片完整原始大小累计。
- 双击隔离启动器可人工查看便签，数据按包路径独立保存。退出时从托盘「Kage 便签人工检查」选择「退出便签检查」。 [隔离启动器](../../.scratch/manual-review/notes-10-0d40d6e-打开便签检查.cmd)
