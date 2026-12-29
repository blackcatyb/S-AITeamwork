using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AITeam.Models;
using AITeam.Services;

namespace AITeam.Tools;

public enum MockScenario { Normal, NotInstalled, NoWinget, NoStore, Broken, Outdated, LoggedOut, LoginTimeout, LoginFailed, OutOfQuota, QuotaSoon, UnknownQuota, MidRunError, BadOutput, TooLong, MissingImage, NeverPasses, TeamWrongOnce, TeamTooSmall, TeamOutOfScope, TeamMismatch, TeamUserEdits, TeamJointIssue, TeamBadPicture }

/// <summary>Điều các công cụ giả lập cùng biết, để giả vờ được việc người dùng sửa file thật trong lúc AI làm ở bản sao.</summary>
public sealed class MockShared
{
    public string? ProjectFolder { get; set; }
}

/// <summary>Công cụ giả lập: không gọi AI, không mở trình duyệt, không tốn hạn mức.</summary>
public sealed class MockTool(IAiTool real, bool loggedIn, IReadOnlyList<QuotaWindow> quota, IReadOnlyList<ModelInfo> models) : IAiTool
{
    private bool _loggedIn = loggedIn;
    private MockScenario _scenario;
    private int _imageCount, _calls;
    private bool _sawPicture;
    private DateTimeOffset? _quotaBack;

    /// <summary>Tình huống QuotaSoon: hết hạn mức bao lâu kể từ lần gọi đầu tiên.</summary>
    public TimeSpan QuotaPause { get; set; } = TimeSpan.FromSeconds(20);
    private bool IsPaused => Scenario == MockScenario.QuotaSoon && _quotaBack > DateTimeOffset.Now;

    /// <summary>Thời gian giả vờ chờ, rút ngắn khi kiểm thử.</summary>
    public TimeSpan Delay { get; init; } = TimeSpan.FromMilliseconds(400);
    public MockShared Shared { get; init; } = new();

    public MockScenario Scenario
    {
        get => _scenario;
        set
        {
            _scenario = value;
            _sawPicture = false;
            _quotaBack = null;
            Winget = new MockWinget(value is not (MockScenario.NoWinget or MockScenario.NoStore), value == MockScenario.NoWinget, Delay);
            _loggedIn = value is not (MockScenario.LoggedOut or MockScenario.LoginTimeout or MockScenario.LoginFailed);
        }
    }

    public string Id => real.Id;
    public string DisplayName => real.DisplayName;
    public string FullName => real.FullName;
    public Uri InstallPage => real.InstallPage;
    public IReadOnlyList<string> LoginHosts => real.LoginHosts;
    public bool OpensBrowserItself => true; // giả vờ CLI đã mở, nên ứng dụng không mở trang thật
    public bool CanPollAuthStatus => true;
    public bool CanInstall => true;

    public async Task InstallAsync(bool reinstall, Action<InstallProgress> onProgress, CancellationToken cancel)
    {
        onProgress(new InstallProgress(true));
        for (var step = 1; step <= 20; step++)
        {
            await Task.Delay(Delay, cancel);
            onProgress(new InstallProgress(true, $"{step * 12} MB / 240 MB"));
        }
        onProgress(new InstallProgress(false));
        await Task.Delay(Delay * 10, cancel);
        Scenario = reinstall ? MockScenario.Normal : MockScenario.LoggedOut;
    }

    public const string NewVersion = "99.0.0";

    public Task<string?> FindUpdateAsync(CancellationToken cancel = default) =>
        Task.FromResult(Scenario == MockScenario.Outdated ? NewVersion : null);

    public Task UpdateAsync(Action<InstallProgress> onProgress, CancellationToken cancel) => InstallAsync(true, onProgress, cancel);

    public IWinget Winget { get; private set; } = new MockWinget(true, true, TimeSpan.Zero);
    public string VendorCommand => real.VendorCommand;

    /// <summary>Giả vờ cửa sổ PowerShell đã chạy xong, không mở gì.</summary>
    public async Task InstallByVendorAsync(CancellationToken cancel)
    {
        await Task.Delay(Delay * 10, cancel);
        Scenario = MockScenario.LoggedOut;
    }

    public bool CanGenerateImages => real.CanGenerateImages;
    public bool CanRunCommands => real.CanRunCommands;
    public bool CanTestApps => real.CanTestApps;
    public string AccessNote => real.AccessNote;

    /// <summary>Giả vờ chạy lệnh và mở sản phẩm khi được phép. Không chạy và không mở gì thật.</summary>
    private async Task TryProductAsync(RunRequest request, Action<AiEvent> onEvent, CancellationToken cancel)
    {
        List<Activity> items = [];
        if (request.CanRun) items.Add(new Activity("lenh", ActivityKind.Command, ActivityState.Started, "node --check game.js"));
        if (request.CanTest) items.AddRange(new[] { "open_app", "screenshot", "click", "close_app" }.Select(a => new Activity(a, ActivityKind.Test, ActivityState.Started, a)));
        foreach (var item in items)
        {
            onEvent(item);
            await Task.Delay(Delay, cancel);
            onEvent(item with { State = ActivityState.Done });
        }
    }

