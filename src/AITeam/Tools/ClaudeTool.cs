using System.IO;
using System.Text.Json;
using AITeam.Models;
using AITeam.Services;

namespace AITeam.Tools;

public sealed class ClaudeTool(AppPaths paths, Func<string?> manualPath) : CliTool(paths, manualPath)
{
    public override string Id => "claude";
    public override string DisplayName => "Claude";
    public override Uri InstallPage { get; } = new("https://code.claude.com/docs/en/setup");
    public override IReadOnlyList<string> LoginHosts { get; } = ["claude.ai", "claude.com", "anthropic.com"];
    protected override string CommandName => "claude";
    protected override string PackageId => "Anthropic.ClaudeCode";
    protected override Uri VendorScript { get; } = new("https://claude.ai/install.ps1");

    protected override IEnumerable<string> KnownLocations() =>
    [
        Path.Combine(CliLocator.Folder(Environment.SpecialFolder.UserProfile), ".local", "bin", "claude.exe"),
        .. CliLocator.InWinget(PackageId, "claude.exe"),
        .. CliLocator.InNpmPackage(Path.Combine("@anthropic-ai", "claude-code"), "claude.exe")
    ];

    protected override async Task<AuthStatus> ReadAuthStatusAsync(CancellationToken cancel) =>
        ParseStatus(await RunAsync(["auth", "status"], cancel));

    /// <summary>Lệnh trả về JSON. Mã thoát 1 nghĩa là chưa đăng nhập, không phải lỗi.</summary>
    public static AuthStatus ParseStatus(ProcessResult result)
    {
        if (!JsonLines.TryParse(result.Output, out var json) || json.Get("loggedIn") is not { } loggedIn)
            return new AuthStatus(AuthState.Unknown, Problem: T("Không đọc được trạng thái đăng nhập của Claude."));
        return loggedIn.ValueKind == System.Text.Json.JsonValueKind.True
            ? new AuthStatus(AuthState.LoggedIn, json.GetText("email"))
            : new AuthStatus(AuthState.LoggedOut);
    }

    public override Task LoginAsync(Action<LoginUpdate> onUpdate, CancellationToken cancel) =>
        LoginByCommandAsync(["auth", "login", "--claudeai"], onUpdate, cancel);

    public override bool CanReadAttachment(string file) =>
        AttachmentTypes.IsImage(file) || AttachmentTypes.IsPdf(file) || AttachmentTypes.IsText(file);

    /// <summary>
    /// --restricted giữ các công cụ file trong thư mục làm việc và bỏ qua cài đặt riêng của người dùng.
    /// Chỉ cấp công cụ đọc, tìm và ghi file, không cấp công cụ chạy lệnh. Việc vượt quyền tự bị từ chối.
    /// Bước chỉ đọc thì không có công cụ ghi nào.
    /// Bật Toàn quyền thì có thêm công cụ chạy lệnh, ở chế độ auto: hãng xét từng lệnh trước khi cho chạy. Không dùng cờ bỏ qua kiểm tra quyền.
    /// </summary>
    protected override IReadOnlyList<string> BuildRunArguments(RunRequest request)
    {
        List<string> arguments =
        [
            "-p", "--output-format", "stream-json", "--verbose", "--include-partial-messages",
            "--restricted", "--strict-mcp-config", "--permission-prompts", "none",
            .. request.IsReadOnly
                ? new[] { "--tools", "Read,Glob,Grep" }
                : request.CanRun ? ["--permission-mode", "auto", "--tools", "Read,Edit,Write,Glob,Grep,Bash,PowerShell"]
                : ["--permission-mode", "acceptEdits", "--tools", "Read,Edit,Write,Glob,Grep"],
            .. BuildModelArguments(request.Choice, request.Model)
        ];
        if (request.CanTest)
        {
            var (file, run) = TestCommand(request);
            var servers = new Dictionary<string, object> { [PromptTemplates.TestToolsName] = new { type = "stdio", command = file, args = run } };
            arguments.AddRange(["--mcp-config", JsonSerializer.Serialize(new { mcpServers = servers }), "--allowedTools", "mcp__" + PromptTemplates.TestToolsName]);
        }
        if (request.SessionId is not null) arguments.AddRange(["--resume", request.SessionId]);
        // Thư mục đính kèm chỉ chứa bản chép của ứng dụng, nên file gốc không bị sửa.
        foreach (var folder in request.Attachments.Select(a => Path.GetDirectoryName(a)!).Distinct()) arguments.AddRange(["--add-dir", folder]);
        return arguments;
    }

    public override bool CanRunCommands => true;
    public override bool CanTestApps => true;
    public override string AccessNote => T("Claude: Anthropic xét từng lệnh và chặn lệnh nguy hiểm, nhưng Windows không có hàng rào cứng giữ lệnh trong thư mục.");

    protected override IRunParser CreateParser(RunRequest request) => new ClaudeRunParser(request.Folder);

    public override Task LogoutAsync(CancellationToken cancel = default) => LogoutByCommandAsync(["auth", "logout"], cancel);

    /// <summary>Lệnh /usage do CLI tự trả lời, không gọi AI: 0 lượt, 0 token (đã thử với bản 2.1.356).</summary>
    public override async Task<Quota> GetQuotaAsync(CancellationToken cancel = default)
    {
        var result = await RunAsync(["-p", "/usage", "--output-format", "stream-json", "--verbose", "--no-session-persistence",
            "--restricted", "--strict-mcp-config", "--permission-prompts", "none", "--tools", "Read"], cancel);
        var windows = ParseUsage(result.Output);
        return windows.Count == 0
            ? Quota.Unknown(T("Claude không trả về hạn mức."))
            : new Quota { Windows = windows, Source = QuotaSource.Live };
    }

    public static List<QuotaWindow> ParseUsage(string output)
    {
        foreach (var line in output.Split('\n'))
            if (JsonLines.TryParse(line, out var json) && json.Get("usage_report")?.Get("rate_limits") is { } limits)
                return QuotaMath.FromClaude(limits);
        return [];
    }
}
