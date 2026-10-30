# 2026-10-30 正式产品反馈接续

用户最新要求：票 01 进度严重不及预期，按 implement-spec 排查并继续。不要结束在探针／文档，不重做规划，也不降低物理验收。整个 16 票图仍为目标；15 resolved，01 claimed，02–14／16 仍受前置约束。

## 唯一实现与角色

- 集成：主工作区 `codex/folder-desktop-upgrade-integration`，最近 `aa4aac4`。
- 唯一新上下文实施者：`/root/ticket01_product`，独占既有 `.scratch/worktrees/folder-upgrade-01`／`codex/folder-upgrade-01-backdrop`。已读 tdd、保留 a5 并合集成。用 followup_task 继续同一票；不要再派第二个产品实现者。
- root 独占全部真实 UI、输入、系统、完整 CI 和包冻结。实现者只编译／隔离业务；只读代理仅复核原图／代码。每个新代理 fork_turns=none。
- 用户授权正常退出已存在，但本日入口重新核对旧正式 PID20572 已 Exited，当前没有正式实例；不要因昨日恢复清单而擅自重新启动正式版。本日没有改变用户正式状态。`20261030-session-entry-audit.json` 记录入口。
- 当前额度已重置且代理可用；外部 visual 根现已恢复写权限。

## 已落实的流程纠正

集成票01已统一 `claimed / ticket01_product`（`8026ade`），不再是主票ready／子树claimed双轨。仓库外 visual 根的 `implementation-flow-audit-20261030.md` 列出状态、基线、oracle和探索未转产品问题；`ticket01-acceptance-inventory-20261030.md` 证明144生成／物理采集器已存在并列最窄缺口。不要再造平台原型或矩阵工具。

## 已有实际产品改动与通过范围

正式红：`066bcff` 的 native-host owned 断言，完整CI0，完整红包 `folder-upgrade-01-owned-red-066bcff/`，真实 `20261030T180821-5aaf9767` 按新增断言报红，PID36828退出恢复。

产品：`7c0be4f`／冻结 `81ad0e7`，实际改了 NativeFolderHost 固定root-owned／统一viewport，FrostedBackdrop只管理DefView无绘制透明输入child，DesktopMaterialScene从共享实际Explorer root取独占BGRA帧并异步交给FolderSurface，同场景材质／着色／控件。着色alpha与强度仍独立。完整CI0，同包正式 native-host、frosted-strength五档真实蓝绿、plain-startup、plain/frosted zorder、transparent-input-frosted均通过，PID全部Exited。

原始入口和完整包都在主工作区 `.scratch/check-runs/folder-upgrade-start/` 与 `.scratch/manual-review/`，各包806项身份冻结。源工作树记录不可拼到下一包。正式源码说明在实施树 `docs/verification/backdrop-product-owned-scene.md`。

## 当前真实缺边反馈

所有下列run原本工具退出0／画面pending，不能据此放行。

| 候选 | 正式smoke运行／独立monitor配对 | 原图结论 |
| --- | --- | --- |
| 81ad0e7 | `182704-36b94b57`／`182702-e4993a51` | resize GDI236与monitor688同时顶部／右侧边框缺失、底边旧界截断，root和代理均完整打开确认。toggle／divider本次全部不同完整SHA原图未确认异常 |
| H1 1a28fa3：只GetLayoutClip | `184246-2efebc6d`／`184243-65760056` | GDI106/174仍缺边，附近monitor完整；异常未闭合，不能称H1修复 |
| H2 62f3574：回到81只改同场景描边 | `185353-1bebe845`／`185350-659fc498` | GDI104仍缺边，monitor定位0；异常未闭合 |
| H3 f1893ce：回到81，只完整几何写入后viewport.UpdateLayout | `190225-856f42a4`／`190222-4196272d` | resize 54 GDI+52 monitor完整不同原图全部打开，无异常；divider 20+22原图全开，monitor879确认顶部水平边几乎整段缺失，878/880完整。整包仍不通过 |

上述日期前缀均 `20261030T`。完整CI、包、程序／monitor均正常结束，相关三PID已Exited、桌面与输入恢复。81原始配对2022文件已逐项复制归档 `20261030-product-81ad0e7-smoke-archive/`；H3归档正在 `20261030-product-f1893ce-smoke-archive/`（若中断先读archive-index或检查活跃会话，不盲重启）。

当前实现者正在准备 H4：相对H3只改布局阶段 GetLayoutClip，不叠H2；已先公布预测。若不足，H5是在H3之上仅同场景描边；H6才考虑native输入child region／position顺序（证据最弱）。H4尚未有运行结果。root应等精确冻结commit，先CI，再冻结完整包，跑同一正式smoke＋已有monitor。

## root可直接复用的命令与索引

主工作区 `.scratch/check-runs/folder-upgrade-start/capture-product-smoke-20261030.ps1 -PackageDirectory <完整包> -CheckName frosted-geometry-smoke`。它复用冻结的monitor-replace、同步首帧闸口、ROI40,80,960,630、64槽、退出恢复门槛，不是新平台原型。当前verify-release源摘要 `877A9FDD…`。

完成后 `index-product-smoke.ps1 -PairRecord <本次monitor-smoke-*.json> -OutputDirectory <新复核目录>`，所有monitor新SHA匹配CSV；生成三场景索引含GDI／monitor所有帧及按完整SHA去重的原图列表。

