# Folder 原生宿主：03 验收

日期：2026-10-17。票据：[03：脱离失败的前景保护与资源终结](../../.scratch/folder-native-host/issues/03-safe-detach-and-finalization.md)。

完整16项分组受测提交：`a3cfb72bd2873a7055dbb58551954dadede23923`；最终产品提交：`19bd7b18d054d88abf958917e4a197c1ce33db5e`；最终组合检查提交：`07f897e01c11fa578651516a8fc4f6c61ed3d48f`（仅修正检查假设，生产代码未变）。03 票据交付双脱离失败保护、唯一保留、恢复及完整终结；父规格由集成审查收尾。

## 实现与真实 seam

宿主首次取得借用前景后固定真实 HWND 身份，释放时通过 `IsWindow` 与 `GetParent` 实查。移回 Explorer 与 `SetParent(0)` 均失败时，前景与唯一背景隐藏，实际前景有效性和父关系仍可查询；可用挂接及前景/子窗/背景的输入归属均为否；保留期间不创建替代背景。隐藏不会自动归还Win32捕获；先清本交互，再仅当GetCapture属于本背景、借用前景或其子窗口时ReleaseCapture，其他Folder/Controller捕获保留。普通 Geometry 保留失败抑制，原 Retry/Recreate 才驱动后续安全检查。候选 OLE 初始化或登记失败后，若已经承载前景，也进入同一唯一槽位。

资源槽、OLE 登记与初始化标志先取出清空，再执行捕获结束、Revoke、OleUninitialize 和渲染释放；同步重入不再次取得同一资源。Runtime 只保留待终结宿主强引用并在原刷新机会驱动 Dispose，原生资源协议不回流 Runtime。单窗口 Close 返回后同步复查；全部前景 Close 返回后再最终同步复查，计时器停止后仍可完成。

Header 绑定创建它的 Runtime，布局会话绑定原窗口与原交互；关闭继续保留既有一次结束提交，Esc/显示环境改变继续取消。排队捕获、旧交互及旧 OLE dropTarget 均校验身份，迟到的旧通知不能清掉新交互或触发新窗口的文件操作。

## TDD 与故障矩阵

