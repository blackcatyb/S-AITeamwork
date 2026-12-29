using System.Windows.Media;
using System.Windows.Media.Imaging;
using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;
using AITeam.ViewModels;
using static AITeam.Tests.TeamWorkTests;

namespace AITeam.Tests;

/// <summary>Chia lỗi về đúng phần và kiểm tra sản phẩm bằng code.</summary>
public sealed class TeamRouterTests : IDisposable
{
    private readonly TempFolder _temp = new();
    public void Dispose() => _temp.Dispose();

    private static readonly TeamPlan Plan = new()
    {
        Summary = "Game",
        Entry = "index.html",
        SharedFiles = ["package.json"],
        Contract = new Contract { Assets = [new("hinh/1.png", "images", 64, 64, true, null), new("hinh/2.png", "images", 64, 64, true, null)] },
        Parts =
        [
            new TeamPart { Id = "logic", Title = "Luật", Files = ["game.js", "src/*"] },
            new TeamPart { Id = "ui", Title = "Trang", Files = ["index.html", "style.css"] },
            new TeamPart { Id = "images", Title = "Hình", Role = TaskRole.Image, Files = ["hinh/*"] }
        ]
    };

    [Theory]
    [InlineData("game.js", "ui", "logic")] // tin tên file, không tin mã phần
    [InlineData("GAME.JS:12", null, "logic")]
    [InlineData("src\\a\\b.js (dòng 4)", "x", "logic")]
    [InlineData("./style.css", "logic", "ui")]
    [InlineData("index.html, style.css", null, "ui")]
    [InlineData("index.html và game.js", "ui", "*")]
    [InlineData("game.js", "*", "*")] // người rà soát nói rõ là hai phần lệch nhau
    [InlineData("package.json", "ui", "*")]
    [InlineData("khac.txt", "ui", "*")]
    [InlineData(null, "ui", "ui")]
    [InlineData(null, "images", "*")] // không biết ảnh nào thì không vẽ lại được
    [InlineData(null, "lạ", "*")]
    [InlineData("hinh/2.png", "ui", "images")]
    [InlineData("hinh/khac.png", "images", "*")]
    [InlineData("../ngoai.js", "logic", "logic")]
    public void Chia_loi_ve_dung_phan(string? file, string? part, string owner) =>
        Assert.Equal(owner, TeamReviewRouter.Owner(Plan, @"D:\Dự án", new ReviewIssue(Severity.High, file, "lỗi", null, part)));

