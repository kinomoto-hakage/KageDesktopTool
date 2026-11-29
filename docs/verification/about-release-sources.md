# 关于页离线历史来源与维护

2026-10-24 通过 GitHub 插件重新读取第一方 [Release 集合](https://api.github.com/repos/kinomoto-hakage/KageDesktopTool/releases?per_page=100)。集合仍只有三个正式、非预发行条目；本次未重新下载历史 ZIP，不把元数据核对描述为包体重新验收。

| 条目 | 正式发布时间（UTC） | 显示日期（Asia/Shanghai） | 来源 |
| --- | --- | --- | --- |
| 1.1.3 | 2026-10-17T08:44:03Z | 2026-10-17 | [发布说明](https://github.com/kinomoto-hakage/KageDesktopTool/releases/tag/v1.1.3) |
| 1.1.1 | 2026-10-11T10:50:45Z | 2026-10-11 | [发布说明](https://github.com/kinomoto-hakage/KageDesktopTool/releases/tag/v1.1.1) |
| 1.1.0 | 2026-10-08T13:01:41Z | 2026-10-08 | [发布说明](https://github.com/kinomoto-hakage/KageDesktopTool/releases/tag/v1.1.0) |

1.1.3 保留两项桌面交互检查未通过、完整桌面分组未全量完成，以及单屏 150%／其他 Windows／真实多屏／混合 DPI／HDR／动态壁纸宿主的未测边界。详细链接固定到 [tag 对应的验收文档提交](https://github.com/kinomoto-hakage/KageDesktopTool/blob/9426ed204e8844098c71658e779caa07ba49a280/docs/verification/release-1.1.3.md)。1.1.0 标为首个已核实版本的功能概览，不补造 1.1.2 或旧版差异。

历史内容维护在 `src/KageDesktopTool/Assets/release-history.json`；开发构建的实际变化维护在相邻 `unpublished-changes.json`。未发布内容不填日期或 Release 链接，不纳入未来计划；正式发布前须按最终实际功能定稿并重新核查来源。

普通编译、`publish.ps1` 和人工包默认生成 `Development` 身份，仍使用当前程序集版本。每次构建生成随包 `build-info.json`；关于页同时核对其格式、身份和实际运行版本，不凭相同版本号认定正式版。正式打包显式使用 `./publish.ps1 -BuildChannel Official -OutputDirectory releases/<唯一目录>`；这仅是包内身份，不代表已经通过整体验收或已经公开发行。正式构建不复制未发布日志，包检查拒绝正式当前条目缺失和未发布文件混入。

日志随包离线读取；正式与开发内容的选择不依赖网络。浏览器启动只代表交给系统，网页加载由浏览器处理。浏览器和剪贴板故障通过平台边界定向注入以核对原处反馈；真实 Windows 检查另验证键盘、正文复制、设置分类和小窗口阅读，不能将隔离文件读取检查当作桌面验收。
