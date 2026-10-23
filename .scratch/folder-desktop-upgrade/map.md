# Folder 交互、外观与桌面便签升级决策地图

Labels: wayfinder:map
Status: open
Created: 2026-10-23

## Destination

为本次 Folder 交互与外观升级、桌面双击显隐、升级日志和独立桌面便签形成可实施的决策记录：各功能的交互、边界、兼容与验收规则均已明确，足以进入实现规格与实施票据编排。
地图完成表示实施前的决策已经收敛，不表示产品已经实现或通过验收。

## Notes

- 用户已确认本轮先建立完整决策地图，全部九项诉求纳入范围。背景闪烁优先；样式窗口先做原型；独立便签先确定领域与交互边界。各项已确认范围只记录在对应子票的 Comments，不在地图重复规格。
- 按 `mattpocock-skills:wayfinder` 推进；本轮仅建图，不人工解决子票，research 票可由研究代理完成。后续每个会话最多解决一张非 research 票。
- 每轮读取本地图后，按[本地 tracker 的 Wayfinding operations](../../docs/agents/issue-tracker.md#wayfinding-operations)扫描子票。`Status: open` 且 `Assignee: unassigned`、全部 `Blocked by` 已 resolved 的票据构成 frontier，按文件编号选择。认领时先保存 `Status: claimed` 和真实 Assignee；解决时在票据 Comments 追加结论记录、填写 Answer、设为 resolved，再只给本地图增加摘要链接。
- 本地 Markdown tracker 没有原生依赖图，使用 `Parent`、`Blocked by` 和 `Type`；`Labels` 只允许 wayfinder 标签，不使用 ready-for-agent 等实施分流标签。先建票，再连依赖；地图不维护未关闭票据清单。
- grilling 会话同时使用 `mattpocock-skills:grilling` 与 `mattpocock-skills:domain-modeling`；prototype 会话使用 `mattpocock-skills:prototype` 并等待用户实际反馈；research 使用 `mattpocock-skills:research`。事实由代理查证，产品决定由用户作答，不将推荐方案默认为已确认。
- 使用[领域术语](../../GLOSSARY.md)。已确认的新术语及时写入词汇表；计划中的能力与现有产品能力分清。开发过程文本使用中文，专业术语保留原文。
- 桌面复现、验证和交接遵循[Windows 验证与交接](../../docs/retro/windows-verification.md)：真实 Explorer 会话串行执行，使用隔离夹具、确切二进制和本次证据；不以模拟输入消息、离屏画面或静态推断代替真实表现。建图没有运行桌面验收。
- 当前只读基线为提交 `8f389cb`。背景标题的源码位置仅为线索，不是已确认的闪烁根因。后续会话重新核对源码、工作区和进程状态。
- 历史版本研究成果保存在独立 `research/folder-desktop-changelog-20261023` 分支，推送但不开 PR、不合入主线；研究票提供上下文入口。其余产品决定不能随研究结论一并关闭。

## Decisions so far

- [核对历史版本与发布来源以建立升级日志依据](issues/09-research-release-history.md)：已取得三个正式版本的第一方依据，区分缺失证据与未发布历史；研究成果和固定分支提交见票据。

## Not yet specified

- 三种视图、八向缩放、零间距与完整行吸附共同形成的几何合同明确后，留意讨论或实测新暴露的特殊场景；已明确的跨功能验收与交接问题已经建票，不在这里重复维护。
- 便签基础模型确定后，梳理随之出现的附件生命周期、容量、迁移、备份与版本兼容问题。当前不能把尚未选择的存储形态预设成实现方案。
- 各原型得到用户反馈后，识别其暴露出的键盘、无障碍、高 DPI、长文本和极端窗口尺寸问题；明确的问题单独建票。

## Out of scope

- 本轮直接修改产品、发布安装包或完成全部功能的实现；本地图当前仅规划，手动复现任务也只为决策提供证据。
- 自动检查更新、自动下载与安装更新；用户已确认本次升级日志不包含自动更新功能。
