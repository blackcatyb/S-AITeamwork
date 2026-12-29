using System.Windows.Media.Imaging;
using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;
using AITeam.ViewModels;

namespace AITeam.Tests;

/// <summary>Đọc kế hoạch và kết quả rà soát do AI trả về.</summary>
public class AiJsonTests
{
    private const string Folder = @"D:\Dự án\Game";

    private static string PlanWith(string images, string entry = "\"index.html\"", string tasks = "[\"làm\"]") =>
        $$"""{ "summary": "Làm game", "productType": "game", "entry": {{entry}}, "codeTasks": {{tasks}}, "images": [{{images}}], "acceptance": ["chạy được"] }""";

    private static string Image(string file, string size = "\"width\": 64, \"height\": 64") =>
        $$"""{ "file": "{{file}}", {{size}}, "transparent": true, "description": "hình" }""";

    [Fact]
    public void Doc_duoc_ke_hoach_ca_khi_co_loi_dan_va_khoi_code()
    {
        var plan = AiJson.ReadPlan($"Đây là {{kế hoạch}}:\n```json\n{PlanWith(Image(@".\\assets\\logo.png"))}\n```\nXong.", Folder, out var problem);
        Assert.Equal("", problem);
        Assert.Equal(("Làm game", "game", "index.html"), (plan!.Summary, plan.ProductType, plan.Entry));
        Assert.Equal(new PlannedImage("assets/logo.png", 64, 64, true, "hình"), Assert.Single(plan.Images));
        Assert.Null(AiJson.ReadPlan(PlanWith("", "null"), Folder, out _)!.Entry);
    }

    [Theory]
    [InlineData("../ngoai.png")]
    [InlineData("C:/Windows/a.png")]
    [InlineData("a/../../b.png")]
    [InlineData("logo.svg")]
    [InlineData("logo.exe")]
    [InlineData("node_modules/a.png")]
    [InlineData(".git/a.png")]
    [InlineData("a.png:an")]
    public void Khong_nhan_duong_dan_anh_nguy_hiem(string file)
    {
        Assert.Null(AiJson.ReadPlan(PlanWith(Image(file)), Folder, out var problem));
        Assert.NotEqual("", problem);
    }

    [Fact]
    public void Khong_nhan_ke_hoach_sai()
    {
        string[] bad =
        [
            "không có JSON", "{}", PlanWith("", "\"../../x.html\""), PlanWith("", tasks: "[]"),
            PlanWith(Image("a.png", "\"width\": 0, \"height\": 64")), PlanWith(Image("a.png", "\"width\": \"to\", \"height\": 64")),
            PlanWith(Image("a.png") + "," + Image("A.png")), PlanWith(string.Join(",", Enumerable.Range(0, 21).Select(i => Image($"{i}.png"))))
        ];
        foreach (var text in bad)
        {
            Assert.Null(AiJson.ReadPlan(text, Folder, out var problem));
            Assert.NotEqual("", problem);
        }
    }

    [Fact]
    public void Doc_ket_qua_ra_soat()
    {
        var review = AiJson.ReadReview("""{"verdict":"fix","issues":[{"severity":"low","problem":"nhỏ"},{"severity":"HIGH","file":"a.js","problem":"nặng","suggestion":"sửa"}]}""", out _)!;
        Assert.Equal([Severity.High, Severity.Low], review.Issues.Select(i => i.Severity));
        Assert.Equal("nặng", Assert.Single(review.Blocking()).Problem);
        Assert.Contains("**Cần sửa 1 lỗi:**", PlanText.Describe(review));
        Assert.Empty(AiJson.ReadReview("""{"verdict":"pass"}""", out _)!.Issues);
        // Nói "đạt" nhưng vẫn nêu lỗi nặng thì vẫn phải sửa.
        Assert.Single(AiJson.ReadReview("""{"verdict":"pass","issues":[{"severity":"high","problem":"x"}]}""", out _)!.Blocking());

        foreach (var bad in new[] { "ổn", """{"verdict":"tốt"}""", """{"verdict":"fix","issues":[]}""", """{"verdict":"fix","issues":[{"severity":"7","problem":"x"}]}""", """{"verdict":"fix","issues":[{"severity":"high"}]}""" })
            Assert.Null(AiJson.ReadReview(bad, out _));
    }

