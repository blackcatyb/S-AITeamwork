using System.Diagnostics;
using System.Text;
using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;
using AITeam.ViewModels;
using Activity = AITeam.Models.Activity;
using ActivityKind = AITeam.Models.ActivityKind;

namespace AITeam.Tests;

/// <summary>Đọc sự kiện của từng CLI và tham số khi chạy.</summary>
public class RunParserTests
{
    private const string Folder = @"D:\Dự án\Game";

    private static (List<AiEvent> Events, RunResult Result) Run(IRunParser parser, string lines, int exitCode = 0, string error = "")
    {
        var events = new List<AiEvent>();
        foreach (var line in lines.Split('\n'))
            if (JsonLines.TryParse(line, out var json)) events.AddRange(parser.Read(json));
        return (events, parser.Finish(exitCode, error));
    }

    private static string Answer(IEnumerable<AiEvent> events) => string.Concat(events.OfType<AnswerText>().Select(t => t.Text));

    [Fact]
    public void Codex_chay_xong()
    {
        var (events, result) = Run(new CodexRunParser(Folder), """
            chữ thường, không phải JSON
            {"type":"thread.started","thread_id":"abc-1"}
            {"type":"turn.started"}
            {"type":"su-kien-la","x":[1,2]}
            {"type":"item.started","item":{"id":"i1","type":"command_execution","command":"ls","status":"in_progress"}}
            {"type":"item.completed","item":{"id":"i1","type":"command_execution","command":"ls","aggregated_output":"a.txt","exit_code":1,"status":"failed"}}
            {"type":"item.completed","item":{"id":"i2","type":"file_change","changes":[{"path":"D:\\Dự án\\Game\\js\\game.js","kind":"add"},{"path":"cu.txt","kind":"delete"}],"status":"completed"}}
            {"type":"item.completed","item":{"id":"i3","type":"agent_message","text":"Đã xong"}}
            {"type":"turn.completed","usage":{"input_tokens":1}}
            """);
        Assert.Equal(RunFailure.None, result.Failure);
        Assert.Equal("abc-1", events.OfType<SessionStarted>().Single().SessionId);
        Assert.Equal("Đã xong", Answer(events));
        var activities = events.OfType<Activity>().ToList();
        Assert.Contains(activities, a => a is { Kind: ActivityKind.Create, Target: "js/game.js", State: ActivityState.Done });
        Assert.Contains(activities, a => a is { Kind: ActivityKind.Delete, Target: "cu.txt" });
        Assert.Contains(activities, a => a is { Kind: ActivityKind.Command, State: ActivityState.Failed, Output: "a.txt" });
    }

    [Theory]
    [InlineData("You've hit your usage limit.", RunFailure.OutOfQuota)]
    [InlineData("unexpected status 401 Unauthorized", RunFailure.NotLoggedIn)]
    [InlineData("stream disconnected", RunFailure.Other)]
    public void Codex_loi(string message, RunFailure expected)
    {
        var (_, result) = Run(new CodexRunParser(Folder), $$$"""{"type":"turn.failed","error":{"message":"{{{message}}}"}}""", 1);
        Assert.Equal(expected, result.Failure);
        Assert.Equal(message, result.Detail);
    }

    [Fact]
    public void Codex_loi_tam_thoi_roi_van_xong() =>
        Assert.Equal(RunFailure.None, Run(new CodexRunParser(Folder), "{\"type\":\"error\",\"message\":\"Reconnecting 1/5\"}\n{\"type\":\"turn.completed\"}").Result.Failure);

    [Fact]
    public void Khong_co_ket_qua_cuoi_thi_khong_coi_la_xong()
    {
        Assert.Equal(RunFailure.BadOutput, Run(new CodexRunParser(Folder), "").Result.Failure);
        Assert.Equal(RunFailure.BadOutput, Run(new ClaudeRunParser(Folder), "").Result.Failure);
        Assert.Equal(RunFailure.BadOutput, Run(new AntigravityRunParser(Folder), "").Result.Failure);
    }

    [Fact]
    public void Claude_chay_xong_va_tu_choi_quyen()
    {
        var (events, result) = Run(new ClaudeRunParser(Folder), """
            {"type":"system","subtype":"init","session_id":"s-1"}
            {"type":"stream_event","event":{"type":"message_start"}}
            {"type":"stream_event","event":{"type":"content_block_start","content_block":{"type":"text"}}}
            {"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":"Đang "}}}
            {"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":"sửa"}}}
            {"type":"assistant","message":{"content":[{"type":"text","text":"Đang sửa"}]}}
            {"type":"assistant","message":{"content":[{"type":"tool_use","id":"t1","name":"Edit","input":{"file_path":"D:\\Dự án\\Game\\game.js"}}]}}
            {"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"t1","is_error":false,"content":"ok"}]}}
            {"type":"result","subtype":"success","is_error":false,"result":"Đang sửa","permission_denials":[{"tool_name":"Bash"}]}
            """);
        Assert.Equal("Đang sửa", Answer(events)); // không bị lặp vì có cả từng mẩu lẫn bản đầy đủ
        Assert.Equal("s-1", events.OfType<SessionStarted>().Single().SessionId);
        Assert.Contains(events.OfType<Activity>(), a => a is { Id: "t1", Kind: ActivityKind.Edit, Target: "game.js" });
        Assert.Equal((RunFailure.None, 1), (result.Failure, result.DeniedActions));
    }