- 首个真实 red：`20261017T215808-4d499909`，双脱离均被拒后旧背景被误销毁；`20261017T215916-249da379` green 证明真实前景仍有效且父关系保留，随后允许恢复。
- 旧会话迟到提交 red：`20261017T220145-1fb19b57`，旧提交清除新交互；`20261017T220304-d84df398` green。
- 真实透明 Thumb 捕获→安全保留→捕获提交已排队→同 STA 消息栈关闭 red：`20261017T220649-348f3b95`，旧 active 残留；`20261017T220746-4332ba59` green 保留一次结束提交，后续新窗口可继续交互。
- 单 Close 轨迹在本机本身已安全，不把自然通过的关闭检查标为 red。Closed 证据同时记录 WPF 包装器 Handle 与原借用 HWND，不能用包装器清零证明安全。WPF 对 Handle 的生命周期可对照[官方 Window 源码](https://github.com/dotnet/wpf/blob/main/src/Microsoft.DotNet.Wpf/src/PresentationFramework/System/Windows/Window.cs)。

| 必须故障/终结轨迹 | 本次检查与观察 |
| --- | --- |
| 创建前、HWND/Composition target 后、共享来源后 | native-host-failure 真实释放、普通降级、对照来源与蓝绿像素；fault-OLE逐条真实投递 |
| 前景挂接、OLE初始化、OLE登记 | native-host-failure 安全释放；retention增加两条候选已承载前景且双脱离失败；fault-OLE恢复后实际Explorer投递 |
| 背景定位、前景定位、普通回退仍失败 | native-host-failure 普通降级/隐藏、Geometry抑制、草稿与字节；fault-OLE恢复 |
| 移回Explorer、解除父关系均失败 | retention旧HWND与真实GetParent、两窗隐藏、唯一背景、其他Folder独立 |
| 安全脱离后来恢复 | retention、四向lifecycle、combined与fault-OLE；旧背景失效、最新意图恢复 |
| 保留内容、一同删除、移出Headers | retention使用正式Workspace入口、真实快捷方式/回收站字节；Closing取消一次，使Close返回后实际仍附着，移出Headers后经原环境机会终结 |
| 单关闭、停timer退出 | retention原HWND实查、Close返回及全部Close后的同步终结、重复Dispose |
| 捕获同步重入、Esc、旧通知 | retention真实Thumb排队/同栈关闭、迟到交互；failure与capture真实捕获转移、取消模式、松开、背景释放与Esc |
| 反复失败/保留/恢复/关闭 | retention30轮、四向lifecycle30轮；实际背景窗口及USER/GDI/进程句柄有界 |

- 单纯安全保留后原生捕获 red：`20261017T221941-413fec55`，背景6885844与GetCapture相同，Hide未释放；`20261017T222013-a501521d` green 的GetCapture=0，另一Folder仍可真实折叠/展开，隐藏前景真实取得捕获后被释放，Controller真实捕获不被释放。

## 72条故事交叉索引

| 故事 | 本次真实检查/证据 |
| --- | --- |
| 1、2、3、4、5、6、7 | native-host、style-layout-feedback、layout-input、frosted-four-way/restart/content、frosted-lifecycle、frosted-dpi |
| 8、9、10、11、12 | appearance、strength、strength-controls、failure、四向lifecycle、combined真实暂停/草稿 |
| 13、14、15、16、17、18、19 | frosted-input、four-way/restart/content、style-layout-feedback |
| 20 | frosted-ole、扩展fault-OLE（原九条与三条保留路径恢复后的真实Explorer→透明背景） |
| 21、22、23、24、25、26、27 | layout-input、failure、capture、retention；真实捕获转移、系统取消、鼠标松开、Esc、背景释放 |
| 28 | retention真实已排队捕获→关闭→同Folder新窗口、迟到旧提交不清新会话；宿主/目标代际守护OLE队列 |
| 29、30、31、32 | native-host、failure、retention；实时IsWindow/GetParent、实际父关系与可用挂接/隐藏/保留区分 |
| 33、34、35、36、37、38、39、40 | failure、retention、combined、system、DPI与代码审阅；最新草稿/几何、原重试时机、原主题延迟与输入避让、Explorer真实重建；未新增timer |
| 41、42、43、44、45、46、47、48、49、50 | 完整failure矩阵、fault-OLE、combined、system；文件字节、根目录、正式JSON与真实目录入口 |
| 51、52、53、54、55、56 | retention、四向lifecycle、fault-OLE、combined；唯一保留/恢复、其他Folder与共享来源对照 |
| 57、58、59、60、61、62、63、64 | retention正式双删除、集合外保活、单Close与停timer退出、重复Dispose；四向lifecycle30轮资源 |
| 65、66、67 | 同一生产NativeFolderHost显示意图/查询/终结seam；实例定向控制不替换Windows查询或真实资源 |
| 68、69、70、71 | failure、strength、combined蓝→绿物理像素；串行run.json、完整包摘要、Defer恢复；下述实测限制 |
| 72 | FolderHeader没有背景所有权/挂接回退/OLE释放时序；FrostedBackdrop不读业务可视树；Runtime只保活和驱动终结；删除宿主后这些复杂协议才会回流调用方 |

## 结果、恢复与限制

| 检查 | 结果与确切提交 |
| --- | --- |
| CI业务、仓库约束、Windows Rebuild、执行器合同 | a3cfb72与19bd7b1均通过；30项隔离业务、42项清单/44入口，0警告0错误。07f897e检查修订也通过CI。 |
| 完整native-host分组16项 | a3cfb72的20261017T221101-11ae6c9c为Passed；样式/布局/外观、强度/控件、透明输入/四向/重建/内容、真实OLE、生命周期、当前DPI与捕获均通过。 |
| 最终保留/宿主/布局输入/透明输入/捕获/生命周期/故障OLE/环境恢复8项 | 19bd7b1对应8份Passed记录；保留后GetCapture=0，其他Folder真实点击可用，Controller实际捕获未被释放；12条故障恢复后真实OLE与原完整文件链通过。 |
| 真实system三项 | 07f897e的20261017T222807-0c82de65为Passed：combined、真实透明/高对比设置、真实现代节能；全部系统恢复完成。 |

完整组30轮普通开关：句柄/GDI/USER为1351/138/69→1368/134/72。最终19bd7b1的30轮失败/保留/恢复为1242/78/57→1247/77/59，四向30轮普通开关为1337/138/69→1338/134/69，均满足原有有界断言。

| 受测完整包 | EXE SHA256 | 完整包SHA256 |
| --- | --- | --- |
| a3cfb72（802文件） | 514C4A1EA402FE2712142091931C7631A0AD4BCEE7CC9E4586CEEDFF095FA1A0 | 8EEF13C7B5DEABB6A529C986F62E01F0BD271C64C5672B2C5AE9A96A9E984DDB |
| 19bd7b1（802文件） | 10ADA88EE0570D06D9A2EF3E37818B613E2B03559E279A1EBCA372205229FBA8 | C8D11CD0C6823A7C84E43DCB51630ADD2102302A597578FC6DF0D2C16392A2B1 |
| 07f897e（802文件） | 963E15AC7E2D3DB6C92C8840C1B8DDC3CCB0D6191C6CEA46E79ACAC57B4A9B12 | 3853D6EF440F579F7341AB55A5AD460FAE94016C0CEB08AC09936FEB72823B99 |

最终Passed运行逐项追溯：

| 提交 | 运行ID | 检查 |
| --- | --- | --- |
| a3cfb72 | 20261017T221101-11ae6c9c | 完整native-host分组16项 |
| 19bd7b1 | 20261017T222217-6c28c419 | native-host-retention |
| 19bd7b1 | 20261017T222223-3b2ea8af | native-host |
| 19bd7b1 | 20261017T222226-ea590394 | layout-input |
| 19bd7b1 | 20261017T222231-8e2d8ad6 | frosted-input |
| 19bd7b1 | 20261017T222243-75ecfdfb | frosted-capture |
| 19bd7b1 | 20261017T222249-45569786 | frosted-lifecycle |
| 19bd7b1 | 20261017T222342-ae9d8078 | native-host-failure-ole，12条故障恢复后真实OLE |
| 19bd7b1 | 20261017T222446-69151cf8 | frosted-system，确定性环境事实 |
| 07f897e | 20261017T222807-0c82de65 | system三项，真实系统设置/节能及Explorer组合 |

本次Explorer组合的实查分支是有效前景保留：旧前景196976仍有效且同一WPF，旧背景2363158失效、资源槽0，前景实际父198136等于新Explorer198136。不是把WPF包装器清零当作安全证明；其他关闭/失效窗口的重建及终结由宿主、保留与重建检查覆盖。

真实透明/高对比限制叠加期间仍只保留一个旧背景；解除后按原主题恢复机会释放并重建。四向后方物理像素为0,0,139→0,100,0、0,0,139→0,100,0、9,9,143→9,105,9、9,9,143→9,105,9；0/25/100/100%宽边缘红通道标准差127.251/118.207/76.942/75.678，证明实际背景跟随及强度差别。

最终combined恢复记录确认透明注册值1、实际透明True、高对比False、现代节能0；real-settings与real-energy各自记录运行时/鼠标/临时资源恢复完成。全部受测进程已退出，未操作右下角SoPY_Status悬浮窗。主代理已只读审阅生产协议、捕获和身份守护，未发现确定新增阻塞；父规格仍由最终双轴集成审查关闭。

三包清单SHA256均为1FDEDCDDF4AA146D093BAA8DE4FE33BA8C57E72A499D1CA02F2C71BC3CF525D2。run.json保存确切提交、工作区修改、完整包/清单摘要、命令、PID/启动时刻、退出码和逐次独立证据。完整包包含.NET与Windows App SDK运行时、语言与图标资源，未通过删除内容改变受测包。

- 初始沙箱CI遇到临时状态文件替换权限拒绝；正常Windows基线与最终CI全部通过。
- 完整组style-layout-feedback首次真实URL改名未完成，夹具自身改名对话框遮挡后续样式目标。核对进程已退出后，以原提交、原包Resume，第二次全项通过；未放宽断言，未宣称已修复该既有偶发。
- 首次system运行20261017T222510-b04dbc2e已真实完成“保留+草稿+透明暂停+Explorer恢复”，但我新增的检查错误要求Explorer一定销毁原前景，断言失败；现场恢复确认透明注册值1/实际True、高对比False、现代节能0。07f897e只修正该夹具假设：旧前景若有效则要求同一WPF真实重挂新Explorer；若失效才要求旧宿主终结和新WPF。两种分支均要求真实旧背景已销毁、资源槽清空，新增原/新HWND与父关系诊断，不改变产品。

所有最终运行和确切完整包保全到主工作区`.scratch/check-runs/native-host-03-archive/`，archive-index.json映射原路径、归档路径、提交与摘要，逐包SHA256SUMS保存每个文件摘要；原run.json保持原始证据路径与进程身份。四条真实TDD red及对应green原始目录、首次system失败原始目录和CI日志也保留。旧OLE目标和排队Drop的代际守护经源码审阅；实际文件行为以12条故障恢复后真实OLE轨迹核对，未调用私有Drop方法伪造文件交互。

本机为Windows 11 x64（10.0.26300），单屏2560×1600，工作区2560×1528，150%缩放。多屏、混合DPI、物理拔屏、主屏切换、系统缩放/分辨率切换、HDR、其他Windows版本和第三方动态壁纸宿主组合未实测。
