# Folder 有效显示：03 与完整规格验收

日期：2026-10-18。票据：[03：窗口重建、旧请求隔离与组合验收](../../.scratch/folder-effective-display/issues/03-window-recovery-and-isolation.md)。生产显示提交：`29789e548ee09cecc26f6e1afc698d6fb688a852`；最终检查夹具提交：`b00d3d5a54cc6a5d9b412fee0e0d333549360471`。两者间只修改 `DesktopCheckSession.cs` 的失败证据和 `FrostedSystemChecks.cs` 的真实系统准备，全部生产代码相同。本文件记录窗口生命周期的最终收敛及全部 72 条故事、13 条轨迹；父规格的关闭由集成分支统一处理。

## 窗口生命周期与最终收敛

`FolderDisplay` 每次同步进入目标 Dispatcher 后，先核对窗口是否仍为当前对象，再核对工作区 Folder 存在性，之后才读取当前草稿／布局。`FolderHeader.DisplayCurrent` 同时检查关闭标记、当前 Runtime、当前字典拥有关系和真实前景 HWND 有效性。失效对象不会向当前窗口转发请求，也不会继续读取业务预览。当前布局来源还要求原始拥有窗口满足同一有效性判断；其他合法显示目标不要求等于 owner。

构造函数只创建窗口局部显示对象。`Runtime.Render` 沿既有完整刷新与输入避让规则，先确保 HWND、登记当前窗口，再调用同一个 `Display.Refresh`。新对象没有旧缓存、关联或历史会话，通过当前 Runtime 重新读取仍有效的外观草稿。正式状态、事务和文件操作均继续由真实工作区负责；未新增设置、持久化字段、计时器、后台调度或跨窗口账本，未修改原生资源协议。

最终 deletion test 搜索 `Interaction.Preview`、`ApplyGeometry`、`ApplyStyle`、`geometry`、`previewingGeometry`、`NativeFolderRefresh`：Runtime 只表达完整刷新、预览或环境目的，保留当前会话身份、相关 Folder 集合调度与原有避让；不选择三种显示来源或逐步组合着色／几何。头部没有独立几何缓存、预览缓存或兼容更新入口，私有 `ApplyStyle`／`ApplyGeometry` 仅实现统一目标内的 WPF 应用；`NativeFolderRefresh` 的剩余用途是该目标到既有原生宿主的低层桥接。`FolderDisplay` 集中解析来源、目的、内容／DPI 策略与最近成功交付意图，缓存只在目标返回后更新，不证明实际 HWND 可见或效果成功。

## Red → green、隔离检查与真实窗口轨迹

主要 seam 沿规格 Q5／Q6 已批准的生产 `IFolderDisplay`，没有新增测试 seam。新增 `WindowLifetime` 用真实 DesktopWorkspace、JSON 和开放 AppearanceInteraction：首先在缺少当前身份保护时失败于“关闭、替换或身份失效后所有旧请求在读取草稿及应用前失效”，加入保护后通过。先前受限沙箱阻断 JSON 原子替换的失败单独识别；正常权限下确认真正红灯与绿灯。

`29789e5` 与最终 `b00d3d5` 均分别运行完整 verify-ci：34 项隔离 CI 业务检查、43 项仓库检查／45 个入口、PowerShell 语法及执行器契约通过；Windows Release Rebuild 为 0 警告、0 错误。记录目标只证明决策与应用协议，真实窗口另由扩展后的 `effective-display-transition` 验证：