    [Fact]
    public void Tham_so_buoc_chi_doc_khong_co_quyen_ghi()
    {
        var paths = new AppPaths(@"D:\x");
        foreach (var task in new[] { AiTask.Plan, AiTask.Review })
        {
            var request = new RunRequest { Task = task, Prompt = "x", Folder = Folder, Choice = new ToolChoice() };
            var claude = RunParserTests.Arguments(new ClaudeTool(paths, () => null), request);
            Assert.Equal("Read,Glob,Grep", claude[claude.IndexOf("--tools") + 1]);
            Assert.DoesNotContain("acceptEdits", claude);
            var codex = RunParserTests.Arguments(new CodexTool(paths, () => null), request);
            Assert.Equal("read-only", codex[codex.IndexOf("--sandbox") + 1]);
            var antigravity = RunParserTests.Arguments(new AntigravityTool(paths, () => null), request);
            Assert.Equal("plan", antigravity[antigravity.IndexOf("--mode") + 1]);
            Assert.DoesNotContain("-p", antigravity); // cờ này nuốt mất tham số đứng sau
        }
    }
}

/// <summary>Quy trình đầy đủ bằng công cụ giả lập.</summary>
public class FullRunTests
{
    private sealed class Bench : IDisposable
    {
        public TempFolder Temp { get; } = new();
        public FakeDialogs Dialogs { get; } = new();
        public MainViewModel Main { get; }
        public string Folder { get; }
        public AppPaths Paths { get; }

        public Bench()
        {
            Paths = new AppPaths(Temp.Sub("dữ liệu"));
            Folder = Temp.Sub("Dự án");
            Main = ProjectTests.CreateMain(Paths, Dialogs);
        }

        public async Task<Bench> OpenAsync()
        {
            Tool(2).Scenario = MockScenario.Normal; // công cụ rà soát mặc định chưa đăng nhập
            await Main.OpenFolderAsync(Folder);
            await Main.RefreshToolsAsync();
            Main.Current!.IsFull = true;
            return this;
        }

        public ConversationViewModel Current => Main.Current!;
        public MockTool Tool(int index) => (MockTool)Main.Tools[index].Tool;
        public RunViewModel Run => Current.Messages.OfType<RunViewModel>().Last();
        public PlanViewModel Plan => Current.Messages.OfType<PlanViewModel>().Last();
        public string At(string path) => Path.Combine(Folder, MockTool.SampleFolder, path);
        public string Steps => string.Join(" | ", Run.Steps.Select(s => $"{s.Model.Name}{(s.Kind == StepKind.Images ? $" {s.Model.Progress}" : "")}={s.State}"));
        public string? Error => Current.Messages.LastOrDefault(m => m.Kind == MessageKind.Error)?.Text;

        public async Task SendAsync(string text)
        {
            Current.Draft = text;
            await Main.SendAsync();
        }

        /// <summary>Bấm một nút và chờ việc chạy xong.</summary>
        public async Task ClickAsync(RelayCommand? command)
        {
            Assert.NotNull(command);
            Assert.True(command.CanExecute(null));
            command.Execute(null);
            while (Main.Runs.IsBusy) await Task.Delay(10);
        }

        public void Dispose() => Temp.Dispose();
    }

    private static Task Test(Func<Bench, Task> test) => Ui.Run(async () =>
    {
        using var bench = new Bench();
        await test(await bench.OpenAsync());
    });

