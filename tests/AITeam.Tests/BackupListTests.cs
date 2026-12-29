using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;
using AITeam.ViewModels;

namespace AITeam.Tests;

/// <summary>Xem dung lượng bản sao lưu và đưa bớt vào Thùng rác.</summary>
public sealed class BackupListTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly AppPaths _paths;
    private readonly string _folder;
    private readonly Guid _project = Guid.NewGuid();

    public BackupListTests()
    {
        _paths = new AppPaths(_temp.Sub("dữ liệu"));
        _folder = _temp.Sub("Dự án");
    }

    public void Dispose() => _temp.Dispose();

    private Snapshot Backup(SnapshotService service, params (string Path, string Text)[] files)
    {
        foreach (var (path, text) in files)
        {
            var full = Path.Combine(_folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
        }
        Thread.Sleep(5);
        return service.Create(_project, Guid.NewGuid(), _folder, FolderScanner.Scan(_folder), true, CancellationToken.None);
    }

    private string Picture() => string.Join("\n", Directory.GetFiles(_paths.Root, "*", SearchOption.AllDirectories).Order());

    [Fact]
    public void Tinh_dung_phan_rieng_va_phan_chung()
    {
        var service = new SnapshotService(_paths, _dialogs.Recycle);
        Assert.Equal(0, service.Measure(_project).Total);
        var first = Backup(service, ("chung.txt", new string('c', 100)), ("a.txt", new string('1', 10)));
        var second = Backup(service, ("a.txt", new string('2', 20)), ("b.txt", new string('b', 7)));
        var third = Backup(service, ("a.txt", new string('3', 40)));

        var all = service.Measure(_project);
        Assert.Equal([third.RunId, second.RunId, first.RunId], all.Items.Select(i => i.RunId));
        Assert.Equal(177, all.Total);
        long Freed(params Snapshot[] chosen) => all.FreedBy(chosen.Select(c => c.RunId).ToHashSet());
        Assert.Equal((10, 20, 40), (Freed(first), Freed(second), Freed(third)));
        Assert.Equal(67, Freed(second, third)); // b.txt chỉ hai bản này giữ
        Assert.Equal(177, Freed(first, second, third));
    }

    [Fact]
    public void Bo_mot_ban_khong_lam_hong_ban_con_lai()
    {
        var service = new SnapshotService(_paths, _dialogs.Recycle);
        var first = Backup(service, ("chung.txt", "chung"), ("trong/a.txt", "một"));
        var second = Backup(service, ("trong/a.txt", "hai"));

        var discarded = new List<Guid>();
        service.Discard(_project, "Tên: có / ký tự lạ", new HashSet<Guid> { first.RunId }, discarded.Add);

        Assert.Equal([first.RunId], discarded);
        Assert.Equal(["ban-ke.json=", @"file\trong\a.txt=một"], _dialogs.Recycled); // tên file thật, không kèm file bản kia còn giữ
        Assert.Equal([second.RunId], service.Measure(_project).Items.Select(i => i.RunId));
        Assert.All(second.State.Files, f => Assert.True(File.Exists(_paths.Blob(_project, f.Hash!))));
        Assert.Equal("hai", File.ReadAllText(Path.Combine(_folder, "trong/a.txt"))); // thư mục dự án không bị đụng tới
    }

    [Fact]
    public void Thung_rac_tu_choi_thi_giu_nguyen_moi_thu()
    {
        var refuse = new SnapshotService(_paths, _ => { });
        var fail = new SnapshotService(_paths, _ => throw new ToolException("lỗi thử"));
        var backup = Backup(refuse, ("a.txt", "một"), ("trong/b.txt", "hai"));
        var before = Picture();
        foreach (var service in new[] { refuse, fail })
        {
            var error = Assert.Throws<ToolException>(() => service.Discard(_project, "x", new HashSet<Guid> { backup.RunId }, _ => Assert.Fail("chưa bỏ được mà đã báo")));
            Assert.NotEmpty(error.Message);
            Assert.Equal(before, Picture());
        }
        Assert.True(refuse.Load(_project, backup.RunId)!.HasContent);
    }

    [Fact]
    public Task Chon_trong_danh_sach_roi_bo() => Ui.Run(async () =>
    {
        var main = ProjectTests.CreateMain(_paths, _dialogs);
        main.Settings.LastMode = RunMode.Fast;
        await main.OpenFolderAsync(_folder);
        await main.RefreshToolsAsync();
        foreach (var text in new[] { "việc một", "việc hai" })
        {
            File.WriteAllText(Path.Combine(_folder, "riêng.txt"), text);
            main.Current!.Draft = text;
            await main.SendAsync();
        }
        var conversation = main.Current!;
        Assert.True(main.Runs.CanUndo(conversation));

        var list = main.CreateBackupList();
        await list.LoadAsync();
        var rows = Assert.Single(list.Groups).Rows;
        Assert.Equal((2, true, false), (rows.Count, rows[0].HasNote, rows[1].HasNote)); // bản mới nhất là bản nút Hoàn tác cần
        Assert.Equal(("", false), (list.Selection, list.DiscardCommand.CanExecute(null)));

        rows[0].IsSelected = true;
        Assert.StartsWith("Đã chọn 1 bản", list.Selection);
        _dialogs.Answers["Bỏ bản sao lưu"] = 1;
        list.DiscardCommand.Execute(null);
        Assert.Empty(_dialogs.Recycled); // bấm Hủy thì không bỏ gì

        _dialogs.Answers["Bỏ bản sao lưu"] = 0;
        list.DiscardCommand.Execute(null);
        for (var i = 0; i < 300 && list.Groups[0].Rows.Count != 1; i++) await Task.Delay(10);
        Assert.Single(list.Groups[0].Rows);
        Assert.NotEmpty(_dialogs.Recycled);
        Assert.False(main.Runs.CanUndo(conversation));
        Assert.Contains("không có bản sao lưu", main.UndoHint);
        Assert.False(new ProjectStore(_paths).LoadRuns(main.Projects[0].Model.Id)[^1].HasBackup); // mở lại ứng dụng vẫn nhớ
        main.Close();
    });

    [Theory]
    [InlineData(0, "0 KB")]
    [InlineData(10, "1 KB")]
    [InlineData(5 * 1024 * 1024, "5 MB")]
    [InlineData(3L * 1024 * 1024 * 1024, "3 GB")]
    public void Doi_ra_don_vi_de_doc(long bytes, string text) => Assert.Equal(text, BackupListViewModel.SizeText(bytes));
}

