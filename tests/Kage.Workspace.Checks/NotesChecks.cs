using Kage.Workspace;

internal static class NotesChecks
{
    private static readonly DisplayArea[] Displays = [new(0, 0, 1000, 800)];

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
        workspace = await OpenWorkspace(fixture);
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
        var area = opened.ActualPath!;
        var file = Path.Combine(area, "notes.json");
        File.WriteAllText(file, "{已损坏");
        workspace = await OpenWorkspace(fixture);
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
