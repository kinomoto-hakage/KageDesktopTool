# 16: 完成候选包整体验收与统一发行

Status: claimed
Labels: ready-for-agent
Publication: published
Assignee: Codex
Created: 2026-10-24

**What to build:** 冻结统一候选完整包，完成专项及组合回归、日志定稿、限制核对与用户整体验收，交付统一正式发行结果。

**Blocked by:** [14：完成统一任务激活、退出与跨桌面恢复](14-unified-task-activation-and-recovery.md)；[15：实现关于页发行身份与离线升级日志](15-about-and-offline-changelog.md)。

**规格故事：** 284–294；全部功能在最终候选包上的回归。
**交付阶段：** 最终门槛。
**内部边界：** 同包重新验证，不拼接旧包证据；系统与输入全部恢复，硬件缺口逐项披露、已确认失败不豁免。此处仅定义未来票据范围，当前不运行验收或发行。

## 验收标准

- [x] 核对全部前置票和阶段用户检查已完成，冻结一个最终候选完整包；本票负责整合实际代码、资源、发行身份和结果，不仅汇总旧记录。
- [x] 同一候选包重新执行所需业务／CI、背景全部专项与热点复核、Folder／样式／显隐／便签／统一任务／日志跨功能组合，不拼不同提交、EXE、DLL、资源或清单的通过。
- [x] 高风险组合逐项覆盖，其他新增采用成对覆盖且失败扩查；既定矩阵、次数及恢复场景不因整合缩减。包变化另建对应运行证据。
- [x] 复核旧配置、三视图兼容、幂等便签初始化、根迁移、升级保护、较新格式和历史程序限制；检查所有内部恢复不会复活可靠永久删除便签。
- [x] 真实检查覆盖画面、物理像素、输入捕获、OLE、系统剪贴板、Win+Tab／Alt+Tab／Peek、模态焦点、跨虚拟桌面以及 Explorer／锁屏／重启恢复，不以原型／事件注入／静态截图代替。
- [x] 本机真实 150% 必须通过；其他因缺真实环境未测的组合逐项披露，已确认失败、丢输入、数据异常及恢复未完不得当未测放行。
- [x] 确认所有原进程身份和退出状态，系统／Explorer／文件／输入恢复全部完成；保留超时、原失败及重试证据，Unknown 或未恢复先停止查明。
- [x] 完整候选包和原始证据保存在主工作区，给用户确切路径、身份和适当检查说明，完成最终整体验收；用户未完成不虚报阶段或发行完成。
- [x] 按实际最终包内容定稿离线日志、正式／开发发行身份、历史来源、当前版条目和已知限制；开发检查包不能冒用正式身份。
- [x] 所有必需门槛满足后完成统一正式发行，核对最终版本／tag 与源码、包内内容、资产 SHA256／平台 digest、公开下载链接及 Release 状态，等待异步上传完毕，不把草稿或旧资产当完成。
- [x] 保持数据与可用版本；整合中发现缺陷暂停受影响链修复，需变更用户合同回原决策，不因接近发布降低标准。
- [x] 将本次确切候选包／最终发行包对应的源码差异、运行环境、命令、进程、结果及恢复入口整理为可接手证据；若发行包与受测候选不同，必须重新证明对应包的必需验收，不借旧身份通过。

## 验证与交接

- [x] 先核对当前源码、工作区及前置票完成情况；必要的局部整理在本票起始完成并保留既有行为，沿共用工作区业务边界打通正式行为，不只交付存储或界面桩。
- [x] 完成适用隔离业务检查、CI 及真实 Windows 检查和代码审查；真实输入、Shell、系统恢复及完整 CI 按约定串行，使用隔离夹具，保留原失败和独立重试。
- [x] 关联源码／工作区差异、Windows 与显示环境、确切完整包及 EXE／DLL／资源／清单摘要、进程身份、命令与证据；全部数据、系统和输入恢复完成。若进程或恢复状态不明，先核对现场，不继续执行或清理。
- [x] 提供本阶段确切完整检查包、证据及恢复说明并完成用户检查；工程通过但用户尚未检查时标记待用户验收，不宣称阶段完成。
- [x] 本机真实 150% 按合同验证，其他实际环境缺口逐项说明；已确认失败或恢复未完成不作未测放行，无法满足合同则保留数据及可用版本、带证据回原决策。

