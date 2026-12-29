using System.IO;
using System.Text.Json;
using AITeam.Models;
using AITeam.Services;

namespace AITeam.Tools;

/// <summary>Dùng "codex app-server" cho đăng nhập, tài khoản, hạn mức và danh sách mô hình.</summary>
public sealed class CodexTool(AppPaths paths, Func<string?> manualPath) : CliTool(paths, manualPath)
{
    public override string Id => "codex";
    public override string DisplayName => "ChatGPT";
    public override Uri InstallPage { get; } = new("https://learn.chatgpt.com/docs/developer-commands?surface=cli");
    public override IReadOnlyList<string> LoginHosts { get; } = ["openai.com", "chatgpt.com"];
    public override bool OpensBrowserItself => false;   // app-server chỉ trả về liên kết
    public override bool CanPollAuthStatus => false;    // app-server tự báo khi xong
    public override bool CanGenerateImages => true;
    protected override string CommandName => "codex";
    protected override string PackageId => "OpenAI.Codex";
    protected override Uri VendorScript { get; } = new("https://chatgpt.com/codex/install.ps1");

    // Giữ nguyên tên và cách xếp thư mục của hãng, vì Codex tìm các file phụ theo đó.
    protected override string BundledFile => Path.Combine(Path.GetDirectoryName(base.BundledFile)!, "codex-x86_64-pc-windows-msvc.exe");

    protected override IEnumerable<string> KnownLocations() =>
    [
        .. CliLocator.InWinget(PackageId, "codex.exe"),
        .. CliLocator.InWinget(PackageId, "codex-x86_64-pc-windows-msvc.exe"),
        Path.Combine(CliLocator.Folder(Environment.SpecialFolder.LocalApplicationData), "Programs", "OpenAI", "Codex", "bin", "codex.exe"), // lệnh cài của hãng
        .. CliLocator.InNpmPackage(Path.Combine("@openai", "codex"), "codex.exe"),
        // Bản đi kèm ứng dụng Codex. Tên thư mục con đổi theo phiên bản nên phải dò lại mỗi lần.
        .. CliLocator.Search(Path.Combine(CliLocator.Folder(Environment.SpecialFolder.LocalApplicationData), "OpenAI", "Codex", "bin"),
            "codex.exe", depth: 1)
    ];

    protected override async Task<AuthStatus> ReadAuthStatusAsync(CancellationToken cancel)
    {
        await using var server = await ConnectAsync(cancel);
        return ParseAccount(await server.RequestAsync("account/read", new { refreshToken = false }, cancel));
    }

    public static AuthStatus ParseAccount(JsonElement result) => result.Get("account") is not { } account
        ? new AuthStatus(AuthState.LoggedOut)
        : account.GetText("type") == "chatgpt"
            ? new AuthStatus(AuthState.LoggedIn, account.GetText("email"))
            : new AuthStatus(AuthState.LoggedOut, Problem: T("Codex đang dùng cách đăng nhập khác. Hãy đăng nhập bằng tài khoản ChatGPT."));

