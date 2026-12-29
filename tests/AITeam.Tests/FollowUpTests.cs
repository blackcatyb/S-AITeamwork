using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;
using AITeam.ViewModels;

namespace AITeam.Tests;

/// <summary>Gửi tiếp khi AI đang làm, gợi ý, mức đã tốn, góp ý nhỏ và quyền của dự án, bằng công cụ giả lập.</summary>
public class FollowUpTests
{
    private static Task Test(Func<MainViewModel, FakeDialogs, ConversationViewModel, Task> test, RunMode mode = RunMode.Fast) => Ui.Run(async () =>
    {
        using var temp = new TempFolder();
        var dialogs = new FakeDialogs();
        var main = ProjectTests.CreateMain(new AppPaths(temp.Sub("dữ liệu")), dialogs);
        main.Settings.LastMode = mode;
        await main.OpenFolderAsync(temp.Sub("Dự án"));
        await main.RefreshToolsAsync();
        await test(main, dialogs, main.Current!);
        while (main.Runs.IsBusy) await Task.Delay(10);
        while (main.Current!.Messages.OfType<RunViewModel>().Any(r => r.Info.Usage.Any(u => !u.Measured))) await Task.Delay(10);
    });

    private static List<RunViewModel> Runs(ConversationViewModel c) => [.. c.Messages.OfType<RunViewModel>()];
    private static List<string> Said(ConversationViewModel c) => [.. c.Messages.Where(m => m.Kind == MessageKind.User).Select(m => m.Text)];

    private static async Task Started(ConversationViewModel c, int count = 1)
    {
        while (Runs(c).Count < count) await Task.Delay(2);
    }

    private static Task Send(MainViewModel main, string text)
    {
        main.Current!.Draft = text;
        Assert.True(main.SendCommand.CanExecute(null));
        return main.SendAsync();
    }

    /// <summary>Người rà soát mặc định của bản giả lập chưa đăng nhập, nên phải bật lên cho chế độ Đầy đủ.</summary>
    private static Task UseReviewer(MainViewModel main)
    {
        main.Tools.Select(t => t.Tool).OfType<MockTool>().Last().Scenario = MockScenario.Normal;
        return main.RefreshToolsAsync();
    }

    [Fact]
    public Task Gui_tiep_thi_cho_luot_va_gop_lai() => Test(async (main, dialogs, c) =>
    {
        var running = Send(main, "một");
        await Started(c);
        await Send(main, "hai");
        await Send(main, "ba");
        Assert.Equal(("", "hai\n\nba"), (c.Draft, c.Queued!.Text));
        Assert.Contains("sẽ chạy tiếp theo", c.QueueText);
        await running;
        Assert.Equal(["một", "hai\n\nba"], Said(c));
        Assert.All(Runs(c), r => Assert.Equal(RunStatus.Done, r.Info.Status));
        Assert.False(c.HasQueued);
        Assert.DoesNotContain(dialogs.Asked, a => a.Contains("chờ"));
    });

    /// <summary>Lúc chuyển sang việc kế tiếp mà ứng dụng tự coi là rảnh thì việc khác có thể chen vào chạy chồng lên.</summary>
    [Theory]
    [InlineData(FollowUp.Queue)]
    [InlineData(FollowUp.Steer)]
    public Task Giua_hai_viec_noi_nhau_van_la_dang_ban(FollowUp followUp) => Test(async (main, _, c) =>
    {
        main.Settings.FollowUp = followUp;
        var running = Send(main, "một");
        await Started(c);
        var idle = new List<int>();
        main.PropertyChanged += (_, _) => { if (!main.Runs.IsBusy) idle.Add(Runs(c).Count); };
        await Send(main, "hai");
        await running;
        Assert.Equal(["một", "hai"], Said(c));
        Assert.NotEmpty(idle);
        Assert.All(idle, runs => Assert.Equal(2, runs));
    });

