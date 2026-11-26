using Kage.Workspace;
using System.Diagnostics;
using System.Text.Json.Nodes;

internal static class NotesChecks
{
    private static readonly DisplayArea[] Displays = [new(0, 0, 1000, 800)];

    internal static async Task NewerWorkspaceFormat()
    {
        using var fixture = new Fixture();
        var workspace = await OpenWorkspace(fixture);
        Require((await workspace.SetNotificationsAsync(false)).Succeeded, "准备有效的旧状态备份");
        var path = Directory.EnumerateFiles(fixture.Home, "workspace.json", SearchOption.AllDirectories).Single();
        const string newer = "{\"Version\":42,\"FutureField\":true}";
        File.WriteAllText(path, newer);
        workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        var result = await workspace.InitializeAsync(Displays);
        Require(result.Outcome == Outcome.RecoveryRequired && result.Message.Contains("请更新程序"), result.Message);
        Require(!(await workspace.RestoreBackupAsync()).Succeeded && !(await workspace.SetNotificationsAsync(true)).Succeeded
            && File.ReadAllText(path) == newer, "较新状态保留，禁止旧备份覆盖");
    }

    internal static async Task MigrateArea()
    {
        using var fixture = new Fixture();
        var workspace = await OpenWorkspace(fixture);
        Require((await workspace.CreateFolderAsync("工作材料")).Succeeded, "建立 Folder");
        var opened = await workspace.OpenNotesAsync();
        Require(opened.Succeeded, opened.Message);
        var first = workspace.Notes!.SelectedId;
        var bytes = new byte[] { 7, 31, 103, 0 };
        var image = await workspace.StageNoteImageAsync(bytes, new(NoteImageFormat.Gif, 2, 2, 2));
        var saved = await workspace.SaveNoteAsync(first, "正文", "标题", [new(0, image)]);
        Require(saved.Succeeded, $"保存图文：{saved.Message}");
        Require((await workspace.CreateNoteAsync()).Succeeded, "建立待删除条目");
        var deleted = workspace.Notes.SelectedId;
        Require((await workspace.RecycleNoteAsync(deleted)).Succeeded && (await workspace.PurgeNotesAsync([deleted])).Succeeded, "永久删除");
        var target = Directory.CreateDirectory(Path.Combine(fixture.Home, "new-root")).FullName;
        File.WriteAllText(Path.Combine(target, "便签数据"), "个人文件");
        using var cancellation = new CancellationTokenSource();
        var cancelled = await workspace.MigrateRootAsync(target, new ObserveMigration(update =>
        {
            if (update.Completed == update.Total) cancellation.Cancel();
        }), cancellation.Token);
        Require(cancelled.Outcome == Outcome.Cancelled && workspace.Snapshot.Root == fixture.Content
            && Directory.Exists(opened.ActualPath!) && Directory.GetFileSystemEntries(target).Length == 1, cancelled.Message);
        var result = await workspace.MigrateRootAsync(target);
        Require(result.Succeeded && workspace.Snapshot.Root == target, result.Message);
        Require(!Directory.Exists(opened.ActualPath!) && File.ReadAllText(Path.Combine(target, "便签数据")) == "个人文件", "旧数据清理且个人文件完整");
        Require(workspace.Notes.SelectedId == first && (await workspace.ReadNoteImageAsync(image)).SequenceEqual(bytes), "同次运行图文仍可读");
        workspace = await OpenWorkspace(fixture);
        Require((await workspace.OpenNotesAsync()).Succeeded && workspace.Notes!.Items.Single() is { Body: "正文", Title: "标题" }
            && workspace.Notes.SelectedId == first && workspace.Notes.Recycled.Count == 0, "重启保持身份、正文和永久删除");
    }

    internal static async Task InterruptedMigration()
    {
        foreach (var stage in new[] { "配置提交前", "配置提交后" })
        {
            using var fixture = new Fixture();
            var workspace = await OpenWorkspace(fixture);
            var opened = await workspace.OpenNotesAsync();
            var id = workspace.Notes!.SelectedId;
            Require((await workspace.SaveNoteAsync(id, "进程退出后仍保留")).Succeeded, "准备原便签");
            var oldIndex = Path.Combine(opened.ActualPath!, "notes.json");
            var original = File.ReadAllBytes(oldIndex);
            await RunChild(73, "--interrupt-migration", fixture.Home, stage);
            workspace = new DesktopWorkspace(fixture.Store, new TestStartup(), new FixtureShell(fixture.Home));
            var loaded = await workspace.InitializeAsync(Displays);
            var target = Path.Combine(fixture.Home, "新根");
            if (stage == "配置提交前")
            {
                Require(loaded.Outcome == Outcome.RecoveryRequired && workspace.Snapshot.Root == fixture.Content, "未提交时停在原根");
                Require((await workspace.OpenNotesAsync()).Succeeded && !(await workspace.SaveNoteAsync(id, "禁止覆盖")).Succeeded, "中断后可读旧便签但不可写");
                var offline = target + "暂不可用";
                Directory.Move(target, offline);
                Require((await workspace.RecoverRootMigrationAsync()).Outcome == Outcome.RecoveryRequired && Directory.Exists(opened.ActualPath!),
                    "目标不可用时保留原数据和日志");
                Directory.Move(offline, target);
                var restored = await workspace.RecoverRootMigrationAsync();
                Require(restored.Succeeded && !Directory.EnumerateFileSystemEntries(target).Any(), restored.Message);
            }
            else
            {
                Require(loaded.Succeeded && workspace.Snapshot.Root == target && workspace.Snapshot.Notices.Any(line => line.Contains("旧便签副本")),
                    "已提交时使用新根并提示旧副本残留");
                Require((await workspace.OpenNotesAsync()).Succeeded && (await workspace.SaveNoteAsync(id, "新根保存成功")).Succeeded
                    && File.ReadAllBytes(oldIndex).SequenceEqual(original), "新根独立可写且未改旧索引");
            }
            Require(workspace.Notes!.SelectedId == id && workspace.Snapshot.RootMigration == null, "保持原身份并清除未提交日志");
        }
    }

