using Kage.Desktop;

internal static class ReleaseHistoryChecks
{
    internal static Task IdentityAndHistory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "Kage-release-history-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "build-info.json"), """{"schemaVersion":1,"channel":"Development","version":"1.1.3"}""");
            File.WriteAllText(Path.Combine(directory, "release-history.json"), """
                {"schemaVersion":1,"candidate":{"version":"1.2.0","publishedOn":"2026-11-26",
                  "releaseUrl":"https://github.com/kinomoto-hakage/KageDesktopTool/releases/tag/v1.2.0","added":["桌面便签"]},"releases":[
                  {"version":"1.1.0","publishedOn":"2026-10-08","summary":"首个已核实版本的功能概览","releaseUrl":"https://github.com/kinomoto-hakage/KageDesktopTool/releases/tag/v1.1.0","added":["真实文件整理"]},
                  {"version":"1.1.3","publishedOn":"2026-10-17","releaseUrl":"https://github.com/kinomoto-hakage/KageDesktopTool/releases/tag/v1.1.3","added":["逐 Folder 毛玻璃"],"knownIssues":["两项交互检查未通过"]}
                ]}
                """);
            var content = ReleaseHistory.Load(directory, "1.1.3");
            Check(content.BuildLabel == "开发构建" && content.CurrentVersion == null, "同号开发包不冒用当前正式版");
            Check(content.Releases.Select(release => release.Version).SequenceEqual(["1.1.3", "1.1.0"])
                && content.DefaultExpanded == "1.1.3", "历史按正式日期降序，缺未发布时展开最新正式版");
            File.WriteAllText(Path.Combine(directory, "build-info.json"), """{"schemaVersion":1,"channel":"Official","version":"1.1.3"}""");
            content = ReleaseHistory.Load(directory, "1.1.3");
            Check(content.BuildLabel == "正式构建" && content.CurrentVersion == "1.1.3" && content.DefaultExpanded == "1.1.3", "仅正式匹配版本标当前并展开");
            File.Delete(Path.Combine(directory, "build-info.json"));
            content = ReleaseHistory.Load(directory, "1.1.3");
            Check(content.BuildLabel == "构建信息不完整" && content.CurrentVersion == null && content.Releases.Count == 2, "身份缺失保留历史且不推断正式版");
            File.WriteAllText(Path.Combine(directory, "unpublished-changes.json"), """{"schemaVersion":1,"changes":{"improved":["离线关于页"]}}""");
            File.WriteAllText(Path.Combine(directory, "build-info.json"), """{"schemaVersion":1,"channel":"Development","version":"1.1.3"}""");
            content = ReleaseHistory.Load(directory, "1.1.3");
            Check(content.Unpublished?.Improved.Single() == "离线关于页" && content.DefaultExpanded == "未发布"
                && content.Unpublished.PublishedOn == null && content.Unpublished.ReleaseUrl == null, "开发构建优先未发布，不伪造日期或 Release");
            File.WriteAllText(Path.Combine(directory, "build-info.json"), """{"schemaVersion":1,"channel":"Development","version":"1.2.0"}""");
            content = ReleaseHistory.Load(directory, "1.2.0");
            Check(content.BuildLabel == "开发构建" && content.Releases.All(item => item.Version != "1.2.0")
                && content.Unpublished?.PublishedOn == null && content.Unpublished?.ReleaseUrl == null,
                "开发构建不把同号未公开候选列为正式历史");
            File.WriteAllText(Path.Combine(directory, "build-info.json"), """{"schemaVersion":1,"channel":"Official","version":"1.2.0"}""");
            content = ReleaseHistory.Load(directory, "1.2.0");
            Check(content.CurrentVersion == "1.2.0" && content.Releases.First().Version == "1.2.0" && content.Unpublished == null,
                "匹配的正式身份候选可核对确切当版条目");
            File.WriteAllText(Path.Combine(directory, "build-info.json"), """{"schemaVersion":1,"channel":"Official","version":"9.0.0"}""");
            content = ReleaseHistory.Load(directory, "9.0.0");
            Check(content.Notice == "当前版本的升级日志尚未收录" && content.CurrentVersion == null && content.Unpublished == null
                && content.DefaultExpanded == "1.1.3", "正式未收录不冒标其他版，也不显示未发布");
            content = ReleaseHistory.Load(directory, "1.1.3");
            Check(content.BuildLabel == "构建信息不完整" && content.CurrentVersion == null, "身份版本与实际运行不匹配不能冒标正式");
            File.WriteAllText(Path.Combine(directory, "release-history.json"), """{"schemaVersion":1,"releases":[null]}""");
            content = ReleaseHistory.Load(directory, "1.1.3");
            Check(content.ReadError == "升级日志暂时无法读取" && content.RunningVersion == "1.1.3", "损坏日志仅影响日志区");
            File.Delete(Path.Combine(directory, "release-history.json"));
            Check(ReleaseHistory.Load(directory, "1.1.3").ReadError == "升级日志暂时无法读取", "缺失日志不阻止版本阅读");
        }
        finally { Directory.Delete(directory, true); }
        return Task.CompletedTask;
    }

    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }
}