- 真实鼠标松开后的布局存储提交尚未完成，暂停／恢复效果继续显示当前几何；像素 `(462.5,383.6)` 蓝 `RGB(0,0,139)` → 绿 `RGB(0,100,0)`。
- 保存成功、外观会话先结束但完整刷新尚未发生时，环境与 DPI 请求保持最后有效显示，HWND 位置通知瞬时回切次数为 0；真实内容输入避让结束后才交接后来正式位置和新增文件。
- 关闭旧 WPF，实查旧 HWND 失效后发送完整刷新、预览、环境重建和 DPI 四类旧请求，旧窗口记录不变。新 WPF 和新局部对象从仍开放业务草稿读到最新 75%，未复制旧窗口 25% 缓存；旧请求不覆盖新窗口。新窗口采样 `(522.5,383.6)` 同样蓝 → 绿，截图经过真实命中／无遮挡核对。
- 原布局拥有窗口仍在字典但已关闭、前景失效时，当前会话仍存在而显示布局来源已无效；完成路径重建的新窗口读取业务状态，不沿历史布局。
- 通过正式 `CreateFolderAsync` 创建有归属标识的隔离删除目标；删除记录成功、WPF 尚在字典且草稿仍开放时，再发送四类显示请求和迟到样式通知，不访问不存在目标的 Preview。随后旧 WPF 终结、原内容字节不变，退出后的请求不会复活窗口。真实 WindowsFolderShell 只在本次 session 的“替换桌面”中创建 `.lnk`，由 session 清理。

## 72 条用户故事覆盖

下表覆盖本规格完整故事编号。业务轨迹均经同一生产显示 interface 与真实工作区；实机名称对应下面逐包列出的本轮检查，不用历史票据记录替代本轮结果。

| 故事 | 本次覆盖与可观察结果 |
| --- | --- |
| 1–6 | 正式／内容轨迹；`appearance`、`frosted-four-way`、`frosted-restart`、`frosted-content`、`frosted-lifecycle`：名称／数量／提示、四向与横竖名称、展开折叠、列表／网格／图标、清晰前景、多实例独立。 |
| 7–8 | 三来源同一 `IFolderDisplay`；Runtime 来源选择 deletion test，`layout-input`、`appearance` 保留入口互斥。 |
| 9–11 | 内容／预览与事务轨迹、AppearanceChecks；`appearance`、`frosted-strength`、`frosted-strength-controls` 验证即时颜色、强度与透明度独立。 |
| 12–18 | 真实工作区非法输入、受阻几何、过期回退、保存失败重试与取消、JSON 未提前提交、后来布局／查看合并；FourWayChecks、AppearanceChecks、`style-layout-feedback`、`frosted-system`。 |
| 19–25 | 布局／环境轨迹、原owner关闭轨迹；`layout-input`、`frosted-capture`、`native-host-retention`、`native-host-failure`：拖动／缩放、集合独立、Esc／松开／丢捕获、同步重入至多一次。 |
| 26–28 | `effective-display-transition` 真实内容按下避让与后来正式状态交接；`style-layout-feedback` 草稿跨轮询不回切且真实新增目录项可见；完整刷新继续授权内容。 |
| 29–36 | 三来源×各刷新目的轨迹；`display-dpi`、`frosted-dpi` 保留已加载 item／图标和目标 DPI 条件；`content-input`、`frosted-content` 选择／滚动／菜单；状态意图与实际 HWND 由原生检查分开核对。 |
| 37–38 | `effective-display-transition` 提交中的真实后方像素；`frosted-system`、`frosted-capture`、`frosted-combined` 的最新有效草稿／布局与暂停恢复。 |
| 39–46 | 真实存储暂停的布局／环境轨迹、保存成功会话结束后的窄交接、输入避让期间后来正式位置与文件；完整刷新获准后交接。取消／失效不绕过 Runtime 避让，最近意图不替代工作区有效性。 |
| 47–48 | Runtime 三秒轮询与一秒主题恢复时机未变；`style-layout-feedback` 跨两个轮询周期，系统恢复检查沿原入口；无新增调度。 |
| 49–56 | `WindowLifetime` 与扩展 `effective-display-transition`：每窗口对象、新代实时草稿、旧代无效、删除先存在性、原owner实际失效；`frosted-combined`／`frosted-desktop-recovery` 实际 Explorer 生命周期。 |
| 57–60 | 生产同步 Dispatcher、异常自然传播且最近记录在成功返回后更新；业务保存／文件字节检查；`native-host` 全组、故障OLE及系统组保持原生保护、捕获、OLE与终结。 |
| 61–64 | FolderDisplayChecks 连接生产同一源码／interface，真实业务会话及外部存储边界；记录 adapter 仅声明来源、策略与应用协议，不当作窗口证明。 |
| 65–68 | 真实 `style-layout-feedback`、交接／代际检查和系统组：HWND 跨周期与窄交接、真实目录新增、蓝绿物理像素；真实输入／菜单／OLE／捕获及原生失败、保留、终结。 |
| 69–71 | 本文运行表、原 run.json／完整包摘要／失败attempt与恢复；全部真实检查串行，硬件边界如下。 |
| 72 | 本文 deletion test；Runtime 与头部移除来源／步骤知识，显示对象承担实际策略，没有平行生产流程。 |

