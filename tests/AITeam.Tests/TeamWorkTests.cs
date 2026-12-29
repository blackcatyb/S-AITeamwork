using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;
using AITeam.ViewModels;

namespace AITeam.Tests;

/// <summary>Mọi phần chạy cùng lúc, và dừng hay làm lại từng phần.</summary>
public class TeamSchedulerTests
{
    private static TeamPart Part(string id) => new() { Id = id };

    /// <summary>Mỗi phần đứng chờ tới khi kiểm thử cho nó xong.</summary>
    private sealed class Table
    {
        private readonly Dictionary<string, TaskCompletionSource<StepState>> _work = [];
        public Dictionary<string, StepState> States { get; } = [];
        public List<string> Started { get; } = [];
        public TeamScheduler Scheduler { get; }
        public Task Running { get; }
        public CancellationTokenSource Stop { get; } = new();

        public Table(params TeamPart[] parts)
        {
            foreach (var part in parts) States[part.Id] = StepState.Waiting;
            Scheduler = new TeamScheduler(parts, States, async (part, cancel) =>
            {
                TaskCompletionSource<StepState> done = new();
                lock (_work) { _work[part.Id] = done; Started.Add(part.Id); }
                using var _ = cancel.Register(() => done.TrySetResult(StepState.Stopped));
                return await done.Task;
            }, (id, state) => { lock (_work) States[id] = state; });
            Running = Scheduler.RunAsync(Stop.Token);
        }

        public async Task WaitAsync(string id, StepState state)
        {
            for (var i = 0; i < 1000; i++)
            {
                lock (_work) if (States[id] == state && (state != StepState.Running || _work.ContainsKey(id))) return;
                await Task.Delay(5);
            }
            Assert.Fail($"{id} vẫn là {States[id]}, không thành {state}");
        }

        public async Task FinishAsync(string id, StepState state)
        {
            await WaitAsync(id, StepState.Running);
            TaskCompletionSource<StepState> done;
            lock (_work) { done = _work[id]; _work.Remove(id); }
            done.SetResult(state);
            await WaitAsync(id, state);
        }
    }

    [Fact]
    public async Task Moi_phan_chay_cung_luc()
    {
        string[] ids = ["a", "b", "c", "d", "e"];
        var t = new Table([.. ids.Select(Part)]);
        foreach (var id in ids) await t.WaitAsync(id, StepState.Running); // chưa phần nào xong mà cả năm đã chạy
        foreach (var id in ids) await t.FinishAsync(id, StepState.Done);
        await t.Running;
        Assert.False(t.Scheduler.Redo("a", () => { })); // đã kết thúc
    }

    [Fact]
    public async Task Phan_loi_lam_lai_duoc_khi_phan_khac_van_chay()
    {
        var t = new Table(Part("a"), Part("b"));
        await t.WaitAsync("b", StepState.Running);
        await t.FinishAsync("a", StepState.Failed);
        Assert.True(t.Scheduler.Redo("a", () => { }));
        await t.FinishAsync("a", StepState.Done);
        await t.WaitAsync("b", StepState.Running);
        await t.FinishAsync("b", StepState.Done);
        await t.Running;
        Assert.Equal("a", t.Started[^1]);
    }

    [Fact]
    public async Task Dung_rieng_mot_phan_va_dung_tat_ca()
    {
        var t = new Table(Part("a"), Part("b"), Part("c"));
        foreach (var id in new[] { "a", "b", "c" }) await t.WaitAsync(id, StepState.Running);
        t.Scheduler.Stop("a");
        await t.WaitAsync("a", StepState.Stopped);
        await t.FinishAsync("b", StepState.Done);
        t.Stop.Cancel();
        await t.Running;
        Assert.Equal((StepState.Stopped, StepState.Done, StepState.Stopped), (t.States["a"], t.States["b"], t.States["c"]));
    }
}