    public override async Task LoginAsync(Action<LoginUpdate> onUpdate, CancellationToken cancel)
    {
        await using var server = await ConnectAsync(cancel);
        var completed = server.WaitForNotificationAsync("account/login/completed", cancel);
        var started = await server.RequestAsync("account/login/start", new { type = "chatgpt" }, cancel);
        if (!Uri.TryCreate(started.GetText("authUrl"), UriKind.Absolute, out var url))
            throw new ToolException(T("Codex không trả về trang đăng nhập. Hãy thử lại."));
        onUpdate(new LoginUpdate(url));

        try
        {
            var result = await completed;
            if (result.Get("success") is not { ValueKind: JsonValueKind.True })
                throw new ToolException(T("ChatGPT chưa đăng nhập được. Hãy thử lại."));
        }
        catch (OperationCanceledException)
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try { await server.RequestAsync("account/login/cancel", new { loginId = started.GetText("loginId") }, limit.Token); }
            catch (Exception e) when (e is ToolException or OperationCanceledException) { } // tiến trình sẽ bị tắt ngay sau đây
            throw;
        }
    }

    public override bool CanReadAttachment(string file) => AttachmentTypes.IsImage(file) || AttachmentTypes.IsText(file);

    /// <summary>
    /// Sandbox workspace-write: chỉ ghi được trong thư mục làm việc và thư mục tạm riêng của ứng dụng.
    /// Bước chỉ đọc dùng sandbox read-only. Bật Toàn quyền vẫn giữ workspace-write, chỉ mở thêm mạng để tải thư viện.
    /// </summary>
    protected override IReadOnlyList<string> BuildRunArguments(RunRequest request)
    {
        List<string> arguments = ["exec", "--sandbox", request.IsReadOnly ? "read-only" : "workspace-write", "--cd", request.Folder];
        if (request.CanRun) arguments.AddRange(["-c", "sandbox_workspace_write.network_access=true"]);
        if (request.CanTest)
        {
            var (file, run) = TestCommand(request);
            const string server = "mcp_servers." + PromptTemplates.TestToolsName;
            // Chữ trong ngoặc kép của TOML viết giống JSON.
            arguments.AddRange(["-c", $"{server}.command={Quote(file)}", "-c", $"{server}.args=[{string.Join(",", run.Select(Quote))}]",
                "-c", $"{server}.default_tools_approval_mode=\"approve\"", "-c", $"{server}.startup_timeout_sec=30"]);
        }
        if (request.SessionId is not null) arguments.Add("resume");
        // -i nhận nhiều giá trị, nên phải có tham số khác theo sau, nếu không nó nuốt luôn mã phiên.
        foreach (var image in request.Attachments.Where(AttachmentTypes.IsImage)) arguments.AddRange(["-i", image]);
        arguments.AddRange(["--json", "--skip-git-repo-check"]);
        arguments.AddRange(BuildModelArguments(request.Choice, request.Model));
        if (request.SessionId is not null) arguments.Add(request.SessionId);
        arguments.Add("-");
        return arguments;
    }

    private static string Quote(string text) => JsonSerializer.Serialize(text, JsonStore.Options);

    public override bool CanRunCommands => true;
    public override bool CanTestApps => true;
    public override string AccessNote => T("ChatGPT: lệnh chạy trong vùng cách ly của OpenAI, chỉ ghi được trong thư mục dự án, và có thêm mạng để tải thư viện.");

    /// <summary>"$imagegen" gọi đích danh kỹ năng tạo ảnh của Codex.</summary>
    protected override string BuildInput(RunRequest request) => request.Task == AiTask.Image ? "$imagegen\n" + request.Prompt : request.Prompt;

    /// <summary>Codex có thể lưu ảnh ở thư mục riêng, chia theo mã phiên. Chỉ lấy ảnh của đúng phiên vừa chạy.</summary>
    protected override IReadOnlyList<string> FindImages(string sessionId)
    {
        if (!Guid.TryParse(sessionId, out _)) return []; // mã phiên đến từ CLI, không ghép thẳng vào đường dẫn khi chưa kiểm tra
        var home = Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } custom ? custom
            : Path.Combine(CliLocator.Folder(Environment.SpecialFolder.UserProfile), ".codex");
        return ImagesIn(Path.Combine(home, "generated_images", sessionId));
    }

    public static IReadOnlyList<string> ImagesIn(string folder) => !Directory.Exists(folder) ? []
        : [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(AttachmentTypes.IsImage).OrderByDescending(File.GetLastWriteTimeUtc)];

    protected override IRunParser CreateParser(RunRequest request) => new CodexRunParser(request.Folder);

    public override Task LogoutAsync(CancellationToken cancel = default) => LogoutByCommandAsync(["logout"], cancel);

    public override async Task<Quota> GetQuotaAsync(CancellationToken cancel = default)
    {
        await using var server = await ConnectAsync(cancel);
        var windows = QuotaMath.FromCodex(await server.RequestAsync("account/rateLimits/read", null, cancel));
        return windows.Count == 0
            ? Quota.Unknown(T("ChatGPT không trả về hạn mức."))
            : new Quota { Windows = windows, Source = QuotaSource.Live };
    }

    public override async Task<IReadOnlyList<ModelInfo>> ListModelsAsync(CancellationToken cancel = default)
    {
        await using var server = await ConnectAsync(cancel);
        return ParseModels(await server.RequestAsync("model/list", new { limit = 100 }, cancel));
    }

    public static List<ModelInfo> ParseModels(JsonElement result)
    {
        if (result.Get("data") is not { ValueKind: JsonValueKind.Array } data) return [];
        var models = new List<ModelInfo>();
        foreach (var item in data.EnumerateArray())
        {
            if ((item.GetText("model") ?? item.GetText("id")) is not { } id) continue;
            var efforts = item.Get("supportedReasoningEfforts") is { ValueKind: JsonValueKind.Array } list
                ? list.EnumerateArray().Select(e => e.GetText("reasoningEffort")).OfType<string>().Where(e => !EffortLevels.IsHidden(e)).ToList()
                : [];
            models.Add(new ModelInfo
            {
                Id = id,
                Name = item.GetText("displayName") ?? id,
                Efforts = efforts,
                DefaultEffort = item.GetText("defaultReasoningEffort"),
                IsDefault = item.Get("isDefault") is { ValueKind: JsonValueKind.True }
            });
        }
        return models;
    }

    private Task<CodexAppServer> ConnectAsync(CancellationToken cancel) => CodexAppServer.StartAsync(RequirePath(), WorkFolder, cancel);
}
