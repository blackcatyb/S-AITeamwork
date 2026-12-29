using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;
using AITeam.ViewModels;

namespace AITeam.Tests;

/// <summary>Xếp hàng chờ, bằng công cụ giả lập ở chế độ Nhanh.</summary>
public class QueueTests
{
    private const string Busy = "Đang có việc chạy";

    private sealed class Bench : IDisposable
    {
        public TempFolder Temp { get; } = new();
        public FakeDialogs Dialogs { get; } = new();
        public AppPaths Paths { get; }
        public MainViewModel Main { get; private set; }
        public string Folder { get; }

        public Bench()
        {
            Paths = new AppPaths(Temp.Sub("dữ liệu"));
            Folder = Temp.Sub("Dự án");
            Main = ProjectTests.CreateMain(Paths, Dialogs);
            Main.Settings.LastMode = RunMode.Fast;
        }

        public MockTool Claude => (MockTool)Main.Tools[0].Tool;

        /// <summary>Cuộc mới, gõ yêu cầu rồi bấm Gửi. Không chờ chạy xong.</summary>
        public async Task<(ConversationViewModel Conversation, Task Sent)> SendAsync(string text)
        {
            await Main.NewConversationAsync(Main.Projects[0]);
            Main.Current!.Draft = text;
            return (Main.Current, Main.SendAsync());
        }

        public async Task IdleAsync()
        {
            while (Main.Runs.IsBusy) await Task.Delay(10);
        }

        public MainViewModel Reopen()
        {
            Main.Close();
            return Main = ProjectTests.CreateMain(Paths, Dialogs);
        }

        public void Dispose() => Temp.Dispose();
    }

    private static Task Test(Func<Bench, Task> test) => Ui.Run(async () =>
    {
        using var bench = new Bench();
        await bench.Main.OpenFolderAsync(bench.Folder);
        await bench.Main.RefreshToolsAsync();
        await test(bench);
    });

    private static RunStatus? Status(ConversationViewModel conversation) => conversation.Messages.OfType<RunViewModel>().LastOrDefault()?.Info.Status;

    [Fact]
    public Task Chay_lan_luot_theo_thu_tu_gui() => Test(async b =>
    {
        var (first, running) = await b.SendAsync("một");
        var (second, sent) = await b.SendAsync("hai");
        await sent;
        var (third, _) = await b.SendAsync("ba");

        Assert.Equal([Busy, Busy], b.Dialogs.Asked.Where(t => t == Busy));
        Assert.Equal(("đang chạy", "đang chờ", "đang chờ"), (first.StatusText, second.StatusText, third.StatusText));
        Assert.Equal(("", "hai", "Hai"), (second.Draft, second.Queued!.Text, second.Title));
        Assert.Contains("sẽ chạy tiếp theo", second.QueueText);
        Assert.Contains("phía trước còn 1", third.QueueText);
        Assert.Empty(second.Messages); // chưa tới lượt thì chưa thành tin nhắn

        second.Draft = "gõ sẵn việc khác";
        await running;
        Assert.All([first, second, third], c => Assert.Equal((RunStatus.Done, false), (Status(c)!.Value, c.HasQueued)));
        Assert.Equal([first.Model.Id, second.Model.Id, third.Model.Id], b.Main.Projects[0].Runs.Select(r => r.ConversationId));
        Assert.Equal("gõ sẵn việc khác", second.Draft);
        Assert.False(b.Main.Runs.IsBusy);
        Assert.True(b.Main.Runs.CanUndo(third));
    });

    [Fact]
    public Task Huy_thi_giu_nguyen_o_nhap() => Test(async b =>
    {
        b.Dialogs.Answers[Busy] = 1;
        var (_, running) = await b.SendAsync("một");
        var (second, _) = await b.SendAsync("hai");
        Assert.Equal(("hai", false), (second.Draft, second.HasQueued));
        await running;
        Assert.Empty(second.Messages);
    });