    [Fact]
    public void Claude_mat_phien_va_het_han_muc()
    {
        var missing = Run(new ClaudeRunParser(Folder), """{"type":"result","subtype":"error_during_execution","is_error":true,"errors":["No conversation found with session ID: 1"],"startup_failure_reason":"resume_target_not_found"}""", 1);
        Assert.Equal(RunFailure.SessionMissing, missing.Result.Failure);

        var limit = Run(new ClaudeRunParser(Folder), """
            {"type":"rate_limit_event","rate_limit_info":{"status":"rejected","resetsAt":1798500000}}
            {"type":"result","subtype":"success","is_error":true,"result":"Limit reached"}
            """, 1);
        Assert.Equal(RunFailure.OutOfQuota, limit.Result.Failure);
        Assert.Equal(1798500000, limit.Result.ResetsAt!.Value.ToUnixTimeSeconds());
    }

    [Fact]
    public void Antigravity_theo_tai_lieu()
    {
        var (events, result) = Run(new AntigravityRunParser(Folder), """
            {"event":"init","conversation_id":"c-1","init":{"model":"m"}}
            {"event":"step_update","step_update":{"step_type":"agent_response","text_delta":"Xin ","state":"ACTIVE"}}
            {"event":"step_update","step_update":{"step_type":"agent_response","text_delta":"chào","state":"DONE"}}
            {"event":"result","result":{"status":"SUCCESS"}}
            """);
        Assert.Equal("Xin chào", Answer(events));
        Assert.Equal("c-1", events.OfType<SessionStarted>().Single().SessionId);
        Assert.Equal(RunFailure.None, result.Failure);
    }

    [Theory]
    [InlineData("ERROR", "", RunFailure.Incomplete)]
    [InlineData("ACTIVE", "", RunFailure.Incomplete)]
    [InlineData("DONE", "", RunFailure.Incomplete)]
    [InlineData("ERROR", """{"event":"step_update","step_update":{"step_type":"agent_response","text_delta":"Xong","state":"DONE"}}""", RunFailure.None)]
    public void Antigravity_bo_do_ma_van_bao_thanh_cong(string state, string after, RunFailure expected)
    {
        var (events, result) = Run(new AntigravityRunParser(Folder), """
            {"event":"init","conversation_id":"c-1","init":{"model":"m"}}
            {"event":"step_update","step_update":{"step_index":2,"step_type":"tool","tool_name":"run_command","state":"TRANG_THAI","tool_info":{"parameters":{"CommandLine":"dir"}}}}
            CUOI
            {"event":"result","result":{"status":"SUCCESS"}}
            """.Replace("TRANG_THAI", state).Replace("CUOI", after));
        Assert.Equal(expected, result.Failure);
        Assert.Contains(events.OfType<Activity>(), a => a is { Kind: ActivityKind.Command, Target: "dir" });
    }

    /// <summary>Lấy tham số thật của một công cụ mà không chạy nó.</summary>
    internal static List<string> Arguments(CliTool tool, RunRequest request) =>
        [.. (IReadOnlyList<string>)tool.GetType().GetMethod("BuildRunArguments", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(tool, [request])!];

    [Fact]
    public void Tham_so_chay_khong_chua_yeu_cau_va_khong_bo_qua_quyen()
    {
        var paths = new AppPaths(@"D:\x");
        CliTool[] tools = [new ClaudeTool(paths, () => null), new CodexTool(paths, () => null), new AntigravityTool(paths, () => null)];
        foreach (var tool in tools)
            foreach (var session in new[] { null, "phien-1" })
            {
                var arguments = Arguments(tool, new RunRequest
                {
                    Prompt = "BÍ MẬT & calc", Folder = Folder, SessionId = session,
                    Choice = new ToolChoice { ToolId = tool.Id, Model = "mo-hinh", Effort = "high" }
                });
                Assert.DoesNotContain(arguments, a => a.Contains("BÍ MẬT"));
                Assert.DoesNotContain(arguments, a => a.Contains("dangerously") || a is "--continue" or "--last" or "--trust" or "-c");
                Assert.Equal(session is not null, arguments.Contains("phien-1"));
                Assert.Contains(arguments, a => a.Contains("mo-hinh"));
            }

        var antigravity = Arguments(tools[2], Request(Folder));
        Assert.Equal("""{"permissions":{"deny":["command(*)"]}}""", antigravity[antigravity.IndexOf("--settings") + 1]);
        var codex = Arguments(tools[1], new RunRequest { Prompt = "x", Folder = Folder, SessionId = "s", Choice = new ToolChoice { ToolId = "codex" }, Attachments = [@"D:\a.png", @"D:\b.txt"] });
        Assert.Equal(["exec", "--sandbox", "workspace-write", "--cd", Folder, "resume", "-i", @"D:\a.png", "--json", "--skip-git-repo-check", "s", "-"], codex);
    }

    /// <summary>CLI giả bằng PowerShell, để thử đường đi thật: tiến trình, stdin, sự kiện, dừng.</summary>
    private sealed class FakeCli(AppPaths paths, string script) : CliTool(paths, () => null)
    {
        protected override Uri VendorScript => new("https://vidu.vn/install.ps1");
        public override string Id => "gia";
        public override string DisplayName => "CLI giả";
        public override Uri InstallPage => new("https://vidu.vn");
        public override IReadOnlyList<string> LoginHosts => [];
        protected override string CommandName => "gia";
        protected override IEnumerable<string> KnownLocations() => [];
        protected override Task<AuthStatus> ReadAuthStatusAsync(CancellationToken cancel) => throw new NotSupportedException();
        public override Task LoginAsync(Action<LoginUpdate> onUpdate, CancellationToken cancel) => throw new NotSupportedException();
        public override Task LogoutAsync(CancellationToken cancel = default) => throw new NotSupportedException();
        public override Task<Quota> GetQuotaAsync(CancellationToken cancel = default) => throw new NotSupportedException();
        public override bool CanReadAttachment(string file) => false;
        protected override string RequirePath() => Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        protected override IRunParser CreateParser(RunRequest request) => new CodexRunParser(request.Folder);
        protected override IReadOnlyList<string> BuildRunArguments(RunRequest request) =>
            ["-NoProfile", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes("$ProgressPreference='SilentlyContinue';" + script))];
    }

