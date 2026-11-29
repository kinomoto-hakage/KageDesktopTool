using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Kage.Desktop;

// 关于页的随包读取边界：两个文件独立失败，不从版本号推断发行身份，也不联网补取。
internal sealed record ReleaseHistory(string RunningVersion, string BuildLabel, string? CurrentVersion,
    string? Notice, string? ReadError, IReadOnlyList<ReleaseEntry> Releases, ReleaseEntry? Unpublished,
    string? DefaultExpanded)
{
    internal const string RepositoryUrl = "https://github.com/kinomoto-hakage/KageDesktopTool";
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    internal static ReleaseHistory Load(string directory, string runningVersion)
    {
        var channel = ReadChannel(directory, runningVersion);
        var label = channel switch { "Official" => "正式构建", "Development" => "开发构建", _ => "构建信息不完整" };
        try
        {
            var document = JsonSerializer.Deserialize<HistoryDocument>(File.ReadAllText(Path.Combine(directory, "release-history.json")), JsonOptions);
            if (document?.SchemaVersion != 1 || document.Releases == null || document.Releases.Length == 0)
                throw new InvalidDataException("无有效正式历史。");
            IEnumerable<ReleaseEntry> entries = document.Releases;
            // 正式身份候选用于验证确切发行包。开发构建只读取已经公开的历史。
            if (channel == "Official" && document.Candidate is { } candidate && candidate.Version == runningVersion)
                entries = entries.Append(candidate);
            var releases = entries.Select(ValidateReleased).OrderByDescending(release => release.PublishedOn, StringComparer.Ordinal).ToArray();
            if (releases.Select(release => release.Version).Distinct(StringComparer.Ordinal).Count() != releases.Length)
                throw new InvalidDataException("版本重复。");
            ReleaseEntry? unpublished = null;
            var unpublishedPath = Path.Combine(directory, "unpublished-changes.json");
            if (channel == "Development" && File.Exists(unpublishedPath))
            {
                var changes = JsonSerializer.Deserialize<ChangesDocument>(File.ReadAllText(unpublishedPath), JsonOptions);
                if (changes?.SchemaVersion != 1 || changes.Changes == null) throw new InvalidDataException("未发布内容损坏。");
                unpublished = ValidateChanges(changes.Changes) with { Version = "未发布", PublishedOn = null, ReleaseUrl = null, DetailsUrl = null };
                if (!unpublished.HasContent) unpublished = null;
            }
            var current = channel == "Official" ? releases.FirstOrDefault(release => release.Version == runningVersion)?.Version : null;
            return new(runningVersion, label, current, channel == "Official" && current == null ? "当前版本的升级日志尚未收录" : null,
                null, releases, unpublished, unpublished?.Version ?? current ?? releases[0].Version);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or NotSupportedException or ArgumentException)
        {
            return new(runningVersion, label, null, null, "升级日志暂时无法读取", [], null, null);
        }
    }

    private static string? ReadChannel(string directory, string runningVersion)
    {
        try
        {
            var info = JsonSerializer.Deserialize<BuildInfo>(File.ReadAllText(Path.Combine(directory, "build-info.json")), JsonOptions);
            return info?.SchemaVersion == 1 && info.Version == runningVersion && info.Channel is "Official" or "Development"
                ? info.Channel : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return null; }
    }

    private static ReleaseEntry ValidateReleased(ReleaseEntry entry)
    {
        if (entry == null || !Version.TryParse(entry.Version, out var version) || version.ToString(3) != entry.Version
            || !DateOnly.TryParseExact(entry.PublishedOn, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            || entry.ReleaseUrl != RepositoryUrl + "/releases/tag/v" + entry.Version
            || entry.DetailsUrl != null && (!Uri.TryCreate(entry.DetailsUrl, UriKind.Absolute, out var details)
                || details.Scheme != "https" || !entry.DetailsUrl.StartsWith(RepositoryUrl + "/", StringComparison.Ordinal)))
            throw new InvalidDataException("正式版本或来源无效。");
        var validated = ValidateChanges(entry);
        if (!validated.HasContent) throw new InvalidDataException("正式版本没有内容。");
        return validated;
    }

    private static ReleaseEntry ValidateChanges(ReleaseEntry entry)
    {
        if (entry.Added == null || entry.Improved == null || entry.Fixed == null || entry.KnownIssues == null
            || entry.Added.Concat(entry.Improved).Concat(entry.Fixed).Concat(entry.KnownIssues).Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("日志分类内容无效。");
        return entry;
    }

    private sealed record BuildInfo(int SchemaVersion, string? Channel, string? Version);
    private sealed record HistoryDocument(int SchemaVersion, ReleaseEntry[]? Releases, ReleaseEntry? Candidate);
    private sealed record ChangesDocument(int SchemaVersion, ReleaseEntry? Changes);
}

internal sealed record ReleaseEntry
{
    public string Version { get; init; } = "";
    public string? PublishedOn { get; init; }
    public string? Summary { get; init; }
    public string? ReleaseUrl { get; init; }
    public string? DetailsUrl { get; init; }
    public string[] Added { get; init; } = [];
    public string[] Improved { get; init; } = [];
    public string[] Fixed { get; init; } = [];
    public string[] KnownIssues { get; init; } = [];
    internal bool HasContent => Added.Length + Improved.Length + Fixed.Length + KnownIssues.Length != 0;
}
