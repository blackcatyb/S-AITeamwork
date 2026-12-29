using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;
using AITeam.ViewModels;

namespace AITeam.Tests;

/// <summary>Kiểm tra bảng phân công bằng code, và việc gộp, bỏ phần.</summary>
public class TeamPlanTests
{
    private const string Folder = @"D:\Dự án\Game";
    private static readonly IReadOnlyList<IAiTool> Tools = ToolFactory.Create(new AppPaths(@"D:\x"), new AppSettings(), mock: true);

    private static TeamPart Part(string id, params string[] files) => new()
    {
        Id = id, Title = id.ToUpperInvariant(), Choice = new ToolChoice { ToolId = "claude" }, Files = files, Tasks = ["làm"]
    };

    private static TeamPlan Plan(params TeamPart[] parts) => new() { Summary = "Game", Parts = parts };

    private static string Check(TeamPlan plan) =>
        string.Join("\n", TeamPlanValidator.Check(plan, Folder, id => Tools.FirstOrDefault(t => t.Id == id)).Select(p => p.Text));

    [Theory]
    [InlineData("game.js", "game.js", true)]
    [InlineData("game.js", "GAME.JS", true)]
    [InlineData("src/*", "src/game.js", true)]
    [InlineData("src/*", "src/a/b.js", true)]
    [InlineData("src", "src/game.js", true)]
    [InlineData("src/*.js", "src/game.*", true)]
    [InlineData("*", "bất kỳ/file.txt", true)]
    [InlineData("a*c", "abd*", true)]
    [InlineData("a*c", "b*c", false)]
    [InlineData("src", "*/game.js", true)]
    [InlineData("src/*", "src2/game.js", false)]
    [InlineData("src/*.js", "src/game.css", false)]
    [InlineData("game.js", "game.json", false)]
    [InlineData("Ảnh/*", "ảnh/1.png", true)]
    public void Tim_mau_file_trung_nhau(string a, string b, bool same)
    {
        Assert.Equal(same, FilePattern.Overlaps(a, b));
        Assert.Equal(same, FilePattern.Overlaps(b, a));
    }

    [Fact]
    public void Mau_nhieu_dau_sao_khong_lam_treo()
    {
        var star = string.Concat(Enumerable.Repeat("a*", 60));
        Assert.False(FilePattern.Overlaps(star + "x", star + "y"));
    }

    [Theory]
    [InlineData(@".\src\game.js", "src/game.js")]
    [InlineData("src/", "src/*")]
    [InlineData("src/**", "src/**")]
    [InlineData("../ngoai.js", null)]
    [InlineData("a/../../b.js", null)]
    [InlineData("C:/Windows/a.dll", null)]
    [InlineData("/etc/a", null)]
    [InlineData("a.js:an", null)]
    [InlineData("a?.js", null)]
    [InlineData(".", null)]
    [InlineData(" ", null)]
    public void Chuan_hoa_duong_dan(string path, string? expected) => Assert.Equal(expected, FilePattern.Normalize(Folder, path));

    [Fact]
    public void Bang_dung_thi_khong_co_loi() => Assert.Equal("", Check(Plan(Part("a", "a.js"), Part("b", "b/*")) with { SharedFiles = ["package.json"], Entry = "b/index.html" }));

    [Fact]
    public void Bao_file_thuoc_hai_phan()
    {
        Assert.Contains("Phần \"A\" và Phần \"B\" cùng phụ trách src/* (trùng với src/Game.js).", Check(Plan(Part("a", "src/*"), Part("b", "src/Game.js"))));
        Assert.Contains("chỉ trưởng nhóm được sửa", Check(Plan(Part("a", "a.js", "Package.json"), Part("b", "b.js")) with { SharedFiles = ["package.json"] }));
    }