    private void Write(string file, string text)
    {
        var path = Path.Combine(_temp.Path, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private void Paint(string file, int width, int height)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, new byte[width * height * 4], width * 4)));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_temp.Path, file))!);
        using var stream = File.Create(Path.Combine(_temp.Path, file));
        encoder.Save(stream);
    }

    [Fact]
    public void Kiem_tra_file_thieu_file_rong_va_anh_sai()
    {
        var run = new TeamRun { Plan = Plan }.Begin();
        foreach (var id in new[] { "logic", "ui", "images" }) run = run.With(id, p => p with { State = StepState.Done });
        Write("game.js", "");
        Write("index.html", "x");
        Write("hinh/1.png", "không phải ảnh");
        Paint("hinh/2.png", 100, 64);
        Assert.Equal([
            "game.js: file rỗng, thuộc phần \"Luật\".",
            "style.css: chưa có, thuộc phần \"Trang\".",
            "hinh/1.png: không mở được như một ảnh.",
            "hinh/2.png: kích thước 100×64, quy ước là 64×64."], TeamIntegrator.Check(_temp.Path, run, []));

        Write("game.js", "x");
        Write("style.css", "x");
        Paint("hinh/1.png", 64, 36); // thu nhỏ giữ tỉ lệ
        Paint("hinh/2.png", 64, 64);
        Assert.Empty(TeamIntegrator.Check(_temp.Path, run, []));
        File.Delete(Path.Combine(_temp.Path, "style.css"));
        Assert.Empty(TeamIntegrator.Check(_temp.Path, run.With("ui", p => p with { State = StepState.Failed }), [])); // phần chưa xong thì đã báo riêng
    }

    [Fact]
    public void Tim_cho_tro_toi_file_khong_ton_tai()
    {
        Write("co.js", "import x from './mat.js'; import('./co.js'); import 'react';");
        Write("anh/co san.png", "x");
        Write("trang/index.html", """
            <script src="../co.js?v=1"></script><script src="mat.js"></script><a href="#top"></a><a href="https://a.vn/x.js"></a>
            <img src="/anh/co%20san.png"><img src="data:image/png;base64,AA"><img src="${ten}.png"><img data-src='mat2.png'><a href="/gioi-thieu"></a>
            """);
        Write("a.css", "a { background: url('anh/mat.png') } b { background: url(\"anh/co san.png\") } c { fill: url(#x) }");
        Assert.Equal(["mat.js", "mat2.png"], TeamIntegrator.MissingLinks(_temp.Path, "trang/index.html"));
        Assert.Equal(["anh/mat.png"], TeamIntegrator.MissingLinks(_temp.Path, "a.css"));
        Assert.Equal(["./mat.js"], TeamIntegrator.MissingLinks(_temp.Path, "co.js"));
        Assert.Empty(TeamIntegrator.MissingLinks(_temp.Path, "khong-co.html"));
    }

    [Fact]
    public void Doc_quy_uoc_moi()
    {
        var plan = Plan with { Parts = [.. Plan.Parts.Select(p => p with { Tasks = ["a"], Choice = new ToolChoice { ToolId = "codex" } })] };
        var tools = ToolFactory.Create(new AppPaths(@"D:\x"), new AppSettings(), mock: true);
        ContractProposal? Read(string text, out string? problem) =>
            TeamPlanner.ReadProposal(text, @"D:\Dự án", plan, id => tools.FirstOrDefault(t => t.Id == id), out problem);
        static string Answer(string provider) => $$"""
            { "contract": { "interfaces": [{ "name": "f(x)", "provider": "{{provider}}", "usedBy": ["ui"] }],
              "assets": [{ "path": "hinh/1.png", "provider": "images", "width": 64, "height": 64 }, { "path": "hinh/2.png", "provider": "images", "width": 64, "height": 64 }] },
              "redo": ["ui", "ui", "lạ"], "reason": "vì" }
            """;

        var proposal = Read(Answer("logic"), out var problem)!;
        Assert.Equal((null, "vì", "f(x)"), (problem, proposal.Reason, proposal.Contract.Interfaces[0].Name));
        Assert.Equal(["ui"], proposal.Redo);
        Assert.Null(Read("""{ "contract": null, "redo": [], "reason": "sửa khi ghép" }""", out problem));
        Assert.Null(problem);
        Assert.Null(Read(Answer("ma"), out problem));
        Assert.Contains("không có phần \"ma\"", problem);
        Assert.Null(Read("tôi thấy ổn", out problem));
        Assert.NotNull(problem);
    }
}

/// <summary>Ghép, rà soát và sửa lỗi của chế độ Chia nhóm bằng công cụ giả lập.</summary>
public class TeamFinishTests
{
    private static string? LastSummary(TeamRunTests.Bench b) => b.Current.Messages.OfType<AnswerViewModel>().LastOrDefault()?.Text;
    private static StepViewModel Merge(TeamRunTests.Bench b) => b.Run.Steps.Single(s => s.Kind == StepKind.Merge);
    private static string[] Fixes(TeamRunTests.Bench b) => [.. b.Run.Steps.Where(s => s.Kind == StepKind.Fix).Select(s => $"{s.Name}={s.State}")];

    [Fact]
    public Task Ghep_ra_soat_va_tra_loi_ve_dung_phan() => TeamRunTests.Test(async b =>
    {
        await StartAsync(b);
        var run = b.Run.Info.Team!;
        Assert.True(run.IsFinished);
        Assert.Equal((1, 0), (run.FixRounds, run.Checks.Count));
        // Lỗi về đúng AI làm file đó.
        Assert.Equal(["Sửa lỗi lần 1: Luật chơi và tính điểm=Done"], Fixes(b));
        Assert.StartsWith("Claude", b.Run.Steps.Single(s => s.Kind == StepKind.Fix).Worker);
        Assert.Contains("Đã sửa theo rà soát", File.ReadAllText(Sample(b, "game.js")));
        Assert.Contains("Đã ghép", File.ReadAllText(Sample(b, "index.html"))); // trưởng nhóm chỉ thêm, không viết lại
        Assert.Contains("id=\"board\"", File.ReadAllText(Sample(b, "index.html")));

        Assert.Equal("Trưởng nhóm đã chỉnh 1 file, bấm vào tên bước để xem lý do", Merge(b).Note);
        Assert.Contains("`mau-gia-lap/index.html`: Nối trang chính với game.js", Merge(b).Part!.Text);
        Assert.Equal("Antigravity, Claude", b.Current.Files.Single(f => f.Text.EndsWith("index.html")).By);
        Assert.Contains("Phụ trách: **Luật chơi và tính điểm**", b.Current.Messages.OfType<ReviewViewModel>().First().Text);

        var summary = LastSummary(b)!;
        foreach (var expected in new[] { "**Claude**, Luật chơi và tính điểm", "**ChatGPT**, Hình các con vật", "Trưởng nhóm (Claude) đã chỉnh khi ghép", "Lần 1, Luật chơi", "Góp ý nhỏ" })
            Assert.Contains(expected, summary);
        Assert.DoesNotContain("Lỗi chưa sửa được", summary);
        Assert.Null(b.Run.ContinueCommand);
        Assert.False(b.Run.CanMergePartial);
    });