    [Fact]
    public Task Du_moi_buoc_tu_ke_hoach_den_ra_soat_lai() => Test(async b =>
    {
        await b.SendAsync("làm trang mẫu");
        Assert.Equal([MessageKind.User, MessageKind.Plan, MessageKind.Run], b.Current.Messages.Select(m => m.Kind));
        Assert.Equal((RunStatus.Waiting, "chờ duyệt"), (b.Run.Info.Status, b.Current.StatusText));
        Assert.Empty(Directory.GetFileSystemEntries(b.Folder)); // chưa duyệt thì chưa ghi gì
        Assert.Empty(b.Current.Project.Runs);
        Assert.True(b.Plan.IsWaiting);
        Assert.Contains("mau-gia-lap/logo.png` 128×128, nền trong suốt", b.Plan.Text);
        Assert.False(b.Main.Runs.IsBusy);

        await b.ClickAsync(b.Plan.ApproveCommand);
        Assert.Equal("Lập kế hoạch=Done | Sao lưu=Done | Viết code=Done | Tạo ảnh 2/2=Done | Rà soát=Done | Sửa lỗi lần 1=Done | Rà soát lại lần 1=Done", b.Steps);
        Assert.Equal((RunStatus.Done, "6 file mới. Rà soát đạt."), (b.Run.Info.Status, b.Run.Text));
        Assert.Equal([MessageKind.User, MessageKind.Plan, MessageKind.Assistant, MessageKind.Review, MessageKind.Assistant, MessageKind.Review, MessageKind.Run],
            b.Current.Messages.Select(m => m.Kind));
        Assert.DoesNotContain(b.Current.Messages, m => m.Text.Contains("\"verdict\"") || m.Text.Contains("\"summary\"")); // không hiện mã JSON
        Assert.False(b.Plan.IsWaiting);
        Assert.False(b.Run.CanContinue);
        Assert.Equal("mau-gia-lap/index.html", b.Run.Info.Product);
        Assert.Equal(["Claude · Mặc định", "ChatGPT · Mặc định", "Antigravity · Mặc định"], b.Run.Steps.Skip(2).Take(3).Select(s => s.Worker));

        // Ảnh giả lập 640×360 được thu nhỏ vừa khung, giữ tỉ lệ.
        Assert.Equal((128, 72), Size(b.At("logo.png")));
        Assert.Equal((320, 180), Size(b.At("anh/nen.png")));

        // Khối tiến độ: ảnh nhỏ, số lỗi tìm thấy và thời gian từng bước.
        var images = b.Run.Steps.Single(s => s.Kind == StepKind.Images);
        while (images.Thumbs.Any(t => t.IsEmpty)) await Task.Delay(10);
        Assert.Equal(["mau-gia-lap/logo.png", "mau-gia-lap/anh/nen.png"], images.Thumbs.Select(t => t.File));
        Assert.Equal(("Tạo ảnh", "Đã xong 2/2 ảnh", ""), (images.Name, images.Note, images.MoreThumbs));
        Assert.Equal(["Rà soát: tìm thấy 1 lỗi", "Rà soát lại lần 1: không có lỗi"], b.Run.Steps.Where(s => s.Kind == StepKind.Review).Select(s => s.Name));
        Assert.False(Directory.Exists(b.Paths.ImageWork) && Directory.EnumerateFileSystemEntries(b.Paths.ImageWork).Any());

        await b.Main.Runs.UndoAsync(b.Current);
        Assert.Empty(Directory.GetFileSystemEntries(b.Folder));
        Assert.All(images.Thumbs, t => Assert.True(t.IsEmpty)); // ảnh không còn trong thư mục thì không hiện nữa
    });

    [Fact]
    public Task Nhieu_anh_thi_chi_hien_sau_o_dau() => Ui.Run(async () =>
    {
        using var temp = new TempFolder();
        File.WriteAllText(Path.Combine(temp.Path, "0.png"), "không phải ảnh");
        var job = new RunJob
        {
            Plan = new Plan { Images = [.. Enumerable.Range(0, 12).Select(i => new PlannedImage($"{i}.png", 64, 64, false, ""))] },
            ImagesDone = ["0.png", "1.png"]
        };
        var step = new StepViewModel(new RunStep { Kind = StepKind.Images, Name = "Tạo ảnh" });
        await step.LoadThumbsAsync(temp.Path, job, undone: false);
        await step.LoadThumbsAsync(temp.Path, job, undone: false); // gọi lại không thêm ô trùng
        Assert.Equal((6, "+6"), (step.Thumbs.Count, step.MoreThumbs));
        Assert.All(step.Thumbs, t => Assert.True(t.IsEmpty)); // ảnh hỏng hoặc đã mất thì để ô trống
    });

