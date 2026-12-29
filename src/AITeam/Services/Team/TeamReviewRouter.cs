using System.Text.RegularExpressions;
using AITeam.Models;

namespace AITeam.Services;

/// <summary>Chia lỗi rà soát về đúng phần phụ trách. Dựa vào tên file, vì AI có thể ghi nhầm mã phần.</summary>
public static partial class TeamReviewRouter
{
    /// <returns>Mã phần, hoặc TeamRun.LeadId khi lỗi nằm giữa hai phần hay ở file dùng chung.</returns>
    public static string Owner(TeamPlan plan, string folder, ReviewIssue issue)
    {
        if (issue.Part == TeamRun.LeadId) return TeamRun.LeadId; // người rà soát nói rõ là hai phần không khớp
        var files = Files(folder, issue.File);
        // Không nêu file thì chỉ còn cách tin mã phần.
        if (files.Count == 0) return issue.Part is { } id && plan.Find(id) is { Role: TaskRole.Code } ? id : TeamRun.LeadId;

        var owners = files.Select(f => plan.Parts.FirstOrDefault(p => p.Files.Any(pattern => FilePattern.Covers(pattern, f)))).Distinct().ToList();
        if (owners is not [{ } owner]) return TeamRun.LeadId;
        // Phần tạo ảnh chỉ vẽ lại được những ảnh có trong quy ước.
        return owner.Role != TaskRole.Image || Images(plan, folder, owner.Id, issue).Count > 0 ? owner.Id : TeamRun.LeadId;
    }

    /// <summary>Những ảnh trong quy ước mà lỗi này nói tới.</summary>
    public static List<ContractAsset> Images(TeamPlan plan, string folder, string id, ReviewIssue issue)
    {
        var files = Files(folder, issue.File);
        return [.. plan.Contract.Assets.Where(a => a.Provider == id && files.Contains(a.Path, StringComparer.OrdinalIgnoreCase))];
    }

    /// <summary>AI có thể ghi nhiều file trong một lỗi, hoặc kèm số dòng.</summary>
    private static List<string> Files(string folder, string? text) => text is null ? []
        : [.. Separators().Split(text).Select(f => FilePattern.Normalize(folder, LineNumber().Replace(f.Trim(' ', '`'), ""))).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)];

    [GeneratedRegex(@"[,;\n]|\s(?:và|and|&)\s")]
    private static partial Regex Separators();

    [GeneratedRegex(@"(:\d+([:-]\d+)?|\s*\(.*\))$")]
    private static partial Regex LineNumber();
}
