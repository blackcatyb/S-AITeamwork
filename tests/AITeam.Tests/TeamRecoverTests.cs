using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;
using AITeam.ViewModels;
using static AITeam.Tests.TeamWorkTests;

namespace AITeam.Tests;

/// <summary>Xử lý sự cố của chế độ Chia nhóm: đổi AI cho phần dang dở, chờ hạn mức, và mở lại sau khi ứng dụng bị tắt.</summary>
public class TeamRecoverTests
{
    private static StepViewModel Row(TeamRunTests.Bench b, StepKind kind) => b.Run.Steps.Last(s => s.Kind == kind);

    /// <summary>Mở bảng chọn của một bước, chọn công cụ rồi bấm giao việc.</summary>
    private static async Task GiveAsync(TeamRunTests.Bench b, StepViewModel step, string? tool = null, bool wait = true)
    {
        var assign = step.Assign!;
        Assert.True(assign.IsVisible);
        assign.ToggleCommand.Execute(null);
        Assert.True(assign.IsOpen);
        if (tool is not null) assign.Picker!.SelectedTool = assign.Picker.Tools.Single(t => t.Tool.Id == tool);
        Assert.True(assign.ApplyCommand.CanExecute(null));
        if (wait) await b.ClickAsync(assign.ApplyCommand);
        else assign.ApplyCommand.Execute(null);
    }

    [Fact]
    public void Doi_AI_giu_cong_cua_AI_cu()
    {
        ToolChoice a = new() { ToolId = "a" }, x = new() { ToolId = "x" };
        var plan = new TeamPlan { Parts = [new TeamPart { Id = "p", Title = "P", Choice = a }, new TeamPart { Id = "q", Title = "Q", Choice = a }] };
        var run = new TeamRun { Plan = plan, Lead = a, Review = new ToolChoice { ToolId = "r" } }.Begin()
            .With("p", p => p with { State = StepState.Done, SessionId = "phiên" }).With("q", p => p with { State = StepState.Failed, SessionId = "phiên" });

        var done = run.Assign("p", x); // chỉ sửa lỗi, phần đã xong không làm lại
        Assert.Equal(("x", "a", null, StepState.Done), (done.Find("p")!.Choice.ToolId, done.DoneBy("p"), done.Part("p").SessionId, done.Part("p").State));
        Assert.Equal("a", done.Assign("p", new ToolChoice { ToolId = "y" }).DoneBy("p"));
        Assert.Equal("x", run.Assign("q", x).Redo("q").DoneBy("q"));
        Assert.Equal("x", run.Assign(TeamRun.LeadId, x).Lead.ToolId);
        Assert.True(run.Assign(TeamRun.ReviewId, a).ReviewsOwnWork);
        Assert.Equal("a", run.Plan.Parts[0].Choice.ToolId); // bản cũ không đổi
    }

    [Fact]
    public void Het_cho_thi_chi_lam_lai_viec_da_dung_vi_AI_do()
    {
        TeamPart Part(string id, string tool) => new() { Id = id, Title = id, Choice = new ToolChoice { ToolId = tool } };
        var run = new TeamRun { Plan = new TeamPlan { Parts = [Part("p", "a"), Part("q", "a"), Part("s", "b")] } }.Begin();
        foreach (var id in new[] { "p", "q", "s" }) run = run.With(id, p => p with { State = StepState.Failed });
        run = run.WithQuota("p", "a", null).WithQuota("s", "b", null).WithQuota("p", "a", DateTimeOffset.Now);
        Assert.Equal(2, run.Quotas.Count);
        var next = run.RetryQuota("a");
        Assert.Equal([StepState.Waiting, StepState.Failed, StepState.Failed], next.Parts.Select(p => p.State)); // q lỗi vì chuyện khác
        Assert.Equal("s", Assert.Single(next.Quotas).Id);
        Assert.True(next.Part("p").Continues); // làm tiếp chứ không làm lại từ đầu
        Assert.False(run.Redo("p").Part("p").Continues);
        Assert.Equal(run.Parts, run.RetryQuota("c").Parts);
    }