    [Fact]
    public void Cot_thoi_gian_cua_tung_buoc()
    {
        var start = DateTimeOffset.Now;
        string Time(StepState state, double seconds) =>
            new StepViewModel(new RunStep { State = state, StartedAt = start, FinishedAt = start.AddSeconds(seconds) }).TimeText;
        Assert.Equal(("01:48", "1:00:05", "Xong"), (Time(StepState.Done, 108), Time(StepState.Done, 3605), Time(StepState.Done, 0.2)));
        Assert.Equal(("Lỗi", "Đã dừng"), (Time(StepState.Failed, 30), Time(StepState.Stopped, 30)));
        Assert.Equal("Chờ", new StepViewModel(new RunStep()).TimeText);
        Assert.Equal("Xong", new StepViewModel(new RunStep { State = StepState.Done }).TimeText); // dữ liệu cũ không có giờ
        Assert.Equal("01:32", new StepViewModel(new RunStep { State = StepState.Running, StartedAt = DateTimeOffset.Now.AddSeconds(-92.3) }).TimeText);
    }

    private static (int, int) Size(string file)
    {
        using var stream = File.OpenRead(file);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        return (frame.PixelWidth, frame.PixelHeight);
    }

    [Fact]
    public Task Yeu_cau_tiep_theo_khong_can_anh_va_tu_chay() => Test(async b =>
    {
        b.Main.Settings.AutoRunPlan = true;
        await b.SendAsync("làm");
        Assert.Equal(RunStatus.Done, b.Run.Info.Status);
        var session = b.Current.Model.Sessions["claude"];
        Assert.Equal(["claude"], b.Current.Model.Sessions.Keys); // phiên của bên tạo ảnh và rà soát không lẫn vào cuộc trò chuyện

        await b.SendAsync("đổi nền");
        Assert.DoesNotContain("Tạo ảnh", b.Steps);
        Assert.Equal(session, b.Current.Model.Sessions["claude"]);
        Assert.Equal(RunStatus.Done, b.Run.Info.Status);
        Assert.True(b.Main.Runs.CanUndo(b.Current));
    });

    [Fact]
    public Task Het_vong_sua_thi_khong_bao_la_xong_va_sua_tiep_duoc() => Test(async b =>
    {
        b.Main.Settings.AutoRunPlan = true;
        b.Tool(2).Scenario = MockScenario.NeverPasses;
        await b.SendAsync("làm");
        Assert.Equal(2, b.Run.Steps.Count(s => s.Kind == StepKind.Fix));
        Assert.Equal((RunStatus.Incomplete, "còn lỗi"), (b.Run.Info.Status, b.Current.StatusText));
        Assert.Contains("Rà soát còn 1 lỗi chưa sửa.", b.Run.Text);
        Assert.Equal("Sửa tiếp các lỗi còn lại", b.Run.ContinueText);

        b.Tool(2).Scenario = MockScenario.Normal;
        await b.ClickAsync(b.Run.ContinueCommand);
        Assert.Equal(RunStatus.Done, b.Run.Info.Status);
        Assert.EndsWith("Sao lưu=Done | Sửa lỗi lần 3=Done | Rà soát lại lần 3=Done", b.Steps);
    });

    [Fact]
    public Task Khong_sua_vong_nao_khi_dat_bang_0() => Test(async b =>
    {
        b.Main.Settings.AutoRunPlan = true;
        b.Main.Settings.FixRounds = 0;
        await b.SendAsync("làm");
        Assert.DoesNotContain(b.Run.Steps, s => s.Kind == StepKind.Fix);
        Assert.Equal(RunStatus.Incomplete, b.Run.Info.Status);
    });

    [Fact]
    public Task Thieu_anh_thi_bao_ro_va_tao_lai_rieng_anh_do() => Test(async b =>
    {
        b.Main.Settings.AutoRunPlan = true;
        b.Tool(1).Scenario = MockScenario.MissingImage;
        await b.SendAsync("làm");
        Assert.Contains("Tạo ảnh 1/2=Failed", b.Steps);
        Assert.Contains("mau-gia-lap/anh/nen.png", b.Error);
        Assert.Equal((RunStatus.Incomplete, "Tạo lại ảnh thiếu"), (b.Run.Info.Status, b.Run.ContinueText));
        var code = File.ReadAllText(b.At("game.js"));
        var logo = File.GetLastWriteTimeUtc(b.At("logo.png"));

        await b.ClickAsync(b.Run.ContinueCommand);
        Assert.Equal((RunStatus.Done, "1 file mới. Rà soát đạt."), (b.Run.Info.Status, b.Run.Text));
        Assert.True(File.Exists(b.At("anh/nen.png")));
        Assert.Equal(code, File.ReadAllText(b.At("game.js"))); // không làm lại phần đã xong
        Assert.Equal(logo, File.GetLastWriteTimeUtc(b.At("logo.png")));
        Assert.Equal(1, b.Current.Messages.OfType<RunViewModel>().Count(r => r.ContinueCommand is null && r.Info.Status == RunStatus.Incomplete));

        await b.Main.Runs.UndoAsync(b.Current);
        await b.Main.Runs.UndoAsync(b.Current);
        Assert.Empty(Directory.GetFileSystemEntries(b.Folder));
    });