    internal static async Task IsolatedDamage()
    {
        using var fixture = new Fixture();
        var workspace = await OpenWorkspace(fixture);
        var opened = await workspace.OpenNotesAsync();
        var first = workspace.Notes!.SelectedId;
        Require((await workspace.CreateNoteAsync()).Succeeded, "创建可独立隔离的条目");
        var file = Path.Combine(opened.ActualPath!, "notes.json");
        var document = JsonNode.Parse(File.ReadAllText(file))!;
        document["Items"]![1]!["Body"] = new JsonObject { ["原损坏内容"] = 567 };
        var damaged = document["Items"]![1]!.ToJsonString();
        File.WriteAllText(file, document.ToJsonString());
        workspace = await OpenWorkspace(fixture);
        Require((await workspace.OpenNotesAsync()).Succeeded && workspace.Notes is { Notice: not null } notes
            && notes.Items.Single().Id == first, "身份可核对时隔离单条损坏记录");
        Require((await workspace.SaveNoteAsync(first, "正常条目仍可保存")).Succeeded && File.ReadAllText(file).Contains(damaged), "保存正常内容仍保留损坏原件");
        Require(!(await workspace.CleanNoteResourcesAsync([])).Succeeded, "停清理归属未确认的引用");
        var target = Path.Combine(fixture.Home, "迁移隔离项");
        var migrated = await workspace.MigrateRootAsync(target);
        Require(migrated.Succeeded && migrated.Message.Contains("隔离")
            && File.ReadAllText(Path.Combine(target, "便签数据", "notes.json")).Contains(damaged), migrated.Message);
        Require((await workspace.CreateNoteAsync()).Succeeded, "原索引保留另一条正常便签");
        var other = workspace.Notes!.SelectedId;
        file = Path.Combine(target, "便签数据", "notes.json");
        document = JsonNode.Parse(File.ReadAllText(file))!;
        document["Items"]![0]!["Title"] = null;
        File.WriteAllText(file, document.ToJsonString());
        workspace = await OpenWorkspace(fixture);
        Require((await workspace.OpenNotesAsync()).Succeeded && workspace.Notes!.DamagedDefaultId == first
            && !(await workspace.SaveNoteAsync(first, "禁止覆盖默认原件")).Succeeded
            && (await workspace.SaveNoteAsync(other, "默认损坏时仍能编辑正常便签")).Succeeded, "默认条目损坏时仍保留唯一身份及其余条目");
    }

    internal static async Task FormatProtection()
    {
        using var fixture = new Fixture();
        var workspace = await OpenWorkspace(fixture);
        var opened = await workspace.OpenNotesAsync();
        var path = opened.ActualPath!;
        var first = workspace.Notes!.SelectedId;
        Require((await workspace.SaveNoteAsync(first, "升级前完整索引")).Succeeded, "普通保存沿用旧格式");
        Require(!Directory.EnumerateDirectories(path).Any(), "普通写入不产生升级副本");
        var original = File.ReadAllBytes(Path.Combine(path, "notes.json"));
        var image = await workspace.StageNoteImageAsync(Enumerable.Repeat((byte)87, 20_000).ToArray(), new(NoteImageFormat.Png, 2, 2, 1));
        Require((await workspace.SaveNoteAsync(first, "升级后的正文", images: [new(0, image)])).Succeeded, "首次图片需要结构转换");
        var backup = Directory.EnumerateDirectories(path).Single();
        Require(File.ReadAllBytes(Path.Combine(backup, "notes.json")).SequenceEqual(original) && Directory.GetFiles(backup).Length == 2,
            "保护副本包含原索引及原图数据");
        var before = await workspace.ReadNoteCapacityAsync([]);
        Require(before.Other >= 20_000 && (await workspace.CleanNoteResourcesAsync([])).Succeeded && Directory.Exists(backup), "同次运行不可退休保护副本");
        var imageFile = Directory.EnumerateFiles(path).Single(file => file.EndsWith(image.Digest, StringComparison.Ordinal));
        File.Delete(imageFile);
        await RunChild(0, "--verify-note-format", fixture.Home);
        Require(Directory.Exists(backup), "现用原图缺失时新进程仍保留完整保护副本");
        File.Copy(Path.Combine(backup, Path.GetFileName(imageFile)), imageFile);
        await RunChild(0, "--verify-note-format", fixture.Home);
        Require(!Directory.Exists(backup) && (await workspace.ReadNoteCapacityAsync([])).Total < before.Total,
            "新进程读写核对后真实容量下降");
    }