    private static string SampleIdeas(RunRequest request) =>
        request.Prompt.Contains(NextIdeas.Open) ? $"\n\n{NextIdeas.Open}\n- Thêm nút đổi màu nền\n- Làm trang hiển thị đẹp trên điện thoại\n{NextIdeas.Close}\n" : "";

    public async Task<ToolDetection> DetectAsync(CancellationToken cancel = default)
    {
        await Task.Delay(Delay, cancel);
        return Scenario switch
        {
            MockScenario.NotInstalled or MockScenario.NoWinget or MockScenario.NoStore => new ToolDetection(false),
            MockScenario.Broken => new ToolDetection(false, Problem: $"{DisplayName} có trên máy nhưng không chạy được (mã 1).", Broken: true),
            _ => new ToolDetection(true, "giả lập")
        };
    }

    public Task<AuthStatus> GetAuthStatusAsync(CancellationToken cancel = default) =>
        Task.FromResult(_loggedIn ? new AuthStatus(AuthState.LoggedIn, "ban@vidu.vn") : new AuthStatus(AuthState.LoggedOut));

    public async Task LoginAsync(Action<LoginUpdate> onUpdate, CancellationToken cancel)
    {
        onUpdate(new LoginUpdate(new Uri($"https://{LoginHosts[0]}/")));
        if (Scenario == MockScenario.LoginTimeout) await Task.Delay(Timeout.Infinite, cancel);
        await Task.Delay(Delay * 10, cancel);
        if (Scenario == MockScenario.LoginFailed) throw new ToolException($"{DisplayName} từ chối đăng nhập. Hãy thử lại.");
        _loggedIn = true;
    }

    public async Task LogoutAsync(CancellationToken cancel = default)
    {
        await Task.Delay(Delay, cancel);
        _loggedIn = false;
    }

    public async Task<Quota> GetQuotaAsync(CancellationToken cancel = default)
    {
        await Task.Delay(Delay, cancel);
        return Scenario switch
        {
            MockScenario.UnknownQuota => Quota.Unknown("Giả lập: không đọc được hạn mức."),
            MockScenario.QuotaSoon when IsPaused => new Quota { Windows = [.. quota.Select(w => w with { RemainingPercent = 0, ResetsAt = _quotaBack })], Source = QuotaSource.Live },
            MockScenario.OutOfQuota => new Quota { Windows = [.. quota.Select(w => w with { RemainingPercent = 0 })], Source = QuotaSource.Live },
            _ => new Quota { Windows = [.. quota.Select((w, i) => i == 0 ? w with { RemainingPercent = Math.Max(2, w.RemainingPercent - _calls) } : w)], Source = QuotaSource.Live }
        };
    }

    public Task<IReadOnlyList<ModelInfo>> ListModelsAsync(CancellationToken cancel = default) => Task.FromResult(models);

    public bool CanReadAttachment(string file) => real.CanReadAttachment(file);

    /// <summary>Chỉ ghi trong thư mục con này, để không bao giờ đè lên file thật của người dùng.</summary>
    public const string SampleFolder = "mau-gia-lap";

    public async Task<RunResult> RunAsync(RunRequest request, Action<AiEvent> onEvent, CancellationToken cancel)
    {
        // Phần viết code thì hết hạn mức sau khi đã ghi file đầu tiên, để thử việc làm tiếp phần đang dở.
        if (Scenario == MockScenario.QuotaSoon && request.Task is not (AiTask.Part or AiTask.Write)) _quotaBack ??= DateTimeOffset.Now + QuotaPause;
        if (IsPaused) return new RunResult { Failure = RunFailure.OutOfQuota, ResetsAt = _quotaBack, Detail = "Giả lập: usage limit reached" };
        if (Scenario == MockScenario.OutOfQuota)
            return new RunResult { Failure = RunFailure.OutOfQuota, ResetsAt = quota[0].ResetsAt, Detail = "Giả lập: usage limit reached" };

        onEvent(new SessionStarted(request.SessionId ?? Guid.NewGuid().ToString()));
        onEvent(new Activity("nghi", ActivityKind.Thinking, ActivityState.Started));
        await Task.Delay(Delay * 2, cancel);
        Interlocked.Increment(ref _calls); // mỗi lượt gọi giả vờ tốn 1%

        return request.Task switch
        {
            AiTask.Plan => await PlanAsync(request, onEvent, cancel),
            AiTask.TeamPlan => await TeamPlanAsync(request, onEvent, cancel),
            AiTask.Image => await ImageAsync(request, onEvent, cancel),
            AiTask.Review => await ReviewAsync(request, onEvent, cancel),
            AiTask.Fix => await FixAsync(request, onEvent, cancel),
            AiTask.Part => await PartAsync(request, onEvent, cancel),
            AiTask.Merge => await MergeAsync(request, onEvent, cancel),
            _ => await WriteAsync(request, onEvent, cancel)
        };
    }

    // ----- Chế độ Đầy đủ -----

    private const string FixedMark = "// Đã sửa theo rà soát";