    [Fact]
    public Task File_khong_phai_anh_thi_khong_dua_vao_du_an() => Test(async b =>
    {
        b.Main.Settings.AutoRunPlan = true;
        b.Tool(1).Scenario = MockScenario.BadOutput;
        await b.SendAsync("làm");
        Assert.Contains("không phải ảnh", b.Error);
        Assert.Empty(Directory.GetFiles(b.Folder, "*.png", SearchOption.AllDirectories));
    });

    [Fact]
    public Task Het_han_muc_thi_dung_giu_phan_da_xong_va_doi_cong_cu_duoc() => Test(async b =>
    {
        await b.SendAsync("làm");
        b.Dialogs.Answers["Sắp hết hạn mức"] = 0;
        b.Tool(0).Scenario = MockScenario.OutOfQuota;
        await b.ClickAsync(b.Plan.ApproveCommand);
        Assert.Equal((RunStatus.Failed, "Chạy lại bước Viết code"), (b.Run.Info.Status, b.Run.ContinueText));
        Assert.Contains("Claude đã hết hạn mức. Hạn mức được đặt lại lúc", b.Error);
        Assert.Contains("Tạo ảnh 2/2=Done", b.Steps); // bên tạo ảnh vẫn làm nốt
        Assert.Contains("Rà soát=NotRun", b.Steps);
        Assert.Equal("claude", b.Current.Model.Choices.Code.ToolId); // không tự đổi công cụ

        b.Main.Roles[0].SelectedTool = b.Main.Tools[1];
        await b.ClickAsync(b.Run.ContinueCommand);
        Assert.Equal(RunStatus.Done, b.Run.Info.Status);
        Assert.Equal("ChatGPT · Mặc định", b.Run.Steps.Single(s => s.Kind == StepKind.Code).Worker);
    });

    [Theory]
    [InlineData(0, "kế hoạch sai định dạng hai lần", "Chạy lại bước Lập kế hoạch")]
    [InlineData(2, "kết quả rà soát sai định dạng hai lần", "Chạy lại bước Rà soát")]
    public Task Sai_dinh_dang_thi_thu_lai_mot_lan_roi_bao_loi(int tool, string error, string button) => Test(async b =>
    {
        b.Main.Settings.AutoRunPlan = true;
        b.Tool(tool).Scenario = MockScenario.BadOutput;
        await b.SendAsync("làm");
        Assert.Contains(error, b.Error);
        Assert.Equal((RunStatus.Failed, button), (b.Run.Info.Status, b.Run.ContinueText));
        Assert.Single(b.Run.Details, d => d.Text.Contains("làm lại một lần"));

        b.Tool(tool).Scenario = MockScenario.Normal;
        await b.ClickAsync(b.Run.ContinueCommand);
        Assert.Equal(RunStatus.Done, b.Run.Info.Status);
    });

    [Fact]
    public Task Sua_yeu_cau_giu_ca_phan_dang_go() => Test(async b =>
    {
        await b.SendAsync("làm game");
        b.Current.Draft = "ý mới";
        await b.ClickAsync(b.Plan.EditCommand);
        Assert.Equal("làm game\ný mới", b.Current.Draft);
        Assert.Equal(RunStatus.Stopped, b.Run.Info.Status);
        Assert.False(b.Plan.IsWaiting);
        await b.Main.SendAsync();
        Assert.Equal(1, b.Current.Messages.OfType<PlanViewModel>().Count(p => p.IsWaiting));
    });