/// <summary>Bản sao riêng và việc chép file về dự án.</summary>
public sealed class ProjectWriterTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly RunRecord _record = new();
    private readonly string _project;
    private readonly ProjectWriter _writer;

    public ProjectWriterTests()
    {
        _project = _temp.Sub("dự án");
        Write("cu.txt", "cũ");
        Write("node_modules/x.js", "bỏ qua");
        Write(".git/config", "bỏ qua");
        var state = FolderScanner.Scan(_project);
        state = state with { Files = [.. state.Files.Select(f => f with { Hash = FolderScanner.Hash(Path.Combine(_project, f.Path)) })] };
        _writer = new ProjectWriter(_project, state, _record, () => { }, _dialogs.Recycle, _ => { });
    }

    public void Dispose()
    {
        _writer.Dispose();
        _temp.Dispose();
    }

    private void Write(string file, string text, string? root = null)
    {
        var path = Path.Combine(root ?? _project, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private string Read(string file) => File.ReadAllText(Path.Combine(_project, file));
    private PartWorkspace Copy(Func<string, bool>? wanted = null) => _writer.Copy(Path.Combine(_temp.Path, "bản sao"), wanted, default);
    private bool Apply(PartWorkspace copy, FileChange change, bool force = false) => _writer.Apply(copy.Folder, change, copy.StartHash(change.Path), "Claude", force);

    [Fact]
    public void Ban_sao_bo_qua_thu_muc_lon_va_biet_AI_doi_gi()
    {
        File.SetAttributes(Path.Combine(_project, "cu.txt"), FileAttributes.ReadOnly);
        var copy = Copy();
        Assert.Equal("cu.txt", Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(copy.Folder))));
        Assert.Empty(copy.Changes());
        Write("cu.txt", "mới", copy.Folder); // bản sao không bị chỉ đọc theo file gốc
        Write("a/b.txt", "thêm", copy.Folder);
        Assert.Equal(["a/b.txt=New", "cu.txt=Modified"], copy.Changes().Select(c => $"{c.Path}={c.Kind}"));
        foreach (var change in copy.Changes()) Assert.True(Apply(copy, change));
        Assert.Equal(("mới", "thêm"), (Read("cu.txt"), Read("a/b.txt")));
        Assert.Equal(["a"], _record.NewFolders);
        Assert.All(_record.Changes, c => Assert.Equal("Claude", c.By));
        Assert.Empty(Directory.GetFiles(_project, "*.tmp", SearchOption.AllDirectories));
        Write("a/b.txt", "làm tiếp", copy.Folder);
        var again = PartWorkspace.Open(copy.Folder)!; // mở lại phần làm dở, kể cả sau khi tắt ứng dụng
        Assert.True(again.IsContinued);
        Assert.Equal(["a/b.txt=New", "cu.txt=Modified"], again.Changes().Select(c => $"{c.Path}={c.Kind}"));
        Assert.Equal(copy.StartHash("cu.txt"), again.StartHash("cu.txt"));
        PartWorkspace.Delete(copy.Folder);
        Assert.False(Directory.Exists(copy.Folder));
        Assert.Null(PartWorkspace.Open(copy.Folder));
        Assert.Empty(Copy(_ => false).Changes()); // phần tạo ảnh không chép dự án
    }

    [Fact]
    public void Khong_ghi_de_file_nguoi_dung_vua_sua()
    {
        var copy = Copy();
        Write("cu.txt", "AI", copy.Folder);
        Write("moi.txt", "AI", copy.Folder);
        Write("cu.txt", "tôi sửa");
        Write("moi.txt", "tôi tạo");
        foreach (var change in copy.Changes()) Assert.False(Apply(copy, change));
        Assert.Equal(("tôi sửa", "tôi tạo", 0), (Read("cu.txt"), Read("moi.txt"), _record.Changes.Count));

        foreach (var change in copy.Changes()) Assert.True(Apply(copy, change, force: true));
        Assert.Equal(("AI", "AI"), (Read("cu.txt"), Read("moi.txt")));
        Assert.Equal(["cu.txt=tôi sửa", "moi.txt=tôi tạo"], _dialogs.Recycled.Order()); // bản của người dùng vẫn lấy lại được
    }

    [Fact]
    public void File_sua_truoc_khi_phan_sau_bat_dau_cung_phai_hoi()
    {
        Write("cu.txt", "tôi sửa sau khi sao lưu");
        var copy = Copy();
        Write("cu.txt", "AI", copy.Folder);
        Assert.False(Apply(copy, copy.Changes().Single())); // hoàn tác sẽ không trả lại được bản này, nên không tự đè
    }

    [Fact]
    public void Xoa_file_vao_thung_rac_va_tro_ve_nhu_cu_thi_khong_con_trong_so()
    {
        var copy = Copy();
        File.Delete(Path.Combine(copy.Folder, "cu.txt"));
        Write("moi.txt", "AI", copy.Folder);
        foreach (var change in copy.Changes()) Assert.True(Apply(copy, change));
        Assert.False(File.Exists(Path.Combine(_project, "cu.txt")));
        Assert.Equal(["cu.txt=cũ"], _dialogs.Recycled);
        Assert.Equal(["moi.txt=New", "cu.txt=Deleted"], _record.Changes.Select(c => $"{c.Path}={c.Kind}"));

        copy = Copy(); // làm lại: AI trả mọi thứ về như ban đầu
        File.Delete(Path.Combine(copy.Folder, "moi.txt"));
        Write("cu.txt", "cũ", copy.Folder);
        foreach (var change in copy.Changes()) Assert.True(Apply(copy, change));
        Assert.Empty(_record.Changes);
    }

    [Fact]
    public void Khong_chep_ra_ngoai_du_an()
    {
        var copy = Copy();
        Write("x.txt", "AI", copy.Folder);
        Assert.Throws<IOException>(() => _writer.Apply(copy.Folder, new FileChange("../x.txt", ChangeKind.New), null, "Claude", true));
    }

    [Theory]
    [InlineData("src/*", "src/a/b.js", true)]
    [InlineData("src", "src/a.js", true)]
    [InlineData("game.js", "GAME.js", true)]
    [InlineData("game.js", "game.js.map", false)]
    [InlineData("src/game.js", "src", false)]
    public void Dung_pham_vi(string pattern, string file, bool covers) => Assert.Equal(covers, FilePattern.Covers(pattern, file));

    [Fact]
    public void Hoi_khi_ban_sao_lon_hoac_o_dia_sap_day()
    {
        const long gb = 1024L * 1024 * 1024;
        Assert.Null(PartWorkspace.SpaceWarning(gb, 10 * gb));
        Assert.Contains("sẽ được dọn khi làm xong", PartWorkspace.SpaceWarning(gb + gb / 2, null));
        Assert.Contains("chỉ còn trống", PartWorkspace.SpaceWarning(gb / 2, gb));
    }

    [Fact]
    public void Ma_phan_do_AI_dat_khong_dua_ra_ngoai_thu_muc()
    {
        var paths = new AppPaths(_temp.Path);
        var run = Guid.NewGuid();
        foreach (var id in new[] { "../../x", "CON", "a/b", "" })
            Assert.Equal(paths.Team(run), Path.GetDirectoryName(paths.TeamPart(run, 0, id)));
        Assert.NotEqual(paths.TeamPart(run, 0, "a.b"), paths.TeamPart(run, 1, "ab"));
    }
}