    private async Task<RunResult> PlanAsync(RunRequest request, Action<AiEvent> onEvent, CancellationToken cancel)
    {
        var first = !File.Exists(Path.Combine(request.Folder, SampleFolder, "index.html"));
        await ReadAsync(first ? "của thư mục dự án" : $"{SampleFolder}/index.html", onEvent, cancel);
        var images = first
            ? $$"""
              { "file": "{{SampleFolder}}/logo.png", "width": 128, "height": 128, "transparent": true, "description": "Biểu tượng hình tròn" },
              { "file": "{{SampleFolder}}/anh/nen.png", "width": 320, "height": 180, "transparent": false, "description": "Ảnh nền màu nhạt" }
              """
            : "";
        await AnswerAsync(Scenario == MockScenario.BadOutput ? "Tôi sẽ làm một trang mẫu." : $$"""
            {
              "summary": "{{(first ? "Tạo một trang mẫu có biểu tượng và ảnh nền." : "Đổi màu nền của trang mẫu.")}}",
              "productType": "web",
              "entry": "{{SampleFolder}}/index.html",
              "codeTasks": ["{{(first ? "Tạo trang chính, kiểu dáng và mã JavaScript" : "Đổi màu nền trong style.css")}}"],
              "images": [{{images}}],
              "acceptance": ["Mở index.html thấy trang hiển thị đúng"]
            }
            """, onEvent, cancel);
        return new RunResult();
    }

    private async Task<RunResult> ReviewAsync(RunRequest request, Action<AiEvent> onEvent, CancellationToken cancel)
    {
        await ReadAsync($"{SampleFolder}/game.js", onEvent, cancel);
        if (request.Prompt.Contains(TeamPrompts.ReviewMark) && TeamIssue(request.Folder) is { } issue)
        {
            await AnswerAsync($$"""{ "verdict": "fix", "issues": [{{issue}}] }""", onEvent, cancel);
            return new RunResult();
        }
        var script = Path.Combine(request.Folder, SampleFolder, "game.js");
        var passes = Scenario != MockScenario.NeverPasses && (!File.Exists(script) || (await File.ReadAllTextAsync(script, cancel)).Contains(FixedMark));
        await AnswerAsync(Scenario == MockScenario.BadOutput ? "Nhìn chung ổn." : passes
            ? """{ "verdict": "pass", "issues": [{ "severity": "low", "file": null, "problem": "Có thể thêm chú thích cho dễ đọc", "suggestion": null }] }"""
            : $$"""
              { "verdict": "fix", "issues": [
                { "severity": "medium", "file": "{{SampleFolder}}/game.js", "problem": "Lời chào chỉ hiện trong bảng điều khiển", "suggestion": "Ghi lời chào lên trang" } ] }
              """, onEvent, cancel);
        return new RunResult();
    }

    private async Task<RunResult> FixAsync(RunRequest request, Action<AiEvent> onEvent, CancellationToken cancel)
    {
        if (Scenario == MockScenario.TooLong) await Task.Delay(Timeout.Infinite, cancel);
        if (Scenario == MockScenario.MidRunError) throw new ToolException($"{DisplayName} dừng giữa chừng (giả lập). Hãy thử lại.");
        var item = new Activity("sua", ActivityKind.Edit, ActivityState.Started, $"{SampleFolder}/game.js");
        onEvent(item);
        await Task.Delay(Delay, cancel);
        Directory.CreateDirectory(Path.Combine(request.Folder, SampleFolder));
        await File.WriteAllTextAsync(Path.Combine(request.Folder, SampleFolder, "game.js"),
            $"{FixedMark}, lúc {DateTime.Now:HH:mm:ss.fff}\ndocument.body.append('Xin chào');\n", cancel);
        onEvent(item with { State = ActivityState.Done });
        await TryProductAsync(request, onEvent, cancel);
        await AnswerAsync("Đã sửa lỗi người rà soát nêu." + SampleIdeas(request), onEvent, cancel);
        return new RunResult();
    }

    /// <summary>Lỗi riêng của chế độ Chia nhóm theo tình huống đang chọn, hoặc null khi đã sửa.</summary>
    private string? TeamIssue(string folder)
    {
        var page = Path.Combine(folder, SampleFolder, "index.html");
        if (Scenario == MockScenario.TeamJointIssue && File.Exists(page) && !File.ReadAllText(page).Contains(JoinedMark))
            return $$"""{ "severity": "high", "part": "*", "file": "{{SampleFolder}}/index.html, {{SampleFolder}}/game.js", "problem": "Trang gọi startGame() khác với game.js", "suggestion": "Dùng cùng một tên" }""";
        if (Scenario != MockScenario.TeamBadPicture || _sawPicture || !File.Exists(Path.Combine(folder, SampleFolder, "hinh", "meo.png"))) return null;
        _sawPicture = true;
        return $$"""{ "severity": "medium", "part": "images", "file": "{{SampleFolder}}/hinh/meo.png", "problem": "Con mèo bị cắt mất tai", "suggestion": "Vẽ đủ cả đầu" }""";
    }