    [Fact]
    public Task Dung_khi_dang_chay_song_song_roi_chay_lai() => Test(async b =>
    {
        await b.SendAsync("làm");
        b.Tool(0).Scenario = MockScenario.TooLong;
        b.Tool(1).Scenario = MockScenario.TooLong;
        b.Plan.ApproveCommand!.Execute(null);
        while (b.Run.Steps.Count(s => s is { State: StepState.Running, HasCurrent: true }) < 2 || b.Current.Files.Count < 5) await Task.Delay(10);
        Assert.StartsWith("Đã xong 0/2 ảnh. Đang tạo ", b.Run.Steps.Single(s => s.Kind == StepKind.Images).Note);
        b.Main.Runs.Stop();
        while (b.Main.Runs.IsBusy) await Task.Delay(10);
        Assert.Equal((RunStatus.Stopped, "Chạy lại bước Viết code, Tạo ảnh"), (b.Run.Info.Status, b.Run.ContinueText));

        File.WriteAllText(b.At("của tôi.txt"), "tôi viết giữa hai lần chạy");
        b.Tool(0).Scenario = b.Tool(1).Scenario = MockScenario.Normal;
        await b.ClickAsync(b.Run.ContinueCommand);
        Assert.Equal(RunStatus.Done, b.Run.Info.Status);
        await b.Main.Runs.UndoAsync(b.Current); // hoàn tác lần chạy lại không đụng tới file người dùng viết ở giữa
        Assert.Equal("tôi viết giữa hai lần chạy", File.ReadAllText(b.At("của tôi.txt")));
        Assert.False(b.Run.CanContinue); // đã hoàn tác thì không chạy tiếp từ kết quả không còn nữa
    });

    [Fact]
    public Task Cong_cu_chua_dung_duoc_thi_hoi_bo_qua_hay_huy() => Test(async b =>
    {
        b.Tool(2).Scenario = MockScenario.NotInstalled;
        b.Tool(1).Scenario = MockScenario.LoggedOut;
        await b.Main.RefreshToolsAsync();
        b.Dialogs.Answers["Chưa rà soát được"] = 1;
        await b.SendAsync("làm");
        Assert.Equal("làm", b.Current.Draft); // hủy thì không mất nội dung
        Assert.Empty(b.Current.Messages);

        b.Dialogs.Answers["Chưa rà soát được"] = 0;
        b.Dialogs.Answers["Chưa tạo ảnh được"] = 1;
        await b.Main.SendAsync();
        await b.ClickAsync(b.Plan.ApproveCommand);
        Assert.Equal(RunStatus.Waiting, b.Run.Info.Status); // hủy thì kế hoạch vẫn chờ

        b.Dialogs.Answers["Chưa tạo ảnh được"] = 0;
        await b.ClickAsync(b.Plan.ApproveCommand);
        Assert.Equal((RunStatus.Done, "4 file mới. Không rà soát. Không tạo ảnh."), (b.Run.Info.Status, b.Run.Text));
    });

    [Fact]
    public Task Mo_lai_ung_dung_van_duyet_duoc_ke_hoach() => Test(async b =>
    {
        await b.SendAsync("làm");
        b.Main.Close();
        var reopened = ProjectTests.CreateMain(b.Paths, new FakeDialogs());
        ((MockTool)reopened.Tools[2].Tool).Scenario = MockScenario.Normal;
        await reopened.StartAsync();
        var plan = reopened.Current!.Messages.OfType<PlanViewModel>().Single();
        await b.ClickAsync(plan.ApproveCommand);
        while (reopened.Runs.IsBusy) await Task.Delay(10);
        Assert.Equal(RunStatus.Done, reopened.Current.Messages.OfType<RunViewModel>().Single().Info.Status);
        reopened.Close();

        // Đọc lại từ ổ đĩa: kế hoạch, kết quả rà soát và các bước vẫn còn.
        var saved = new ProjectStore(b.Paths).LoadConversations(reopened.Current.Model.ProjectId).Single();
        Assert.Equal(2, saved.Messages.Count(m => m.Review is not null));
        Assert.Equal(7, saved.Messages.Single(m => m.Run is not null).Run!.Steps.Count);
        Assert.Equal(1, saved.Messages.Single(m => m.Run is not null).Run!.Job!.FixRounds);
    });

