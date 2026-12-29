using System.Text.Json;
using AITeam.Models;
using AITeam.Tools;

namespace AITeam.Services;

/// <param name="Tools">Các công cụ đang đăng nhập, trưởng nhóm chỉ được chia việc cho những công cụ này.</param>
/// <param name="Defaults">Lựa chọn dưới ô nhập, dùng cho mô hình và mức của từng loại việc.</param>
/// <param name="Current">Bảng đang có, khi người dùng nhờ chia lại.</param>
/// <param name="Wish">Lời người dùng nhờ chia lại.</param>
public sealed record TeamPlanRequest(IReadOnlyList<IAiTool> Tools, RoleChoices Defaults, TeamPlan? Current = null, string? Wish = null);

/// <summary>Nhờ trưởng nhóm lập bảng phân công. Bước này chỉ đọc.</summary>
public static class TeamPlanner
{
    private static string Retry => T("bấm Chạy lại ở khối tiến độ");

    /// <summary>Trả về bảng đã kiểm tra. Sai thì gửi lỗi cụ thể cho trưởng nhóm sửa một lần, vẫn sai thì báo lỗi.</summary>
    public static Task<(TeamPlan? Plan, AiAnswer Answer)> PlanAsync(RunSetup setup, TeamPlanRequest request, RunCallbacks callbacks, CancellationToken cancel) =>
        Task.Run(() => WorkAsync(setup, request, callbacks, cancel), CancellationToken.None);

    private static async Task<(TeamPlan?, AiAnswer)> WorkAsync(RunSetup setup, TeamPlanRequest request, RunCallbacks callbacks, CancellationToken cancel)
    {
        var caller = new AiCaller(setup, callbacks, request.Current is null ? Retry : T("bấm Chia lại"), cancel);
        var answer = await caller.TalkAsync(StepKind.Plan, AiTask.TeamPlan, summary => TeamPrompts.Plan(setup.Job, request, summary), setup.Job.Attachments);
        if (answer.Problem is not null) return (null, answer);
        if (Read(answer.Text, setup.Folder, request, out var problem) is { } plan) return (plan, answer);

        callbacks.Detail(StepKind.Plan, T($"Bảng phân công chưa hợp lệ, yêu cầu trưởng nhóm sửa một lần. {problem}"));
        var session = answer.SessionId;
        answer = await caller.TalkAsync(StepKind.Plan, AiTask.TeamPlan,
            summary => (session is null || summary is not null ? TeamPrompts.Plan(setup.Job, request, summary) + "\n\n" : "") + PromptTemplates.Reformat(problem), []);
        if (answer.Problem is not null) return (null, answer);
        if (Read(answer.Text, setup.Folder, request, out problem) is { } second) return (second, answer);
        return (null, answer with
        {
            Problem = T($"{setup.Code.Tool.DisplayName} lập bảng phân công chưa hợp lệ hai lần nên đã dừng:\n{problem}\n\nHãy thử lại, viết yêu cầu rõ hơn, hoặc chọn trưởng nhóm khác."),
            Result = new RunResult { Failure = RunFailure.BadOutput }
        });
    }

    /// <param name="problem">Các lỗi, để nhắc trưởng nhóm sửa và để báo cho người dùng.</param>
    internal static TeamPlan? Read(string answer, string folder, TeamPlanRequest request, out string problem)
    {
        if (AiJson.FindObject(answer, "parts") is not { } json)
        {
            problem = T("Không tìm thấy đối tượng JSON có trường \"parts\".");
            return null;
        }
        var plan = new TeamPlan
        {
            Summary = json.GetText("summary")?.Trim() ?? "",
            Entry = json.GetText("entry")?.Trim() is { Length: > 0 } entry && entry != "null" ? FilePattern.Normalize(folder, entry) ?? entry : null,
            Contract = ReadContract(json.Get("contract") ?? default, folder),
            Parts = [.. AiJson.Items(json, "parts").Select(p => ReadPart(p, folder, request))],
            SharedFiles = Paths(json, "sharedFiles", folder),
            Advice = ReadAdvice(json)
        };
        var problems = TeamPlanValidator.Check(plan, folder, id => request.Tools.FirstOrDefault(t => t.Id == id));
        if (plan.Summary.Length == 0) problems.Insert(0, new TeamProblem(null, T("Thiếu \"summary\".")));
        problem = string.Join("\n", problems.Select(p => "• " + p.Text));
        return problems.Count == 0 ? plan : null;
    }

    private static TeamAdvice? ReadAdvice(JsonElement json) =>
        json.Get("advice") is { } advice && advice.GetText("reason")?.Trim() is { Length: > 0 } reason
            ? new TeamAdvice(advice.GetText("mode")?.Trim().ToLowerInvariant() == "fast" ? RunMode.Fast : RunMode.Full, reason)
            : null;