反馈工具 `20261030-product-smoke-review/scan-scene-edges-v3.ps1 -Index <resize或divider-index.json> -Output <新json>` 用Windows PowerShell5.1执行。v3在81 resize精确red2（GDI236／monitor688）、H3 resize0、H3 divider精确red1（monitor879）。对878/880顶边中央存在250列，879为0。它只定位此蓝色静态来源Bottom夹具，不给自动视觉通过；v1顶部固定RGB误标已保留纠正，v2仅侧边漏顶边，不要退回去。

H3完整原图报告：`20261030-product-h3-smoke-review/resize-review.json/.md`、`divider-review.json`。前者106个不同SHA全部原图打开；后者42个不同SHA全部打开并另查邻帧。root已完整打开879确认，不把计数0抵销它。monitor最大间隔与GDI最大间隔分别记录，不能混成同一上限。

## 首个物理green后的必要工作

不要在故障／OLE检查尚未迁移前就跑最终144矩阵，因为换DLL后不能拼通过记录。实现者已只读准备：旧parent和整HWND几何期待改为root-owned／TryGetPanelBounds，但继续验证真实恢复；新材质像素下WPF前景捕获释放可能需真实红验证；正式透明OLE复用`Run(frosted:true,transparent:true)`加入口；真实`.lnk`每站字节及目标不动；现有几何执行器补实际指针／按键QPC轨迹。系统各恢复阶段的动态与输入闭环、真正新EXE重启也仍缺。

最终同包仍须CI、144×4、六热点12轮×三次独立复核、业务输入／双向OLE／系统／Explorer／重启、代码审查与用户阶段检查。没有可让用户日常使用的最终验收候选，不关闭01，不启动02，不提前合并已确认视觉失败产品。新merger应在票完成后执行，保留原数据、正式可用版与全部失败。

## 19:35 后更新

- H4 `c0ee73c`（H3+布局期clip）完整CI0，`191703-c9fb9040`／`191701-e90aff2d`：resize GDI43/104异常，divider monitor986顶边缺失，root完整开确认，1058 monitor全存、三PID退出恢复；不能通过。
- H5 `f07c821`（H3+OnRender描边、SizeChanged clip恢复）完整CI0，`192338-80ccbf23`／`192335-32dfc376`：resize98种完整原图、divider41种完整原图全开未确认异常，然而root完整开toggle13种发现monitor429旧折叠条中出现新展开分隔直线，上角变直；428正确collapsed、430正确expanded。原图SHA `0AB43036B065ECEBA5D3C3DC54FF69612577E6D2E8225FA0CC970C8735BD0551`。因此H5仍不能通过。
- `scan-toggle-corners.ps1` 在H5的732帧/13种原图准确red1=monitor429；主体尚未呈现时检验折叠上圆角外侧是否被新直线占用，仅此夹具定位。三类操作必须都复核，不因resize/divider绿就放行。
- 新只读报告：visual根 `remaining-edge-state-20261030.md`。说明同OnRender移去独立描边状态；材质payload无Panel几何，不会直接写回旧Panel；input child非前景祖先，H6解释弱；若继续红需正式Visual/Clip/Drawing带QPC诊断，不能继续盲叠猜测。
- 当前H7 `4bd5b527381ec475a24048d55fd27309b3d19950`：相对H5只加布局期GetLayoutClip；同步layout+同OnRender描边保留。树干净，完整CI→新包→正式smoke串行正在root执行，必须先查运行session/最新run，不能重复启动。新包主工作区 `.scratch/manual-review/folder-upgrade-01-layout-scene-4bd5b52/`，新日志前缀 `20261030-product-owned-4bd5b52-*`。
- H3完整数据2055项归档已Verified，非正在复制。H1/H2/H4/H5原始数据仍在主工作区/原实施树，未删未改判。全部反馈索引与逐图报告均在对应 `20261030-product-hN-smoke-review/`。

## 19:45 后更新

H7也确认失败：完整CI0，正式run `193704-796c8be3`／配对`193702-816b9b32`，1042monitor全保存丢0、三PID退出恢复。resize v3准确red2=GDI171／monitor632，root完整打开632确认顶右缺边；divider及toggle定位0未继续全图通过声明。新索引及confirmed-failure在`20261030-product-h7-smoke-review/`。

当前唯一实施者正在**不改4bd产品行为**前提下补有界正式诊断：NativeGeometryApplied只读观察点与可选OnRender序号/QPC stamp，PhysicalFrames各场景记录geometry/layout/rendering/Render操作完成四类快照，含实际RenderSize/offset/transform/public及Visual clip/retained Drawing实际几何及bounds/native RECT-owner-region。8192硬上限，结束后序列化，无生产文件日志、无渲染等待/消息泵；HRGN检查侧finally释放。预测区分“托管已混合”与“提交后像素异常”，不得把UI先于DWM当作豁免。root收到冻结commit再CI/包/原正式smoke＋monitor；不要重复跑旧4bd当新候选。

此时没有已验证全视觉通过的候选，不能走144最终矩阵/用户验收。H5 resize98原图、divider41原图的有限正向结果保留，但toggle429失败阻止该包通过。诊断前明确停止继续叠H6弱猜测。所有独立原型（含未跑的旧透明OLE探针）继续暂停，下一结果必须回到正式产品。