    [Fact]
    public Task Het_vong_sua_thi_liet_ke_loi_con_lai() => TeamRunTests.Test(async b =>
    {
        await StartAsync(b, 1, MockScenario.NeverPasses); // ChatGPT rà soát
        Assert.Equal((RunStatus.Incomplete, "Chưa trọn vẹn", "còn lỗi"), (b.Run.Info.Status, b.Run.Title, b.Current.StatusText));
        Assert.Contains("Rà soát còn 1 lỗi chưa sửa", b.Run.Text);
        Assert.Equal(2, b.Run.Info.Team!.FixRounds);
        Assert.Contains("Lỗi chưa sửa được", LastSummary(b));

        b.Tool(1).Scenario = MockScenario.Normal;
        Assert.Equal("Sửa tiếp các lỗi còn lại", b.Run.ContinueText);
        await b.ClickAsync(b.Run.ContinueCommand);
        Assert.Equal((RunStatus.Done, 3), (b.Run.Info.Status, b.Run.Info.Team!.FixRounds));
        Assert.Single(b.Current.Project.Runs);
        Assert.DoesNotContain("Lỗi chưa sửa được", LastSummary(b));
    });

    [Fact]
    public Task Hai_phan_lech_nhau_thi_truong_nhom_sua() => TeamRunTests.Test(async b =>
    {
        await StartAsync(b, 1, MockScenario.TeamJointIssue);
        Assert.Equal(["Sửa lỗi lần 1: chỗ nối giữa các phần=Done", "Sửa lỗi lần 2: Luật chơi và tính điểm=Done"], Fixes(b));
        Assert.Equal(RunStatus.Done, b.Run.Info.Status);
        Assert.Contains("chỗ nối", File.ReadAllText(Sample(b, "index.html")));
        Assert.Contains("Gọi đúng tên hàm", Merge(b).Part!.Text);
    });

