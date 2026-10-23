# 核对历史版本与发布来源以建立升级日志依据

Parent: ../map.md
Labels: wayfinder:research
Type: research
Mode: AFK
Status: resolved
Assignee: /root/research_release_history
Blocked by: none

## Question

本地 tags、Git 提交、本地发布说明与 origin 对应 GitHub Releases 分别证明了哪些已发布版本、日期、具体面向用户的变化和可访问链接？它们是否存在 tag／Release／源码版本不一致、缺失版本或未发布变更，历史升级日志最多能可靠补到哪里？

以当前 origin 实际指向的第一方仓库为准，逐项给出官方发布或固定提交／比较链接。区分确认事实、提交推断、无法核实与未发布内容，不把当前功能倒填旧版，也不凭版本序号补造版本。研究产物是一份带来源的 Markdown；不修改正式日志、不选择设置界面设计。

研究代理先认领本票，调用 `mattpocock-skills:research`，成果保存到独立 `research/folder-desktop-changelog-20261023` 分支并推送；不创建 PR、不合并、不切换主工作区分支或提交他人改动。把成果路径、固定提交和分支 URL 回填本票；核查结束后按 tracker 协议解决 research 票。

## Comments

2026-10-23 Q8 已确认：先核对 tag、提交和 GitHub Release，尽量补全有依据的版本记录；未发布与已发布分开，证据不足不编造。当前只读基线包含 v1.1.0、v1.1.1、v1.1.3 三个本地 tag，以及 docs/release-notes/v1.1.3.md，均需继续交叉核验。

2026-10-23 20:20（Asia/Shanghai）resolution comment：已完成第一方历史核查并发布独立研究分支。GitHub Releases 与全部 tag 引用确认三个正式版本：1.1.0（2026-10-08）、1.1.1（2026-10-11）、1.1.3（2026-10-17）；本地 tag、远端 tag 最终 commit 及各版源码 Version 一致。当前未发现 1.1.2 或更早正式版，不按序号补造。1.1.1 发布说明可从固定历史提交恢复；1.1.3 必须保留两项交互检查未通过及覆盖限制。本地 HEAD 相对远端 main 多 68 个提交，宿主／有效显示／真实输入／验证工具等后续改动作为未发布候选，未倒填到正式版本。本次未下载或重算三个历史包、不运行桌面检查。

研究分支以远端 main `06ae917790501eb599a9bd8600cfd8853b5f8a77` 为唯一父提交，只增加一份研究 Markdown；未推送本地未发布产品历史，未创建 PR、未合并。推送成功，GitHub 引用 API 与 `git ls-remote` 双重确认远端研究分支为 `669d5d0c71d165a78bb15328bb0fd2be4c677f15`；远端 main 与本地 main／HEAD 保持原值。地图索引由主代理回填。

## Answer

- 本地成果：[历史版本与发布来源核查](../research/release-history.md)。文档逐项列出官方 Release、固定源码／比较来源、正式发布时间、状态、资产摘要、证据强弱及限制。
- 固定成果：[研究文档固定提交版本](https://github.com/kinomoto-hakage/KageDesktopTool/blob/669d5d0c71d165a78bb15328bb0fd2be4c677f15/.scratch/folder-desktop-upgrade/research/release-history.md)。
- 远程分支：[升级日志历史研究分支](https://github.com/kinomoto-hakage/KageDesktopTool/tree/research/folder-desktop-changelog-20261023)；提交：[历史来源核查成果](https://github.com/kinomoto-hakage/KageDesktopTool/commit/669d5d0c71d165a78bb15328bb0fd2be4c677f15)。
- 可实施的数据起点：三个已核实正式版本及对应官方链接；缺号不补造，当前后续开发另列未发布，设置界面展示方式仍由对应 HITL 决策确认。