    [Fact]
    public void Bao_duong_dan_sai()
    {
        var text = Check(Plan(Part("a", "../a.js"), Part("b", "node_modules/b.js")) with { SharedFiles = ["C:/c.json"], Entry = "../x.html" });
        Assert.Contains("../a.js không phải đường dẫn tương đối", text);
        Assert.Contains("nằm trong thư mục node_modules", text);
        Assert.Contains("File dùng chung: C:/c.json", text);
        Assert.Contains("File chính phải là đường dẫn tương đối", text);
        Assert.Contains("chưa có và không phần nào phụ trách", Check(Plan(Part("a", "a.js"), Part("b", "b.js")) with { Entry = "index.html" }));
    }

    [Fact]
    public void Bao_quy_uoc_tro_toi_phan_khong_co_that()
    {
        var text = Check(Plan(Part("a", "a.js"), Part("b", "b.js")) with
        {
            Contract = new Contract
            {
                Interfaces = [new("start()", "x", ["y"], ""), new("end()", "a", ["b"], ""), new("end()", "b", ["a"], "")],
                Assets = [new("hinh.png", "a", 64, 64, true, null)]
            }
        });
        Assert.Contains("không có phần \"x\" để cung cấp", text);
        Assert.Contains("không có phần \"y\" để dùng", text);
        Assert.Contains("end() bị ghi 2 lần", text);
        Assert.Contains("Phần \"A\" không phụ trách file này", text);
    }

    [Fact]
    public void Phan_tao_anh_phai_dung_cong_cu_va_co_quy_uoc_anh()
    {
        var images = Part("i", "hinh/*") with { Role = TaskRole.Image };
        var plan = Plan(Part("a", "a.js"), images);
        var text = Check(plan);
        Assert.Contains("Claude không tạo được ảnh", text);
        Assert.Contains("quy ước chưa ghi ảnh nào cho hinh/*", text);

        plan = Plan(Part("a", "a.js"), images with { Choice = new ToolChoice { ToolId = "codex" } });
        Assert.Equal("", Check(plan with { Contract = new Contract { Assets = [new("hinh/1.png", "i", 64, 64, true, null)] } }));
        text = Check(plan with { Contract = new Contract { Assets = [new("hinh/1.svg", "i", 0, 64, true, null)] } });
        Assert.Contains("phải là .png hoặc .jpg", text);
        Assert.Contains("kích thước từ 16 đến 4096", text);
    }

    [Fact]
    public void Bao_so_phan_va_thong_tin_thieu()
    {
        Assert.Contains("bảng này có 1 phần", Check(Plan(Part("a", "a.js"))));
        Assert.Contains("bảng này có 6 phần", Check(Plan([.. Enumerable.Range(0, 6).Select(i => Part($"p{i}", $"{i}.js"))])));
        Assert.Contains("bị dùng 2 lần", Check(Plan(Part("a", "a.js"), Part("A", "b.js"))));
        var text = Check(Plan(Part("a", "a.js"), new TeamPart { Id = "b", Choice = new ToolChoice { ToolId = "lạ" } }));
        foreach (var expected in new[] { "chưa có tên", "chưa có việc cần làm", "chưa có file phụ trách", "không giao được cho \"lạ\"" }) Assert.Contains(expected, text);
        Assert.Equal("", Check(new TeamPlan { Summary = "nhỏ", Advice = new TeamAdvice(RunMode.Fast, "một file") }));
    }

    [Fact]
    public void Tinh_so_lan_goi()
    {
        var images = Part("i", "hinh/*") with { Role = TaskRole.Image };
        var plan = Plan(Part("a", "a.js"), Part("b", "b.js"), images) with
        {
            Contract = new Contract { Assets = [new("hinh/1.png", "i", 64, 64, true, null), new("hinh/2.png", "i", 64, 64, true, null)] }
        };
        Assert.Equal((6, 18), plan.Calls(2)); // hai phần code, hai ảnh, ghép, rà soát; mỗi vòng sửa nhiều nhất cũng chừng đó
        Assert.Equal((6, 6), plan.Calls(0));
    }