## 13 条状态轨迹覆盖

| 轨迹 | 同一生产 seam／真实证据 |
| --- | --- |
| 1 正式 → 完整刷新 | ContentAndPreview；`appearance`、`content-input`。 |
| 2 草稿 → 完整刷新 → 目录新增 | ContentAndPreview；`style-layout-feedback` 的跨 6.5 秒 HWND hook 与真实新文件双断言。 |
| 3 有效草稿 → 非法输入 | Transactions／AppearanceChecks／FourWayChecks；`appearance`、`frosted-strength-controls`。 |
| 4 保存失败 → 环境 → 重试／取消 | Transactions，真实工作区与失败存储；`frosted-system`、`appearance`。 |
| 5 正式变化 → 草稿过期 | Transactions 由工作区实时裁定；FourWayChecks／AppearanceChecks，不复制业务判定。 |
| 6 保存成功 → 会话结束 → 完整刷新前环境 | Transactions 与 `effective-display-transition` 真实窄窗口、HWND hook。 |
| 7 拖动／缩放 → 效果暂停恢复 | LayoutAndEnvironment；`layout-input`、`frosted-capture`／`frosted-system`，捕获销毁仍按既有规则完成。 |
| 8 提交中 → 环境 → 完成 | LayoutAndEnvironment 真存储暂停；`effective-display-transition` 真实鼠标松开进入提交及蓝绿像素。 |
| 9 输入避让 → 正式变化 → 环境 | LayoutAndEnvironment；`effective-display-transition` 真实内容按下，后来正式位置／目录变化直到获准刷新才交接。 |
| 10 预览／效果 ↔ DPI | LayoutAndEnvironment／内容策略轨迹；`display-dpi`、`frosted-dpi` 和真实交接检查的 DPI 通知。 |
| 11 Explorer 失效 → 重建 → 旧请求 | WindowLifetime；`effective-display-transition` 确定旧 HWND 失效与新 WPF 保留开放草稿，`frosted-combined`／`frosted-desktop-recovery` 实际 Explorer。按真实 HWND 决定保留前景或新建，不能假定重启总销毁前景。 |
| 12 删除／退出 → 迟到通知 | `effective-display-transition` 真实删除记录且草稿开放、退出后的四类请求；`native-host-retention` 的两种删除／集合外保留／关闭／退出终结。 |
| 13 多 Folder／原owner交错 | LayoutAndEnvironment 两目标／同会话；WindowLifetime 当前身份；`effective-display-transition` 原owner字典仍持有但原生失效；`frosted-lifecycle`、`native-host-retention` 独立实例。 |

## 完整包、运行与恢复

所有检查由 verify-release.ps1 串行执行，原 run.json 保留提交、工作树修改、完整包／EXE／清单摘要、进程身份和各 attempt。`29789e5` 先完成生产路径的 22 项必要检查；系统组首次真实设置检查被普通 Explorer 遮挡。最终仅修正检查准备和失败诊断，以 `b00d3d5` 的独立包定向重验默认环境与系统三项。没有把不同二进制拼成一次全组通过；未变化的生产显示代码由原包完整回归覆盖。

| 受测提交／完整包 | 检查 | 原运行 ID | 结果 |
| --- | --- | --- | --- |
| `29789e5`／`build-5dde71a05a7043dd82ac53dc3348e923` | `effective-display-transition` | `20261018T131609-3a9413a2` | Passed |
| 同上 | `native-host` 全部 16 项 | `20261018T131649-4ddf7c3d` | Passed；保留 retention 首次失败及原包 Resume 第二次通过 |
| 同上 | `native-host-failure-ole` | `20261018T132438-ac15292c` | Passed |
| 同上 | `frosted-system` 默认模式 | `20261018T132529-cc7fe463` | Passed |
| 同上 | `display-dpi` | `20261018T132532-b1f4475b` | Passed |
| 同上 | `content-input` | `20261018T132535-ded25a1e` | Passed |
| 同上 | `frosted-desktop-recovery` | `20261018T132643-02f9efd1` | Passed；实际 Explorer 重启后真实输入和双向 OLE |
| `b00d3d5`／`build-ff97c426aee946609d20505777855520` | `frosted-system` 默认模式 | `20261018T133154-61f60752` | Passed |
| 同上 | `system`：combined、real-settings、real-energy | `20261018T133158-8def094e` | Passed，三项均通过且真实系统设置恢复 |

