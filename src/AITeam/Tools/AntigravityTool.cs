using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using AITeam.Models;
using AITeam.Services;

namespace AITeam.Tools;

/// <summary>Đã thử với bản 1.6.4. Xem docs/cli-notes.md.</summary>
public sealed partial class AntigravityTool(AppPaths paths, Func<string?> manualPath) : CliTool(paths, manualPath)
{
    public override string Id => "antigravity";
    public override string DisplayName => "Antigravity";
    public override string FullName => "Antigravity (Google)";
    public override Uri InstallPage { get; } = new("https://antigravity.google/docs/cli/install");
    public override IReadOnlyList<string> LoginHosts { get; } = ["accounts.google.com", "antigravity.google"];
    protected override string CommandName => "agy";
    protected override string PackageId => "Google.AntigravityCLI";
    protected override Uri VendorScript { get; } = new("https://antigravity.google/cli/install.ps1");

    protected override IEnumerable<string> KnownLocations() =>
    [
        Path.Combine(CliLocator.Folder(Environment.SpecialFolder.LocalApplicationData), "agy", "bin", "agy.exe"),
        .. CliLocator.InWinget(PackageId, "agy.exe")
    ];

    protected override async Task<AuthStatus> ReadAuthStatusAsync(CancellationToken cancel) =>
        (await RunAsync(["login", "--status"], cancel)).ExitCode switch
        {
            0 => new AuthStatus(AuthState.LoggedIn),
            1 => new AuthStatus(AuthState.LoggedOut),
            var code => new AuthStatus(AuthState.Unknown, Problem: T($"Lệnh trạng thái của Antigravity báo lỗi (mã {code})."))
        };

    public override Task LoginAsync(Action<LoginUpdate> onUpdate, CancellationToken cancel) =>
        LoginByCommandAsync(["login"], onUpdate, cancel);

    /// <summary>Chế độ tự chạy lệnh của hãng cần vùng cách ly chỉ có từ Windows 11 24H2, và chưa có cách gắn công cụ kiểm thử mà không sửa cấu hình chung.</summary>
    public override string AccessNote => T("Antigravity: vẫn chỉ tạo và sửa file, không chạy lệnh và không mở sản phẩm.");

    public override bool CanReadAttachment(string file) => AttachmentTypes.IsText(file);

    /// <summary>
    /// Cấm hẳn việc chạy lệnh, chỉ áp dụng cho phiên này và không ghi vào cấu hình chung.
    /// Nếu để CLI tự hỏi quyền, nó bỏ dở cả yêu cầu mà vẫn báo thành công.
    /// </summary>
    private const string SessionSettings = """{"permissions":{"deny":["command(*)"]}}""";

    private const string ToolNote = """


        Lưu ý về công cụ: phiên này không được chạy lệnh, kể cả lệnh chỉ để liệt kê file. Gọi run_command sẽ làm hỏng cả yêu cầu.
        Hãy dùng các công cụ xem thư mục, đọc, tìm, tạo và sửa file có sẵn.
        """;

    /// <summary>Không dùng -p: cờ này đòi yêu cầu ngay trên dòng lệnh. Có --input-format stream-json là CLI tự chạy ngầm và đọc stdin.</summary>
    protected override IReadOnlyList<string> BuildRunArguments(RunRequest request)
    {
        List<string> arguments =
        [
            "--input-format", "stream-json", "--output-format", "stream-json", "--mode", request.IsReadOnly ? "plan" : "accept-edits", "--sandbox",
            "--settings", SessionSettings,
            .. BuildModelArguments(request.Choice, request.Model)
        ];
        if (request.SessionId is not null) arguments.AddRange(["--conversation", request.SessionId]);
        return arguments;
    }

    protected override string BuildInput(RunRequest request) =>
        JsonSerializer.Serialize(new { @event = "user", message = new { content = request.Prompt + ToolNote } }) + "\n";

    protected override IRunParser CreateParser(RunRequest request) => new AntigravityRunParser(request.Folder);

    public override Task LogoutAsync(CancellationToken cancel = default) => LogoutByCommandAsync(["logout"], cancel);

    /// <summary>Lệnh chỉ đọc, không tốn lượt. Cấu trúc JSON lấy từ bản 1.6.4, đọc không ra thì báo "Không rõ".</summary>
    public override async Task<Quota> GetQuotaAsync(CancellationToken cancel = default)
    {
        var result = await RunAsync(["usage", "--json"], cancel);
        var windows = result.ExitCode == 0 ? ParseUsage(result.Output) : [];
        return windows.Count == 0
            ? Quota.Unknown(T("Antigravity không trả về hạn mức."))
            : new Quota { Windows = windows, Source = QuotaSource.Live };
    }

    public static List<QuotaWindow> ParseUsage(string output)
    {
        try
        {
            using var json = JsonDocument.Parse(output);
            return QuotaMath.FromAntigravity(json.RootElement);
        }
        catch (JsonException) { return []; }
    }

    public override async Task<IReadOnlyList<ModelInfo>> ListModelsAsync(CancellationToken cancel = default)
    {
        var result = await RunAsync(["models"], cancel);
        return result.ExitCode == 0 ? ParseModels(result.Output) : [];
    }

    /// <summary>
    /// Mỗi dòng gồm mã và tên, ví dụ "gemini-4-neon-xhigh   Gemini Neon (XHigh)".
    /// Các mã chỉ khác nhau ở mức sử dụng được gộp thành một mô hình.
    /// </summary>
    public static List<ModelInfo> ParseModels(string output)
    {
        var models = new List<ModelInfo>();
        foreach (var line in output.Split('\n'))
        {
            var match = ModelLine().Match(line.Trim());
            if (!match.Success) continue;
            var slug = match.Groups[1].Value;
            var name = match.Groups[2].Value.Trim();
            var effort = EffortLevels.Standard.FirstOrDefault(l => slug.EndsWith("-" + l.Id, StringComparison.Ordinal))?.Id;
            if (effort is null)
            {
                models.Add(new ModelInfo { Id = slug, Name = name });
                continue;
            }

            var id = slug[..^(effort.Length + 1)];
            var index = models.FindIndex(m => m.Id == id && m.EffortInName);
            if (index < 0) models.Add(new ModelInfo { Id = id, Name = LastParentheses().Replace(name, ""), Efforts = [effort], EffortInName = true });
            else models[index].Efforts.Add(effort);
        }

        return [.. models.Select(m => m.EffortInName ? SortEfforts(m) : m)];
    }

    private static ModelInfo SortEfforts(ModelInfo model)
    {
        var sorted = EffortLevels.Standard.Select(l => l.Id).Where(model.Efforts.Contains).ToList();
        return model with { Efforts = sorted, DefaultEffort = sorted.Contains("medium") ? "medium" : sorted[0] };
    }

    public override IReadOnlyList<string> BuildModelArguments(ToolChoice choice, ModelInfo? model)
    {
        if (choice.Model is null || model is not { EffortInName: true }) return base.BuildModelArguments(choice, model);
        var effort = choice.Effort ?? model.DefaultEffort ?? model.Efforts.FirstOrDefault();
        return ["--model", CheckModelName(effort is null ? choice.Model : $"{choice.Model}-{effort}")];
    }

    [GeneratedRegex(@"^([a-z0-9][a-z0-9.-]*-[a-z0-9.-]*)(?:\t\s*|\s{2,})(\S.*)$")]
    private static partial Regex ModelLine();

    [GeneratedRegex(@"\s*\([^()]*\)$")]
    private static partial Regex LastParentheses();
}