    [Fact]
    public void Chon_nguoi_ra_soat()
    {
        static string Pick(string[] writers, params string[] available) => TeamPlanner.PickReviewer(
            Plan([.. writers.Select(w => Part(w, w) with { Choice = new ToolChoice { ToolId = w } })]),
            new ToolChoice { ToolId = "claude" }, new ToolChoice { ToolId = "antigravity" }, available).ToolId;
        Assert.Equal("antigravity", Pick(["claude", "codex"], "claude", "codex", "antigravity"));
        Assert.Equal("codex", Pick(["claude", "antigravity"], "claude", "codex", "antigravity")); // người không viết code được ưu tiên
        Assert.Equal("antigravity", Pick(["claude", "codex", "antigravity"], "claude", "codex", "antigravity"));
        Assert.Equal("codex", Pick(["claude", "codex"], "claude", "codex"));
        Assert.Equal("claude", Pick(["claude"], "claude")); // chỉ có một tài khoản vẫn dùng được

        var run = new TeamRun { Plan = Plan(Part("a", "a.js")), Lead = new() { ToolId = "codex" }, Review = new() { ToolId = "claude" } };
        Assert.True(run.ReviewsOwnWork);
        Assert.False((run with { Review = new() { ToolId = "antigravity" } }).ReviewsOwnWork);
    }

    private static readonly TeamPlan Three = Plan(
        Part("a", "a.js"), Part("b", "b.js"), Part("c", "c.js")) with
    {
        Contract = new Contract { Interfaces = [new("f()", "a", ["b"], ""), new("g()", "b", ["c"], ""), new("h()", "c", ["a", "b"], "")] }
    };

    [Fact]
    public void Gop_hai_phan()
    {
        var plan = TeamPlanEditor.Merge(Three, "a", "b");
        Assert.Equal(["a", "c"], plan.Parts.Select(p => p.Id));
        Assert.Equal(("A và B", 2), (plan.Parts[0].Title, plan.Parts[0].Files.Count));
        Assert.Equal(["g() a>c", "h() c>a"], plan.Contract.Interfaces.Select(i => $"{i.Name} {i.Provider}>{string.Join(",", i.UsedBy)}")); // f() thành việc nội bộ
        Assert.Equal("", Check(plan));
    }

    [Fact]
    public void Bo_mot_phan()
    {
        var (plan, lost) = TeamPlanEditor.Remove(Three, "b");
        Assert.Equal(["g()"], lost);
        Assert.Equal(["h() c>a"], plan.Contract.Interfaces.Where(i => i.UsedBy.Count > 0).Select(i => $"{i.Name} {i.Provider}>{string.Join(",", i.UsedBy)}"));
        Assert.Equal("", Check(plan));
    }

    [Fact]
    public void Cua_so_sua_kiem_tra_lai_sau_moi_lan_go()
    {
        var edit = new TeamEditViewModel(Three, Folder, id => Tools.FirstOrDefault(t => t.Id == id));
        Assert.True(edit.CanSave);
        edit.Parts[1].Files = "A.js\r\nmoi/";
        Assert.False(edit.CanSave);
        Assert.Contains("cùng phụ trách", edit.Problems);
        edit.Parts[1].Files = "moi/";
        edit.Parts[1].Title = " Tên mới ";
        edit.Parts[1].Tasks = "một\n\nhai";
        Assert.True(edit.CanSave);
        Assert.Equal(("Tên mới", "moi/*", 2), (edit.Plan.Parts[1].Title, edit.Plan.Parts[1].Files[0], edit.Plan.Parts[1].Tasks.Count));

        Assert.False(edit.MergeCommand.CanExecute(null));
        edit.Parts[0].IsPicked = edit.Parts[1].IsPicked = true;
        Assert.True(edit.MergeCommand.CanExecute(null));
        edit.MergeCommand.Execute(null);
        Assert.Equal(["A và Tên mới", "C"], edit.Parts.Select(p => p.Title)); // phần đang gõ dở không bị mất khi gộp
        edit.Parts[0].RemoveCommand.Execute(null);
        Assert.Contains("còn cần: g()", edit.Note);
        Assert.Contains("bảng này có 1 phần", edit.Problems);
        Assert.False(edit.CanReplan);
        edit.Wish = "tách nhỏ hơn";
        Assert.True(edit.CanReplan);
    }