    [Fact]
    public Task Anh_bi_che_thi_chi_ve_lai_anh_do() => TeamRunTests.Test(async b =>
    {
        await StartAsync(b, 1, MockScenario.TeamBadPicture);
        Assert.Equal("Sửa lỗi lần 1: Hình các con vật=Done", Fixes(b)[0]);
        var fix = b.Run.Info.Team!.Fixes[0];
        Assert.Equal("Vẽ lại mau-gia-lap/hinh/meo.png", fix.Summary);
        Assert.DoesNotContain(fix.Files, f => !f.EndsWith("meo.png"));
        Assert.Equal(RunStatus.Done, b.Run.Info.Status);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Quy_uoc_chua_du_thi_hoi_truoc_khi_lam_lai(bool accept) => TeamRunTests.Test(async b =>
    {
        await StartAsync(b, 2, MockScenario.TeamMismatch);
        Assert.Equal((RunStatus.Incomplete, "Chờ bạn quyết định", "chờ bạn"), (b.Run.Info.Status, b.Run.Title, b.Current.StatusText));
        Assert.Contains("startGame(level)", b.Run.ProposalText);
        Assert.Contains("tốn thêm khoảng 1 lần gọi AI**\n- Giao diện", b.Run.ProposalText);
        Assert.Null(b.Run.ContinueCommand);
        Assert.False(Merge(b).Part!.CanRedo);
        Assert.DoesNotContain("Đã ghép", File.ReadAllText(Sample(b, "index.html"))); // chưa đồng ý thì chưa làm gì thêm
        var (page, script) = (File.ReadAllText(Sample(b, "index.html")), File.ReadAllText(Sample(b, "game.js")));

        await b.ReopenAsync();
        b.Tool(2).Scenario = MockScenario.Normal;
        await b.Main.RefreshToolsAsync();
        Assert.True(b.Run.HasProposal);
        await b.ClickAsync(accept ? b.Run.AcceptContractCommand : b.Run.KeepContractCommand);
        Assert.Equal(RunStatus.Done, b.Run.Info.Status);
        Assert.False(b.Run.HasProposal);
        Assert.Equal(accept ? "startGame(level)" : "startGame()", b.Run.Info.Team!.Plan.Contract.Interfaces[0].Name);
        Assert.StartsWith(script, File.ReadAllText(Sample(b, "game.js"))); // phần không bị ảnh hưởng thì không làm lại
        Assert.Equal(!accept, File.ReadAllText(Sample(b, "index.html")).StartsWith(page.TrimEnd()));
        Assert.Single(b.Current.Project.Runs);
    });

    [Fact]
    public Task Ghep_phan_da_co_phai_canh_bao() => TeamRunTests.Test(async b =>
    {
        await StartAsync(b, 2, MockScenario.MidRunError);
        Assert.Equal(StepState.NotRun, Merge(b).State); // không tự ghép khi còn thiếu
        b.Dialogs.Answer = 1;
        await b.ClickAsync(b.Run.MergePartialCommand);
        Assert.Contains("Sản phẩm sẽ thiếu:\n• Giao diện: mau-gia-lap/index.html, mau-gia-lap/style.css", b.Dialogs.Messages[^1]);
        Assert.Contains("đang cần: #board, #score, #time", b.Dialogs.Messages[^1]);
        Assert.Equal(StepState.NotRun, Merge(b).State);

        b.Dialogs.Answer = 0;
        await b.ClickAsync(b.Run.MergePartialCommand);
        Assert.Equal((RunStatus.Incomplete, true), (b.Run.Info.Status, b.Run.Info.Team!.IsFinished)); // thiếu phần thì không báo hoàn thành
        Assert.Contains("còn thiếu phần chưa làm xong", b.Run.Text);
        Assert.Contains("Phần còn thiếu", LastSummary(b));
        Assert.Equal(StepState.Failed, State(b, "ui"));
        Assert.False(b.Run.CanMergePartial);

        b.Tool(2).Scenario = MockScenario.Normal;
        Assert.Equal("Làm tiếp các phần còn lại", b.Run.ContinueText);
        await b.ClickAsync(b.Run.ContinueCommand);
        Assert.Equal(RunStatus.Done, b.Run.Info.Status);
        Assert.Single(b.Run.Steps, s => s.Kind == StepKind.Merge);
        Assert.Empty(Fixes(b)); // vòng sửa của lần ghép thiếu đã bỏ, và game.js đã sửa từ lần đó
    });

    [Fact]
    public Task Ghep_loi_hoac_ra_soat_loi_thi_lam_tiep_tu_dung_buoc() => TeamRunTests.Test(async b =>
    {
        await StartAsync(b, 2, MockScenario.MidRunError);
        b.Tool(2).Scenario = MockScenario.Normal;
        b.Tool(0).Scenario = MockScenario.OutOfQuota; // phần Luật chơi đã xong, giờ trưởng nhóm hết lượt
        await b.ClickAsync(Step(b, "ui").Part!.RedoCommand);
        Assert.Equal((StepState.Failed, RunStatus.Incomplete, "chờ hạn mức"), (Merge(b).State, b.Run.Info.Status, b.Current.StatusText));
        Assert.Contains("Claude đã hết hạn mức", Merge(b).Note);
        Assert.Equal(("Ghép và rà soát", "Đã làm xong các phần, chưa ghép"), (b.Run.ContinueText, b.Run.Title));

        b.Tool(0).Scenario = MockScenario.Normal;
        b.Tool(1).Scenario = MockScenario.MidRunError; // người rà soát
        await b.ClickAsync(b.Run.ContinueCommand);
        Assert.Equal((StepState.Done, "Chạy lại bước Rà soát"), (Merge(b).State, b.Run.ContinueText));
        Assert.Contains("giữa chừng", b.Error);
        var page = File.GetLastWriteTimeUtc(Sample(b, "index.html"));

        b.Tool(1).Scenario = MockScenario.Normal;
        await b.ClickAsync(b.Run.ContinueCommand);
        Assert.Equal(RunStatus.Done, b.Run.Info.Status);
        Assert.Null(b.Error); // lỗi của lần trước đã qua thì không để lại
        Assert.Equal(b.Current.Model.Messages.Select(m => m.Kind), b.Current.Messages.Select(m => m.Kind));
        Assert.Equal(page, File.GetLastWriteTimeUtc(Sample(b, "index.html"))); // không ghép lại
    });

    [Fact]
    public Task Dung_luc_ra_soat_va_luc_sua_loi_roi_lam_tiep() => TeamRunTests.Test(async b =>
    {
        await StartAsync(b, 2, MockScenario.MidRunError);
        b.Tool(2).Scenario = MockScenario.Normal;
        b.Tool(1).Scenario = MockScenario.TooLong; // người rà soát chạy mãi
        Step(b, "ui").Part!.RedoCommand.Execute(null);
        await UntilAsync(() => b.Run.Steps.Any(s => s is { Kind: StepKind.Review, State: StepState.Running }), "chưa rà soát");
        Assert.False(Step(b, "logic").Part!.RedoCommand.CanExecute(null)); // đang rà soát thì không làm lại từng phần được
        b.Main.Runs.Stop();
        await IdleAsync(b);
        Assert.Equal((RunStatus.Stopped, StepState.Done, StepState.Stopped), (b.Run.Info.Status, Merge(b).State, b.Run.Steps[^1].State));

        b.Tool(1).Scenario = MockScenario.Normal;
        b.Tool(0).Scenario = MockScenario.TooLong; // phần Luật chơi treo khi sửa lỗi
        b.Run.ContinueCommand!.Execute(null);
        await UntilAsync(() => b.Run.Steps.Any(s => s is { Kind: StepKind.Fix, State: StepState.Running }), "chưa sửa lỗi");
        b.Main.Runs.Stop();
        await IdleAsync(b);
        Assert.Equal(["Sửa lỗi lần 1: Luật chơi và tính điểm=Stopped"], Fixes(b));
        Assert.Equal(["logic=Done", "ui=Done", "images=Done"], States(b));
        Assert.DoesNotContain("Đã sửa theo rà soát", File.ReadAllText(Sample(b, "game.js"))); // bản sửa dở không được chép

        await b.ReopenAsync();
        await b.Main.RefreshToolsAsync();
        Assert.Equal("Sửa tiếp các lỗi còn lại", b.Run.ContinueText);
        await b.ClickAsync(b.Run.ContinueCommand);
        Assert.Equal((RunStatus.Done, 1), (b.Run.Info.Status, b.Run.Info.Team!.FixRounds));
        Assert.Single(Fixes(b));
        await b.Main.Runs.UndoAsync(b.Current); // làm, ghép, dừng, sửa vẫn là một lần hoàn tác
        Assert.Equal("san-co.txt", Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(b.Folder))));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Sua_file_trong_luc_ghep_thi_hoi(bool useAi) => TeamRunTests.Test(async b =>
    {
        await StartAsync(b, 2, MockScenario.MidRunError);
        b.Tool(2).Scenario = MockScenario.Normal;
        b.Tool(0).Scenario = MockScenario.TeamUserEdits;
        await b.ClickAsync(Step(b, "ui").Part!.RedoCommand);
        Assert.Equal((StepState.Deciding, "chờ bạn"), (Merge(b).State, b.Current.StatusText));
        Assert.Contains("Bạn tự sửa trong lúc ghép", File.ReadAllText(Sample(b, "index.html")));
        b.Tool(0).Scenario = MockScenario.Normal;
        var conflict = Assert.Single(Merge(b).Part!.Conflicts);
        conflict.ShowDiff.Execute(null);
        Assert.NotNull(b.Dialogs.Diff);
        await b.ClickAsync(useAi ? conflict.UseAi : conflict.KeepMine);
        Assert.Equal(RunStatus.Done, b.Run.Info.Status);
        Assert.Equal(!useAi, File.ReadAllText(Sample(b, "index.html")).Contains("Bạn tự sửa"));
        Assert.Equal(useAi, File.ReadAllText(Sample(b, "index.html")).Contains("Đã ghép"));
    });

    [Fact]
    public Task Lam_lai_mot_phan_sau_khi_xong_thi_ghep_lai() => TeamRunTests.Test(async b =>
    {
        await StartAsync(b);
        await b.ClickAsync(Step(b, "logic").Part!.RedoCommand);
        Assert.Equal((RunStatus.Done, 1), (b.Run.Info.Status, b.Run.Info.Team!.FixRounds));
        Assert.Equal(9, b.Run.Steps.Count);
        Assert.Equal("Ghép lại", Merge(b).Part!.RedoText);
        await b.ClickAsync(Merge(b).Part!.RedoCommand); // mọi thứ đã đúng nên lần này không có gì để sửa
        Assert.Equal((RunStatus.Done, 0, 0), (b.Run.Info.Status, b.Run.Info.Team!.FixRounds, Fixes(b).Length));
        Assert.Equal("Trưởng nhóm không phải sửa file nào", Merge(b).Note);
        Assert.Contains("Không phải sửa file nào", LastSummary(b));
    });

    [Fact]
    public Task Khong_sua_vong_nao_theo_Cai_dat() => TeamRunTests.Test(async b =>
    {
        b.Main.Settings.FixRounds = 0;
        await StartAsync(b);
        Assert.Equal((RunStatus.Incomplete, 0), (b.Run.Info.Status, Fixes(b).Length));
        Assert.Contains("còn 1 lỗi chưa sửa", b.Run.Text);
    });

    [Fact]
    public Task Lan_chay_cu_dung_truoc_buoc_ghep_van_ghep_tiep_duoc() => TeamRunTests.Test(async b =>
    {
        await StartAsync(b);
        var info = b.Run.Info; // giả làm dữ liệu bản 1.10.0: đã xong các phần, chưa biết bước ghép
        info.Team = info.Team!.Redo(TeamRun.LeadId);
        info.Status = RunStatus.Incomplete;
        info.Steps.RemoveAll(s => s.Kind == StepKind.Fix || s is { Kind: StepKind.Review, Round: > 0 });
        foreach (var step in info.Steps.Where(s => s.Kind is StepKind.Merge or StepKind.Review)) (step.State, step.PartId, step.Progress) = (StepState.NotRun, null, null);
        b.Current.IsDirty = true;
        await b.ReopenAsync();
        await b.Main.RefreshToolsAsync();
        Assert.Equal("Ghép và rà soát", b.Run.ContinueText);
        await b.ClickAsync(b.Run.ContinueCommand);
        Assert.Equal(RunStatus.Done, b.Run.Info.Status);
    });

    [Fact]
    public Task Cau_lenh_chi_gui_dieu_can_thiet() => TeamRunTests.Test(async b =>
    {
        await StartAsync(b);
        var run = b.Run.Info.Team!;
        var job = b.Run.Info.Job!;
        List<ReviewIssue> issues = [new(Severity.High, "mau-gia-lap/game.js", "Sai điểm.", "Cộng 10", "logic")];
        var again = TeamPrompts.Fix(job, run, run.Plan.Parts[0], issues, isNewSession: false);
        Assert.Contains("mau-gia-lap/game.js: Sai điểm. Gợi ý: Cộng 10", again);
        Assert.DoesNotContain("Việc cần làm:", again); // phiên cũ còn nhớ
        Assert.Contains("Việc cần làm:", TeamPrompts.Fix(job, run, run.Plan.Parts[0], issues, isNewSession: true));

        var lead = TeamPrompts.Fix(job, run, run.Find(TeamRun.LeadId)!, issues, isNewSession: false);
        Assert.Contains("Không viết lại phần đã đúng", lead);
        Assert.Contains("startGame()", lead);
        var partial = run.With("ui", p => p with { State = StepState.Failed });
        var merge = TeamPrompts.Merge(job, partial, ["thiếu a.png"], _ => "Claude");
        Assert.Contains("chưa làm xong, người dùng đã biết", merge);
        Assert.Contains("- thiếu a.png", merge);
        Assert.DoesNotContain("ui (Giao diện)", TeamPrompts.ReviewPart(partial));
    });

    [Fact]
    public void Buoc_ghep_duoc_ghi_con_ra_soat_chi_duoc_doc()
    {
        static RunRequest Request(AiTask task) => new() { Task = task, Prompt = "x", Folder = @"D:\bản sao", Choice = new ToolChoice { ToolId = "codex" } };
        var codex = new CodexTool(new AppPaths(@"D:\x"), () => null);
        var merge = RunParserTests.Arguments(codex, Request(AiTask.Merge));
        Assert.Equal("workspace-write", merge[merge.IndexOf("--sandbox") + 1]);
        var review = RunParserTests.Arguments(codex, Request(AiTask.Review));
        Assert.Equal("read-only", review[review.IndexOf("--sandbox") + 1]);
    }
}