两个受测包已完整复制到主工作区的 `.scratch/check-runs/effective-display-03-archive/<构建目录>/Release/net10.0-windows10.0.19041.0/win-x64/`；原 worktree 包保留至归档核验及集成审查完成：

| 提交 | EXE SHA256 | 完整包 SHA256 |
| --- | --- | --- |
| `29789e5` | `7FCEC1733FA21E70E24BAA616A16364C64292047E0446F79DC54DC8BBC15D420` | `89A2551DAE884958DD518288E63FD9D8B92636FFA890F5A777B4B96FA1F83430` |
| `b00d3d5` | `17E9D84F341E2CCBB2FFFC95345B46CABF338FF595354CBD9CFA239AFBA1004F` | `D25CC6B12867534BC34A894C58CED5B59BEC1363EC74E23B23EB359D68B2622A` |

清单摘要均为 `E75C2D28CEECAF12F0A9E773FBFD0178E03699A4C683EB5F78B37A198CEA2E74`。transition 与 native 组启动时工作树干净，其后只有本验收文档草稿；未混入生产源修改。apphost 摘要不足以代表 DLL 与资源，因此按完整包摘要归档。

## 原始失败、诊断与恢复

首次 transition 包 `build-4bf3d60748dc44b1ae7fbf9459f719f9` 的 `20261018T131426-c24a0a7d` 两次 attempt 均在新增删除阶段失败：原几何种子不是业务创建，没有目录归属标识。保留原包／原运行并 Resume 重试后，将删除阶段改为正式 CreateFolderAsync 创建独立目标，没有放宽删除或迟到通知断言。该包不算通过证据。

最终生产包的 native 组首次 retention 在“旧会话迟到提交不能清除新交互”断言失败；恢复完成后，同提交、同包 Resume 第二次通过，随后整组通过，没有更改断言或提交／Esc 产品逻辑。首次现象单独保留，不能仅凭后续通过消除历史记录，也不据此断言已定位某个产品缺陷。

`29789e5` 的系统运行 `20261018T132740-260ad178`：combined 通过；real-settings 原包两次均失败于样式窗口真实输入命中，energy 未执行。诊断包提交 `20024e1`、目录 `build-20024e1-diagnostic/KageDesktopTool/Release/net10.0-windows10.0.19041.0/win-x64/`，运行 `20261018T133043-332667c4` 在同一位置复现并保存截图：目标 HWND `1245696`、滑块落点 `(153,217)`，实际命中 `398114`／根 `2950406`；控件所属 HWND 正确、尺寸 11×18、控件与窗口可见且没有布局／内容输入。截图确认实际 Explorer 普通窗口覆盖样式。与其他真实组合相比，该分支漏掉 session.ShowDesktop；修正只在真实设置／节能 Runtime 创建前调用它，结束时沿现有 session 恢复普通窗口。严格命中、目标和输入避让条件未变。

保留的失败诊断只位于检查专用 DesktopCheckSession，没有临时 DEBUG 插桩或产品文件日志。以上每次失败的进程均已结束，日志确认系统透明恢复为 1／实际 True、高对比 False、运行时／鼠标／临时资源恢复。新运行不 Resume 已改变提交／包的旧记录；所有历史失败、诊断、独立二进制和重试 attempt 都保留。

