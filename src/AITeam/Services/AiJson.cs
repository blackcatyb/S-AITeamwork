using System.IO;
using System.Text.Json;
using AITeam.Models;

namespace AITeam.Services;

/// <summary>Đọc kế hoạch và kết quả rà soát từ câu trả lời của AI. Mọi trường đều được kiểm tra trước khi dùng.</summary>
public static class AiJson
{
    public const int MaxImages = 20;
    private static readonly string[] ProductTypes = ["web", "game", "desktop", "script", "document", "other"];

    /// <param name="problem">Lý do không dùng được, để nhắc AI làm lại.</param>
    public static Plan? ReadPlan(string answer, string folder, out string problem)
    {
        if (FindObject(answer, "summary") is not { } json)
        {
            problem = T("Không tìm thấy đối tượng JSON có trường \"summary\".");
            return null;
        }
        problem = "";
        var summary = json.GetText("summary")?.Trim();
        if (string.IsNullOrEmpty(summary)) { problem = T("Thiếu \"summary\"."); return null; }

        string? entry = null;
        if (json.GetText("entry")?.Trim() is { Length: > 0 } wanted && wanted != "null")
        {
            entry = RelativePath(folder, wanted);
            if (entry is null) { problem = T($"\"entry\" phải là đường dẫn tương đối trong dự án: {wanted}"); return null; }
        }

        var images = new List<PlannedImage>();
        foreach (var item in Items(json, "images"))
        {
            if (ReadImage(item, folder, out problem) is not { } image) return null;
            if (images.Any(i => i.File.Equals(image.File, StringComparison.OrdinalIgnoreCase))) { problem = T($"Ảnh bị lặp: {image.File}"); return null; }
            images.Add(image);
        }
        if (images.Count > MaxImages) { problem = T($"Tối đa {MaxImages} ảnh."); return null; }

        var type = json.GetText("productType")?.ToLowerInvariant();
        var plan = new Plan
        {
            Summary = summary,
            ProductType = ProductTypes.Contains(type) ? type! : "other",
            Entry = entry,
            CodeTasks = Texts(json, "codeTasks"),
            Images = images,
            Acceptance = Texts(json, "acceptance")
        };
        if (plan.CodeTasks.Count + images.Count > 0) return plan;
        problem = T("\"codeTasks\" và \"images\" không được cùng rỗng.");
        return null;
    }

    private static PlannedImage? ReadImage(JsonElement item, string folder, out string problem)
    {
        problem = "";
        var name = item.GetText("file")?.Trim();
        var file = RelativePath(folder, name);
        if (file is null) problem = T($"Đường dẫn ảnh phải nằm trong dự án: {name}");
        else if (Path.GetExtension(file).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg")) problem = T($"Ảnh phải là .png hoặc .jpg: {name}");
        else if (file.Split('/').Any(FolderScanner.SkippedFolders.Contains)) problem = T($"Không đặt ảnh trong thư mục không được sao lưu: {name}");
        var width = item.GetNumber("width") ?? 0;
        var height = item.GetNumber("height") ?? 0;
        if (width is < 16 or > 4096 || height is < 16 or > 4096) problem = T($"Kích thước ảnh phải từ 16 đến 4096: {name}");
        var description = item.GetText("description")?.Trim();
        if (string.IsNullOrEmpty(description)) problem = T($"Ảnh thiếu mô tả: {name}");
        return problem.Length > 0 ? null
            : new PlannedImage(file!, (int)width, (int)height, item.Get("transparent") is { ValueKind: JsonValueKind.True }, description!);
    }

    /// <param name="team">Đọc thêm trường "part" của chế độ Chia nhóm.</param>
    public static Review? ReadReview(string answer, out string problem, bool team = false)
    {
        if (FindObject(answer, "verdict") is not { } json)
        {
            problem = T("Không tìm thấy đối tượng JSON có trường \"verdict\".");
            return null;
        }
        problem = "";
        var issues = new List<ReviewIssue>();
        foreach (var item in Items(json, "issues"))
        {
            if (!Enum.TryParse<Severity>(item.GetText("severity"), ignoreCase: true, out var severity) || !Enum.IsDefined(severity))
            {
                problem = T("\"severity\" phải là high, medium hoặc low.");
                return null;
            }
            if (item.GetText("problem")?.Trim() is not { Length: > 0 } text) { problem = T("Có lỗi thiếu \"problem\"."); return null; }
            issues.Add(new ReviewIssue(severity, Blank(item.GetText("file")), text, Blank(item.GetText("suggestion")), team ? Blank(item.GetText("part")) : null));
        }
        var verdict = json.GetText("verdict")?.ToLowerInvariant();
        if (verdict is not ("pass" or "fix")) problem = T("\"verdict\" phải là pass hoặc fix.");
        else if (verdict == "fix" && issues.Count == 0) problem = T("\"verdict\" là fix nhưng không nêu lỗi nào.");
        return problem.Length > 0 ? null : new Review([.. issues.OrderBy(i => i.Severity)]);
    }

    public static PartResult? ReadPart(string answer, out string problem)
    {
        if (FindObject(answer, "status") is not { } json)
        {
            problem = T("Không tìm thấy đối tượng JSON có trường \"status\".");
            return null;
        }
        var status = json.GetText("status")?.Trim().ToLowerInvariant();
        var summary = json.GetText("summary")?.Trim();
        problem = status is not ("done" or "blocked") ? T("\"status\" phải là done hoặc blocked.") : string.IsNullOrEmpty(summary) ? T("Thiếu \"summary\".") : "";
        return problem.Length > 0 ? null
            : new PartResult(status == "blocked", summary!, Texts(json, "provided"), Texts(json, "requests"), Texts(json, "contractProblems"), NextIdeas.Clean(Texts(json, "next")));
    }

    /// <summary>Danh sách file trưởng nhóm đã sửa kèm lý do. Chỉ để giải thích, còn file nào thật sự đổi thì ứng dụng tự biết.</summary>
    public static List<FileNote> ReadEdits(string answer, string folder) => FindObject(answer, "status") is not { } json ? []
        : [.. Items(json, "files").Select(f => new FileNote(RelativePath(folder, f.GetText("file")?.Trim()) ?? "", f.GetText("reason")?.Trim() ?? "")).Where(f => f.File.Length > 0 && f.Reason.Length > 0)];

    /// <summary>Tìm đối tượng JSON trong câu trả lời, kể cả khi AI viết thêm lời dẫn hoặc bọc trong khối code.</summary>
    internal static JsonElement? FindObject(string text, string field)
    {
        var end = text.LastIndexOf('}');
        var start = text.IndexOf('{');
        for (var attempt = 0; attempt < 50 && start >= 0 && start < end; attempt++, start = text.IndexOf('{', start + 1))
            if (JsonLines.TryParse(text[start..(end + 1)], out var json) && json.Get(field) is not null) return json;
        return null;
    }

    internal static string? RelativePath(string folder, string? path) =>
        path is null || Path.IsPathRooted(path) || ProjectFolder.ResolveInside(folder, path) is not { } full || ProjectFolder.Same(full, folder)
            ? null
            : Path.GetRelativePath(folder, full).Replace('\\', '/');

    internal static IEnumerable<JsonElement> Items(JsonElement json, string name) =>
        json.Get(name) is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray() : [];

    internal static List<string> Texts(JsonElement json, string name) =>
        [.. Items(json, name).Where(i => i.ValueKind == JsonValueKind.String).Select(i => i.GetString()!.Trim()).Where(t => t.Length > 0)];

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