/// <summary>Cả bước làm song song của chế độ Chia nhóm bằng công cụ giả lập, từ lúc bấm Bắt đầu làm.</summary>
public class TeamWorkTests
{
    internal static string[] States(TeamRunTests.Bench b) => [.. (b.Run.Info.Team?.Parts ?? []).Select(p => $"{p.Id}={p.State}")];
    internal static StepState State(TeamRunTests.Bench b, string id) => b.Run.Info.Team?.Part(id).State ?? StepState.Waiting;
    internal static StepViewModel Step(TeamRunTests.Bench b, string id) => b.Run.Steps.Single(s => s.Part?.Id == id);
    internal static string Sample(TeamRunTests.Bench b, string name) => Path.Combine(b.Folder, "mau-gia-lap", name);
    internal static string Copies(TeamRunTests.Bench b) => b.Paths.Team(b.Run.Info.RunId);

    /// <param name="index">Vị trí công cụ: 0 làm Luật chơi, 1 vẽ hình, 2 làm Giao diện.</param>
    internal static async Task StartAsync(TeamRunTests.Bench b, int index = 0, MockScenario scenario = MockScenario.Normal)
    {
        await b.SendAsync();
        b.Tool(index).Scenario = scenario;
        await b.ClickAsync(b.Team.StartCommand);
    }