    [Fact]
    public Task Dung_thi_tin_gui_tiep_duoc_tam_giu() => Test(async (main, _, c) =>
    {
        ((MockTool)main.Tools[0].Tool).Scenario = MockScenario.TooLong;
        var running = Send(main, "một");
        await Started(c);
        await Send(main, "hai");
        main.Runs.Stop();
        await running;
        Assert.True(c is { HasQueued: true, IsQueuePaused: true });
        Assert.Equal(["một"], Said(c));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Chuyen_huong_o_che_do_Nhanh(bool fromQueue) => Test(async (main, _, c) =>
    {
        main.Settings.FollowUp = fromQueue ? FollowUp.Queue : FollowUp.Steer;
        var mock = (MockTool)main.Tools[0].Tool;
        mock.Scenario = MockScenario.TooLong;
        var running = Send(main, "một");
        await Started(c);
        await Task.Delay(100);
        mock.Scenario = MockScenario.Normal;
        await Send(main, "đổi hướng");
        if (fromQueue)
        {
            Assert.True(c.SteerQueuedCommand.CanExecute(null));
            c.SteerQueuedCommand.Execute(null);
        }
        await running;
        Assert.Equal(["một", "đổi hướng"], Said(c));
        Assert.Equal(["Đã chuyển hướng", "Đã hoàn thành"], Runs(c).Select(r => r.Title));
        Assert.Contains(c.Messages, m => m.Kind == MessageKind.Assistant && m.Text.StartsWith("Đã đổi hướng theo tin nhắn mới."));
        Assert.Equal(("", false), (c.Draft, c.HasQueued));
        Assert.Equal(2, c.Project.Runs.Count); // hai bản sao lưu, hoàn tác được từng lần
    });

    [Fact]
    public Task Chuyen_huong_khi_dang_lap_ke_hoach_thi_lap_lai() => Test(async (main, _, c) =>
    {
        main.Settings.FollowUp = FollowUp.Steer;
        await UseReviewer(main);
        var mock = (MockTool)main.Tools[0].Tool;
        mock.Scenario = MockScenario.TooLong;
        var running = Send(main, "một");
        await Started(c);
        await Task.Delay(100);
        mock.Scenario = MockScenario.Normal;
        await Send(main, "đổi hướng");
        await running;
        Assert.Equal(["Đã chuyển hướng", "Chờ bạn duyệt kế hoạch"], Runs(c).Select(r => r.Title));
        Assert.Equal(("một", "đổi hướng"), (Runs(c)[1].Info.Job!.Request, Assert.Single(Runs(c)[1].Info.Job!.Steers)));
    }, RunMode.Full);

    [Fact]
    public Task Chuyen_huong_khi_dang_viet_code_thi_giu_ke_hoach() => Test(async (main, _, c) =>
    {
        main.Settings.FollowUp = FollowUp.Steer;
        await UseReviewer(main);
        await Send(main, "một");
        var mock = (MockTool)main.Tools[0].Tool;
        mock.Scenario = MockScenario.TooLong;
        c.Messages.OfType<PlanViewModel>().Single().ApproveCommand!.Execute(null);
        while (!Runs(c)[0].Steps.Any(s => s is { Kind: StepKind.Code, IsRunning: true })) await Task.Delay(2);
        await Task.Delay(60);
        mock.Scenario = MockScenario.Normal;
        await Send(main, "đổi hướng");
        while (main.Runs.IsBusy) await Task.Delay(10);
        Assert.Equal("Đã chuyển hướng", Runs(c)[0].Title);
        Assert.Single(c.Messages.OfType<PlanViewModel>());
        var job = Runs(c)[1].Info.Job!;
        Assert.Equal((true, "đổi hướng"), (job.CodeDone, Assert.Single(job.Steers)));
        Assert.Contains(Runs(c)[1].Steps, s => s is { Kind: StepKind.Review, State: StepState.Done });
    }, RunMode.Full);

    [Fact]
    public Task Gui_tiep_khong_tu_bo_ke_hoach_dang_cho_duyet() => Test(async (main, _, c) =>
    {
        await UseReviewer(main);
        var running = Send(main, "một");
        await Started(c);
        await Send(main, "hai");
        await running;
        Assert.Equal(RunStatus.Waiting, Assert.Single(Runs(c)).Info.Status);
        Assert.Contains("duyệt", c.QueueText);
        c.Messages.OfType<PlanViewModel>().Single().ApproveCommand!.Execute(null);
        while (main.Runs.IsBusy) await Task.Delay(10);
        Assert.Equal(["một", "hai"], Said(c)); // làm xong kế hoạch rồi mới tới tin nhắn sau
        Assert.True(Runs(c)[0].Info.Status is RunStatus.Done or RunStatus.Incomplete);
    }, RunMode.Full);

    [Fact]
    public Task Bo_ke_hoach_thi_tin_gui_tiep_khong_tu_chay() => Test(async (main, _, c) =>
    {
        await UseReviewer(main);
        var running = Send(main, "một");
        await Started(c);
        await Send(main, "hai");
        await running;
        c.Messages.OfType<PlanViewModel>().Single().EditCommand!.Execute(null);
        Assert.True(c is { HasQueued: true, IsQueuePaused: true, Draft: "một" });
    }, RunMode.Full);

    [Fact]
    public Task Bam_Dung_truoc_khi_kip_chuyen_huong_thi_tra_tin_ve_o_nhap() => Test(async (main, _, c) =>
    {
        main.Settings.FollowUp = FollowUp.Steer;
        ((MockTool)main.Tools[0].Tool).Scenario = MockScenario.TooLong;
        var running = Send(main, "một");
        await Started(c);
        await Send(main, "hai");
        main.Runs.Stop();
        await running;
        Assert.Equal(("hai", "Đã dừng"), (c.Draft, Assert.Single(Runs(c)).Title));
    });

    [Fact]
    public Task Goi_y_thanh_nut_va_khong_hien_trong_cau_tra_loi() => Test(async (main, _, c) =>
    {
        await Send(main, "một");
        Assert.Equal(2, c.Ideas.Count);
        Assert.True(c.ShowsIdeas);
        Assert.DoesNotContain(c.Messages, m => m.Text.Contains("goi-y"));
        c.Ideas[0].UseCommand.Execute(null);
        Assert.Equal(c.Ideas[0].Text, c.Draft);
        Assert.Single(Runs(c)); // chỉ đưa vào ô nhập, không tự gửi

        main.Settings.SuggestNext = false;
        await main.SendAsync();
        Assert.Empty(c.Ideas);
    });

    [Theory]
    [InlineData("Xong rồi.\n\n<goi-y>\n- Thêm nhạc\n* \"Đổi màu\"\n- a\n- b\n</goi-y>", "Xong rồi.", "Thêm nhạc|Đổi màu|a")]
    [InlineData("Xong rồi.\n<goi-y>\n- Thêm nh", "Xong rồi.", "Thêm nh")]
    [InlineData("Xong rồi.\n<goi", "Xong rồi.\n", "")]
    [InlineData("So sánh a < b", "So sánh a < b", "")]
    public void Tach_goi_y(string answer, string text, string ideas)
    {
        var (shown, found) = NextIdeas.Split(answer);
        Assert.Equal((text, ideas), (shown, string.Join("|", found)));
    }

    [Fact]
    public Task Hien_muc_da_ton() => Test(async (main, _, c) =>
    {
        await Send(main, "một");
        while (!Runs(c)[0].HasUsage) await Task.Delay(10);
        Assert.StartsWith("Claude: 1 lượt gọi. Hạn mức 5 giờ ", Runs(c)[0].UsageText);

        ((MockTool)main.Tools[0].Tool).Scenario = MockScenario.UnknownQuota;
        await Send(main, "hai");
        while (!Runs(c)[1].HasUsage) await Task.Delay(10);
        Assert.Equal("Claude: 1 lượt gọi. Hạn mức: Không rõ.", Runs(c)[1].UsageText);
    });

    [Fact]
    public void Viet_muc_da_ton()
    {
        var usage = new ToolUsage
        {
            Name = "Claude",
            Calls = 3,
            Before = [new("5 giờ", 93, null), new("7 ngày", 5, null), new("lạ", 1, null)],
            After = [new("5 giờ", 91.6, null), new("7 ngày", 100, null)]
        };
        Assert.Equal("Claude: 3 lượt gọi. Hạn mức 5 giờ còn 93% → 92%, 7 ngày vừa được đặt lại, còn 100%.", UsageText.Describe(usage));
    }

    [Fact]
    public void Nhac_buoc_chay_lau()
    {
        var start = DateTimeOffset.Now;
        RunStep Step(StepKind kind, string name, int seconds) =>
            new() { Kind = kind, Name = name, State = StepState.Done, StartedAt = start, FinishedAt = start.AddSeconds(seconds) };
        var (slow, ratio) = SlowStep.Find([Step(StepKind.Part, "Giao diện", 302), Step(StepKind.Part, "Logic", 32), Step(StepKind.Merge, "Ghép", 900)])!.Value;
        Assert.Equal("Giao diện", slow.Name);
        Assert.Contains("5 phút 2 giây, lâu gấp khoảng 9 lần các phần khác", SlowStep.Describe(slow, ratio, "Claude", "high"));
        Assert.Contains("mức Trung bình cho Claude", SlowStep.Describe(slow, ratio, "Claude", "high"));
        Assert.Contains("thấp nhất", SlowStep.Describe(slow, ratio, "Claude", "low"));
        Assert.Null(SlowStep.Find([Step(StepKind.Part, "a", 100), Step(StepKind.Part, "b", 5)]));   // chưa tới 3 phút
        Assert.Null(SlowStep.Find([Step(StepKind.Part, "a", 400), Step(StepKind.Part, "b", 300)])); // không chênh nhiều
        Assert.Null(SlowStep.Find([Step(StepKind.Code, "a", 4000)]));                               // không có gì để so
    }

    [Fact]
    public Task Chon_gop_y_nho_de_sua() => Test(async (main, _, c) =>
    {
        await UseReviewer(main);
        main.Settings.AutoRunPlan = true;
        await Send(main, "một");
        var review = c.Messages.OfType<ReviewViewModel>().Last();
        Assert.True(review is { HasMinor: true, CanFix: true });
        Assert.DoesNotContain(review.Minor[0].Issue.Problem, review.Text);
        Assert.False(review.FixCommand!.CanExecute(null)); // chưa chọn mục nào
        review.Minor[0].IsSelected = true;
        c.Draft = "đang gõ dở";
        review.FixCommand.Execute(null);
        while (main.Runs.IsBusy) await Task.Delay(10);
        Assert.Contains(review.Minor[0].Issue.Problem, Said(c)[^1]);
        Assert.Equal((2, "đang gõ dở"), (Runs(c).Count, c.Draft));
        Assert.False(review.CanFix); // đã có yêu cầu mới hơn
    }, RunMode.Full);

    [Fact]
    public Task Tang_quyen_phai_hoi_va_luu_theo_du_an() => Test((main, dialogs, c) =>
    {
        dialogs.Answer = 1;
        main.ChooseAccess(c.Project, ProjectAccess.Test);
        Assert.Equal(ProjectAccess.Edit, c.Project.Access);
        Assert.Contains("không có hàng rào cứng", dialogs.Messages[^1]);
        dialogs.Answer = 0;
        main.ChooseAccess(c.Project, ProjectAccess.Full);
        Assert.Equal("Quyền: Toàn quyền", c.Project.AccessText);
        var asked = dialogs.Asked.Count;
        main.ChooseAccess(c.Project, ProjectAccess.Edit); // giảm quyền thì không hỏi
        Assert.Equal(asked, dialogs.Asked.Count);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Co_quyen_thu_thi_buoc_ghi_file_moi_chay_lenh_va_mo_san_pham() => Test(async (main, _, c) =>
    {
        c.Project.Access = ProjectAccess.Test;
        await Send(main, "một");
        var details = Runs(c)[0].Details.Select(d => d.Text).ToList();
        Assert.Contains(details, d => d.Contains("node --check"));
        Assert.Contains(details, d => d.Contains("Thử sản phẩm: mở sản phẩm"));

        c.Project.Access = ProjectAccess.Edit;
        await Send(main, "hai");
        Assert.DoesNotContain(Runs(c)[1].Details, d => d.Text.Contains("node --check") || d.Text.Contains("Thử sản phẩm"));
    });
}