    /// <summary>Tạo một ảnh PNG thật, lớn hơn yêu cầu để thử luôn việc thu nhỏ.</summary>
    private async Task<RunResult> ImageAsync(RunRequest request, Action<AiEvent> onEvent, CancellationToken cancel)
    {
        if (Scenario == MockScenario.TooLong) await Task.Delay(Timeout.Infinite, cancel);
        if (Scenario == MockScenario.MidRunError) throw new ToolException($"{DisplayName} dừng giữa chừng (giả lập). Hãy thử lại.");
        await Task.Delay(Delay * 3, cancel);
        if (Scenario == MockScenario.MissingImage && ++_imageCount % 2 == 0) return new RunResult(); // xong nhưng không có ảnh
        var file = Path.Combine(request.Folder, "anh.png");
        if (Scenario == MockScenario.BadOutput)
        {
            await File.WriteAllTextAsync(file, "không phải ảnh", cancel);
            return new RunResult();
        }

        const int width = 640, height = 360;
        var pixels = new byte[width * height * 4]; // góc để trong suốt, giữa là hình tròn xanh
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                if (Math.Pow(x - width / 2, 2) + Math.Pow(y - height / 2, 2) < 150 * 150)
                    (pixels[(y * width + x) * 4], pixels[(y * width + x) * 4 + 1], pixels[(y * width + x) * 4 + 3]) = (200, 120, 255);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4)));
        await using var stream = File.Create(file);
        encoder.Save(stream);
        return new RunResult();
    }

    private async Task ReadAsync(string target, Action<AiEvent> onEvent, CancellationToken cancel)
    {
        var item = new Activity("doc", ActivityKind.Read, ActivityState.Started, target);
        onEvent(item);
        await Task.Delay(Delay, cancel);
        if (Scenario == MockScenario.TooLong) await Task.Delay(Timeout.Infinite, cancel);
        if (Scenario == MockScenario.MidRunError) throw new ToolException($"{DisplayName} dừng giữa chừng (giả lập). Hãy thử lại.");
        onEvent(item with { State = ActivityState.Done });
    }

    private async Task AnswerAsync(string text, Action<AiEvent> onEvent, CancellationToken cancel)
    {
        if (L.IsEnglish) foreach (var (vietnamese, english) in EnglishSamples) text = text.Replace(vietnamese, english);
        onEvent(new AnswerStarted());
        foreach (var part in text.Chunk(40))
        {
            onEvent(new AnswerText(new string(part)));
            await Task.Delay(Delay / 10, cancel);
        }
    }

    /// <summary>Bản tiếng Anh cho các câu trả lời mẫu hay gặp nhất.</summary>
    private static readonly (string, string)[] EnglishSamples =
    [
        ("Thêm nút đổi màu nền", "Add a button to change the background color"),
        ("Làm trang hiển thị đẹp trên điện thoại", "Make the page look good on phones"),
        ("Biểu tượng hình tròn", "Round logo"), ("Ảnh nền màu nhạt", "Soft background picture"),
        ("Tạo một trang mẫu có biểu tượng và ảnh nền.", "Create a sample page with a logo and a background picture."),
        ("Đổi màu nền của trang mẫu.", "Change the background color of the sample page."),
        ("Tạo trang chính, kiểu dáng và mã JavaScript", "Create the main page, styles and JavaScript"),
        ("Đổi màu nền trong style.css", "Change the background color in style.css"),
        ("Mở index.html thấy trang hiển thị đúng", "Opening index.html shows the page correctly"),
        ("Có thể thêm chú thích cho dễ đọc", "Comments could make the code easier to read"),
        ("Lời chào chỉ hiện trong bảng điều khiển", "The greeting only appears in the console"), ("Ghi lời chào lên trang", "Show the greeting on the page"),
        ("Đã sửa lỗi người rà soát nêu", "Fixed the issues found by the reviewer"),
        ("Đổi màu một nút", "Change the color of a button"),
        ("Yêu cầu này chỉ sửa một file, chia nhóm sẽ chậm và tốn hạn mức hơn.", "This request edits a single file, so splitting it would be slower and use more quota."),
        ("Màu sắc và bố cục", "Colors and layout"), ("Chọn màu, cỡ chữ và khoảng cách", "Choose colors, text sizes and spacing"), ("Đọc rõ trên màn hình nhỏ", "Readable on small screens"),
        ("Hình các con vật", "Animal pictures"), ("Vẽ 4 con vật cùng phong cách", "Draw 4 animals in one style"), ("Nền trong suốt", "Transparent background"),
        ("Con vật nhìn thẳng, nét tròn", "Animal facing forward, rounded lines"),
        ("Game nối hình 8 x 8, có tính điểm và đếm giờ.", "An 8 x 8 matching game with scoring and a timer."),
        ("Bắt đầu ván mới, level từ 1 đến 3", "Start a new game, level from 1 to 3"), ("Bắt đầu ván mới", "Start a new game"),
        ("Bảng chơi, ô điểm và ô giờ có sẵn trong trang", "The board, score and time elements on the page"),
        ("Tên hàm tiếng Anh, chữ hiển thị tiếng Việt", "Function names and visible text in English"),
        ("Luật chơi và tính điểm", "Game rules and scoring"), ("Tạo bảng 8 x 8", "Create the 8 x 8 board"), ("Kiểm tra đường nối", "Check the connecting path"),
        ("Tính điểm và đếm giờ", "Keep score and time"), ("Không cho chọn một hình hai lần", "The same tile can't be picked twice"),
        ("\"Giao diện\"", "\"Interface\""), ("Trang chính, bảng chơi, ô điểm và ô giờ", "Main page, board, score and time"), ("Nút Chơi lại dễ thấy", "Play again is easy to find"),
        ("Giao diện cần chọn độ khó, nên hàm bắt đầu ván phải nhận thêm độ khó.", "The interface needs a difficulty choice, so the start function must accept a level."),
        ("Gọi đúng tên hàm trong game.js", "Call the correct function in game.js"), ("Nối trang chính với game.js và style.css", "Connect the main page to game.js and style.css"),
        ("Đã sửa chỗ hai phần không khớp", "Fixed the mismatch between two parts"),
        ("Đã nối các phần thành một trang chạy được, mở index.html để chơi", "Connected the parts into one working page, open index.html to play"),
        ("Thêm bảng xếp hạng", "Add a leaderboard"), ("Thêm âm thanh khi nối đúng", "Add a sound for each match"),
        ("Đã làm xong phần được giao", "Finished the assigned part"), ("(giả lập)", "(simulated)"),
        ("Quy ước ghi startGame(), nhưng phần này cần thêm tham số độ khó", "The conventions say startGame(), but this part needs a difficulty argument"),
        ("Đã đổi hướng theo tin nhắn mới.", "Followed the new message."), ("Đã tạo **trang mẫu** trong thư mục", "Created a **sample page** in the folder"),
        ("Đã **đổi màu nền** của trang mẫu.", "**Changed the background color** of the sample page."),
        ("Mở `index.html` để xem kết quả", "Open `index.html` to see the result"), ("Gửi thêm yêu cầu để thử sửa file", "Send another request to try editing files"),
        ("Vai trò", "Role"), ("Trang chính", "Main page"), ("Màu và chữ", "Colors and text"), ("Xin chào", "Hello")
    ];

    // ----- Chế độ Chia nhóm -----

    /// <summary>Lập bảng phân công mẫu cho đúng các công cụ có trong câu lệnh, như trưởng nhóm thật phải làm.</summary>
    private async Task<RunResult> TeamPlanAsync(RunRequest request, Action<AiEvent> onEvent, CancellationToken cancel)
    {
        Shared.ProjectFolder = request.Folder;
        await ReadAsync("của thư mục dự án", onEvent, cancel);
        if (request.Prompt.Contains(TeamPrompts.ContractMark))
        {
            await AnswerAsync(NewContract(request.Prompt), onEvent, cancel);
            return new RunResult();
        }
        var again = request.Prompt.Contains(TeamPrompts.ReplanMark);
        var fixing = request.Prompt.Contains(PromptTemplates.BadAnswer);
        await AnswerAsync(Scenario switch
        {
            MockScenario.BadOutput => "Tôi sẽ chia thành ba phần.",
            MockScenario.TeamTooSmall when !again =>
                """{ "summary": "Đổi màu một nút", "parts": [], "advice": { "mode": "fast", "reason": "Yêu cầu này chỉ sửa một file, chia nhóm sẽ chậm và tốn hạn mức hơn." } }""",
            _ => SampleTeam(request.Prompt, again, wrong: Scenario == MockScenario.TeamWrongOnce && !fixing)
        }, onEvent, cancel);
        return new RunResult();
    }

    /// <param name="again">Người dùng nhờ chia lại: tách riêng phần kiểu dáng.</param>
    /// <param name="wrong">Cố ý để hai phần cùng nhận một file.</param>
    private string SampleTeam(string prompt, bool again, bool wrong)
    {
        var tools = Regex.Matches(prompt, @"^- (\w+) \(.+\): viết code(, tạo ảnh)?", RegexOptions.Multiline);
        string[] ids = [.. tools.Select(m => m.Groups[1].Value).DefaultIfEmpty(Id)];
        var painter = tools.FirstOrDefault(m => m.Groups[2].Success)?.Groups[1].Value;
        var other = ids.FirstOrDefault(i => i != ids[0] && i != painter) ?? ids[^1];
        var style = again
            ? $$"""
              , { "id": "style", "title": "Màu sắc và bố cục", "type": "code", "tool": "{{ids[0]}}", "files": ["{{SampleFolder}}/style.css"],
                  "tasks": ["Chọn màu, cỡ chữ và khoảng cách"], "acceptance": ["Đọc rõ trên màn hình nhỏ"] }
              """
            : "";
        var images = painter is null ? "" : $$"""
            , { "id": "images", "title": "Hình các con vật", "type": "image", "tool": "{{painter}}", "files": ["{{SampleFolder}}/hinh/*"],
                "tasks": ["Vẽ 4 con vật cùng phong cách"], "acceptance": ["Nền trong suốt"] }
            """;
        var assets = painter is null ? "" : string.Join(", ", new[] { "meo", "cho", "tho", "ga" }.Select(a =>
            $$"""{ "path": "{{SampleFolder}}/hinh/{{a}}.png", "provider": "images", "width": 128, "height": 128, "transparent": true, "detail": "Con vật nhìn thẳng, nét tròn" }"""));
        return $$"""
            {
              "summary": "Game nối hình 8 x 8, có tính điểm và đếm giờ.",
              "entry": "{{SampleFolder}}/index.html",
              "contract": {
                "interfaces": [
                  { "name": "startGame()", "provider": "logic", "usedBy": ["ui"], "detail": "Bắt đầu ván mới" },
                  { "name": "#board, #score, #time", "provider": "ui", "usedBy": ["logic"], "detail": "Bảng chơi, ô điểm và ô giờ có sẵn trong trang" }
                ],
                "assets": [{{assets}}],
                "rules": ["Tên hàm tiếng Anh, chữ hiển thị tiếng Việt"]
              },
              "parts": [
                { "id": "logic", "title": "Luật chơi và tính điểm", "type": "code", "tool": "{{ids[0]}}", "files": ["{{SampleFolder}}/game.js"],
                  "tasks": ["Tạo bảng 8 x 8", "Kiểm tra đường nối", "Tính điểm và đếm giờ"], "acceptance": ["Không cho chọn một hình hai lần"] },
                { "id": "ui", "title": "Giao diện", "type": "code", "tool": "{{other}}",
                  "files": ["{{SampleFolder}}/index.html"{{(again ? "" : $", \"{SampleFolder}/style.css\"")}}{{(wrong ? $", \"{SampleFolder}/GAME.js\"" : "")}}],
                  "tasks": ["Trang chính, bảng chơi, ô điểm và ô giờ"], "acceptance": ["Nút Chơi lại dễ thấy"] }{{style}}{{images}}
              ],
              "sharedFiles": ["package.json"],
              "advice": null
            }
            """;
    }

    /// <summary>Đề nghị thêm tham số cho startGame() và làm lại phần Giao diện.</summary>
    private static string NewContract(string prompt)
    {
        var assets = !prompt.Contains("hinh/meo.png") ? "" : string.Join(", ", new[] { "meo", "cho", "tho", "ga" }.Select(a =>
            $$"""{ "path": "{{SampleFolder}}/hinh/{{a}}.png", "provider": "images", "width": 128, "height": 128, "transparent": true, "detail": "Con vật nhìn thẳng, nét tròn" }"""));
        return $$"""
            {
              "contract": {
                "interfaces": [
                  { "name": "startGame(level)", "provider": "logic", "usedBy": ["ui"], "detail": "Bắt đầu ván mới, level từ 1 đến 3" },
                  { "name": "#board, #score, #time", "provider": "ui", "usedBy": ["logic"], "detail": "Bảng chơi, ô điểm và ô giờ có sẵn trong trang" }
                ],
                "assets": [{{assets}}],
                "rules": ["Tên hàm tiếng Anh, chữ hiển thị tiếng Việt"]
              },
              "redo": ["ui"],
              "reason": "Giao diện cần chọn độ khó, nên hàm bắt đầu ván phải nhận thêm độ khó."
            }
            """;
    }

    private const string JoinedMark = "<!-- Đã sửa chỗ nối (giả lập) -->";

    /// <summary>Trưởng nhóm ghép: chỉ thêm một dòng vào trang chính, trong bản sao riêng.</summary>
    private async Task<RunResult> MergeAsync(RunRequest request, Action<AiEvent> onEvent, CancellationToken cancel)
    {
        await ReadAsync($"{SampleFolder}/index.html", onEvent, cancel);
        var page = Path.Combine(request.Folder, SampleFolder, "index.html");
        var fixing = request.Prompt.Contains(TeamPrompts.FixMark);
        var mark = fixing ? JoinedMark : "<!-- Đã ghép (giả lập) -->";
        var edits = "";
        if (File.Exists(page) && await File.ReadAllTextAsync(page, cancel) is var text && text.StartsWith("<!DOCTYPE") && !text.Contains(mark))
        {
            var item = new Activity("ghep", ActivityKind.Edit, ActivityState.Started, $"{SampleFolder}/index.html");
            onEvent(item);
            await Task.Delay(Delay * 3, cancel);
            await File.WriteAllTextAsync(page, text.TrimEnd() + $"\n{mark}\n", cancel);
            onEvent(item with { State = ActivityState.Done });
            edits = $$"""{ "file": "{{SampleFolder}}/index.html", "reason": "{{(fixing ? "Gọi đúng tên hàm trong game.js" : "Nối trang chính với game.js và style.css")}}" }""";
        }
        if (Scenario == MockScenario.TeamUserEdits && !fixing && Shared.ProjectFolder is { } project)
            await File.AppendAllTextAsync(Path.Combine(project, SampleFolder, "index.html"), "<!-- Bạn tự sửa trong lúc ghép (giả lập) -->\n", cancel);
        await AnswerAsync(Scenario == MockScenario.BadOutput ? "Đã ghép xong." : $$"""
            { "status": "done", "summary": "{{(fixing ? "Đã sửa chỗ hai phần không khớp (giả lập)." : "Đã nối các phần thành một trang chạy được, mở index.html để chơi (giả lập).")}}",
              "files": [{{edits}}], "requests": []{{(request.Prompt.Contains("\"next\"") ? ", \"next\": [\"Thêm bảng xếp hạng\", \"Thêm âm thanh khi nối đúng\"]" : "")}} }
            """, onEvent, cancel);
        return new RunResult();
    }

    /// <summary>Làm một phần: tạo đúng các file được giao trong bản sao riêng, chỉ trong thư mục mẫu.</summary>
    private async Task<RunResult> PartAsync(RunRequest request, Action<AiEvent> onEvent, CancellationToken cancel)
    {
        var fixing = request.Prompt.Contains(TeamPrompts.FixMark);
        if (!request.Prompt.Contains(PromptTemplates.BadAnswer))
        {
            var start = request.Prompt.IndexOf(TeamPrompts.PartFilesMark, StringComparison.Ordinal) + TeamPrompts.PartFilesMark.Length;
            var files = request.Prompt.Substring(start).Split('\n', StringSplitOptions.RemoveEmptyEntries).TakeWhile(l => l.StartsWith("- "))
                .Select(l => l.Substring(2)).Where(f => f.StartsWith(SampleFolder + "/") && !f.Contains('*')).ToList();
            if (request.Prompt.Contains(TeamPrompts.ContinueMark) && !fixing) files.RemoveAll(f => File.Exists(Path.Combine(request.Folder, f)));
            foreach (var file in files)
            {
                await WriteFileAsync(file);
                if (Scenario == MockScenario.QuotaSoon && _quotaBack is null)
                {
                    _quotaBack = DateTimeOffset.Now + QuotaPause;
                    return new RunResult { Failure = RunFailure.OutOfQuota, ResetsAt = _quotaBack, Detail = "Giả lập: usage limit reached" };
                }
                if (Scenario == MockScenario.TooLong) await Task.Delay(Timeout.Infinite, cancel);
                if (Scenario == MockScenario.MidRunError) throw new ToolException($"{DisplayName} dừng giữa chừng (giả lập). Hãy thử lại.");
            }
            if (Scenario == MockScenario.TeamOutOfScope) await WriteFileAsync($"{SampleFolder}/ngoai-pham-vi.txt");
            if (Scenario == MockScenario.TeamUserEdits && Shared.ProjectFolder is { } project && files.Count > 0)
            {
                var mine = Path.Combine(project, files.First());
                Directory.CreateDirectory(Path.GetDirectoryName(mine)!);
                await File.AppendAllTextAsync(mine, "Bạn tự sửa trong lúc AI đang làm (giả lập)\n", cancel);
            }
        }
        await AnswerAsync(Scenario == MockScenario.BadOutput ? "Đã làm xong phần của tôi." : $$"""
            {
              "status": "done",
              "summary": "{{(fixing ? "Đã sửa lỗi người rà soát nêu (giả lập)." : "Đã làm xong phần được giao (giả lập).")}}",
              "provided": [],
              "requests": [{{(Scenario == MockScenario.TeamOutOfScope ? "\"Thêm ghi chú ngoài phạm vi vào sản phẩm\"" : "")}}],
              "contractProblems": [{{(Scenario == MockScenario.TeamMismatch ? "\"Quy ước ghi startGame(), nhưng phần này cần thêm tham số độ khó\"" : "")}}]
            }
            """, onEvent, cancel);
        return new RunResult();

        async Task WriteFileAsync(string file)
        {
            var path = Path.Combine(request.Folder, file);
            var item = new Activity(file, File.Exists(path) ? ActivityKind.Edit : ActivityKind.Create, ActivityState.Started, file);
            onEvent(item);
            await Task.Delay(Delay * 6, cancel);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Khi sửa lỗi thì giữ những gì trưởng nhóm đã nối, chỉ thêm dấu đã sửa vào file JavaScript.
            if (!fixing || !File.Exists(path)) await File.WriteAllTextAsync(path, SamplePart(file), cancel);
            if (fixing && file.EndsWith(".js")) await File.AppendAllTextAsync(path, FixedMark + "\n", cancel);
            onEvent(item with { State = ActivityState.Done });
        }
    }

    private static string SamplePart(string file) => Path.GetExtension(file) switch
    {
        ".html" => $"<!DOCTYPE html>\n<!-- Mẫu giả lập, ghi lúc {DateTime.Now:HH:mm:ss.fff} -->\n"
            + "<html lang=\"vi\">\n<meta charset=\"utf-8\">\n<title>Mẫu giả lập</title>\n<link rel=\"stylesheet\" href=\"style.css\">\n"
            + "<h1>Nối hình (giả lập)</h1>\n<p>Điểm: <b id=\"score\">0</b>, giờ: <b id=\"time\">0</b></p>\n<div id=\"board\"></div>\n"
            + "<button onclick=\"startGame()\">Chơi lại</button>\n<script src=\"game.js\"></script>\n</html>\n",
        ".js" => $"// Mẫu giả lập, ghi lúc {DateTime.Now:HH:mm:ss.fff}\nfunction startGame() {{\n  document.querySelector('#score').textContent = '0';\n"
            + "  document.querySelector('#board').innerHTML = 'meo cho tho ga'.split(' ').map(t => `<img src=\"hinh/${t}.png\" alt=\"${t}\">`).join('');\n}\nstartGame();\n",
        ".css" => "body {\n  background: white;\n  font-family: 'Segoe UI';\n}\n",
        _ => "Nội dung mẫu (giả lập).\n"
    };

    // ----- Viết code -----

    private async Task<RunResult> WriteAsync(RunRequest request, Action<AiEvent> onEvent, CancellationToken cancel)
    {
        var folder = Directory.CreateDirectory(Path.Combine(request.Folder, SampleFolder)).FullName;
        var first = !File.Exists(Path.Combine(folder, "index.html"));
        if (first)
        {
            await SaveAsync("index.html", "<!DOCTYPE html>\n<html lang=\"vi\">\n<meta charset=\"utf-8\">\n<title>Mẫu giả lập</title>\n"
                + "<link rel=\"stylesheet\" href=\"style.css\">\n<h1>Mẫu giả lập</h1>\n<script src=\"game.js\"></script>\n</html>\n");

            if (Scenario == MockScenario.MidRunError) throw new ToolException($"{DisplayName} dừng giữa chừng (giả lập). Hãy thử lại.");
            await SaveAsync("style.css", "body {\n  background: white;\n  font-family: 'Segoe UI';\n}\n");
            await SaveAsync("nhap.txt", "File nháp, lần chạy sau sẽ bị xóa.\n");
        }
        else
        {
            onEvent(new Activity("doc", ActivityKind.Read, ActivityState.Started, $"{SampleFolder}/style.css"));
            await Task.Delay(Delay, cancel);
            onEvent(new Activity("doc", ActivityKind.Read, ActivityState.Done, $"{SampleFolder}/style.css"));
            if (Scenario == MockScenario.MidRunError) throw new ToolException($"{DisplayName} dừng giữa chừng (giả lập). Hãy thử lại.");
            await SaveAsync("style.css", $"body {{\n  background: #{Random.Shared.Next(0x1000000):x6};\n  font-family: 'Segoe UI';\n}}\n", ActivityKind.Edit);
            File.Delete(Path.Combine(folder, "nhap.txt"));
            onEvent(new Activity("xoa", ActivityKind.Delete, ActivityState.Done, $"{SampleFolder}/nhap.txt"));
        }
        if (Scenario == MockScenario.QuotaSoon && _quotaBack is null)
        {
            _quotaBack = DateTimeOffset.Now + QuotaPause;
            return new RunResult { Failure = RunFailure.OutOfQuota, ResetsAt = _quotaBack, Detail = "Giả lập: usage limit reached" };
        }
        await SaveAsync("game.js", $"// Mẫu giả lập, ghi lúc {DateTime.Now:HH:mm:ss.fff}\nconsole.log('Xin chào');\n", first ? ActivityKind.Create : ActivityKind.Edit);

        if (Scenario == MockScenario.TooLong) await Task.Delay(Timeout.Infinite, cancel);
        if (Scenario == MockScenario.BadOutput) return new RunResult { Failure = RunFailure.BadOutput, Detail = "Giả lập: không có kết quả cuối." };

        await TryProductAsync(request, onEvent, cancel);
        await AnswerAsync((request.Prompt.Contains(PromptTemplates.SteerMark) ? "Đã đổi hướng theo tin nhắn mới. " : "") + SampleAnswer(first) + SampleIdeas(request), onEvent, cancel);
        return new RunResult();

        async Task SaveAsync(string name, string text, ActivityKind kind = ActivityKind.Create)
        {
            var item = new Activity(name, kind, ActivityState.Started, $"{SampleFolder}/{name}");
            onEvent(item);
            await Task.Delay(Delay, cancel);
            await File.WriteAllTextAsync(Path.Combine(folder, name), text, cancel);
            onEvent(item with { State = ActivityState.Done });
        }
    }

    private static string SampleAnswer(bool first) => (first ? "Đã tạo **trang mẫu** trong thư mục `mau-gia-lap`." : "Đã **đổi màu nền** của trang mẫu.") + """


        - Mở `index.html` để xem kết quả
        - Gửi thêm yêu cầu để thử sửa file

        | File | Vai trò |
        |---|---|
        | index.html | Trang chính |
        | style.css | Màu và chữ |

        ```js
        console.log('Xin chào');
        ```
        """;

    public IReadOnlyList<string> BuildModelArguments(ToolChoice choice, ModelInfo? model) => real.BuildModelArguments(choice, model);
}

/// <summary>Winget giả: có sau khi "cài" ở Microsoft Store giả vài giây, không mở gì trên máy.</summary>
public sealed class MockWinget(bool ready, bool hasStore, TimeSpan delay) : IWinget
{
    private int _checksLeft = -1;

    public bool Opened => _checksLeft >= 0;
    public bool HasStore => hasStore;
    public TimeSpan CheckEvery => delay * 3;

    public Task<bool> IsReadyAsync(CancellationToken cancel)
    {
        if (_checksLeft > 0) _checksLeft--;
        return Task.FromResult(ready || _checksLeft == 0);
    }

    public async Task<bool> RepairAsync(CancellationToken cancel)
    {
        await Task.Delay(delay * 3, cancel);
        return ready;
    }

    public void OpenStore() => _checksLeft = 5;
}