/// <summary>Bộ cài gọi ứng dụng để cài luôn công cụ AI.</summary>
public sealed class ToolSetupTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private (ToolSetupViewModel Setup, List<MockTool> Tools) Create(double delay, params MockScenario[] scenarios)
    {
        var tools = ToolFactory.Create(new AppPaths(_temp.Path), new AppSettings(), mock: true, TimeSpan.FromMilliseconds(delay)).Cast<MockTool>().ToList();
        for (var i = 0; i < tools.Count; i++) tools[i].Scenario = scenarios[i];
        return (new ToolSetupViewModel(tools, (_, _, _) => throw new InvalidOperationException("không được hỏi")), tools);
    }

    [Fact]
    public Task Chi_cai_cong_cu_con_thieu_hoac_hong() => Ui.Run(async () =>
    {
        var (setup, tools) = Create(1, MockScenario.NotInstalled, MockScenario.Normal, MockScenario.Broken);
        Assert.True(await setup.CheckAsync());
        await setup.RunAsync();
        Assert.True(setup is { AllReady: true, IsFinished: true, CanCancel: false });
        Assert.Equal(["Đã cài xong", "Đã có sẵn", "Đã cài xong"], setup.Items.Select(i => i.Status));
        Assert.Equal(MockScenario.LoggedOut, tools[0].Scenario);
    });

    [Fact]
    public Task Du_roi_thi_khong_can_cai() => Ui.Run(async () =>
    {
        var (setup, _) = Create(1, MockScenario.Normal, MockScenario.LoggedOut, MockScenario.Normal);
        Assert.False(await setup.CheckAsync());
    });

    [Theory]
    [InlineData(null, "claude,codex,antigravity")]
    [InlineData("--mock", "claude,codex,antigravity")]
    [InlineData("codex", "codex")]
    [InlineData("antigravity,Claude", "claude,antigravity")]
    [InlineData("lạ", "")]
    [InlineData("", "")]
    public void Chi_lay_cong_cu_da_chon_trong_bo_cai(string? ids, string expected)
    {
        var tools = ToolFactory.Create(new AppPaths(_temp.Path), new AppSettings(), mock: true);
        Assert.Equal(expected, string.Join(",", ToolSetupViewModel.Choose(tools, ids).Select(t => t.Id)));
    }

    [Fact]
    public void Ten_muc_trong_bo_cai_trung_voi_ma_cong_cu()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "cai-dat", "S-AITeamwork.iss"))) folder = folder.Parent;
        var script = File.ReadAllText(Path.Combine(folder.FullName, "cai-dat", "S-AITeamwork.iss"));
        foreach (var tool in ToolFactory.Create(new AppPaths(_temp.Path), new AppSettings(), mock: true))
        {
            Assert.Contains($"Name: \"{tool.Id}\"; Description", script);
            Assert.Contains($"WizardIsTaskSelected('{tool.Id}') then Result := Result + ',{tool.Id}'", script);
        }
    }

    [Fact]
    public Task Huy_thi_dung_va_bo_qua_phan_con_lai() => Ui.Run(async () =>
    {
        var (setup, _) = Create(30, MockScenario.NotInstalled, MockScenario.NotInstalled, MockScenario.Normal);
        await setup.CheckAsync();
        var running = setup.RunAsync();
        await Task.Delay(60);
        setup.Cancel();
        await running;
        Assert.Equal(["Đã hủy", "Chưa cài", "Đã có sẵn"], setup.Items.Select(i => i.Status));
        Assert.False(setup.AllReady);
        Assert.Contains("Cài tự động", setup.Note);
    });
}