最终九份 Passed 运行覆盖全部 25 个必要检查名称，十二份原始运行均保留。逐一核对最终末次 attempt 的日志，没有失败或恢复错误；当前 KageDesktopTool 检查进程为 0。系统组最终记录透明注册值 1／实际 True、高对比 False、现代节能 0；节能开关实际开启时读到 EnergySaver=1，关闭后回到 0。四向高对比恢复后四个采样点均随蓝 → 绿；实际 0／25／100／100% 宽边缘红通道标准差为 127.251／118.207／76.942／75.678，保留端点和强度方向差别。

本轮 Explorer 组合走真实前景仍有效的分支：同一 WPF 重挂新 Explorer，旧背景已销毁，开放 25% 草稿与正式 100% 记录保持独立。确定失效前景后新 WPF 的分支由本轮 transition 另行证明，未把 Explorer 重启必然销毁前景作为假设。所有完整构建、诊断包及原 run 由归档中的 `handoff.json` 列出；原记录的工作树绝对路径保持原样，后续访问使用下面的归档映射。

## 主工作区归档复核

03 分支快进集成至 `1df86d2c2076393c556a69c5c2fd8c2c24c8bba7` 后，归档到主工作区 `.scratch/check-runs/effective-display-03-archive/`。复制范围为原 `.scratch/worktrees/effective-display-03/.scratch/check-runs/` 全部 1,534 个文件、766,843,352 字节，包含 4 个完整包、12 个原运行目录、handoff／latest 及诊断截图。每个源文件与归档文件分别计算 SHA256 并逐一相等；原包、run.json 和证据内容没有改写。

| 完整包目录 | 文件数 | 源／归档完整包 SHA256 |
| --- | --- | --- |
| `build-4bf3d60748dc44b1ae7fbf9459f719f9` | 335 | `B72DF1881456C95780FDA7F5E2DB6BAB5345EBCDE0DEBF1CA234158B96E96A97` |
| `build-5dde71a05a7043dd82ac53dc3348e923` | 335 | `89A2551DAE884958DD518288E63FD9D8B92636FFA890F5A777B4B96FA1F83430` |
| `build-20024e1-diagnostic/KageDesktopTool` | 335 | `B8065C07E0FCDE207682B90C5FE8BE217059AFA0C5BE15B3768201B6EAED8398` |
| `build-ff97c426aee946609d20505777855520` | 335 | `D25CC6B12867534BC34A894C58CED5B59BEC1363EC74E23B23EB359D68B2622A` |

每个完整包均用仓库 `Read-CheckPackageStamp` 重新计算源／归档摘要，并核对 EXE 与 checks.json。12 份原 run 的包、EXE、catalog 摘要均与对应包相等；9 份 Passed、3 份 NeedsAttention 及全部 33 次 attempt 按原状态保留。逐次按 PID、启动时刻、EXE 路径核对，记录中的 33 个 PID 当前均不存在，同身份存活进程及全部 KageDesktopTool 进程均为 0。本次只复制和读取证据，没有重新执行桌面或系统检查。

归档新增的 `archive-index.json` 保存全部原路径→归档路径、逐文件源／归档 SHA256、完整包核验、12 份运行与 33 次进程身份核对，以及 `requiredCheckCoverage` 中 25 个必要检查名称→通过运行／末次 attempt／包摘要／证据路径的明确映射。生产包 `89A255…` 覆盖 22 项，最终夹具包 `D25CC6…` 覆盖 system 三项并复验默认 frosted-system；两提交仅差 `DesktopCheckSession.cs` 与 `FrostedSystemChecks.cs`，生产源码相同。失败运行未用于通过覆盖。

归档 `handoff.json` SHA256 为 `5FAE770F929C2E40A35BBC4001B1E2798116CE700620462726E45D798AD5A693`；`archive-index.json` SHA256 为 `A8088D2FE16EF9CEBDC215587021F88306C472529C9A1C770ACFFE2C48F2D4C1`。这些包及证据留在主工作区；worktree 清理由集成审查与父规格关闭后统一处理。

## 实测边界

本轮实际工作区 `DisplayArea(0,0,2560,1528,1.5)`，单屏 2560×1600／150%；系统 build `26300.9711`、26H2。记录中的注入度量只证明坐标计算，不扩大真实硬件结论。多屏、混合 DPI、物理拔屏、主屏切换、实际缩放／分辨率切换、HDR、其他 Windows 版本和第三方动态壁纸组合未实测。