    [Fact]
    public Task Het_han_muc_thi_giao_phan_do_cho_AI_khac() => TeamRunTests.Test(async b =>
    {
        await StartAsync(b, 2, MockScenario.OutOfQuota);
        var step = Step(b, "ui");
        Assert.Contains("Bạn có thể chờ, hoặc giao cho AI khác", step.Note);
        Assert.StartsWith("Antigravity", step.Worker);
        Assert.False(Step(b, "logic").Assign!.IsVisible); // phần đã xong thì không cần đổi
        Assert.False(Row(b, StepKind.Merge).Assign!.IsVisible);
        var logic = File.ReadAllText(Sample(b, "game.js"));

        step.Assign!.ToggleCommand.Execute(null);
        Assert.NotEqual("antigravity", step.Assign.Picker!.SelectedTool!.Tool.Id); // chọn sẵn AI khác
        Assert.Equal("antigravity", b.Run.Info.Team!.Find("ui")!.Choice.ToolId); // nhưng chưa bấm thì chưa đổi
        step.Assign.Picker.SelectedTool = step.Assign.Picker.Tools.Single(t => t.Tool.Id == "codex");
        Assert.Contains("chính nó làm", step.Assign.Note); // ChatGPT đang là người rà soát
        step.Assign.ToggleCommand.Execute(null);

        await GiveAsync(b, step, "claude");
        Assert.Equal(RunStatus.Done, b.Run.Info.Status);
        Assert.StartsWith("Claude", step.Worker);
        Assert.False(step.Assign.IsVisible);
        Assert.Empty(b.Run.Info.Team!.Quotas);
        Assert.StartsWith(logic, File.ReadAllText(Sample(b, "game.js")));
        Assert.Equal("Claude", b.Current.Files.Single(f => f.Text.EndsWith("style.css")).By);
        Assert.Contains("**Claude**, Giao diện", b.Current.Messages.OfType<AnswerViewModel>().Last().Text);

        await b.Main.Runs.UndoAsync(b.Current); // vẫn là một lần hoàn tác
        Assert.Equal("san-co.txt", Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(b.Folder))));
    });

    [Fact]
    public Task Giao_cho_AI_khac_khi_phan_con_lai_van_chay() => TeamRunTests.Test(async b =>
    {
        await b.SendAsync();
        b.Tool(0).Scenario = MockScenario.TooLong;
        b.Tool(2).Scenario = MockScenario.MidRunError;
        b.Team.StartCommand!.Execute(null);
        await UntilAsync(() => State(b, "ui") == StepState.Failed && State(b, "images") == StepState.Done, "chưa lỗi");
        Assert.Equal(StepState.Running, State(b, "logic"));
        await GiveAsync(b, Step(b, "ui"), "codex", wait: false);
        await UntilAsync(() => State(b, "ui") == StepState.Done, "AI mới chưa làm xong");
        Assert.Equal(StepState.Running, State(b, "logic"));
        Assert.StartsWith("ChatGPT", Step(b, "ui").Worker);
        b.Main.Runs.Stop();
        await IdleAsync(b);

        await b.ReopenAsync(); // lựa chọn mới vẫn còn sau khi mở lại
        await b.Main.RefreshToolsAsync();
        Assert.Equal("codex", b.Run.Info.Team!.Find("ui")!.Choice.ToolId);
        await GiveAsync(b, Step(b, "logic"), "codex"); // phần bị dừng cũng giao được
        Assert.Equal(RunStatus.Done, b.Run.Info.Status);
    });

    [Fact]
    public Task Truong_nhom_va_nguoi_ra_soat_cung_doi_duoc() => TeamRunTests.Test(async b =>
    {
        await StartAsync(b, 2, MockScenario.MidRunError);
        b.Tool(2).Scenario = MockScenario.Normal;
        b.Tool(0).Scenario = b.Tool(1).Scenario = MockScenario.OutOfQuota;
        await b.ClickAsync(Step(b, "ui").Part!.RedoCommand);
        Assert.Equal(StepState.Failed, Row(b, StepKind.Merge).State);
        Assert.True(Row(b, StepKind.Review).Assign!.IsVisible);
        await b.ReopenAsync();
        b.Tool(0).Scenario = b.Tool(1).Scenario = MockScenario.OutOfQuota;
        b.Tool(2).Scenario = MockScenario.Normal;
        await b.Main.RefreshToolsAsync();

        await GiveAsync(b, Row(b, StepKind.Merge), "antigravity");
        Assert.Equal((StepState.Done, StepState.Failed), (Row(b, StepKind.Merge).State, Row(b, StepKind.Review).State));
        Assert.StartsWith("Antigravity", Row(b, StepKind.Merge).Worker);
        Assert.Contains("ChatGPT đã hết hạn mức", b.Error);

        await GiveAsync(b, Row(b, StepKind.Review), "antigravity"); // tìm thấy lỗi ở phần của Claude, mà Claude hết lượt
        var fix = Row(b, StepKind.Fix);
        Assert.Equal(("Sửa lỗi lần 1: Luật chơi và tính điểm", StepState.Failed), (fix.Name, fix.State));
        Assert.StartsWith("Antigravity", b.Run.Steps.First(s => s.Kind == StepKind.Review).Worker);

        await GiveAsync(b, fix, "antigravity");
        Assert.Equal((RunStatus.Done, 1), (b.Run.Info.Status, b.Run.Info.Team!.FixRounds));
        Assert.StartsWith("Antigravity", fix.Worker);
        Assert.StartsWith("Claude", Step(b, "logic").Worker);
        var summary = b.Current.Messages.OfType<AnswerViewModel>().Last().Text;
        Assert.Contains("**Claude**, Luật chơi và tính điểm", summary);
        Assert.Contains("Luật chơi và tính điểm, Antigravity sửa", summary);
        Assert.Contains("Trưởng nhóm (Antigravity)", summary);
    });

    /// <summary>Trang chính mà AI đã viết xong trước khi hết hạn mức, còn nằm trong bản sao riêng.</summary>
    private static string HalfDone(TeamRunTests.Bench b) =>
        File.ReadAllText(Path.Combine(b.Paths.TeamPart(b.Run.Info.RunId, b.Run.Info.Team!.IndexOf("ui"), "ui"), "mau-gia-lap", "index.html"));

    [Fact]
    public Task Het_han_muc_thi_tu_lam_tiep_tu_cho_do() => TeamRunTests.Test(async b =>
    {
        b.Tool(2).QuotaPause = TimeSpan.FromSeconds(1.5);
        b.Main.Runs.QuotaMargin = TimeSpan.Zero;
        await StartAsync(b, 2, MockScenario.QuotaSoon);
        var assign = Step(b, "ui").Assign!;
        Assert.Equal((StepState.Failed, true, false, "chờ hạn mức"), (State(b, "ui"), assign.IsWaiting, assign.CanWait, b.Current.StatusText)); // không phải bấm gì
        Assert.StartsWith("Sẽ tự làm tiếp lúc", assign.WaitNote);
        Assert.False(File.Exists(Sample(b, "index.html"))); // phần dở chưa vào dự án
        var (half, session) = (HalfDone(b), b.Run.Info.Team!.Part("ui").SessionId);
        Assert.NotNull(session);
        Assert.False(b.Main.Runs.IsBusy);
        var asked = b.Dialogs.Asked.Count;

        await UntilAsync(() => b.Run.Info.Status == RunStatus.Done && !b.Main.Runs.IsBusy, "chưa tự làm tiếp");
        Assert.StartsWith(half.TrimEnd(), File.ReadAllText(Sample(b, "index.html"))); // không viết lại file đã có
        Assert.True(File.Exists(Sample(b, "style.css")));
        Assert.Equal(session, b.Run.Info.Team!.Part("ui").SessionId);
        Assert.Equal(asked, b.Dialogs.Asked.Count);
        Assert.NotEqual("chờ hạn mức", b.Current.StatusText);
        Assert.False(assign.IsVisible);
        Assert.Single(b.Current.Project.Runs);
    });

    [Fact]
    public Task Tu_lam_tiep_ngay_khi_phan_khac_van_dang_chay() => TeamRunTests.Test(async b =>
    {
        b.Tool(2).QuotaPause = TimeSpan.FromSeconds(1);
        b.Main.Runs.QuotaMargin = TimeSpan.Zero;
        await b.SendAsync();
        b.Tool(0).Scenario = MockScenario.TooLong;
        b.Tool(2).Scenario = MockScenario.QuotaSoon;
        b.Team.StartCommand!.Execute(null);
        await UntilAsync(() => State(b, "ui") == StepState.Failed, "chưa hết hạn mức");
        await UntilAsync(() => State(b, "ui") == StepState.Done, "chưa tự làm tiếp");
        Assert.Equal(StepState.Running, State(b, "logic"));
        b.Main.Runs.Stop();
        await IdleAsync(b);
    });

    [Fact]
    public Task AI_khac_lam_tiep_viec_dang_do() => TeamRunTests.Test(async b =>
    {
        b.Tool(2).QuotaPause = TimeSpan.FromHours(1);
        await StartAsync(b, 2, MockScenario.QuotaSoon);
        var half = HalfDone(b);
        await b.ReopenAsync(); // phần dở vẫn còn sau khi tắt ứng dụng
        await b.Main.RefreshToolsAsync();
        Assert.True(Step(b, "ui").Assign!.IsWaiting);
        await GiveAsync(b, Step(b, "ui"), "claude");
        Assert.Equal(RunStatus.Done, b.Run.Info.Status);
        Assert.StartsWith(half.TrimEnd(), File.ReadAllText(Sample(b, "index.html")));
        Assert.False(b.Current.IsWaitingQuota);
        Assert.Contains("**Claude** (làm tiếp việc Antigravity làm dở), Giao diện", b.Current.Messages.OfType<AnswerViewModel>().Last().Text);
    });

    [Fact]
    public Task Lam_lai_phan_nay_thi_viet_lai_tu_dau() => TeamRunTests.Test(async b =>
    {
        b.Tool(2).QuotaPause = TimeSpan.FromHours(1);
        await StartAsync(b, 2, MockScenario.QuotaSoon);
        var half = HalfDone(b);
        b.Tool(2).Scenario = MockScenario.Normal;
        await b.ClickAsync(Step(b, "ui").Part!.RedoCommand);
        Assert.Equal(RunStatus.Done, b.Run.Info.Status);
        Assert.False(File.ReadAllText(Sample(b, "index.html")).StartsWith(half.TrimEnd()));
    });

    [Fact]
    public Task Mo_lai_ung_dung_van_tu_lam_tiep_khi_AI_san_sang() => TeamRunTests.Test(async b =>
    {
        b.Tool(2).QuotaPause = TimeSpan.FromSeconds(0.5);
        await StartAsync(b, 2, MockScenario.QuotaSoon);
        await b.ReopenAsync();
        b.Main.Runs.QuotaMargin = TimeSpan.Zero;
        await Task.Delay(1500);
        Assert.Equal((StepState.Failed, false), (State(b, "ui"), b.Main.Runs.IsBusy)); // chưa đăng nhập thì chờ, không hiện hộp thoại
        Assert.Equal("Sẽ tự làm tiếp ngay khi AI này sẵn sàng.", Step(b, "ui").Assign!.WaitNote);
        b.Tool(2).Scenario = MockScenario.Normal;
        await b.Main.RefreshToolsAsync();
        await UntilAsync(() => b.Run.Info.Status == RunStatus.Done && !b.Main.Runs.IsBusy, "chưa tự làm tiếp");
    });

    [Theory]
    [InlineData("bấm Thôi chờ")]
    [InlineData("tắt trong Cài đặt")]
    [InlineData("bấm Dừng")]
    public Task Khong_tu_chay_khi_nguoi_dung_khong_muon(string how) => TeamRunTests.Test(async b =>
    {
        b.Tool(2).QuotaPause = TimeSpan.FromSeconds(1);
        b.Main.Runs.QuotaMargin = TimeSpan.Zero;
        b.Main.Settings.AutoResume = how != "tắt trong Cài đặt";
        await b.SendAsync();
        if (how == "bấm Dừng") b.Tool(0).Scenario = MockScenario.TooLong;
        b.Tool(2).Scenario = MockScenario.QuotaSoon;
        b.Team.StartCommand!.Execute(null);
        await UntilAsync(() => State(b, "ui") == StepState.Failed, "chưa hết hạn mức");
        if (how == "bấm Dừng") b.Main.Runs.Stop();
        await IdleAsync(b);
        var assign = Step(b, "ui").Assign!;
        if (how == "bấm Thôi chờ") assign.CancelWaitCommand.Execute(null);
        Assert.Equal((false, false), (assign.IsWaiting, b.Current.IsWaitingQuota));
        await Task.Delay(1800);
        Assert.Equal((StepState.Failed, false), (State(b, "ui"), b.Main.Runs.IsBusy));
        Assert.True(b.Run.CanContinue);
        assign.WaitCommand.Execute(null); // đổi ý thì vẫn chờ được
        Assert.True(assign.IsWaiting);
    });

    [Fact]
    public void Khong_biet_gio_dat_lai_va_du_lieu_cu()
    {
        var plan = new TeamPlan { Parts = [new TeamPart { Id = "p", Choice = new ToolChoice { ToolId = "a" } }] };
        var run = new TeamRun { Plan = plan }.Begin().With("p", p => p with { State = StepState.Failed }).WithQuota("p", "a", null);
        Assert.True(run.Quotas[0].StoppedAt > DateTimeOffset.Now.AddMinutes(-1));
        Assert.False(run.Wait("a", false).Quotas[0].Wait);
        Assert.Null(run.Wait("b", false).Quotas[0].Wait);
        var old = System.Text.Json.JsonSerializer.Deserialize<QuotaStop>("""{ "id": "p", "toolId": "a", "resetsAt": null }""", JsonStore.Options)!;
        Assert.Equal((default, null), (old.StoppedAt, old.Wait));
    }

    [Fact]
    public Task Gui_yeu_cau_moi_thi_thoi_cho() => TeamRunTests.Test(async b =>
    {
        await StartAsync(b, 2, MockScenario.OutOfQuota);
        var old = Step(b, "ui").Assign!;
        Assert.True(old.IsWaiting);
        b.Current.IsFast = true;
        await b.SendAsync("đổi màu");
        Assert.False(old.IsVisible);
        Assert.False(b.Current.IsWaitingQuota);
    });

    [Fact]
    public Task Khong_co_AI_nao_khac_thi_noi_ro() => TeamRunTests.Test(async b =>
    {
        await StartAsync(b, 1, MockScenario.OutOfQuota); // phần vẽ hình
        b.Tool(0).Scenario = b.Tool(2).Scenario = MockScenario.LoggedOut;
        await b.Main.RefreshToolsAsync();
        var assign = Step(b, "images").Assign!;
        assign.ToggleCommand.Execute(null);
        Assert.All(assign.Picker!.Tools, t => Assert.True(t.Tool.CanGenerateImages));
        Assert.Contains("Chưa có AI nào khác", assign.Note);
    });

    /// <summary>Chép dữ liệu đúng lúc đang chạy rồi mở bằng một ứng dụng khác, như khi mất điện.</summary>
    [Theory]
    [InlineData(StepKind.Review, "Chạy lại bước Rà soát")]
    [InlineData(StepKind.Fix, "Sửa tiếp các lỗi còn lại")]
    [InlineData(StepKind.Merge, "Ghép và rà soát")]
    public Task Mat_dien_luc_ghep_ra_soat_hoac_sua_loi(StepKind kind, string next) => TeamRunTests.Test(async b =>
    {
        await StartAsync(b, 2, MockScenario.MidRunError);
        b.Tool(2).Scenario = MockScenario.Normal;
        b.Tool(kind == StepKind.Merge ? 0 : 1).Scenario = MockScenario.TooLong; // trưởng nhóm hoặc người rà soát chạy mãi
        Step(b, "ui").Part!.RedoCommand.Execute(null);
        if (kind == StepKind.Fix)
        {
            await UntilAsync(() => Row(b, StepKind.Review).State == StepState.Running, "chưa rà soát");
            b.Main.Runs.Stop();
            await IdleAsync(b);
            b.Tool(1).Scenario = MockScenario.Normal;
            b.Tool(0).Scenario = MockScenario.TooLong; // phần Luật chơi treo khi sửa lỗi
            b.Run.ContinueCommand!.Execute(null);
        }
        await UntilAsync(() => b.Run.Steps.Any(s => s.Kind == kind && s.State == StepState.Running), "chưa tới bước cần thử");
        b.Main.SaveDrafts();
        var crashed = Path.Combine(b.Temp.Path, "sau sự cố");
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
        await main.RefreshToolsAsync();
        RunViewModel Run() => main.Current!.Messages.OfType<RunViewModel>().Last();
        Assert.Equal((RunStatus.Stopped, false, next), (Run().Info.Status, main.Runs.IsBusy, Run().ContinueText));
        Assert.True(Run().Info.Team!.IsAllDone);
        Assert.True(Run().Steps.Last(s => s.Kind == kind).Assign!.IsVisible);
        Run().ContinueCommand!.Execute(null);
        await UntilAsync(() => !main.Runs.IsBusy, "chưa làm tiếp xong");
        Assert.Equal(RunStatus.Done, Run().Info.Status);
        Assert.Single(main.Current!.Project.Runs);
        main.Close();
    });
}