    private static RunRequest Request(string folder) => new() { Prompt = "đổi nền sang màu xanh", Folder = folder, Choice = new ToolChoice { ToolId = "gia" } };

    [Fact]
    public async Task Chay_tien_trinh_that_ghi_file_vao_thu_muc()
    {
        using var temp = new TempFolder();
        var paths = new AppPaths(temp.Sub("dữ liệu"));
        var folder = temp.Sub("Dự án");
        var events = new List<AiEvent>();
        var result = await new FakeCli(paths, """
            $in = (New-Object IO.StreamReader([Console]::OpenStandardInput(), (New-Object Text.UTF8Encoding $false))).ReadToEnd()
            [IO.File]::WriteAllText((Join-Path (Get-Location).Path 'yêu cầu.txt'), "$in|$env:TEMP")
            Write-Output '{"type":"thread.started","thread_id":"p1"}'
            Write-Output '{"type":"turn.completed"}'
            """).RunAsync(Request(folder), events.Add, CancellationToken.None);
        Assert.Equal(RunFailure.None, result.Failure);
        Assert.Equal("p1", events.OfType<SessionStarted>().Single().SessionId);
        Assert.Equal($"đổi nền sang màu xanh|{paths.Temp}", File.ReadAllText(Path.Combine(folder, "yêu cầu.txt")));
    }

    [Fact]
    public async Task Dung_thi_tien_trinh_da_tat_han()
    {
        using var temp = new TempFolder();
        var started = new TaskCompletionSource<int>();
        using var cancel = new CancellationTokenSource();
        var running = new FakeCli(new AppPaths(temp.Sub("d")), "Write-Output ('{\"type\":\"thread.started\",\"thread_id\":\"' + $PID + '\"}'); Start-Sleep 60")
            .RunAsync(Request(temp.Sub("p")), e => { if (e is SessionStarted s) started.TrySetResult(int.Parse(s.SessionId)); }, cancel.Token);
        using var process = Process.GetProcessById(await started.Task.WaitAsync(TimeSpan.FromSeconds(30)));
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.True(process.HasExited);
    }
}

/// <summary>Sao lưu, theo dõi file và hoàn tác.</summary>
public class SnapshotTests
{
    private sealed class Bench : IDisposable
    {
        public TempFolder Temp { get; } = new();
        public FakeDialogs Dialogs { get; } = new();
        public AppPaths Paths { get; }
        public string Folder { get; }
        public Guid Project { get; } = Guid.NewGuid();
        public SnapshotService Service { get; }

        public Bench()
        {
            Paths = new AppPaths(Temp.Sub("dữ liệu"));
            Folder = Temp.Sub("Dự án của tôi");
            Service = new SnapshotService(Paths, Dialogs.Recycle);
        }

        public string At(string path) => Path.Combine(Folder, path);

