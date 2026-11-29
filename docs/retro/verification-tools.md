# 验证工具

## 归档与清理工作树

从主工作区运行，来源必须是其 `.scratch/worktrees/` 的直接子目录，分支须为已完整合入当前集成分支的 `codex/` 临时分支。证据、原运行及完整受测包应位于来源的 `.scratch/check-runs/`。旧包曾搬迁时，在该目录的 `package-relocations.json` 中登记 `packages` 数组，每项包含 `originalDirectory` 与 `relocatedDirectory`；搬迁目标仍须在来源证据树内。

```powershell
./tools/windows/archive-check-worktree.ps1 -SourceWorktree .scratch/worktrees/example-01 -ArchiveName example-01-archive
./tools/windows/archive-check-worktree.ps1 -SourceWorktree .scratch/worktrees/example-01 -ArchiveName example-01-archive -Resume -Cleanup
```

第一步只归档，`Verified` 表示逐文件 SHA256、原运行、完整包和进程退出均已核验。第二步再次核对来源和稳定归档后清理该工作树及临时分支。`archive-index.json` 原子保存 `Copying → Verified → Removing → WorktreeRemoved → Complete`；每百个文件报告进度并保存复制检查点，完整包按唯一目录缓存摘要。已存在归档必须显式 `-Resume`，损坏或变化会中止，原始失败记录保持不变。

归档与清理取得真实检查的同一 Windows 会话 mutex，避免新执行器在核验期间启动。删除前还保存完整工作树文件摘要快照。清理使用本次命令的 Git 长路径选项。若中断于 Git 注销与目录移除之间，保持 `Removing`，再次 `-Resume -Cleanup` 会先核对稳定归档及 Git 登记，仍登记的来源完整重验；已注销残留仅在每个现存文件均匹配删除前快照时移除，新增或变化内容会保留现场。越界、重解析点、脏工作树、新证据、未合入提交或身份未知均阻止清理；`Complete` 可重复核验。清理前还需按原任务核对主工作区交付包，不能把临时工作树中的 EXE 作为最终交接路径。

## HTML 校验与预览

`Test-Repository.ps1` 调用 Python 3 标准库检查器，CI 显式配置 Python 3.13；检查 `docs/` 下 HTML 的显式标签嵌套、唯一 ID、本地目标及 HTML 锚点。校验入口也可单独运行：

```powershell
python tools/html/check_html.py --root .
node tools/html/preview_html.mjs --file docs/ICA/architecture-review-20261017-172155-404046.html --outdir .scratch/check-runs/html-preview --offline --section input --width 390 --height 1600
```

预览需要 Node 22 或更新版本及本机 Edge／Chrome，无 npm 依赖；可用 `--browser <绝对路径>` 指定浏览器。每次创建独立证据及无界面 profile，不复用用户浏览器。CDP 指定实际视口，等待正文与字体绘制，核对横向溢出及 PNG 尺寸；目标章节用 DOM 定位，不依赖启动 URL 锚点截图。`preview.json` 保存状态、实际视口、正文范围、截图摘要及失败原因。

`--offline` 只移除临时副本中的脚本，沿用原资源基址，仅证明正文与本地样式。去掉该参数才检查完整依赖，核对每个外部脚本／模块加载状态、脚本初始化异常，并等待文档完成及 Mermaid SVG 绘制；超时以 `Failed` 报告，不能用离线通过替代完整 CDN 页面结论。原 HTML 始终保持不变。

预览工具自身的真实浏览器契约运行 `node tools/html/test_preview.mjs`，使用本机 HTTP 夹具覆盖脚本 404、初始化失败、真实初始化成功及离线结果分离；证据保存在忽略的 check-runs 目录，不依赖外部 CDN。