    [Fact]
    public void Doc_bang_phan_cong_tu_cau_tra_loi()
    {
        var before = Plan(Part("logic", "x.js") with { Choice = new ToolChoice { ToolId = "claude", Effort = "max" } });
        var request = new TeamPlanRequest(Tools, new RoleChoices { Code = new ToolChoice { ToolId = "codex", Model = "m" } }, before, "chia lại");
        const string answer = """
            Đây là bảng: { "summary": "Game", "entry": "index.html", "contract": { "assets": [], "rules": ["r"] },
              "parts": [ { "id": "logic", "title": "Luật", "type": "code", "tool": "claude", "files": ["src\\", "SRC/*"], "tasks": ["a"] },
                         { "id": "ui", "title": "Trang", "type": "code", "tool": "codex", "files": ["index.html"], "tasks": ["b"], "dependsOn": ["logic", "logic"] } ],
              "advice": { "mode": "full", "reason": "ít việc" } }
            """;
        var plan = TeamPlanner.Read(answer, Folder, request, out var problem)!;
        Assert.Equal("", problem);
        Assert.Equal(["src/*"], plan.Parts[0].Files);
        Assert.Equal(("max", "m"), (plan.Parts[0].Choice.Effort, plan.Parts[1].Choice.Model)); // giữ lựa chọn cũ của người dùng
        Assert.Equal(new TeamAdvice(RunMode.Full, "ít việc"), plan.Advice);

        Assert.Null(TeamPlanner.Read(answer.Replace("\"index.html\"]", "\"../index.html\"]"), Folder, request, out problem));
        Assert.Contains("../index.html", problem);
        Assert.Null(TeamPlanner.Read("tôi sẽ chia ba phần", Folder, request, out problem));
        Assert.Null(TeamPlanner.Read("""{ "summary": "x", "parts": "không phải mảng", "contract": 5 }""", Folder, request, out problem));
        // Công cụ chưa đăng nhập thì không được giao việc.
        Assert.Null(TeamPlanner.Read(answer, Folder, request with { Tools = [Tools[0]] }, out problem));
    }

    [Fact]
    public void Quy_uoc_viet_thanh_loi()
    {
        var plan = Three with { Contract = Three.Contract with { Assets = [new("1.png", "a", 64, 32, true, "Con mèo")], Rules = ["Quy tắc"] }, SharedFiles = ["package.json"] };
        var text = TeamText.FullContract(plan);
        Assert.Contains("`f()`: **A** làm, **B** dùng.", text);
        Assert.Contains("`1.png` 64×32, nền trong suốt: **A** làm. Con mèo", text);
        Assert.Contains("`package.json`", text);
        Assert.Contains("- Quy tắc", TeamText.ShortContract(plan));
        Assert.Contains("không dùng chung", TeamText.ShortContract(Plan()));
    }

    [Fact]
    public void Buoc_phan_cong_chi_duoc_doc()
    {
        var paths = new AppPaths(@"D:\x");
        var request = new RunRequest { Task = AiTask.TeamPlan, Prompt = "x", Folder = Folder, Choice = new ToolChoice { ToolId = "claude", Effort = "high" } };
        var claude = RunParserTests.Arguments(new ClaudeTool(paths, () => null), request);
        Assert.Equal("Read,Glob,Grep", claude[claude.IndexOf("--tools") + 1]);
        Assert.Contains("high", claude);
        var codex = RunParserTests.Arguments(new CodexTool(paths, () => null), request);
        Assert.Equal("read-only", codex[codex.IndexOf("--sandbox") + 1]);
        var antigravity = RunParserTests.Arguments(new AntigravityTool(paths, () => null), request);
        Assert.Equal("plan", antigravity[antigravity.IndexOf("--mode") + 1]);
    }
}

/// <summary>Chế độ Chia nhóm bằng công cụ giả lập, tới hết bước phân công.</summary>
public class TeamRunTests
{
    internal sealed class Bench : IDisposable
    {
        public TempFolder Temp { get; } = new();
        public FakeDialogs Dialogs { get; } = new();
        public AppPaths Paths { get; }
        public string Folder { get; }
        public MainViewModel Main { get; private set; }