    private sealed class ObserveMigration(Action<RootMigrationProgress> action) : IProgress<RootMigrationProgress>
    {
        public void Report(RootMigrationProgress value) => action(value);
    }

    internal static async Task MigrationSourceChanged()
    {
        using var fixture = new Fixture();
        var workspace = await OpenWorkspace(fixture);
        var opened = await workspace.OpenNotesAsync();
        var source = Path.Combine(opened.ActualPath!, "notes.json");
        var target = Path.Combine(fixture.Home, "源变化目标");
        var migrated = await workspace.MigrateRootAsync(target, new ObserveMigration(update =>
        {
            if (update.Completed != update.Total) return;
            var index = JsonNode.Parse(File.ReadAllText(source))!;
            index["Items"]![0]!["Body"] = "源文件已有外部修改";
            File.WriteAllText(source, index.ToJsonString());
        }));
        Require(migrated.Outcome == Outcome.Failed && workspace.Snapshot.RootMigration == null
            && workspace.Snapshot.Root == fixture.Content && migrated.Message.Contains("暂存保留"), migrated.Message);
        workspace = await OpenWorkspace(fixture);
        Require((await workspace.OpenNotesAsync()).Succeeded && workspace.Notes!.Items.Single().Body == "源文件已有外部修改",
            "新根没有启用，重启读回外部修改后的来源");
    }

    internal static async Task<int> VerifyFormatChild(string home)
    {
        var workspace = new DesktopWorkspace(new JsonWorkspaceStore(Path.Combine(home, "状态")), new TestStartup());
        Require((await workspace.InitializeAsync(Displays)).Succeeded, "新进程读取工作区");
        Require((await workspace.OpenNotesAsync()).Succeeded && workspace.Notes!.Items.Single().Body == "升级后的正文", "新进程读取升级版正文");
        return 0;
    }