    [Fact]
    public Task Moi_cuoc_chi_mot_yeu_cau_cho_va_bo_ra_duoc() => Test(async b =>
    {
        var (_, running) = await b.SendAsync("một");
        var (second, _) = await b.SendAsync("hai");
        second.Draft = "ba";
        await b.Main.SendAsync();
        Assert.Contains("Đã có yêu cầu chờ", b.Dialogs.Asked);
        second.CancelQueuedCommand.Execute(null);
        Assert.Equal(("hai\nba", false), (second.Draft, second.HasQueued));
        await running;
        Assert.Empty(second.Messages);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Viec_truoc_bi_dung_hoac_loi_thi_tam_giu_ca_hang(bool stop) => Test(async b =>
    {
        b.Claude.Scenario = stop ? MockScenario.TooLong : MockScenario.MidRunError;
        var (first, running) = await b.SendAsync("một");
        var (second, _) = await b.SendAsync("hai");
        while (Status(first) is null) await Task.Delay(5); // dừng khi đã chạy thật
        if (stop) b.Main.Runs.Stop();
        await running;
        Assert.Equal(stop ? RunStatus.Stopped : RunStatus.Failed, Status(first));
        Assert.Equal(stop ? "đã dừng" : "có lỗi", first.StatusText);
        Assert.Equal(("tạm giữ", "Yêu cầu đang tạm giữ, chưa chạy"), (second.StatusText, second.QueueText));
        Assert.Empty(second.Messages);

        b.Claude.Scenario = MockScenario.Normal;
        second.RunQueuedCommand.Execute(null);
        await b.IdleAsync();
        Assert.Equal((RunStatus.Done, false), (Status(second)!.Value, second.HasQueued));
    });

    [Fact]
    public Task Bam_chay_khi_dang_ban_thi_xep_lai_vao_hang() => Test(async b =>
    {
        b.Claude.Scenario = MockScenario.TooLong;
        var (_, running) = await b.SendAsync("một");
        var (second, _) = await b.SendAsync("hai");
        b.Main.Runs.Stop();
        await running;

        b.Claude.Scenario = MockScenario.Normal;
        var (_, third) = await b.SendAsync("ba");
        Assert.True(b.Main.Runs.IsBusy);
        second.RunQueuedCommand.Execute(null);
        Assert.Equal("đang chờ", second.StatusText);
        await third;
        Assert.Equal(RunStatus.Done, Status(second));
    });

    [Fact]
    public Task Mo_lai_ung_dung_van_con_yeu_cau_cho_nhung_khong_tu_chay() => Test(async b =>
    {
        var (first, running) = await b.SendAsync("một");
        var (second, _) = await b.SendAsync("hai");
        var id = second.Model.Id;
        Assert.True(b.Main.Runs.HasQueue);
        var main = b.Reopen(); // tắt giữa chừng
        await running;
        Assert.Empty(second.Messages); // đang tắt thì không chạy tiếp hàng chờ
        Assert.NotEqual(RunStatus.Running, Status(first));

        await main.StartAsync();
        var again = main.Projects[0].Conversations.Single(c => c.Model.Id == id);
        Assert.Equal(("hai", "tạm giữ", "Yêu cầu đang tạm giữ, chưa chạy"), (again.Queued!.Text, again.StatusText, again.QueueText));

        // Việc mới chạy xong cũng không kéo theo yêu cầu cũ.
        var (_, other) = await b.SendAsync("việc mới");
        await other;
        Assert.Empty(again.Messages);
        again.RunQueuedCommand.Execute(null);
        await b.IdleAsync();
        Assert.Equal(RunStatus.Done, Status(again));
    });

    [Fact]
    public Task Den_luot_ma_nguoi_dung_huy_thi_khong_mat_yeu_cau() => Test(async b =>
    {
        const string secrets = "Thư mục có file nhạy cảm";
        var (first, running) = await b.SendAsync("một");
        var (second, _) = await b.SendAsync("hai");
        while (Status(first) is null) await Task.Delay(5); // việc đầu đã qua bước kiểm tra thư mục
        File.WriteAllText(Path.Combine(b.Folder, ".env"), "x");
        b.Dialogs.Answers[secrets] = 1;
        b.Main.Select(first);
        await running;
        Assert.Equal(("hai", "tạm giữ"), (second.Queued!.Text, second.StatusText));
        Assert.Empty(second.Messages);
        Assert.Contains("Yêu cầu đến lượt ở \"Hai\"", b.Dialogs.Messages[b.Dialogs.Asked.IndexOf(secrets)]); // đang xem cuộc khác nên phải nói rõ
    });

    [Fact]
    public Task Cho_duyet_ke_hoach_khong_chan_hang_cho() => Test(async b =>
    {
        b.Main.Settings.LastMode = RunMode.Full;
        ((MockTool)b.Main.Tools[2].Tool).Scenario = MockScenario.Normal;
        await b.Main.RefreshToolsAsync();
        b.Main.Current!.IsFull = true;
        var (first, running) = await b.SendAsync("một");
        await b.Main.NewConversationAsync(b.Main.Projects[0]);
        var second = b.Main.Current!;
        second.IsFast = true;
        second.Draft = "hai";
        await b.Main.SendAsync();
        await running;
        Assert.Equal((RunStatus.Waiting, RunStatus.Done), (Status(first)!.Value, Status(second)!.Value));
    });

    [Fact]
    public Task Yeu_cau_cho_giu_file_dinh_kem_va_che_do() => Test(async b =>
    {
        var (_, running) = await b.SendAsync("một");
        await b.Main.NewConversationAsync(b.Main.Projects[0]);
        var second = b.Main.Current!;
        var file = Path.Combine(b.Temp.Path, "ghi chú.txt");
        File.WriteAllText(file, "x");
        await b.Main.Runs.AttachAsync(second, [file]);
        second.Draft = "hai";
        await b.Main.SendAsync();
        Assert.Empty(second.Attachments);
        second.IsFull = true; // đổi chế độ sau khi gửi không ảnh hưởng yêu cầu đã xếp hàng
        await running;
        Assert.Equal("ghi chú.txt", Path.GetFileName(Assert.Single(second.Messages[0].Model.Attachments)));
        Assert.Equal(RunStatus.Done, Status(second));
        Assert.DoesNotContain(second.Messages, m => m.Kind == MessageKind.Plan);
    });
}