        public Bench()
        {
            Paths = new AppPaths(Temp.Sub("dữ liệu"));
            Folder = Temp.Sub("Dự án");
            File.WriteAllText(Path.Combine(Folder, "san-co.txt"), "của tôi");
            Main = ProjectTests.CreateMain(Paths, Dialogs);
        }

        public async Task<Bench> OpenAsync()
        {
            Tool(2).Scenario = MockScenario.Normal;
            await Main.OpenFolderAsync(Folder);
            await Main.RefreshToolsAsync();
            Current.IsTeam = true;
            return this;
        }

        public async Task ReopenAsync()
        {
            Main.Close();
            Main = ProjectTests.CreateMain(Paths, Dialogs);
            await Main.StartAsync();
        }

        public ConversationViewModel Current => Main.Current!;
        public MockTool Tool(int index) => (MockTool)Main.Tools[index].Tool;
        public RunViewModel Run => Current.Messages.OfType<RunViewModel>().Last();
        public TeamViewModel Team => Current.Messages.OfType<TeamViewModel>().Last();
        public string? Error => Current.Messages.LastOrDefault(m => m.Kind == MessageKind.Error)?.Text;

        public async Task SendAsync(string text = "làm game nối hình có tính điểm và đếm giờ")
        {
            Current.Draft = text;
            await Main.SendAsync();
        }

        public async Task ClickAsync(RelayCommand? command)
        {
            Assert.NotNull(command);
            Assert.True(command.CanExecute(null));
            command.Execute(null);
            while (Main.Runs.IsBusy) await Task.Delay(10);
        }