    private static async Task RunChild(int expectedExit, params string[] arguments)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true };
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath!).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(NotesChecks).Assembly.Location);
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var child = Process.Start(start)!;
        var output = child.StandardOutput.ReadToEndAsync();
        var errors = child.StandardError.ReadToEndAsync();
        try { await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30)); }
        catch { child.Kill(true); await child.WaitForExitAsync(); throw; }
        Require(child.ExitCode == expectedExit, $"隔离进程 {string.Join(' ', arguments)}：{child.ExitCode}。{await output}{await errors}");
    }

    internal static async Task InitializeOnce()
    {
        using var fixture = new Fixture();
        var workspace = await OpenWorkspace(fixture);
        Require((await workspace.CreateFolderAsync("便签数据")).Succeeded, "创建同名 Folder");
        var folder = workspace.Snapshot.Folders.Single();
        var personalFile = Path.Combine(folder.ActualPath, "个人文件.txt");
        File.WriteAllText(personalFile, "个人内容");
        Require((await workspace.OpenNotesAsync()).Succeeded, "首次建立便签区");
        var notes = workspace.Notes!;
        Require(notes.Items.Single() is { Title: "默认便签", Body: "" } && notes.Items[0].Id == notes.SelectedId,
            "唯一空白默认便签被选中");
        Require(workspace.Snapshot.Folders.Single().Folder == folder.Folder && File.ReadAllText(personalFile) == "个人内容",
            "不接管或修改已有 Folder");
        Require((await workspace.OpenNotesAsync()).Succeeded && workspace.Notes!.SelectedId == notes.SelectedId, "重复打开身份保持");
        workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        Require((await workspace.InitializeAsync(Displays, enableNotesLayout: true)).Succeeded
            && workspace.Snapshot.NotesConfigured && workspace.Snapshot.NotesLayout == null
            && fixture.Store.Read().State.NotesLayout == null, "尚未保存便签布局时重启先保留 Folder 布局优先级");
        Require((await workspace.OpenNotesAsync()).Succeeded && workspace.Notes!.SelectedId == notes.SelectedId, "重启保持默认身份");
    }

    internal static async Task SaveAndRestart()
    {
        using var fixture = new Fixture();
        var workspace = await OpenWorkspace(fixture);
        var opened = await workspace.OpenNotesAsync();
        Require(opened.Succeeded, opened.Message);
        var first = workspace.Notes!.SelectedId;
        Require((await workspace.SaveNoteAsync(first, "第一行\r\n第二行", "默认已改名")).Succeeded, "保存默认条目");
        Require((await workspace.CreateNoteAsync()).Succeeded, "新建普通便签");
        var second = workspace.Notes!.SelectedId;
        Require((await workspace.CreateNoteAsync()).Succeeded, "允许重复名称");
        var third = workspace.Notes!.SelectedId;
        Require(workspace.Notes.Items.Select(item => item.Id).SequenceEqual([first, second, third])
            && workspace.Notes.Items.Skip(1).All(item => item.Title == "新便签"), "创建顺序及重名均保留");
        Require(!(await workspace.SaveNoteAsync(third, "草稿", "  ")).Succeeded, "空白标题不可提交");
        var file = Path.Combine(opened.ActualPath!, "notes.json");
        var previous = File.ReadAllBytes(file);
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Require(!(await workspace.SaveNoteAsync(third, "草稿", "待改名")).Succeeded, "真实原子替换被占用阻断");
            Require(!(await workspace.SelectNoteAsync(first)).Succeeded && !(await workspace.CreateNoteAsync()).Succeeded,
                "失败的选择或新建均不可发布");
            Require(workspace.Notes.SelectedId == third && workspace.Notes.Items.Last() is { Title: "新便签", Body: "" }
                && File.ReadAllBytes(file).SequenceEqual(previous), "失败保留上次完整内容和当前选择");
        }
        // 中断写入留下的临时文件不可作为已提交版本读取。
        File.WriteAllText(file + ".tmp-interrupted", "{\"Body\":");
        workspace = await OpenWorkspace(fixture);
        Require((await workspace.OpenNotesAsync()).Succeeded && workspace.Notes!.SelectedId == third
            && workspace.Notes.Items.Last().Body == "", "重启仅恢复上次完整提交");
        Require((await workspace.SaveNoteAsync(third, "草稿", "待改名")).Succeeded, "解除占用后可重试");
        Require((await workspace.SelectNoteAsync(second)).Succeeded, "保存当前便签选择");
        Require((await workspace.CreateFolderAsync("独立内容")).Succeeded, "创建独立 Folder");
        var folder = workspace.Snapshot.Folders.Single();
        var incoming = Path.Combine(fixture.Home, "不能混入便签.txt");
        File.WriteAllText(incoming, "个人文件");
        var moved = await workspace.MoveAsync([opened.ActualPath!, file], MoveTarget.Folder(folder.Folder.Id));
        Require(moved.Items.All(item => item.Outcome == Outcome.Failed) && File.Exists(file), "内容操作不能移出便签区域或内部文件");
        moved = await workspace.MoveAsync([incoming], MoveTarget.Directory(opened.ActualPath!));
        Require(moved.Items.Single().Outcome == Outcome.Failed && File.Exists(incoming), "内容操作不能向便签区域写入");
        Require((await workspace.DeleteFolderAsync(folder.Folder.Id, FolderDeleteChoice.Recycle)).Succeeded, "移除 Folder");
        workspace = await OpenWorkspace(fixture);
        Require((await workspace.OpenNotesAsync()).Succeeded, "再次打开");
        Require(workspace.Notes!.SelectedId == second && workspace.Notes.Items[0].Body == "第一行\r\n第二行"
            && workspace.Notes.Items[2] is { Title: "待改名", Body: "草稿" }, "重启恢复内容及选中项，Folder 删除无影响");
        Require((await workspace.SaveNoteAsync(first, "")).Succeeded
            && workspace.Notes.Items[0] == new DesktopNote(first, "默认已改名", ""), "默认便签可以清空正文，仍在首项");
    }

    internal static async Task RecycleAndPurge()
    {
        using var fixture = new Fixture();
        var workspace = await OpenWorkspace(fixture);
        var opened = await workspace.OpenNotesAsync();
        Require(opened.Succeeded, opened.Message);
        var first = workspace.Notes!.SelectedId;
        Require(!(await workspace.RecycleNoteAsync(first)).Succeeded, "默认便签不能删除");
        Require((await workspace.CreateNoteAsync()).Succeeded, "创建普通便签");
        var item = workspace.Notes!.Items.Last() with { Title = "保留标题", Body = "保留正文" };
        Require((await workspace.SaveNoteAsync(item.Id, item.Body, item.Title)).Succeeded, "提交完整内容");
        var index = Path.Combine(opened.ActualPath!, "notes.json");
        var oldActive = File.ReadAllBytes(index);
        Require((await workspace.RecycleNoteAsync(item.Id)).Succeeded
            && workspace.Notes!.SelectedId == first && workspace.Notes.Recycled.Single() == item, "删除当前项转默认，回收站保留正文和标题");
        workspace = await OpenWorkspace(fixture);
        Require((await workspace.OpenNotesAsync()).Succeeded && workspace.Notes!.Recycled.Single() == item, "回收站跨重启");
        Require((await workspace.RestoreNoteAsync(item.Id)).Succeeded && workspace.Notes!.Items.Last() == item, "整条恢复");
        Require((await workspace.RecycleNoteAsync(item.Id)).Succeeded, "再次回收");
        var oldRecycled = File.ReadAllBytes(index);
        using (File.OpenRead(index))
        {
            var committed = await workspace.PurgeNotesAsync([item.Id]);
            Require(committed.Succeeded && committed.Message.Contains("残留") && workspace.Notes!.Recycled.Count == 0,
                "删除决定先于索引替换，原索引占用时逻辑删除生效但明确报告残留");
        }
        Require((await workspace.CleanNoteResourcesAsync([])).Succeeded, "解除占用后可清理旧索引");
        foreach (var oldIndex in new[] { oldActive, oldRecycled })
        {
            File.WriteAllBytes(index, oldIndex);
            workspace = await OpenWorkspace(fixture);
            Require((await workspace.OpenNotesAsync()).Succeeded && workspace.Notes!.Items.Single().Id == first
                && workspace.Notes.Recycled.Count == 0 && !(await workspace.RestoreNoteAsync(item.Id)).Succeeded, "旧正文索引不能复活已永久删除的便签");
        }
        Require((await workspace.CreateNoteAsync()).Succeeded, "创建另一条普通便签");
        var next = workspace.Notes!.SelectedId;
        Require((await workspace.RecycleNoteAsync(next)).Succeeded, "回收后可重试永久删除");
        using (File.OpenRead(Path.Combine(opened.ActualPath!, "deleted-notes.json")))
            Require(!(await workspace.PurgeNotesAsync([next])).Succeeded && workspace.Notes.Recycled.Single().Id == next,
                "删除决定无法提交时，原回收站保持可恢复");
        Require((await workspace.CreateNoteAsync()).Succeeded, "回收期间另建较新的便签");
        var newest = workspace.Notes.SelectedId;
        Require((await workspace.RestoreNoteAsync(next)).Succeeded
            && workspace.Notes.Items.Select(note => note.Id).SequenceEqual([first, next, newest]),
            "删除决定失败后仍可恢复，并回到原创建顺序");
    }

    internal static async Task ResourceCleanup()
    {
        using var fixture = new Fixture();
        var workspace = await OpenWorkspace(fixture);
        var opened = await workspace.OpenNotesAsync();
        Require(opened.Succeeded, opened.Message);
        var area = opened.ActualPath!;
        var first = workspace.Notes!.SelectedId;
        var shared = await Stage(1);
        var inHistory = await Stage(2);
        var exclusive = await Stage(3);
        var pending = await Stage(4);
        Require((await workspace.SaveNoteAsync(first, "", images: [new(0, shared), new(0, inHistory)])).Succeeded
            && (await workspace.SaveNoteAsync(first, "", images: [new(0, shared)])).Succeeded, "正常正文及移除后历史样本");
        Require((await workspace.CreateNoteAsync()).Succeeded, "创建回收站样本");
        var second = workspace.Notes!.SelectedId;
        Require((await workspace.SaveNoteAsync(second, new string('文', 1400), images: [new(0, shared), new(0, exclusive)])).Succeeded
            && (await workspace.RecycleNoteAsync(second)).Succeeded, "共享及专属原图进入回收站");
        await workspace.ReleaseStagedNoteImagesAsync([shared, inHistory, exclusive]);
        var before = await workspace.ReadNoteCapacityAsync([inHistory]);
        Require(before.Recycled > 65_536 && before.History >= 65_536 && before.Other >= 65_536
            && before.Total == before.Active + before.Recycled + before.History + before.Other, "容量分类按文件实际分配且共享图片只归入正常便签");
        Require((await workspace.CleanNoteResourcesAsync([inHistory])).Succeeded, "全部在保护范围时清理无损");
        var file = Directory.EnumerateFiles(area).Single(path => path.EndsWith(exclusive.Digest, StringComparison.Ordinal));
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        {
            Require((await workspace.PurgeNotesAsync([second])).Succeeded && workspace.Notes!.Recycled.Count == 0, "逻辑删除成功");
            var locked = await workspace.ReadNoteCapacityAsync([inHistory]);
            Require(!(await workspace.CleanNoteResourcesAsync([inHistory])).Succeeded
                && File.Exists(file) && (await workspace.ReadNoteCapacityAsync([inHistory])).Total == locked.Total,
                "物理文件被占用时失败可重试，实际总量不提前下降");
        }
        var foreign = Path.Combine(area, "身份待核对.txt");
        File.WriteAllText(foreign, "个人数据");
        Require(!(await workspace.CleanNoteResourcesAsync([inHistory])).Succeeded && File.Exists(file)
            && File.ReadAllText(foreign) == "个人数据", "归属不明时暂停并保留原件");
        File.Delete(foreign);
        var retained = await workspace.ReadNoteCapacityAsync([inHistory]);
        Require((await workspace.CleanNoteResourcesAsync([inHistory])).Succeeded && !File.Exists(file)
            && (await workspace.ReadNoteCapacityAsync([inHistory])).Total <= retained.Total - 65_536, "清理后占用真实下降");
        foreach (var image in new[] { shared, inHistory, pending })
            Require((await workspace.ReadNoteImageAsync(image)).Length == image.Size, "共享图、撤销及未提交租用的资源仍可读取");
        await workspace.ReleaseStagedNoteImagesAsync([pending]);
        Require((await workspace.CleanNoteResourcesAsync([])).Succeeded
            && !Directory.EnumerateFiles(area).Any(path => path.EndsWith(pending.Digest) || path.EndsWith(inHistory.Digest)),
            "会话放弃资源后可以清理");

        Task<NoteImage> Stage(byte value) => workspace.StageNoteImageAsync(Enumerable.Repeat(value, 65_536).ToArray(),
            new(NoteImageFormat.Png, 1, 1, 1));
    }

    internal static async Task RepairAndExport()
    {
        using var fixture = new Fixture();
        var workspace = await OpenWorkspace(fixture);
        var opened = await workspace.OpenNotesAsync();
        Require(opened.Succeeded, opened.Message);
        var bytes = new byte[] { 10, 12, 39 };
        var image = await workspace.StageNoteImageAsync(bytes, new(NoteImageFormat.Ico, 16, 16, 1));
        var first = workspace.Notes!.SelectedId;
        var twoPlaces = new[] { new NoteImagePlacement(0, image), new(1, image) };
        Require((await workspace.SaveNoteAsync(first, "字", images: twoPlaces)).Succeeded, "两处共享图片");
        await workspace.ReleaseStagedNoteImagesAsync([image]);
        var area = opened.ActualPath!;
        var oldFile = Directory.EnumerateFiles(area).Single(path => path.EndsWith(image.Digest, StringComparison.Ordinal));
        File.WriteAllBytes(oldFile, [1, 2, 3]);
        Require((await workspace.SaveNoteAsync(first, "字可继续编辑")).Succeeded, "损坏原图仍保留两处引用且文字可编辑");
        var repaired = await workspace.StageNoteImageAsync(bytes, image.Info, independent: true);
        Require((await workspace.SaveNoteAsync(first, "字", images: [new(0, repaired), twoPlaces[1]])).Succeeded
            && File.ReadAllBytes(oldFile).SequenceEqual(new byte[] { 1, 2, 3 }), "以同样的原字节只修复当前一处，其他引用和文件不变");
        var export = Path.Combine(fixture.Home, "原格式.ico");
        Require((await workspace.ExportNoteImageAsync(repaired, export)).Succeeded && File.ReadAllBytes(export).SequenceEqual(bytes),
            "另存逐字节保留原文件");
        Require(!(await workspace.ExportNoteImageAsync(image, export)).Succeeded && File.ReadAllBytes(export).SequenceEqual(bytes)
            && !(await workspace.ExportNoteImageAsync(repaired, oldFile)).Succeeded, "坏图或内部目录另存失败时保留原记录、原文件与目的文件");
        Require(!(await workspace.SaveNoteAsync(first, "字", images: twoPlaces)).Succeeded, "普通新增引用仍须校验真实文件");
        Require((await workspace.SaveNoteAsync(first, "字", images: twoPlaces, historyImages: [image])).Succeeded, "撤销修复可恢复原占位");
        var index = Path.Combine(area, "notes.json");
        File.WriteAllText(index, File.ReadAllText(index).Replace("\"Size\":3", "\"Size\":0", StringComparison.Ordinal));
        workspace = await OpenWorkspace(fixture);
        Require((await workspace.OpenNotesAsync()).Succeeded && workspace.Notes!.Items[0].ImagePlacements!.All(entry => entry.Image.Size == 0),
            "缺少原大小记录的占位仍可加载");
        var added = await workspace.StageNoteImageAsync(new byte[] { 4 }, image.Info, independent: true);
        var originalPlacements = workspace.Notes!.Items[0].ImagePlacements!;
        var rejected = await workspace.SaveNoteAsync(first, "字", images: [.. originalPlacements, new(1, added)]);
        Require(!rejected.Succeeded && rejected.Message.Contains("大小未知") && (await workspace.SaveNoteAsync(first, "字仍可编辑")).Succeeded,
            "未知大小阻止增加图片，文字仍可编辑");
        Require((await workspace.SaveNoteAsync(first, "字", images: [new(0, added), originalPlacements[1]])).Succeeded,
            "用未知项的单图上界验证容量后仍能逐个修复");
    }

    internal static async Task SaveImageAndRestart()
    {
        using var fixture = new Fixture();
        var workspace = await OpenWorkspace(fixture);
        var opened = await workspace.OpenNotesAsync();
        Require(opened.Succeeded, opened.Message);
        var id = workspace.Notes!.SelectedId;
        Require((await workspace.SaveNoteAsync(id, "上\r\n下")).Succeeded, "建立上次完整版本");
        var original = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+X2ioAAAAASUVORK5CYII=");
        var image = await workspace.StageNoteImageAsync(original, new(NoteImageFormat.Png, 1, 1, 1));
        var placement = new NoteImagePlacement(3, image);
        Array.Clear(original);
        using (File.Open(Path.Combine(opened.ActualPath!, "notes.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Require(!(await workspace.SaveNoteAsync(id, "前\r\n后", images: [placement])).Succeeded, "正文提交失败");
            var reopened = await OpenWorkspace(fixture);
            Require((await reopened.OpenNotesAsync()).Succeeded && reopened.Notes!.Items[0] == new DesktopNote(id, "默认便签", "上\r\n下"),
                "中断重开只读到上次完整正文及其资源集合");
        }
        Require((await workspace.SaveNoteAsync(id, "前\r\n后", images: [placement])).Succeeded, "独立副本保留供重试");
        workspace = await OpenWorkspace(fixture);
        Require((await workspace.OpenNotesAsync()).Succeeded && workspace.Notes!.Items[0].ImagePlacements!.SequenceEqual([placement]),
            "重启保留图文顺序及引用");
        var restored = await workspace.ReadNoteImageAsync(image);
        Require(Convert.ToBase64String(restored) == "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+X2ioAAAAASUVORK5CYII=",
            "恢复完整独立原始数据");
    }

    internal static async Task ContentLimits()
    {
        using var fixture = new Fixture();
        var workspace = await OpenWorkspace(fixture);
        Require((await workspace.OpenNotesAsync()).Succeeded, "加载便签区");
        var id = workspace.Notes!.SelectedId;
        var text = new string('字', 99_998) + "\r\n👩‍💻";
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+X2ioAAAAASUVORK5CYII=");
        var small = await workspace.StageNoteImageAsync(png, new(NoteImageFormat.Png, 1, 1, 1));
        var exact = Enumerable.Repeat(new NoteImagePlacement(0, small), 100).ToArray();
        Require((await workspace.SaveNoteAsync(id, text, images: exact)).Succeeded, "100 个重复位置、10 万可见字符可同时提交");
        Require(!(await workspace.SaveNoteAsync(id, text, images: [.. exact, exact[0]])).Succeeded, "第 101 处被拒绝");
        Require(!(await workspace.SaveNoteAsync(id, text + "超", images: [])).Succeeded, "删除图不放宽文字上限");
        Require((await workspace.SaveNoteAsync(id, text[..^"👩‍💻".Length], images: exact)).Succeeded, "图片已满仍可删除文字");

        var fullSize = new byte[20 * 1024 * 1024];
        png.CopyTo(fullSize, 0);
        var large = await workspace.StageNoteImageAsync(fullSize, new(NoteImageFormat.Png, 1, 1, 1));
        try
        {
            await workspace.StageNoteImageAsync(new byte[fullSize.Length + 1], large.Info);
            throw new InvalidOperationException("超过 20 MiB 的图片被接受");
        }
        catch (IOException error) when (error.Message.Contains("20 MiB")) { }
        var ten = Enumerable.Repeat(new NoteImagePlacement(0, large), 10).ToArray();
        Require((await workspace.SaveNoteAsync(id, "", images: ten)).Succeeded, "20 MiB 原图重复十处恰好达到 200 MiB");
        Require(!(await workspace.SaveNoteAsync(id, "", images: [.. ten, exact[0]])).Succeeded, "已复用的文件仍按各处完整原始数据计费");
        Require((await workspace.SaveNoteAsync(id, "仍可写文字", images: ten)).Succeeded, "图片累计容量用满仍可增加正文文字");
        Require((await workspace.SaveNoteAsync(id, "仍可写文字", images: ten[1..])).Succeeded
            && (await workspace.ReadNoteImageAsync(large)).SequenceEqual(fullSize), "删除一处仍可完整读取其他位置的原图");
    }

    internal static async Task UnavailableArea()
    {
        using var fixture = new Fixture();
        var workspace = await OpenWorkspace(fixture);
        var opened = await workspace.OpenNotesAsync();
        Require(opened.Succeeded, opened.Message);
        Require((await workspace.EnableNotesLayoutAsync()).Succeeded && workspace.Snapshot.NotesLayout?.Panel != null,
            "建立带有效面板位置的便签布局");
        var config = Path.Combine(fixture.Home, "状态", "workspace.json");
        using (File.Open(config, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
            var movedDisplays = Displays.Select(display => display with { X = display.X + 3000 }).ToArray();
            Require(!(await workspace.InitializeAsync(movedDisplays, enableNotesLayout: true)).Succeeded
                && workspace.Snapshot.NotesConfigured && workspace.Snapshot.NotesLayout == null,
                "重启恢复位置保存失败且无法打开便签时，不能保留不可见的便签占位");
        }
        var area = opened.ActualPath!;
        var file = Path.Combine(area, "notes.json");
        File.WriteAllText(file, "{已损坏");
        workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
        Require((await workspace.InitializeAsync(Displays, enableNotesLayout: true)).Succeeded
            && workspace.Snapshot.NotesConfigured && workspace.Snapshot.NotesLayout == null,
            "重启遇到损坏便签时保留原登记，便签停用且不占用 Folder 空间");
        Require(!(await workspace.OpenNotesAsync()).Succeeded && workspace.Notes == null && File.ReadAllText(file) == "{已损坏",
            "损坏时保留原件");
        var reserved = Path.GetFileName(area);
        Directory.Move(area, area + "-lost");
        Require(!(await workspace.OpenNotesAsync()).Succeeded && !Directory.Exists(area), "丢失时不另建区域");
        Require((await workspace.CreateFolderAsync(reserved)).Outcome == Outcome.Conflict && !Directory.Exists(area), "缺失的便签目录仍保留归属");
        Require(!(await workspace.SelectRootAsync(Path.Combine(fixture.Home, "其他根"))).Succeeded, "保留旧根绑定");
        Directory.Move(fixture.Content, fixture.Content + "-offline");
        Require(!(await workspace.OpenNotesAsync()).Succeeded && !Directory.Exists(fixture.Content), "离线根或区域不重建");
    }

    internal static async Task InterruptedInitialization()
    {
        using var fixture = new Fixture();
        var workspace = await OpenWorkspace(fixture);
        var config = Path.Combine(fixture.Home, "状态", "workspace.json");
        workspace = await OpenWorkspace(fixture, new InterruptStore(fixture.Store, NotesAreaPhase.Prepared));
        Require(!(await workspace.OpenNotesAsync()).Succeeded && workspace.Notes == null, "暂存写完但登记失败不发布便签");
        var reservation = fixture.Store.Read().State.NotesArea!;
        var staged = Directory.EnumerateDirectories(fixture.Content).Single();
        Require(reservation.Phase == NotesAreaPhase.Reserved && File.Exists(Path.Combine(staged, "notes.json")), "首条内容已写入已登记的暂存目录");
        await RestoreDamagedConfig(reservation);

        workspace = await OpenWorkspace(fixture, new InterruptStore(fixture.Store, NotesAreaPhase.Ready));
        Require(!(await workspace.OpenNotesAsync()).Succeeded && workspace.Notes == null, "最终登记失败不发布便签");
        var intent = fixture.Store.Read().State.NotesArea!;
        Require(intent.Id == reservation.Id && intent.Phase == NotesAreaPhase.Prepared
            && !Directory.Exists(staged) && Directory.Exists(Path.Combine(fixture.Content, intent.DirectoryName)), "只提升原事务的暂存目录");
        await RestoreDamagedConfig(intent);
        var result = await workspace.OpenNotesAsync();
        Require(result.Succeeded && fixture.Store.Read().State.NotesArea == intent with { Phase = NotesAreaPhase.Ready }
            && workspace.Notes!.Items.Count == 1 && Directory.EnumerateDirectories(fixture.Content).Count() == 1,
            "重启完成同一份数据，只有一个默认条目和数据区域");

        async Task RestoreDamagedConfig(NotesArea expected)
        {
            File.WriteAllText(config, "{中断后损坏");
            workspace = new DesktopWorkspace(fixture.Store, new TestStartup());
            Require(!(await workspace.InitializeAsync(Displays)).Succeeded && (await workspace.RestoreBackupAsync()).Succeeded
                && fixture.Store.Read().State.NotesArea == expected, "主配置损坏后从备份找回同一事务");
        }
    }

    private static async Task<IDesktopWorkspace> OpenWorkspace(Fixture fixture, IWorkspaceStore? store = null)
    {
        IDesktopWorkspace workspace = new DesktopWorkspace(store ?? fixture.Store, new TestStartup(), new FixtureShell(fixture.Home));
        Require((await workspace.InitializeAsync(Displays)).Succeeded, "加载工作区");
        if (!Directory.Exists(fixture.Content))
        {
            var selected = await workspace.SelectRootAsync(fixture.Content);
            Require(selected.Succeeded, selected.Message);
        }
        return workspace;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class InterruptStore(IWorkspaceStore disk, NotesAreaPhase stopAt) : IWorkspaceStore
    {
        public StateRead Read() => disk.Read();
        public void Save(WorkspaceState state)
        {
            if (state.NotesArea?.Phase == stopAt) throw new IOException("模拟便签数据区域登记失败");
            disk.Save(state);
        }
        public void RestoreBackup() => disk.RestoreBackup();
    }

    private sealed class FixtureShell(string desktop) : IFolderShell
    {
        public string DesktopDirectory => desktop;
        public void CreateShortcut(string shortcutPath, string targetPath) => throw new NotSupportedException();
        public bool ShortcutTargets(string shortcutPath, string targetPath) => false;
        public string? ReadShortcutTarget(string shortcutPath, Guid folderId) => throw new NotSupportedException();
        public void RetargetShortcut(string shortcutPath, string previousPath, string targetPath, Guid folderId) => throw new NotSupportedException();
        public string? FindRecycledFolder(string contentPath, Guid folderId) => throw new NotSupportedException();
        public OperationResult Recycle(string contentPath, Guid folderId)
        {
            Directory.Move(contentPath, Path.Combine(desktop, folderId.ToString("N")));
            return new(Outcome.Success, "隔离 Folder 已移出。");
        }
    }
}
