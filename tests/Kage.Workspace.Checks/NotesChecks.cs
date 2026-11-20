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