        /// <summary>Tiêu chí của giai đoạn này: thư mục dự án không đổi gì, và không có lần chạy nào trong sổ hoàn tác.</summary>
        public void AssertUntouched()
        {
            Assert.Equal("san-co.txt", Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(Folder))));
            Assert.Equal("của tôi", File.ReadAllText(Path.Combine(Folder, "san-co.txt")));
            Assert.Empty(Current.Project.Runs);
        }

        public void Dispose() => Temp.Dispose();
    }

    internal static Task Test(Func<Bench, Task> test) => Ui.Run(async () =>
    {
        using var bench = new Bench();
        await test(await bench.OpenAsync());
    });

    [Fact]
    public Task Lap_bang_phan_cong_roi_cho_duyet() => Test(async b =>
    {
        await b.SendAsync();
        Assert.Equal([MessageKind.User, MessageKind.Team, MessageKind.Run], b.Current.Messages.Select(m => m.Kind));
        Assert.Equal(("Chờ bạn duyệt phân công", "chờ duyệt"), (b.Run.Title, b.Current.StatusText));
        Assert.Equal(("Phân công", "Claude · Cao"), (b.Run.Steps.Single().Name, b.Run.Steps.Single().Worker));
        Assert.Equal(["Luật chơi và tính điểm", "Giao diện", "Hình các con vật"], b.Team.Parts.Select(r => r.Title));
        Assert.Equal(["claude", "antigravity", "codex"], b.Team.Parts.Select(r => r.Picker.SelectedTool!.Tool.Id));
        Assert.Equal(["Ghép sản phẩm", "Rà soát"], b.Team.Steps.Select(r => r.Title));
        Assert.Equal(["claude", "codex"], b.Team.Steps.Select(r => r.Picker.SelectedTool!.Tool.Id)); // ChatGPT chỉ vẽ ảnh nên rà soát được khách quan
        Assert.Equal(["", "Antigravity, 7 ngày: sắp hết, còn 12%.", "", "", ""], b.Team.Parts.Concat(b.Team.Steps).Select(r => r.Warning)); // giả lập để sẵn Antigravity sắp hết
        Assert.Contains("từ 8 đến 24 lần gọi AI", b.Team.CallsText); // 2 phần code, 4 ảnh, ghép, rà soát
        Assert.Contains("startGame()", b.Team.ContractText);
        Assert.Same(b.Team, b.Current.Team);

        b.Team.ShowContractCommand!.Execute(null);
        Assert.Contains("hinh/meo.png", b.Dialogs.Shown);
        Assert.True(b.Team.StartCommand!.CanExecute(null)); // chưa bấm thì chưa có file nào thay đổi
        b.AssertUntouched();
    });

    [Fact]
    public Task Doi_AI_va_mo_lai_ung_dung_van_con() => Test(async b =>
    {
        await b.SendAsync();
        var codex = b.Main.Tools.Single(t => t.Tool.Id == "codex");
        b.Team.Parts[0].Picker.SelectedTool = codex;
        Assert.Contains("AI này rà soát cả phần do chính nó làm", b.Team.Steps[1].Warning);
        Assert.Equal("claude", b.Current.Model.Choices.Code.ToolId); // chỉ đổi trong bảng, không đổi lựa chọn ở ô nhập

        await b.ReopenAsync();
        Assert.True(b.Team.IsWaiting);
        Assert.Equal("codex", b.Team.Parts[0].Picker.SelectedTool!.Tool.Id);
        Assert.True(b.Current.IsTeam);
        Assert.True(b.Main.Roles.Single(r => r.Role == TaskRole.Lead).IsVisible);
    });

    [Fact]
    public Task Canh_bao_ngay_tai_dong() => Test(async b =>
    {
        await b.SendAsync();
        b.Tool(2).Scenario = MockScenario.LoggedOut;
        b.Tool(1).Scenario = MockScenario.OutOfQuota;
        await b.Main.RefreshToolsAsync();
        Assert.Equal("Antigravity: chưa đăng nhập.", b.Team.Parts[1].Warning);
        Assert.StartsWith("ChatGPT, ", b.Team.Parts[2].Warning);
        await b.ClickAsync(b.Team.StartCommand);
        Assert.Contains("Chưa bắt đầu được", b.Dialogs.Asked);
        Assert.Contains("Antigravity chưa đăng nhập", b.Dialogs.Messages[^1]);
    });

    [Fact]
    public Task Bang_sai_thi_truong_nhom_sua_mot_lan() => Test(async b =>
    {
        b.Tool(0).Scenario = MockScenario.TeamWrongOnce;
        await b.SendAsync();
        Assert.True(b.Team.IsWaiting);
        Assert.Contains(b.Run.Details, d => d.Text.Contains("cùng phụ trách mau-gia-lap/game.js"));

        b.Tool(0).Scenario = MockScenario.BadOutput;
        await b.SendAsync("làm game khác");
        Assert.Equal(RunStatus.Failed, b.Run.Info.Status);
        Assert.Contains("chưa hợp lệ hai lần nên đã dừng", b.Error);
        Assert.Equal("Chạy lại bước Phân công", b.Run.ContinueText);
        Assert.Null(b.Current.Team); // bảng cũ đã bỏ
        b.AssertUntouched();

        b.Tool(0).Scenario = MockScenario.Normal;
        await b.ClickAsync(b.Run.ContinueCommand);
        Assert.True(b.Team.IsWaiting);
    });

    [Fact]
    public Task Yeu_cau_nho_thi_khuyen_che_do_khac() => Test(async b =>
    {
        b.Tool(0).Scenario = MockScenario.TeamTooSmall;
        await b.SendAsync("đổi màu nút");
        Assert.True(b.Team is { HasAdvice: true, HasParts: false, CanForce: true });
        Assert.Contains("khuyên dùng chế độ Nhanh", b.Team.AdviceText);

        await b.ClickAsync(b.Team.ForceCommand); // vẫn muốn chia
        Assert.True(b.Team is { HasAdvice: false, HasParts: true, IsWaiting: true });

        await b.SendAsync("đổi màu nút");
        await b.ClickAsync(b.Team.SwitchCommand);
        Assert.True(b.Current.IsFast);
        Assert.Equal("đổi màu nút", b.Current.Draft);
        Assert.False(b.Team.IsWaiting);
        b.AssertUntouched();
    });

    [Fact]
    public Task Sua_va_chia_lai() => Test(async b =>
    {
        await b.SendAsync();
        b.Dialogs.EditingTeam = edit => edit.Parts[0].Title = "Luật chơi mới";
        await b.ClickAsync(b.Team.EditCommand);
        Assert.Equal("Luật chơi mới", b.Team.Parts[0].Title);

        b.Dialogs.EditingTeam = edit => edit.Parts[0].Files = "../ngoai.js"; // đang sai thì không lưu được
        await b.ClickAsync(b.Team.EditCommand);
        Assert.Equal("mau-gia-lap/game.js", b.Team.Parts[0].Files);

        b.Dialogs.EditingTeam = edit => (edit.Wish, edit.WantsReplan) = ("tách riêng kiểu dáng", true);
        await b.ClickAsync(b.Team.EditCommand);
        Assert.Equal(4, b.Team.Parts.Count);
        Assert.Equal("Màu sắc và bố cục", b.Team.Parts[2].Title);
        Assert.Equal(["Phân công=Done", "Phân công lại lần 1=Done"], b.Run.Steps.Select(s => $"{s.Name}={s.State}"));

        b.Tool(0).Scenario = MockScenario.BadOutput; // chia lại hỏng thì giữ bảng đang có
        await b.ClickAsync(b.Team.EditCommand);
        Assert.Equal((4, true), (b.Team.Parts.Count, b.Team.IsWaiting));
        Assert.Contains("vẫn được giữ nguyên", b.Run.Text);
        b.AssertUntouched();
    });

    [Fact]
    public Task Huy_va_dung() => Test(async b =>
    {
        await b.SendAsync();
        await b.ClickAsync(b.Team.CancelCommand);
        Assert.Equal((RunStatus.Stopped, false, false), (b.Run.Info.Status, b.Team.IsWaiting, b.Current.HasTeam));

        b.Tool(0).Scenario = MockScenario.TooLong;
        b.Current.Draft = "làm game";
        var sending = b.Main.SendAsync();
        while (!b.Run.IsRunning || b.Run.Steps.Count == 0) await Task.Delay(5);
        b.Main.Runs.Stop();
        await sending;
        Assert.Equal((RunStatus.Stopped, StepState.Stopped), (b.Run.Info.Status, b.Run.Steps[0].State));
        b.AssertUntouched();
    });

    [Fact]
    public Task Mot_tai_khoan_van_dung_duoc() => Test(async b =>
    {
        b.Tool(1).Scenario = b.Tool(2).Scenario = MockScenario.LoggedOut;
        await b.Main.RefreshToolsAsync();
        await b.SendAsync();
        Assert.All(b.Team.Parts.Concat(b.Team.Steps), r => Assert.Equal("claude", r.Picker.SelectedTool!.Tool.Id));
        Assert.Equal(2, b.Team.Parts.Count); // không ai vẽ được ảnh thì không có phần ảnh
        Assert.Contains("do chính nó làm", b.Team.Steps[1].Warning);
    });

    [Fact]
    public Task Truong_nhom_chi_hien_khi_chia_nhom() => Test(b =>
    {
        var lead = b.Main.Roles.Single(r => r.Role == TaskRole.Lead);
        Assert.True(lead.IsVisible);
        b.Current.IsFull = true;
        Assert.Equal((false, RunMode.Full, false), (lead.IsVisible, b.Main.Settings.LastMode, b.Current.IsTeam));
        b.Current.IsTeam = false; // nút tròn vừa bị bỏ chọn cũng gửi giá trị về
        Assert.True(b.Current.IsFull);
        return Task.CompletedTask;
    });

    [Fact]
    public void Du_lieu_cu_chua_co_truong_nhom_van_mo_duoc()
    {
        using var temp = new TempFolder();
        var file = Path.Combine(temp.Path, "cu.json");
        File.WriteAllText(file, """{ "mode": "Fast", "choices": { "code": { "toolId": "codex" } }, "messages": [ { "kind": "User", "text": "a" } ] }""");
        var old = JsonStore.Load<Conversation>(file)!;
        Assert.Equal((RunMode.Fast, "codex", "claude", "high"), (old.Mode, old.Choices.Code.ToolId, old.Choices.Lead.ToolId, old.Choices.Lead.Effort));
    }
}