        public void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(At(path))!);
            File.WriteAllText(At(path), text);
        }

        public Snapshot Backup() => Service.Create(Project, Guid.NewGuid(), Folder, FolderScanner.Scan(Folder), true, CancellationToken.None);

        public RunRecord Finish(Snapshot snapshot) => new()
        {
            Id = snapshot.RunId,
            Changes = FolderScanner.Compare(snapshot.State, Folder, deep: true),
            NewFolders = [.. FolderScanner.Scan(Folder).Folders.Except(snapshot.State.Folders)]
        };

        /// <summary>Mọi file, thư mục, nội dung và giờ sửa, để so sánh nguyên trạng.</summary>
        public string Picture() => string.Join("\n", Directory.GetFileSystemEntries(Folder, "*", SearchOption.AllDirectories).Order()
            .Select(p => File.Exists(p) ? $"{p}|{File.ReadAllText(p)}|{File.GetLastWriteTimeUtc(p).Ticks}" : p));

        public void Dispose() => Temp.Dispose();
    }

    [Fact]
    public void Hoan_tac_dua_thu_muc_ve_dung_nhu_cu()
    {
        using var bench = new Bench();
        bench.Write("index.html", "cũ");
        bench.Write("thư mục con/ảnh đẹp.txt", "ảnh");
        bench.Write("giữ nguyên.txt", "x");
        bench.Write("chỉ đọc.txt", "gốc");
        Directory.CreateDirectory(bench.At("trống/sâu"));
        var before = bench.Picture();
        var snapshot = bench.Backup();

        bench.Write("index.html", "mới");
        Directory.Delete(bench.At("thư mục con"), true);
        Directory.Delete(bench.At("trống"), true);
        bench.Write("assets/icons/1.svg", "<svg/>");
        Directory.CreateDirectory(bench.At("mới tạo"));
        bench.Write("chỉ đọc.txt", "đổi");
        File.SetAttributes(bench.At("chỉ đọc.txt"), FileAttributes.ReadOnly);

        var run = bench.Finish(snapshot);
        Assert.Equal(["assets/icons/1.svg", "chỉ đọc.txt", "index.html", "thư mục con/ảnh đẹp.txt"], run.Changes.Select(c => c.Path).Order(StringComparer.Ordinal));
        var items = SnapshotService.Plan(snapshot, run, bench.Folder);
        Assert.DoesNotContain(items, i => i.EditedByUser);
        Assert.Empty(bench.Service.Undo(bench.Project, snapshot, run, bench.Folder, items));
        Assert.Equal(before, bench.Picture());
        Assert.Equal(["1.svg=<svg/>"], bench.Dialogs.Recycled); // file mới vào Thùng rác, không xóa hẳn
        Assert.Empty(SnapshotService.Plan(snapshot, run, bench.Folder)); // làm lại lần nữa không đổi gì
    }

    [Fact]
    public void File_nguoi_dung_tu_sua_duoc_canh_bao_va_giu_ban_hien_tai()
    {
        using var bench = new Bench();
        bench.Write("a.txt", "cũ");
        bench.Write("b.txt", "cũ");
        var snapshot = bench.Backup();
        bench.Write("a.txt", "AI sửa");
        File.Delete(bench.At("b.txt"));
        bench.Write("c.txt", "AI tạo");
        var run = bench.Finish(snapshot);
        bench.Write("a.txt", "tôi sửa");
        bench.Write("b.txt", "tôi viết lại");
        bench.Write("c.txt", "tôi thêm");
        bench.Write("của tôi.txt", "không liên quan");

        var items = SnapshotService.Plan(snapshot, run, bench.Folder);
        Assert.Equal(3, items.Count(i => i.EditedByUser));
        bench.Service.Undo(bench.Project, snapshot, run, bench.Folder, items);
        Assert.Equal("cũ", File.ReadAllText(bench.At("a.txt")));
        Assert.False(File.Exists(bench.At("c.txt")));
        Assert.True(File.Exists(bench.At("của tôi.txt")));
        Assert.Equal(["a.txt=tôi sửa", "b.txt=tôi viết lại", "c.txt=tôi thêm"], bench.Dialogs.Recycled.Order());
    }

    [Fact]
    public void Sua_ma_giu_nguyen_kich_thuoc_va_gio_van_phat_hien()
    {
        using var bench = new Bench();
        bench.Write("a.txt", "1234");
        var time = File.GetLastWriteTimeUtc(bench.At("a.txt"));
        var snapshot = bench.Backup();
        bench.Write("a.txt", "5678");
        File.SetLastWriteTimeUtc(bench.At("a.txt"), time);
        Assert.Equal(ChangeKind.Modified, Assert.Single(bench.Finish(snapshot).Changes).Kind);
    }

    [Fact]
    public void Khong_di_theo_junction_va_bo_qua_thu_muc_lon()
    {
        using var bench = new Bench();
        bench.Write("node_modules/x/index.js", "x");
        bench.Write(".git/config", "x");
        bench.Write("src/bin/a.dll", "x");
        bench.Write("src/a.cs", "x");
        var outside = bench.Temp.Sub("ngoài");
        File.WriteAllText(Path.Combine(outside, "bí mật.txt"), "x");
        using (var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{bench.At("lien-ket")}\" \"{outside}\"") { CreateNoWindow = true, UseShellExecute = false })!)
            process.WaitForExit();
        Assert.True(Directory.Exists(bench.At("lien-ket")));
        try { Assert.Equal("src/a.cs", Assert.Single(FolderScanner.Scan(bench.Folder).Files).Path); }
        finally { Directory.Delete(bench.At("lien-ket")); }
    }

    [Fact]
    public void File_bi_khoa_thi_khong_cho_chay()
    {
        using var bench = new Bench();
        bench.Write("a.docx", "x");
        var state = FolderScanner.Scan(bench.Folder);
        using var locked = new FileStream(bench.At("a.docx"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var runId = Guid.NewGuid();
        var error = Assert.Throws<ToolException>(() => bench.Service.Create(bench.Project, runId, bench.Folder, state, true, CancellationToken.None));
        Assert.Contains("a.docx", error.Message);
        Assert.Null(bench.Service.Load(bench.Project, runId)); // không có bản kê dở dang
    }

    [Fact]
    public void Ban_sao_luu_thieu_file_thi_khong_doi_gi()
    {
        using var bench = new Bench();
        bench.Write("a.txt", "cũ");
        var snapshot = bench.Backup();
        bench.Write("a.txt", "mới");
        bench.Write("b.txt", "mới");
        var run = bench.Finish(snapshot);
        Directory.Delete(bench.Paths.Blobs(bench.Project), true);
        var items = SnapshotService.Plan(snapshot, run, bench.Folder);
        Assert.Throws<ToolException>(() => bench.Service.Undo(bench.Project, snapshot, run, bench.Folder, items));
        Assert.Equal(("mới", "mới"), (File.ReadAllText(bench.At("a.txt")), File.ReadAllText(bench.At("b.txt"))));
    }

    [Fact]
    public void Chi_giu_5_ban_va_don_noi_dung_thua()
    {
        using var bench = new Bench();
        bench.Write("chung.txt", "chung");
        for (var i = 0; i < 7; i++)
        {
            bench.Write("a.txt", $"bản {i}");
            bench.Backup();
            Thread.Sleep(5);
        }
        bench.Service.Prune(bench.Project);
        Assert.Equal(5, Directory.GetFiles(bench.Paths.Snapshots(bench.Project), "*.json").Length);
        Assert.Equal(6, Directory.GetFiles(bench.Paths.Blobs(bench.Project), "*", SearchOption.AllDirectories).Length); // 5 bản của a.txt và 1 file chung
    }

    [Fact]
    public void Thung_rac_that_nhan_file()
    {
        using var temp = new TempFolder();
        var file = Path.Combine(temp.Path, "AI Team kiểm thử thùng rác.txt");
        File.WriteAllText(file, "file của kiểm thử, xóa được");
        RecycleBin.Send([file]);
        Assert.False(File.Exists(file));
    }

    [Theory]
    [InlineData(".env", true)]
    [InlineData("config/.env.local", true)]
    [InlineData(".env.example", false)]
    [InlineData("khoa/server.pem", true)]
    [InlineData("id_rsa", true)]
    [InlineData("monkey.js", false)]
    public void Nhan_ra_file_nhay_cam(string path, bool expected) =>
        Assert.Equal(expected, FolderScanner.FindSecrets(new FolderState([new FileEntry(path, 1, default)], [])).Count == 1);
}

/// <summary>Toàn bộ chế độ Nhanh qua ViewModel, với công cụ giả lập.</summary>
public class FastModeTests
{
    private static async Task<(MainViewModel Main, FakeDialogs Dialogs, string Folder)> OpenAsync(TempFolder temp, MockScenario scenario = MockScenario.Normal)
    {
        var dialogs = new FakeDialogs();
        var main = ProjectTests.CreateMain(new AppPaths(temp.Sub("dữ liệu")), dialogs);
        var folder = temp.Sub("Dự án");
        await main.OpenFolderAsync(folder);
        await main.RefreshToolsAsync();
        main.Current!.IsFast = true;
        ((MockTool)main.Tools[0].Tool).Scenario = scenario;
        return (main, dialogs, folder);
    }

    private static RunViewModel LastRun(ConversationViewModel conversation) => conversation.Messages.OfType<RunViewModel>().Last();

    private static async Task SendAsync(MainViewModel main, string text)
    {
        main.Current!.Draft = text;
        await main.SendAsync();
    }

    [Fact]
    public Task Chay_roi_sua_tiep_roi_hoan_tac_ca_hai() => Ui.Run(async () =>
    {
        using var temp = new TempFolder();
        var (main, dialogs, folder) = await OpenAsync(temp);
        File.WriteAllText(Path.Combine(folder, "của tôi.txt"), "giữ");
        var conversation = main.Current!;

        await SendAsync(main, "làm trang mẫu");
        Assert.Equal([MessageKind.User, MessageKind.Assistant, MessageKind.Run], conversation.Messages.Select(m => m.Kind));
        Assert.StartsWith("Đã tạo **trang mẫu**", conversation.Messages[1].Text);
        var run = LastRun(conversation);
        Assert.Equal((RunStatus.Done, "4 file mới."), (run.Info.Status, run.Text));
        Assert.All(run.Steps, s => Assert.Equal(StepState.Done, s.State));
        Assert.Equal("Claude · Mặc định", run.Steps[1].Worker);
        Assert.Equal("mau-gia-lap/index.html", run.Info.Product);
        Assert.Equal("Mới (4)", conversation.Files[0].Text);
        var session = conversation.Model.Sessions["claude"];

        await SendAsync(main, "đổi nền");
        Assert.Equal(session, conversation.Model.Sessions["claude"]);
        Assert.Equal("2 file đã sửa, 1 file đã xóa.", LastRun(conversation).Text);

        main.Runs.ShowDiff(conversation, new FileChange("mau-gia-lap/style.css", ChangeKind.Modified));
        Assert.Contains(dialogs.Diff!, l => l is { Kind: DiffKind.Removed, Text: "  background: white;" });

        await main.Runs.UndoAsync(conversation);
        Assert.Contains("background: white", File.ReadAllText(Path.Combine(folder, "mau-gia-lap", "style.css")));
        Assert.True(File.Exists(Path.Combine(folder, "mau-gia-lap", "nhap.txt")));
        Assert.True(conversation.Model.FilesReverted);

        await main.Runs.UndoAsync(conversation);
        Assert.Equal("của tôi.txt", Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(folder))));
        Assert.Equal(4, dialogs.Recycled.Count);
        Assert.False(main.Runs.CanUndo(conversation));
        Assert.Empty(conversation.Files);
    });

    [Theory]
    [InlineData(MockScenario.MidRunError, "giữa chừng")]
    [InlineData(MockScenario.BadOutput, "không đọc được")]
    [InlineData(MockScenario.OutOfQuota, "hết hạn mức")]
    public Task Loi_thi_bao_ro_va_van_hoan_tac_duoc(MockScenario scenario, string expected) => Ui.Run(async () =>
    {
        using var temp = new TempFolder();
        var (main, _, folder) = await OpenAsync(temp, scenario);
        await SendAsync(main, "làm");
        var conversation = main.Current!;
        Assert.Equal(MessageKind.Error, conversation.Messages[^1].Kind);
        Assert.Contains(expected, conversation.Messages[^1].Text);
        Assert.Equal(RunStatus.Failed, LastRun(conversation).Info.Status);
        Assert.Equal(scenario == MockScenario.OutOfQuota ? "chờ hạn mức" : "có lỗi", conversation.StatusText);
        if (Directory.GetFileSystemEntries(folder).Length == 0) return; // hết hạn mức thì chưa ghi gì
        await main.Runs.UndoAsync(conversation);
        Assert.Empty(Directory.GetFileSystemEntries(folder));
    });

    [Fact]
    public Task Dung_giua_chung_va_khong_chay_hai_viec_cung_luc() => Ui.Run(async () =>
    {
        using var temp = new TempFolder();
        var (main, dialogs, _) = await OpenAsync(temp, MockScenario.TooLong);
        var first = main.Current!;
        first.Draft = "chạy lâu";
        var running = main.SendAsync();
        Assert.True(first.IsRunning);
        await main.NewConversationAsync(first.Project);
        dialogs.Answers["Đang có việc chạy"] = 1; // Hủy
        await SendAsync(main, "việc khác");
        Assert.Contains("Đang có việc chạy", dialogs.Asked);
        Assert.Equal("việc khác", main.Current!.Draft); // không mất nội dung đang gõ
        Assert.False(main.Runs.CanUndo(first));

        while (first.Files.Count < 5) await Task.Delay(20); // danh sách file cập nhật ngay trong lúc chạy
        main.Runs.Stop();
        await running;
        Assert.Equal(RunStatus.Stopped, LastRun(first).Info.Status);
        Assert.Equal(StepState.Stopped, LastRun(first).Steps[1].State);
        Assert.True(main.Runs.CanUndo(first));
        Assert.False(main.Runs.CanUndo(main.Current)); // chỉ bật ở cuộc chứa lần chạy gần nhất
    });

    [Fact]
    public Task Loi_giao_dien_thi_AI_cung_phai_dung() => Ui.Run(async () =>
    {
        using var temp = new TempFolder();
        var (main, _, _) = await OpenAsync(temp, MockScenario.TooLong);
        var conversation = main.Current!;
        conversation.Files.CollectionChanged += (_, _) => { if (conversation.Files.Count > 0) throw new InvalidOperationException("lỗi vẽ"); };
        conversation.Draft = "làm";
        await Assert.ThrowsAsync<InvalidOperationException>(main.SendAsync);
        Assert.Null(main.Runs.Running);
        var run = Assert.Single(conversation.Project.Runs);
        Assert.Equal(RunStatus.Stopped, run.Status); // công cụ đã dừng thật và sổ đã ghi, nên vẫn hoàn tác được
        Assert.NotEmpty(run.Changes);
    });

    [Fact]
    public Task Hoan_tac_theo_thu_tu_ca_du_an() => Ui.Run(async () =>
    {
        using var temp = new TempFolder();
        var (main, _, _) = await OpenAsync(temp);
        var first = main.Current!;
        await SendAsync(main, "việc một");
        await main.NewConversationAsync(first.Project);
        var second = main.Current!;
        second.IsFast = true;
        await SendAsync(main, "việc hai");

        Assert.False(main.Runs.CanUndo(first));
        Assert.Contains("Việc hai", main.Runs.UndoHint(first));
        await main.Runs.UndoAsync(second);
        Assert.True(main.Runs.CanUndo(first));
        Assert.NotEqual(first.Model.Sessions["claude"], second.Model.Sessions["claude"]);
    });

    [Fact]
    public Task Ung_dung_tat_dot_ngot_van_hoan_tac_duoc() => Ui.Run(async () =>
    {
        using var temp = new TempFolder();
        var (main, _, folder) = await OpenAsync(temp, MockScenario.TooLong);
        main.Current!.Draft = "đang làm";
        var running = main.SendAsync();
        while (main.Current.Files.Count < 5) await Task.Delay(20);
        main.SaveDrafts();

        // Chép dữ liệu tại thời điểm này, giống như ứng dụng bị tắt ngay lúc đó.
        var crashed = temp.Sub("dữ liệu lúc tắt");
        foreach (var file in Directory.GetFiles(Path.Combine(temp.Path, "dữ liệu"), "*.json", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(Path.Combine(temp.Path, "dữ liệu"), "*", SearchOption.AllDirectories).Where(f => f.Contains("snapshots"))).Distinct())
        {
            var target = Path.Combine(crashed, Path.GetRelativePath(Path.Combine(temp.Path, "dữ liệu"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, true);
        }
        main.Runs.Stop();
        await running;

        var reopened = ProjectTests.CreateMain(new AppPaths(crashed), new FakeDialogs());
        await reopened.StartAsync();
        var conversation = reopened.Current!;
        Assert.Equal(RunStatus.Stopped, LastRun(conversation).Info.Status);
        Assert.Equal(StepState.Done, LastRun(conversation).Steps[0].State);
        Assert.Contains("4 file mới", LastRun(conversation).Text);
        await reopened.Runs.UndoAsync(conversation);
        Assert.Empty(Directory.GetFileSystemEntries(folder));
    });

    [Fact]
    public Task File_nhay_cam_hoi_mot_lan_va_huy_thi_khong_chay() => Ui.Run(async () =>
    {
        using var temp = new TempFolder();
        var (main, dialogs, folder) = await OpenAsync(temp);
        File.WriteAllText(Path.Combine(folder, ".env"), "X=1");
        dialogs.Answers["Thư mục có file nhạy cảm"] = 1;
        await SendAsync(main, "làm");
        Assert.Equal("làm", main.Current!.Draft);
        Assert.Empty(main.Current.Messages);
        Assert.Single(Directory.GetFileSystemEntries(folder));

        dialogs.Answers["Thư mục có file nhạy cảm"] = 0;
        await main.SendAsync();
        await SendAsync(main, "tiếp");
        Assert.Equal(2, dialogs.Asked.Count(a => a == "Thư mục có file nhạy cảm")); // đã đồng ý thì không hỏi lại
    });

    [Fact]
    public Task Dinh_kem_duoc_chep_rieng_va_chan_loai_khong_doc_duoc() => Ui.Run(async () =>
    {
        using var temp = new TempFolder();
        var (main, dialogs, _) = await OpenAsync(temp);
        var conversation = main.Current!;
        var note = Path.Combine(temp.Sub("nguồn"), "ghi chú.txt");
        var program = Path.Combine(temp.Sub("nguồn"), "a.bin");
        File.WriteAllText(note, "nội dung");
        File.WriteAllBytes(program, [1, 0, 2]);
        await main.Runs.AttachAsync(conversation, [note, note, program]);
        Assert.Equal(["ghi chú.txt", "ghi chú 2.txt"], conversation.Attachments.Select(a => a.Name));
        Assert.Contains("Không đính kèm được", dialogs.Asked);
        Assert.NotEqual(note, conversation.Attachments[0].Path);

        await SendAsync(main, "đọc giúp");
        Assert.Empty(conversation.Attachments);
        Assert.Equal("ghi chú.txt, ghi chú 2.txt", conversation.Messages[0].AttachmentText);
    });

    [Fact]
    public Task Mo_file_chay_duoc_phai_hoi_truoc() => Ui.Run(async () =>
    {
        using var temp = new TempFolder();
        var (main, dialogs, folder) = await OpenAsync(temp);
        File.WriteAllText(Path.Combine(folder, "a.bat"), "echo");
        File.WriteAllText(Path.Combine(folder, "a.html"), "x");
        main.Runs.OpenFile(folder, "a.html");
        main.Runs.OpenFile(folder, "a.bat");
        dialogs.Answers["File chạy được"] = 2;
        main.Runs.OpenFile(folder, "a.bat");
        main.Runs.OpenFile(folder, @"..\..\x.txt");
        Assert.Equal(["mở a.html", "xem a.bat"], dialogs.Opened);
    });

    [Fact]
    public void Prompt_co_yeu_cau_va_chi_kem_tom_tat_khi_can()
    {
        Assert.EndsWith("Yêu cầu:\nđổi nền", PromptTemplates.Fast(new RunJob { Request = "đổi nền" }, null));
        Assert.DoesNotContain("Tóm tắt", PromptTemplates.Fast(new RunJob { Request = "đổi nền" }, null));
        Assert.Contains("AI: xong", PromptTemplates.Fast(new RunJob { Request = "x" }, PromptTemplates.Summarize([new() { Kind = MessageKind.Assistant, Text = "xong" }])));
    }
}

public class TextTests
{
    [Fact]
    public void Markdown_hay_gap()
    {
        var blocks = Markdown.Parse("# Tiêu đề\nĐoạn **đậm**\ndòng hai\n\n- một\n  - hai\n1. ba\n\n| A | B |\n|---|---|\n| 1 | 2 |\n\n```js\nlet a = '**';\n```\nCuối");
        Assert.Equal([MdKind.Heading, MdKind.Paragraph, MdKind.ListItem, MdKind.ListItem, MdKind.ListItem, MdKind.Table, MdKind.Code, MdKind.Paragraph], blocks.Select(b => b.Kind));
        Assert.Equal((1, "1."), (blocks[3].Level, blocks[4].Marker));
        Assert.Equal(["1", "2"], Markdown.Rows(blocks[5])[1]);
        Assert.Equal(("let a = '**';", "js"), (blocks[6].Text, blocks[6].Marker));
        Assert.Equal([new("Mở "), new("a.js", Code: true), new(" và "), new("chạy", Bold: true), new(" ở trang (https://x.vn)")],
            Markdown.Spans("Mở `a.js` và **chạy** ở [trang](https://x.vn)").Aggregate(new List<MdSpan>(), Merge));
    }

    private static List<MdSpan> Merge(List<MdSpan> list, MdSpan next)
    {
        if (list.Count > 0 && list[^1] is { Bold: false, Code: false } last && next is { Bold: false, Code: false }) list[^1] = last with { Text = last.Text + next.Text };
        else list.Add(next);
        return list;
    }

    /// <summary>Chữ về từng ký tự, nên mọi đoạn đầu dở dang đều phải vẽ được, và kết quả cuối giống như vẽ một lần.</summary>
    [Fact]
    public Task Ve_duoc_moi_doan_dang_do() => Ui.Run(() =>
    {
        const string text = "# A\nĐoạn **đậm** `x`\n- một\n  - \n1. ba\n\n| A | B |\n|---|---|\n| 1 |\n\n```js\nlet a;\n```\nCuối [a](https://b.vn)";
        var view = new AITeam.Views.MarkdownView();
        for (var i = 0; i <= text.Length; i++) view.Text = text[..i];
        static string Read(AITeam.Views.MarkdownView v) => new System.Windows.Documents.TextRange(v.Document.ContentStart, v.Document.ContentEnd).Text;
        Assert.Equal(Read(new AITeam.Views.MarkdownView { Text = text }), Read(view));
        Assert.Equal(Markdown.Parse(text).Count, view.Document.Blocks.Count);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("</C:/Dự án thật/index.html>")]
    [InlineData("/C:/Dự%20án%20thật/index.html")]
    public void Lien_ket_toi_file_chi_hien_ten(string target) => Assert.Equal("Đã tạo index.html với nền trắng",
        string.Concat(Markdown.Spans($"Đã tạo [index.html]({target}) với nền trắng").Select(s => s.Text)));

    [Theory]
    [InlineData("\"C:\\\\Windows\\\\System32\\\\WindowsPowerShell\\\\v1.0\\\\powershell.exe\" -Command 'Get-ChildItem -Force | Select-Object Name,Mode'", "Get-ChildItem -Force | Select-Object Name,Mode")]
    [InlineData("cmd.exe /c dir\n  /b", "dir /b")]
    [InlineData("npm run build", "npm run build")]
    [InlineData("powershell.exe -Command \"\\$b = Read(\"'\"a.png\"'\")\"","$b = Read(\"a.png\")")]
    [InlineData("powershell.exe -Command \"Set-Content '<\"'!doctype'\" 'b'\"", "Set-Content '<!doctype 'b'")]
    [InlineData("powershell.exe -Command \"Copy-Item 'C:\\\\Dự án\\\\a'\"", "Copy-Item 'C:\\Dự án\\a'")]
    public void Lenh_hien_gon(string command, string expected) => Assert.Equal(expected, ActivityMapper.ShortCommand(command));

    [Fact]
    public void Lien_ket_toi_file_co_dau_cach_chi_hien_ten() => Assert.Equal("Mở index.html (chính) và a.js, xem trang (https://x.vn) nhé (tạm)",
        string.Concat(Markdown.Spans(@"Mở [index.html](D:\Dự án (mới)\quán cà phê\index.html) (chính) và [a.js](file:///D:/Dự án/a.js), xem [trang](https://x.vn) nhé (tạm)").Select(s => s.Text)));

    [Fact]
    public void Khoi_code_chua_dong_van_hien() => Assert.Equal(MdKind.Code, Markdown.Parse("```\nabc").Single().Kind);

    [Fact]
    public void So_sanh_dong_va_rut_gon()
    {
        var before = Enumerable.Range(1, 30).Select(i => $"dòng {i}").ToArray();
        var after = before.Select(l => l == "dòng 15" ? "dòng mới" : l).ToArray();
        var lines = LineDiff.Compare(before, after);
        Assert.Equal("dòng 15", Assert.Single(lines, l => l.Kind == DiffKind.Removed).Text);
        Assert.Equal("dòng mới", Assert.Single(lines, l => l.Kind == DiffKind.Added).Text);
        Assert.Equal(["… 11 dòng không đổi", "… 12 dòng không đổi"], lines.Where(l => l.Kind == DiffKind.Gap).Select(l => l.Text));
        Assert.DoesNotContain(LineDiff.Compare(before, before), l => l.Kind is DiffKind.Added or DiffKind.Removed);
    }
}