## 规格与决策来源

- [Folder 交互、外观、桌面便签与统一任务升级实现规格](../../folder-desktop-upgrade/spec.md)
- [确定跨功能验收门槛与实施交接顺序](../../folder-desktop-upgrade/issues/13-decide-integration-handoff.md#answer)
- [确定背景闪烁修复边界与真实画面验收标准](../../folder-desktop-upgrade/issues/02-decide-flicker-fix-contract.md#answer)
- [确定原型风格的 Folder 基础外观与既有改动复核合同](../../folder-desktop-upgrade/issues/14-decide-base-appearance.md#answer)
- [确定便签图片存储、容量与清理边界](../../folder-desktop-upgrade/issues/15-decide-note-storage-capacity.md#answer)
- [确定便签数据迁移、备份与版本兼容](../../folder-desktop-upgrade/issues/16-decide-note-migration-backup.md#answer)
- [确定任务视图中 Folder 与便签区的单一任务合同](../../folder-desktop-upgrade/issues/17-decide-task-view-grouping.md#answer)
- [确定升级日志内容组织与设置中的仓库入口](../../folder-desktop-upgrade/issues/10-decide-changelog-settings.md#answer)
- [实施票据计划](../ticket-plan.md)
- [Windows 验证与交接](../../../docs/retro/windows-verification.md)

## Comments

2026-10-24 用户确认 16 张合并方案并回复“按此发布”。本票按批准的粒度及依赖发布为 ready-for-agent；发布票据不表示已经实现、运行验收或发行产品。

2026-11-26 从干净的集成分支 `d2d825d` 认领。第 02–15 号工单均已关闭；第 01 号工单的阶段用户验收已由 `7198173` 勾选，原自动采样失败和人工观察仍分别留证。开始整合回归时优先复查已发生过停滞的 Explorer 捕获释放链路及组合物理像素证据。独立运行保留原始结果，受测开发包使用开发身份。

2026-11-26 开发包 `fbdbf94` 通过完整 CI、123 项业务检查及 ZIP 解压核验。真实单屏 150% 完成背景起始采样。用户配合的实体 Win+D 已记录进入和退出，Explorer 重建后的毛玻璃、布局及热键断言通过，随后检查误用托盘菜单下标而失败。原运行 `20261126T202140-60cafd4f` 出口码为 1，清单为 `FailedAndRestored`，原进程、隔离目录和快捷方式均已核对。修正检查入口后另建包和运行记录。[包身份](../../check-runs/integrated-release-16/candidate01-package.json) · [原运行](../../check-runs/20261126T202140-60cafd4f/run.json) · [恢复核对](../../check-runs/integrated-release-16/candidate01-explorer-recovery-inspection.json)

2026-11-26 普通启动路径缺少便签入口在隔离工作区复现；接通便签后，首次从托盘明确打开才初始化，重启恢复已登记区域。双轴审查发现损坏便签可能在启动时留下不可见占位，隔离业务检查先复现，再修正数据核对与占位的先后顺序。`4e6e36c` 的组合检查在点击原生设置提示前受已恢复的 Explorer 窗口遮挡，未发送该次输入，恢复清单确认无待释放输入；之后仍须同包复验。[缺入口的原运行](../../check-runs/20261126T202903-c0bd0c3f/run.json) · [遮挡原运行](../../check-runs/20261126T203214-5a795ed8/run.json) · [占位红灯日志](../../check-runs/integrated-release-16/notes-occupancy-red.log)

2026-11-26 `13d9e8b` 完成单屏 150% 的普通启动、真实托盘首次开便签及统一任务预览取证。执行器保留退出码 2 与 `NeedsReview`；Explorer 原路径与窗口矩形已恢复。随后将便签占位预检改为只读，保护副本仍在正常加载时核对并清理。`0184bbc` 的完整 CI、123 项业务检查和 ZIP 解压通过。托盘专项复现溢出区域在查询期间失效，记录窗口命中后改用同一稳定位置和真实手势，独立调试构建通过四套图标、保存失败与重启恢复。不同完整包的记录各自保留。[预览取证](../../check-runs/20261126T203838-453b9416/run.json) · [只读预检开发包](../../check-runs/integrated-release-16/candidate05-package.json) · [托盘首次失败](../../check-runs/20261126T215250-651bff29/run.json) · [托盘独立重试](../../check-runs/20261126T215708-e418fa62/run.json)

2026-11-26 冻结首份 1.2.0 正式身份候选 `7b84041`，以本地整包进行验收。完整 CI、123 项业务检查和 ZIP 校验通过。实体 Win+D、Explorer 重建后的毛玻璃、活动布局、热键和托盘双击已取证，溢出按钮在紧接的右键菜单流程中变更，手势在按下前停止。原运行退出码 1，原证据和 `FailedAndRestored` 清单保留。等待按钮稳定的修正须用新包核对，恢复后的 OLE 仍待执行。[候选身份](../../check-runs/integrated-release-16/official01-package.json) · [原运行](../../check-runs/20261126T220839-ffb66ca4/run.json)

2026-11-26 `9de9565` 正式候选通过托盘与 Explorer 后显隐恢复。该包毛玻璃 Win+D 复试在等待首次实体键时退出，未进入 Explorer 重建。公开 1.1.3 的 ZIP 与本地 DLL 已按公开资产摘要核对，隔离复测确认旧版会回退到旧备份，显式恢复会回写格式 1，并在保存时丢弃便签字段。正式候选当版日志与公开历史分开存放；普通开发构建只读公开历史，匹配版本的正式身份包才能读候选条目。[候选身份](../../check-runs/integrated-release-16/official02-package.json) · [复试原记录](../../check-runs/20261126T221415-774bbc91/run.json) · [历史程序集核对](../../check-runs/integrated-release-16/legacy-release-retest.json)

2026-11-27 `97f2e9f` 的完整 CI、123 项业务检查、ZIP 校验、托盘、系统材质、关于页、便签编辑／布局／图片通过。背景 144 组各四轮和三轮热点各六组、每组十二轮完成，合计 792 轮、37,890 帧，六个检查进程已退出，代表帧已核看。资源检查等待修复图片文件选择器超时，剪贴板、窗口和输入恢复。毛玻璃实体 Win+D 成功进入与退出，Explorer 后托盘和折叠均通过，拖动提交断言失败。真实锁屏及解锁后，检查器无法序列化会话指针，原失败保留，进程、夹具、默认桌面、光标与按键已独立核对。后续候选需重新取证，包内候选日期更新为 2026-11-27，公开状态仍待整体验收。[候选身份](../../check-runs/integrated-release-16/official03-package.json) · [背景审计](../../check-runs/integrated-release-16/official03-backdrop-audit.json) · [资源原运行](../../check-runs/20261127T213433-a6db1483/run.json) · [毛玻璃原运行](../../check-runs/20261127T213527-b5e76a9b/run.json) · [锁屏中断核对](../../check-runs/integrated-release-16/official03-lock-interruption-inspection.json)

2026-11-27 候选 `8ee16a1` 通过 CI、ZIP 校验。便签资源实窗首轮被「此电脑」遮挡，在发送点击前停止。对已核对窗口做可逆最小化后，同包独立重试实际通过另存原图、修复、独立剪贴板接收、永久删除清理和容量详情。原 Explorer 窗口恢复同一矩形，剪贴板实读恢复。复审后补齐文件选择器真实标题、类和归属校验及二维拖动／宽高证据，后续从新冻结的完整包重验。[遮挡原运行](../../check-runs/20261127T214551-9005c078/run.json) · [同包重试](../../check-runs/20261127T214729-a6b80e17/run.json) · [窗口恢复](../../check-runs/integrated-release-16/official04-resources-retry-notes-resources-window.json)

2026-11-28 候选 `3c49453` 通过完整 CI、123 项业务、ZIP 解压、便签、三视图、普通／毛玻璃平铺 OLE、显隐与 384 次完整行吸附等检查。统一任务逐图核对发现空任务 Alt+Tab 黑图，原证据保留。毛玻璃实体 Win+D 记录进入和退出，返回后的折叠等待超时，尚未进入 Explorer 重建，原进程和夹具已核对。分离空任务安全图提交与普通缓存失败，将失效覆盖图标及显隐实际状态。五次基线均显示通用「预览暂不可用」，修正后六次独立首开 Alt+Tab 的初帧和稳定帧都显示正确 B 图标及「无 Folder」。同一隔离构建实拍从隐藏状态恢复单 Folder，初帧已更新；随后便签原生选择器场景遭前景遮挡，原始失败与恢复记录保留。正式身份候选日期更新为 2026-11-28，尚待新包完整回归和公开门槛。[候选身份](../../check-runs/integrated-release-16/official05-package.json) · [黑图原记录](../../check-runs/20261127T220730-eeb3b48f/run.json) · [实体按键原运行](../../check-runs/20261127T221220-f06f280b/run.json) · [首开复核](../../check-runs/integrated-release-16/cold-start-altfirst-early-comparison.png) · [显隐复核](../../check-runs/integrated-release-16/cold-start-visibility-comparison.png)

2026-11-28 用户要求继续，已经通过的检查不再执行。保留 `610e9ac` 的实体 Win+D、锁屏、冷启动及组合证据，离线图审发现一次非空样式 Alt+Tab 卡片为黑图。只为该失败场景补查，修复后的针对性构建实际显示样式窗口。补测了此前未覆盖的超过 1 GiB 实际占用提示和继续保存。新修订、原始证据及正式门槛缺项见[整体验收记录](../../../docs/verification/integrated-verification-and-release.md)。正式发行的证据口径等待用户确认。

2026-11-28 用户确认「保留原门槛，暂缓发行」。本票保持待验收，既有通过、失败和独立复查均保留。新修订 `e1efa01` 的本地完整候选与摘要已生成，未重跑通过项目。[包身份](../../check-runs/integrated-release-16/official07-package.json) · [交接](../../../docs/verification/integrated-verification-and-release.md#本地候选-e1efa01)

2026-11-28 用户要求依本票完成全部项目并关闭实施票据，恢复最终同包验收。第 01 号工单按 `7198173` 已记录的阶段用户验收补齐关闭状态，其余前置票均已关闭。复核 `e1efa01` 的完整包、ZIP、检查清单摘要与源码差异。完整 CI 首轮在沙箱内的原子替换失败，正常 Windows 会话独立重试通过。旧候选结果继续保留各自身份。[摘要复核](../../check-runs/integrated-release-16/official07-identity-recheck.json) · [沙箱原运行](../../check-runs/integrated-release-16/official07-ci.log) · [正常环境 CI](../../check-runs/integrated-release-16/official07-ci-native.log)

2026-11-28 双轴审查后，在隔离实窗中复现恢复锁定期间便签改名草稿跨条目，修订只读切换并保留原始失败。补足 WebP 原图／静态载荷、已有 Folder 冷启动、二维缩放落盘和任务视图退出组合的检查。独立诊断已核看初帧与样式预览。改名落盘、WebP 和新增退出组合仍需实窗复查；最终证据由修订后的确切完整包重新取得。[定向运行与恢复](../../../docs/verification/integrated-verification-and-release.md#审查发现与定向核对)

2026-11-28 冻结修订后的完整候选 `e1c434c`。完整 CI、123 项隔离业务、同包自包含检查及 ZIP 的 812 个文件校验通过。四次独立诊断的原进程均已退出，临时数据、桌面与输入已恢复。下一步在 `e1c434c` 上完成定向复查与完整实窗回归，再交给用户做整体验收。[同包记录](../../../docs/verification/integrated-verification-and-release.md#本地候选-e1c434c)

2026-11-29 `6698b64` 完成 CI、123 项隔离业务、67 项通用实窗、背景 792 轮、两组实体 Win+D、用户解锁、Explorer 恢复及实际 1 GiB 容量取证。逐图核对发现设置窗口在 Alt+Tab 有一次黑卡，另保留完整预览被挡及恢复检查的托盘定位原失败。独立诊断完成针对性取证并恢复。[同包取证与失败记录](../../../docs/verification/integrated-verification-and-release.md#2026-11-29-同包取证-6698b64)

2026-11-29 用户要求继续后面的项目，保留已通过记录，已做多次的专项无需再跑。本轮提交预览与检查修订，定稿离线日志内容和发行说明稿，编译打包 `0acd8fa`。最新候选尚待原工单规定的同包工程与用户整体验收，暂缓正式发行。[最新候选及摘要](../../../docs/verification/integrated-verification-and-release.md#最新本地候选-0acd8fa)