    [Fact]
    public void Prompt_dung_vai_tro()
    {
        var job = new RunJob
        {
            Request = "làm game",
            Plan = new Plan { Summary = "Game", CodeTasks = ["viết"], Images = [new("a.png", 10, 20, true, "mèo")] },
            Review = new Review([new(Severity.High, "x.js", "hỏng", "sửa đi"), new(Severity.Low, null, "góp ý vặt", null)])
        };
        Assert.Contains("không tự tạo hay sửa chúng", PromptTemplates.Code(job, null));
        Assert.Contains("Lần này không tạo ảnh", PromptTemplates.Code(job with { SkipImages = true }, null));
        Assert.Contains("a.png", PromptTemplates.Image(job.Plan.Images[0], job.Plan));
        Assert.Contains("x.js: hỏng Gợi ý: sửa đi", PromptTemplates.Fix(job, null));
        Assert.DoesNotContain("góp ý vặt", PromptTemplates.Fix(job, null)); // lỗi nhẹ không sửa
        Assert.Contains("chưa tạo được", PromptTemplates.Review(job, ["x.js"], [], []));
        Assert.Contains("Không tạo, vẽ lại hay sửa file ảnh", PromptTemplates.Fix(job, null));
        Assert.Contains("Ứng dụng đã tự kiểm tra:\n- x.js: ổn", PromptTemplates.Review(job, ["x.js"], ["x.js: ổn"], []));
        Assert.Matches(@"--- Bắt đầu x\.html \((\w{8})\) ---\nalt=""Ổ bánh""\n--- Hết x\.html \(\1\) ---", PromptTemplates.Review(job, ["x.html"], [], [("x.html", "alt=\"Ổ bánh\"")]));
    }

    /// <summary>Lần chạy thật: AI xem qua cửa sổ lệnh nên báo nhầm chữ tiếng Việt và ảnh bị hỏng.</summary>
    [Fact]
    public void Tu_kiem_tra_chu_va_anh_de_bao_cho_ben_ra_soat()
    {
        using var temp = new TempFolder();
        var folder = temp.Sub("Dự án");
        File.WriteAllText(Path.Combine(folder, "đúng.html"), "Cà phê Sáng");
        File.WriteAllBytes(Path.Combine(folder, "sai.html"), [0x43, 0xE0, 0x20, 0x70, 0x68]);
        File.WriteAllText(Path.Combine(folder, "hỏng.html"), "C\uFFFD phê");
        File.WriteAllText(Path.Combine(folder, "a.png"), "không phải ảnh");
        var plan = new Plan { Images = [new("a.png", 10, 20, true, "mèo")] };
        Assert.Equal(["đúng.html: chữ UTF-8 hợp lệ, không có ký tự hỏng", "sai.html: không phải UTF-8 hợp lệ",
                "hỏng.html: có ký tự \uFFFD nằm trong chính file", "a.png: không mở được như một ảnh"],
            FileCheck.Describe(folder, ["đúng.html", "sai.html", "hỏng.html", "a.png", "không có.txt", "../ngoài.txt"], plan));

        // Gửi kèm nội dung: bỏ file hỏng mã, file ngoài dự án và file làm vượt tổng dung lượng.
        File.WriteAllText(Path.Combine(folder, "dài.txt"), new string('a', 60_000));
        File.WriteAllText(Path.Combine(temp.Path, "ngoài.txt"), "bí mật");
        Assert.Equal([("đúng.html", "Cà phê Sáng")], FileCheck.Contents(folder, ["đúng.html", "sai.html", "dài.txt", "../ngoài.txt", "không có.txt"]));
    }

    [Fact]
    public void Chi_lay_anh_trong_thu_muc_cua_dung_phien()
    {
        using var temp = new TempFolder();
        var folder = temp.Sub("phiên");
        File.WriteAllText(Path.Combine(folder, "cũ.png"), "1");
        File.SetLastWriteTimeUtc(Path.Combine(folder, "cũ.png"), DateTime.UtcNow.AddMinutes(-5));
        File.WriteAllText(Path.Combine(folder, "mới.png"), "2");
        File.WriteAllText(Path.Combine(folder, "ghi chú.txt"), "3");
        Assert.Equal(["mới.png", "cũ.png"], CodexTool.ImagesIn(folder).Select(Path.GetFileName));
        Assert.Empty(CodexTool.ImagesIn(Path.Combine(temp.Path, "không có")));
    }
}
