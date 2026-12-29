using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;
using AITeam.ViewModels;
using static AITeam.Tests.TeamWorkTests;
using Bench = AITeam.Tests.TeamRunTests.Bench;

namespace AITeam.Tests;

/// <summary>Chế độ Nhanh và Đầy đủ: hết hạn mức thì tự làm tiếp, kèm thông báo của Windows.</summary>
public class QuotaResumeTests
{
    private static Task Test(bool fast, Func<Bench, Task> test) => TeamRunTests.Test(async b =>
    {
        if (fast) b.Current.IsFast = true;
        else b.Current.IsFull = true;
        b.Main.Runs.QuotaMargin = TimeSpan.Zero;
        b.Dialogs.Answers["Sắp hết hạn mức"] = 0;
        await test(b);
    });

    private static Task DoneAsync(Bench b, RunStatus status = RunStatus.Done) =>
        UntilAsync(() => b.Run.Info.Status == status && !b.Main.Runs.IsBusy, "chưa tự làm tiếp");

    [Fact]
    public Task Nhanh_tu_lam_tiep() => Test(true, async b =>
    {
        b.Tool(0).QuotaPause = TimeSpan.FromSeconds(1.5);
        b.Tool(0).Scenario = MockScenario.QuotaSoon;
        await b.SendAsync("làm trang mẫu");
        var stopped = b.Run;
        Assert.Equal((RunStatus.Failed, "chờ hạn mức", "Làm tiếp"), (stopped.Info.Status, b.Current.StatusText, stopped.ContinueText));
        Assert.True(stopped.QuotaWait.IsWaiting);
        Assert.StartsWith("Sẽ tự làm tiếp lúc", stopped.QuotaWait.WaitNote);
        Assert.True(File.Exists(Sample(b, "index.html"))); // file viết dở được giữ
        Assert.False(File.Exists(Sample(b, "game.js")));
        var asked = b.Dialogs.Asked.Count;

        await DoneAsync(b);
        Assert.NotSame(stopped, b.Run);
        Assert.True(File.Exists(Sample(b, "game.js")));
        Assert.Single(b.Current.Messages, m => m.Kind == MessageKind.User); // không lặp lại tin nhắn
        Assert.Equal(asked, b.Dialogs.Asked.Count);
        Assert.False(stopped.QuotaWait.IsWaiting);
        Assert.False(b.Current.IsWaitingQuota);
        Assert.Equal(2, b.Dialogs.Notified.Count);
        Assert.StartsWith("Claude đã hết hạn mức", b.Dialogs.Notified[0]);
        Assert.Contains("Sẽ tự làm tiếp lúc", b.Dialogs.Notified[0]);
        Assert.EndsWith("AI đã làm tiếp xong.", b.Dialogs.Notified[1]);

        await b.Main.Runs.UndoAsync(b.Current);
        await b.Main.Runs.UndoAsync(b.Current);
        Assert.Equal("san-co.txt", Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(b.Folder))));
    });

    [Fact]
    public Task Nhanh_thoi_cho_hoac_tu_bam_lam_tiep() => Test(true, async b =>
    {
        b.Tool(0).QuotaPause = TimeSpan.FromSeconds(1);
        b.Tool(0).Scenario = MockScenario.QuotaSoon;
        await b.SendAsync("làm");
        b.Run.QuotaWait.CancelWaitCommand.Execute(null);
        Assert.Equal((false, true), (b.Run.QuotaWait.IsWaiting, b.Run.QuotaWait.CanWait));
        await Task.Delay(1700);
        Assert.Equal((RunStatus.Failed, false), (b.Run.Info.Status, b.Main.Runs.IsBusy));
        await b.ClickAsync(b.Run.ContinueCommand);
        Assert.Equal(RunStatus.Done, b.Run.Info.Status);
        Assert.False(b.Run.CanContinue);
    });

    [Fact]
    public Task Nhanh_hoan_tac_hoac_gui_moi_thi_thoi_cho() => Test(true, async b =>
    {
        b.Tool(0).QuotaPause = TimeSpan.FromHours(1);
        b.Tool(0).Scenario = MockScenario.QuotaSoon;
        await b.SendAsync("làm");
        Assert.True(b.Current.IsWaitingQuota);
        await b.Main.Runs.UndoAsync(b.Current);
        Assert.Equal((false, false), (b.Current.IsWaitingQuota, b.Run.CanContinue));

        b.Tool(0).Scenario = MockScenario.QuotaSoon;
        await b.SendAsync("làm lại");
        Assert.True(b.Current.IsWaitingQuota);
        b.Tool(0).Scenario = MockScenario.Normal;
        await b.SendAsync("việc khác");
        Assert.False(b.Current.IsWaitingQuota);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Mo_lai_ung_dung_van_tu_lam_tiep(bool fast) => Test(fast, async b =>
    {
        b.Main.Settings.AutoRunPlan = true;
        b.Tool(0).QuotaPause = TimeSpan.FromSeconds(0.5);
        b.Tool(0).Scenario = MockScenario.QuotaSoon;
        await b.SendAsync("làm");
        Assert.True(b.Current.IsWaitingQuota);
        await b.ReopenAsync();
        b.Main.Settings.AutoRunPlan = true;
        b.Main.Runs.QuotaMargin = TimeSpan.Zero;
        foreach (var i in new[] { 0, 1, 2 }) b.Tool(i).Scenario = MockScenario.Normal;
        Assert.False(b.Main.Runs.IsBusy);
        await b.Main.RefreshToolsAsync();
        await DoneAsync(b);
        Assert.Single(b.Current.Messages, m => m.Kind == MessageKind.User);
    });

    [Fact]
    public Task Day_du_het_luc_lap_ke_hoach_roi_luc_viet_code() => Test(false, async b =>
    {
        b.Tool(0).QuotaPause = TimeSpan.FromSeconds(1);
        b.Tool(0).Scenario = MockScenario.QuotaSoon;
        await b.SendAsync("làm trang mẫu");
        Assert.Equal((RunStatus.Failed, true), (b.Run.Info.Status, b.Run.QuotaWait.IsWaiting));
        b.AssertUntouched();
        await DoneAsync(b, RunStatus.Waiting); // có kế hoạch rồi vẫn chờ duyệt như thường
        Assert.Contains("chờ bạn duyệt", b.Dialogs.Notified[^1]);

        b.Tool(0).Scenario = MockScenario.Normal;
        b.Tool(0).Scenario = MockScenario.QuotaSoon; // bắt đầu một lần hết hạn mức mới
        var plan = b.Current.Messages.OfType<PlanViewModel>().Last();
        await b.ClickAsync(plan.ApproveCommand);
        Assert.Equal((RunStatus.Failed, true), (b.Run.Info.Status, b.Current.IsWaitingQuota));
        var asked = b.Dialogs.Asked.Count;
        await DoneAsync(b);
        Assert.Equal(asked, b.Dialogs.Asked.Count);
        Assert.Contains("Rà soát đạt", b.Run.Text);
        Assert.True(File.Exists(Sample(b, "game.js")));
        Assert.False(b.Run.Info.Job!.Resumes);
    });

    [Fact]
    public Task Nhieu_AI_cung_het_thi_cho_gio_muon_nhat() => Test(false, async b =>
    {
        await b.SendAsync("làm");
        (b.Tool(0).QuotaPause, b.Tool(1).QuotaPause) = (TimeSpan.FromHours(1), TimeSpan.FromHours(3));
        b.Tool(0).Scenario = b.Tool(1).Scenario = MockScenario.QuotaSoon;
        await b.ClickAsync(b.Current.Messages.OfType<PlanViewModel>().Last().ApproveCommand);
        Assert.Equal(["claude", "codex"], b.Run.Info.Quotas.Select(q => q.ToolId).Order());
        Assert.Contains(QuotaWaitViewModel.Time(b.Run.Info.Quotas.Max(q => q.ResetsAt)!.Value), b.Run.QuotaWait.WaitNote);
        await UntilAsync(() => b.Dialogs.Notified.Count(n => n.Contains("hết hạn mức")) == 2, "mỗi AI phải được báo một lần");
    });

    [Fact]
    public Task Tat_trong_Cai_dat() => Test(true, async b =>
    {
        (b.Main.Settings.NotifyQuota, b.Main.Settings.AutoResume) = (false, false);
        b.Tool(0).Scenario = MockScenario.QuotaSoon;
        await b.SendAsync("làm");
        Assert.Empty(b.Dialogs.Notified);
        Assert.Equal((false, true, "có lỗi"), (b.Run.QuotaWait.IsWaiting, b.Run.QuotaWait.CanWait, b.Current.StatusText));
        b.Run.QuotaWait.WaitCommand.Execute(null); // vẫn chọn chờ riêng lần này được
        Assert.True(b.Current.IsWaitingQuota);
    });

    [Fact]
    public Task Loi_khac_thi_khong_cho_va_khong_co_nut_lam_tiep() => Test(true, async b =>
    {
        b.Tool(0).Scenario = MockScenario.MidRunError;
        await b.SendAsync("làm");
        Assert.Equal((false, false, false), (b.Run.CanContinue, b.Run.QuotaWait.IsWaiting, b.Run.QuotaWait.CanWait));
        Assert.Empty(b.Dialogs.Notified);
    });

    [Fact]
    public void Cau_lenh_lam_tiep_noi_ro_viec_dang_do()
    {
        var job = new RunJob { Request = "làm" };
        Assert.DoesNotContain(PromptTemplates.ResumeNote, PromptTemplates.Fast(job, null));
        Assert.Contains(PromptTemplates.ResumeNote, PromptTemplates.Fast(job with { Resumes = true }, null));
    }
}

/// <summary>AI dự phòng chọn sẵn trong bảng phân công.</summary>
public class TeamBackupTests
{
    private static TeamRowViewModel Row(Bench b, string id) => b.Team.Parts.Concat(b.Team.Steps).ElementAt(id switch { "logic" => 0, "ui" => 1, "images" => 2, TeamRun.LeadId => 3, _ => 4 });

    private static void Choose(Bench b, string id, string tool)
    {
        var backup = Row(b, id).Backup;
        Assert.True(backup.CanAdd);
        backup.AddCommand.Execute(null);
        backup.Picker!.SelectedTool = backup.Picker.Tools.Single(t => t.Tool.Id == tool);
        Assert.Equal(tool, b.Team.Run.Backup(id)!.ToolId);
    }

    [Fact]
    public Task Chon_bo_va_doi_AI_chinh() => TeamRunTests.Test(async b =>
    {
        await b.SendAsync();
        var row = Row(b, "ui"); // AI chính là Antigravity
        Assert.Equal((false, true), (row.Backup.HasBackup, row.Backup.CanAdd));
        row.Backup.AddCommand.Execute(null);
        Assert.Equal("Dự phòng", row.Backup.Picker!.RoleName);
        Assert.DoesNotContain(row.Backup.Picker.Tools, t => t.Tool.Id == "antigravity");
        row.Backup.Picker.SelectedTool = row.Backup.Picker.Tools.Single(t => t.Tool.Id == "claude");

        row.Picker.SelectedTool = row.Picker.Tools.Single(t => t.Tool.Id == "codex");
        Assert.Equal("claude", b.Team.Run.Backup("ui")!.ToolId); // đổi AI chính vẫn giữ AI dự phòng
        Assert.DoesNotContain(row.Backup.Picker!.Tools, t => t.Tool.Id == "codex");
        row.Picker.SelectedTool = row.Picker.Tools.Single(t => t.Tool.Id == "claude"); // trùng nhau thì AI dự phòng bị bỏ
        Assert.Null(b.Team.Run.Backup("ui"));
        Assert.True(row.Backup.CanAdd);

        row.Backup.AddCommand.Execute(null);
        row.Backup.RemoveCommand.Execute(null);
        Assert.Equal((false, null), (row.Backup.HasBackup, b.Team.Run.Backup("ui")));
        Assert.All(Row(b, "images").Picker.Tools, t => Assert.True(t.Tool.CanGenerateImages));
    });

    [Fact]
    public Task Chua_dang_nhap_thi_canh_bao_va_luu_duoc() => TeamRunTests.Test(async b =>
    {
        await b.SendAsync();
        Choose(b, "logic", "codex");
        b.Tool(1).Scenario = MockScenario.LoggedOut;
        await b.Main.RefreshToolsAsync();
        Assert.Contains("Dự phòng ChatGPT: chưa đăng nhập.", Row(b, "logic").Warning);
        await b.ReopenAsync();
        Assert.Equal("codex", b.Team.Run.Backup("logic")!.ToolId);
        Assert.Equal("codex", Row(b, "logic").Backup.Picker!.SelectedTool!.Tool.Id);
    });

    [Fact]
    public Task Het_han_muc_thi_AI_du_phong_lam_not() => TeamRunTests.Test(async b =>
    {
        b.Tool(2).QuotaPause = TimeSpan.FromHours(1);
        await b.SendAsync();
        Choose(b, "ui", "claude");
        b.Tool(2).Scenario = MockScenario.QuotaSoon;
        await b.ClickAsync(b.Team.StartCommand);
        Assert.Equal(["logic=Done", "ui=Done", "images=Done"], States(b));
        Assert.Equal((RunStatus.Done, false), (b.Run.Info.Status, b.Current.IsWaitingQuota));
        Assert.StartsWith("Claude", Step(b, "ui").Worker);
        Assert.Empty(b.Run.Info.Team!.Quotas);
        Assert.Null(b.Run.Info.Team.Backup("ui")); // đã dùng
        Assert.Contains("**Claude** (làm tiếp việc Antigravity làm dở), Giao diện", b.Current.Messages.OfType<AnswerViewModel>().Last().Text);
        Assert.Contains(b.Dialogs.Notified, n => n.StartsWith("Antigravity đã hết hạn mức") && n.EndsWith("Claude đang làm tiếp thay."));
        await b.Main.Runs.UndoAsync(b.Current); // vẫn là một lần hoàn tác
        Assert.Equal("san-co.txt", Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(b.Folder))));
    });

    [Fact]
    public Task AI_du_phong_cung_het_thi_cho_nhu_thuong() => TeamRunTests.Test(async b =>
    {
        (b.Tool(0).QuotaPause, b.Tool(2).QuotaPause) = (TimeSpan.FromHours(1), TimeSpan.FromHours(1));
        await b.SendAsync();
        Choose(b, "ui", "claude");
        Choose(b, "logic", "codex");
        b.Tool(0).Scenario = b.Tool(2).Scenario = MockScenario.LoggedOut;
        await b.Main.RefreshToolsAsync();
        b.Tool(2).Scenario = MockScenario.QuotaSoon;
        await b.Main.Tools[2].RefreshAsync(false);
        b.Tool(0).Scenario = MockScenario.Normal;
        await b.Main.Tools[0].RefreshAsync(false);
        b.Tool(0).Scenario = MockScenario.OutOfQuota;
        await b.Main.Tools[0].RefreshQuotaAsync();
        b.Dialogs.Answers["Sắp hết hạn mức"] = 0;
        await b.ClickAsync(b.Team.StartCommand);
        Assert.Equal(["logic=Done", "ui=Failed", "images=Done"], States(b));
        Assert.StartsWith("ChatGPT", Step(b, "logic").Worker);
        Assert.StartsWith("Antigravity", Step(b, "ui").Worker);
        Assert.True(Step(b, "ui").Assign!.IsWaiting);
        Assert.Equal("claude", b.Run.Info.Team!.Backup("ui")!.ToolId); // chưa dùng nên còn giữ
    });

    [Fact]
    public Task Truong_nhom_va_nguoi_ra_soat() => TeamRunTests.Test(async b =>
    {
        b.Tool(0).QuotaPause = TimeSpan.FromHours(1);
        await b.SendAsync();
        var review = Row(b, TeamRun.ReviewId);
        review.Picker.SelectedTool = review.Picker.Tools.Single(t => t.Tool.Id == "claude");
        foreach (var id in new[] { "logic", TeamRun.LeadId, TeamRun.ReviewId }) Choose(b, id, "antigravity");
        b.Tool(0).Scenario = MockScenario.QuotaSoon; // Claude hết ngay ở phần đầu, và vẫn hết tới lúc rà soát
        await b.ClickAsync(b.Team.StartCommand);
        Assert.Equal((RunStatus.Done, 1), (b.Run.Info.Status, b.Run.Info.Team!.FixRounds));
        Assert.StartsWith("Antigravity", b.Run.Steps.First(s => s.Kind == StepKind.Merge).Worker);
        Assert.All(b.Run.Steps.Where(s => s.Kind == StepKind.Review), s => Assert.StartsWith("Antigravity", s.Worker));
        Assert.Empty(b.Run.Info.Team.Quotas);
        Assert.Single(b.Dialogs.Notified, n => n.Contains("hết hạn mức")); // ba việc cùng dừng vì một AI
        Assert.Contains("Trưởng nhóm (Antigravity)", b.Current.Messages.OfType<AnswerViewModel>().Last().Text);
    });

    [Fact]
    public Task Viec_sua_loi() => TeamRunTests.Test(async b =>
    {
        await b.SendAsync();
        Choose(b, "logic", "antigravity");
        b.Tool(2).Scenario = MockScenario.MidRunError;
        await b.ClickAsync(b.Team.StartCommand);
        b.Tool(2).Scenario = MockScenario.Normal;
        b.Tool(1).Scenario = MockScenario.TooLong; // dừng đúng ở bước rà soát
        Step(b, "ui").Part!.RedoCommand.Execute(null);
        await UntilAsync(() => b.Run.Steps.Any(s => s is { Kind: StepKind.Review, State: StepState.Running }), "chưa rà soát");
        b.Main.Runs.Stop();
        await IdleAsync(b);
        b.Tool(1).Scenario = MockScenario.Normal;
        b.Tool(0).Scenario = MockScenario.OutOfQuota;
        await b.ClickAsync(b.Run.ContinueCommand);
        Assert.Equal((RunStatus.Done, 1), (b.Run.Info.Status, b.Run.Info.Team!.FixRounds));
        Assert.StartsWith("Antigravity", b.Run.Steps.Single(s => s.Kind == StepKind.Fix).Worker);
        Assert.StartsWith("Claude", Step(b, "logic").Worker);
        Assert.Contains("Luật chơi và tính điểm, Antigravity sửa", b.Current.Messages.OfType<AnswerViewModel>().Last().Text);
    });
}