    private static TeamPart ReadPart(JsonElement json, string folder, TeamPlanRequest request)
    {
        var role = json.GetText("type")?.Trim().ToLowerInvariant() == "image" ? TaskRole.Image : TaskRole.Code;
        var id = json.GetText("id")?.Trim() ?? "";
        var tool = json.GetText("tool")?.Trim().ToLowerInvariant();
        var wanted = request.Defaults.Get(role);
        var before = request.Current?.Find(id);
        return new TeamPart
        {
            Id = id,
            Title = json.GetText("title")?.Trim() ?? "",
            Role = role,
            // Cùng công cụ thì giữ mô hình và mức người dùng đã chọn.
            Choice = before?.Role == role && before.Choice.ToolId == tool ? before.Choice
                : string.IsNullOrEmpty(tool) || tool == wanted.ToolId ? wanted
                : new ToolChoice { ToolId = tool },
            Files = Paths(json, "files", folder),
            Tasks = AiJson.Texts(json, "tasks"),
            Acceptance = AiJson.Texts(json, "acceptance")
        };
    }

    /// <summary>Quy ước mới trưởng nhóm đề nghị. Trả về null nếu không cần đổi, hoặc kèm lý do nếu quy ước mới không dùng được.</summary>
    internal static ContractProposal? ReadProposal(string answer, string folder, TeamPlan plan, Func<string, IAiTool?> findTool, out string? problem)
    {
        problem = null;
        if (AiJson.FindObject(answer, "redo") is not { } json)
        {
            problem = T("Câu trả lời sai định dạng.");
            return null;
        }
        if (json.Get("contract") is not { ValueKind: JsonValueKind.Object } contract) return null;
        var next = plan with { Contract = ReadContract(contract, folder) };
        // Chỉ xét lỗi do quy ước mới gây ra. Bảng cũ đã được người dùng duyệt.
        var added = TeamPlanValidator.Check(next, folder, findTool).Except(TeamPlanValidator.Check(plan, folder, findTool)).Select(p => p.Text).ToList();
        if (added.Count > 0)
        {
            problem = string.Join(" ", added);
            return null;
        }
        var redo = AiJson.Texts(json, "redo").Distinct().Where(id => plan.Find(id) is not null).ToList();
        return new ContractProposal(next.Contract, redo, json.GetText("reason")?.Trim() ?? "");
    }

    private static Contract ReadContract(JsonElement json, string folder) => new()
    {
        Interfaces = [.. AiJson.Items(json, "interfaces").Select(i => new ContractItem(
            i.GetText("name")?.Trim() ?? "", i.GetText("provider")?.Trim() ?? "", [.. AiJson.Texts(i, "usedBy").Distinct()], i.GetText("detail")?.Trim() ?? ""))],
        Assets = [.. AiJson.Items(json, "assets").Select(a => new ContractAsset(
            FilePattern.Normalize(folder, a.GetText("path")) ?? a.GetText("path") ?? "", a.GetText("provider")?.Trim() ?? "",
            Size(a, "width"), Size(a, "height"), a.Get("transparent") is { ValueKind: JsonValueKind.True }, a.GetText("detail")?.Trim()))],
        Rules = AiJson.Texts(json, "rules")
    };

    private static int Size(JsonElement json, string name) => (int)Math.Clamp(json.GetNumber(name) ?? 0, 0, 100_000);

    /// <summary>Đường dẫn sai thì giữ nguyên, để phần kiểm tra báo đúng chữ AI đã viết.</summary>
    private static List<string> Paths(JsonElement json, string name, string folder) =>
        [.. AiJson.Texts(json, name).Select(f => FilePattern.Normalize(folder, f) ?? f).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>
    /// Đề xuất người rà soát. Ưu tiên công cụ không viết code và không phải trưởng nhóm, rồi tới công cụ người dùng đang chọn.
    /// Đây chỉ là đề xuất trên bảng phân công, người dùng xem và đổi được trước khi chạy.
    /// </summary>
    public static ToolChoice PickReviewer(TeamPlan plan, ToolChoice lead, ToolChoice wanted, IReadOnlyList<string> available)
    {
        var writers = plan.Parts.Where(p => p.Role == TaskRole.Code).Select(p => p.Choice.ToolId).ToHashSet();
        var order = available.OrderByDescending(id => id == wanted.ToolId).ToList(); // công cụ đang chọn đứng đầu
        var id = order.Find(t => t != lead.ToolId && !writers.Contains(t)) ?? order.Find(t => t != lead.ToolId) ?? order.FirstOrDefault() ?? wanted.ToolId;
        return id == wanted.ToolId ? wanted : new ToolChoice { ToolId = id };
    }
}