    internal static async Task UntilAsync(Func<bool> ready, string what)
    {
        for (var i = 0; i < 2000 && !ready(); i++) await Task.Delay(5);
        Assert.True(ready(), what);
    }

    internal static Task IdleAsync(TeamRunTests.Bench b) => UntilAsync(() => !b.Main.Runs.IsBusy, "chưa dừng");

    [Fact]
    public Task Lam_xong_ba_phan_va_hoan_tac_mot_lan() => TeamRunTests.Test(async b =>
    {
        await StartAsync(b);
        Assert.Equal(["logic=Done", "ui=Done", "images=Done"], States(b));
        Assert.Equal(["Phân công", "Sao lưu", "Luật chơi và tính điểm", "Giao diện", "Hình các con vật", "Ghép sản phẩm", "Rà soát: tìm thấy 1 lỗi",
            "Sửa lỗi lần 1: Luật chơi và tính điểm", "Rà soát lại lần 1: không có lỗi"], b.Run.Steps.Select(s => s.Name));
        Assert.All(b.Run.Steps, s => Assert.Equal(StepState.Done, s.State));
        Assert.Equal((RunStatus.Done, "Đã hoàn thành"), (b.Run.Info.Status, b.Run.Title));
        Assert.Equal("3/3 phần đã xong. 7 file mới. Rà soát đạt sau 1 vòng sửa.", b.Run.Text);
        Assert.False(b.Run.CanContinue);
        Assert.False(b.Team.IsWaiting);
        Assert.Equal("mau-gia-lap/index.html", b.Run.Info.Product);
        Assert.False(Directory.Exists(Copies(b)));
        Assert.Equal("Claude", b.Current.Files.Single(f => f.Text.EndsWith("game.js")).By);
        Assert.Equal("ChatGPT", b.Current.Files.Single(f => f.Text.EndsWith("meo.png")).By);
        Assert.Contains("Đã xong 4/4 ảnh", Step(b, "images").Note);
        Assert.Contains("mau-gia-lap/game.js", Step(b, "logic").Part!.Text);
        Assert.NotEmpty(Step(b, "logic").Part!.Details);

        await b.Main.Runs.UndoAsync(b.Current);
        Assert.Equal("san-co.txt", Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(b.Folder))));
        Assert.True(b.Run.IsUndone);
        Assert.False(Step(b, "logic").Part!.CanRedo);
    });

    [Fact]
    public Task Mot_phan_loi_thi_lam_lai_rieng_phan_do() => TeamRunTests.Test(async b =>
    {
        await StartAsync(b, 2, MockScenario.MidRunError);
        Assert.Equal(["logic=Done", "ui=Failed", "images=Done"], States(b));
        Assert.False(File.Exists(Sample(b, "index.html"))); // phần dở dang không được chép
        Assert.True(Step(b, "ui").Part is { IsOpen: true, CanRedo: true, CanStop: false });
        Assert.Contains("giữa chừng", Step(b, "ui").Note);
        Assert.True(Directory.Exists(Copies(b)));
        Assert.Equal("chưa xong", b.Current.StatusText);
        var logic = File.ReadAllText(Sample(b, "game.js"));

        b.Tool(2).Scenario = MockScenario.Normal;
        await b.ClickAsync(Step(b, "ui").Part!.RedoCommand);
        Assert.Equal(["logic=Done", "ui=Done", "images=Done"], States(b));
        Assert.StartsWith(logic, File.ReadAllText(Sample(b, "game.js"))); // phần đã xong không bị làm lại, chỉ sửa theo rà soát
        Assert.Single(b.Current.Project.Runs);
        Assert.Single(b.Current.Messages.OfType<RunViewModel>());
        Assert.False(Directory.Exists(Copies(b)));

        await b.Main.Runs.UndoAsync(b.Current); // hai lượt vẫn là một lần hoàn tác
        Assert.Equal("san-co.txt", Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(b.Folder))));
    });

    [Fact]
    public Task Het_han_muc_thi_phan_khac_van_xong() => TeamRunTests.Test(async b =>
    {
        await StartAsync(b, 2, MockScenario.OutOfQuota);
        Assert.Equal(["logic=Done", "ui=Failed", "images=Done"], States(b));
        Assert.Contains("đã hết hạn mức. Hạn mức được đặt lại lúc", Step(b, "ui").Note);
        Assert.Contains("Bạn có thể chờ, hoặc giao cho AI khác làm tiếp", Step(b, "ui").Note);
        Assert.Equal("antigravity", b.Run.Info.Team!.Plan.Parts[1].Choice.ToolId); // không tự đổi AI
    });

    [Fact]
    public Task Dung_tat_ca_roi_mo_lai_ung_dung_va_lam_tiep() => TeamRunTests.Test(async b =>
    {
        await b.SendAsync();
        b.Tool(2).Scenario = MockScenario.TooLong;
        b.Team.StartCommand!.Execute(null);
        await UntilAsync(() => State(b, "logic") == StepState.Done, "phần Luật chơi chưa xong");
        b.Main.Runs.Stop();
        await IdleAsync(b);
        Assert.Equal((RunStatus.Stopped, StepState.Done, StepState.Stopped), (b.Run.Info.Status, State(b, "logic"), State(b, "ui")));
        Assert.True(File.Exists(Sample(b, "game.js")));

        await b.ReopenAsync();
        b.Tool(2).Scenario = MockScenario.Normal;
        await b.Main.RefreshToolsAsync();
        Assert.Equal("Làm tiếp các phần còn lại", b.Run.ContinueText);
        await b.ClickAsync(b.Run.ContinueCommand);
        Assert.True(b.Run.Info.Team!.IsAllDone);
        Assert.Single(b.Current.Project.Runs);
    });

    [Fact]
    public Task Dung_rieng_mot_phan_khi_dang_chay_roi_lam_lai_ngay() => TeamRunTests.Test(async b =>
    {
        await b.SendAsync();
        b.Tool(0).Scenario = b.Tool(2).Scenario = MockScenario.TooLong;
        b.Team.StartCommand!.Execute(null);
        await UntilAsync(() => State(b, "logic") == StepState.Running && State(b, "ui") == StepState.Running, "chưa chạy");
        Assert.True(Step(b, "logic").Part!.CanStop);
        Step(b, "logic").Part!.StopCommand.Execute(null);
        await UntilAsync(() => State(b, "logic") == StepState.Stopped, "chưa dừng phần Luật chơi");
        Assert.True(b.Main.Runs.IsBusy); // phần Giao diện vẫn chạy
        b.Tool(0).Scenario = MockScenario.Normal;
        Step(b, "logic").Part!.RedoCommand.Execute(null);
        await UntilAsync(() => State(b, "logic") == StepState.Done, "chưa làm lại xong");
        Step(b, "ui").Part!.StopCommand.Execute(null);
        await IdleAsync(b);
        Assert.Equal(["logic=Done", "ui=Stopped", "images=Done"], States(b));
        Assert.Equal(RunStatus.Incomplete, b.Run.Info.Status);
    });

    [Fact]
    public Task Tat_ca_cac_phan_chay_cung_luc_roi_moi_ghep() => TeamRunTests.Test(async b =>
    {
        await b.SendAsync();
        for (var i = 0; i < 3; i++) b.Tool(i).Scenario = MockScenario.TooLong;
        b.Team.StartCommand!.Execute(null);
        await UntilAsync(() => States(b).SequenceEqual(["logic=Running", "ui=Running", "images=Running"]), "chưa chạy đủ ba phần");
        Assert.Equal(StepState.Waiting, b.Run.Info.Team!.Merge.State);
        b.Main.Runs.Stop();
        await IdleAsync(b);
        Assert.Equal(["logic=Stopped", "ui=Stopped", "images=Stopped"], States(b));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Nguoi_dung_sua_file_trong_luc_chay(bool useAi) => TeamRunTests.Test(async b =>
    {
        await StartAsync(b, 2, MockScenario.TeamUserEdits);
        Assert.Equal(["logic=Done", "ui=Deciding", "images=Done"], States(b));
        Assert.Equal("chờ bạn", b.Current.StatusText);
        Assert.StartsWith("Bạn tự sửa", File.ReadAllText(Sample(b, "index.html")));
        Assert.True(File.Exists(Sample(b, "style.css"))); // file không bị sửa vẫn được chép
        Assert.False(b.Run.CanContinue);

        await b.ReopenAsync(); // lựa chọn vẫn chờ sau khi mở lại
        var conflict = Assert.Single(Step(b, "ui").Part!.Conflicts);
        conflict.ShowDiff.Execute(null);
        Assert.NotNull(b.Dialogs.Diff);
        await b.ClickAsync(useAi ? conflict.UseAi : conflict.KeepMine);
        Assert.True(b.Run.Info.Team!.IsAllDone);
        Assert.Equal(!useAi, File.ReadAllText(Sample(b, "index.html")).StartsWith("Bạn tự sửa"));
        Assert.Equal(useAi ? 1 : 0, b.Dialogs.Recycled.Count);

        await b.Main.Runs.UndoAsync(b.Current);
        Assert.Equal(!useAi, File.Exists(Sample(b, "index.html"))); // file của người dùng không bị hoàn tác theo
        Assert.False(File.Exists(Sample(b, "game.js")));
    });

    [Fact]
    public Task Ngoai_pham_vi_va_quy_uoc_khong_khop_duoc_ghi_lai() => TeamRunTests.Test(async b =>
    {
        await b.SendAsync();
        b.Tool(0).Scenario = MockScenario.TeamOutOfScope;
        b.Tool(2).Scenario = MockScenario.TeamMismatch;
        await b.ClickAsync(b.Team.StartCommand);
        Assert.True(b.Run.Info.Team!.IsAllDone);
        Assert.False(File.Exists(Sample(b, "ngoai-pham-vi.txt")));
        Assert.Equal("mau-gia-lap/ngoai-pham-vi.txt", Assert.Single(b.Run.Info.Team.Part("logic").OutOfScope).Path);
        Assert.Contains("Không chép vì ngoài phạm vi", Step(b, "logic").Part!.Text);
        Assert.Contains("tham số độ khó", Step(b, "ui").Part!.Text);
        Assert.Contains("để lại lưu ý cho trưởng nhóm", b.Run.Text);
        Assert.True(b.Run.HasProposal);
    });

    [Fact]
    public Task Tom_tat_sai_dinh_dang_van_giu_file() => TeamRunTests.Test(async b =>
    {
        await StartAsync(b, 0, MockScenario.BadOutput);
        Assert.Equal(StepState.Done, State(b, "logic"));
        Assert.Null(b.Run.Info.Team!.Part("logic").Result);
        Assert.Contains(b.Run.Details, d => d.Text.Contains("hỏi lại một lần"));
        Assert.True(File.Exists(Sample(b, "game.js")));
    });

    [Fact]
    public Task Thieu_anh_thi_chi_tao_lai_anh_thieu() => TeamRunTests.Test(async b =>
    {
        await StartAsync(b, 1, MockScenario.MissingImage);
        Assert.Equal((StepState.Failed, 2), (State(b, "images"), b.Run.Info.Team!.Part("images").ImagesDone.Count));
        var kept = File.GetLastWriteTimeUtc(Sample(b, "hinh/meo.png"));
        b.Tool(1).Scenario = MockScenario.Normal;
        await b.ClickAsync(b.Run.ContinueCommand);
        Assert.True(b.Run.Info.Team!.IsAllDone);
        Assert.Equal(kept, File.GetLastWriteTimeUtc(Sample(b, "hinh/meo.png")));
    });

    [Fact]
    public Task Mot_phan_loi_khong_giu_chan_phan_nao() => TeamRunTests.Test(async b =>
    {
        await b.SendAsync();
        b.Dialogs.EditingTeam = edit => (edit.Wish, edit.WantsReplan) = ("tách riêng kiểu dáng", true);
        await b.ClickAsync(b.Team.EditCommand);
        b.Tool(2).Scenario = MockScenario.MidRunError;
        await b.ClickAsync(b.Team.StartCommand);
        Assert.Equal((StepState.Failed, StepState.Done), (State(b, "ui"), State(b, "style")));
        b.Tool(2).Scenario = MockScenario.Normal;
        await b.ClickAsync(Step(b, "ui").Part!.RedoCommand);
        Assert.True(b.Run.Info.Team!.IsAllDone);
    });

    [Fact]
    public Task Yeu_cau_moi_thi_bo_phan_dang_do_va_don_ban_sao() => TeamRunTests.Test(async b =>
    {
        await StartAsync(b, 2, MockScenario.MidRunError);
        var (old, copies) = (b.Run, Copies(b));
        Assert.True(Directory.Exists(copies));
        b.Tool(2).Scenario = MockScenario.Normal;
        b.Current.IsFast = true;
        await b.SendAsync("đổi màu");
        Assert.False(old.CanContinue);
        Assert.False(old.Steps.Single(s => s.Part?.Id == "ui").Part!.CanRedo);
        await UntilAsync(() => !Directory.Exists(copies), "chưa dọn bản sao");
    });

    [Fact]
    public Task Tat_dot_ngot_khi_dang_chay() => TeamRunTests.Test(async b =>
    {
        await b.SendAsync();
        b.Tool(2).Scenario = MockScenario.TooLong;
        b.Team.StartCommand!.Execute(null);
        await UntilAsync(() => State(b, "logic") == StepState.Done && State(b, "images") == StepState.Done, "hai phần chưa xong");
        var crashed = Path.Combine(b.Temp.Path, "sau sự cố"); // chép dữ liệu đúng lúc đang chạy, như khi mất điện
        foreach (var file in Directory.GetFiles(b.Paths.Root, "*.json", SearchOption.AllDirectories))
        {
            var target = Path.Combine(crashed, Path.GetRelativePath(b.Paths.Root, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        b.Main.Runs.Stop();
        await IdleAsync(b);

        var main = ProjectTests.CreateMain(new AppPaths(crashed), new FakeDialogs());
        await main.StartAsync();
        var run = main.Current!.Messages.OfType<RunViewModel>().Last();
        Assert.Equal((RunStatus.Stopped, false), (run.Info.Status, main.Runs.IsBusy)); // không tự chạy lại
        Assert.Equal([StepState.Done, StepState.Stopped, StepState.Done], run.Info.Team!.Parts.Select(p => p.State));
        Assert.True(run.CanContinue);
        Assert.Equal(5, main.Current.Project.Runs.Single().Changes.Count); // game.js và 4 ảnh, không kể file người dùng
    });
}
