using System.IO;
using AITeam.Models;
using AITeam.Tools;

namespace AITeam.Services;

/// <summary>Đường dẫn hoặc mẫu đường dẫn mà một phần phụ trách, ví dụ "game.js" hay "src/*".</summary>
public static class FilePattern
{
    private const char Star = '\uE000'; // giữ chỗ cho dấu *, vì Windows không cho dấu này trong tên file

    /// <summary>Chuẩn hóa. Trả về null nếu không phải đường dẫn tương đối nằm trong dự án.</summary>
    public static string? Normalize(string folder, string? path)
    {
        path = path?.Trim().Replace('\\', '/');
        if (string.IsNullOrEmpty(path) || path.IndexOfAny(['?', '"', '<', '>', '|', Star]) >= 0) return null;
        if (path.EndsWith('/')) path += "*";
        return AiJson.RelativePath(folder, path.Replace('*', Star))?.Replace(Star, '*');
    }

    /// <summary>Có file nào khớp cả hai mẫu không. Không phân biệt chữ hoa, chữ thường, như Windows.</summary>
    public static bool Overlaps(string a, string b)
    {
        return Meets(a, b) || HoldsInside(a, b) || HoldsInside(b, a);
    }

    /// <summary>File này có thuộc mẫu không.</summary>
    public static bool Covers(string pattern, string file) => Meets(pattern, file) || HoldsInside(pattern, file);

    /// <summary>Một thư mục và file bên trong nó cũng là trùng: "src" với "src/game.js". Tên có đuôi thì coi là file.</summary>
    private static bool HoldsInside(string folder, string file) =>
        file.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase)
        || !folder.Contains('*') && Path.GetExtension(folder).Length == 0 && Meets(folder + "/*", file);

    private static bool Meets(string a, string b)
    {
        (a, b) = (a.ToUpperInvariant(), b.ToUpperInvariant());
        var seen = new bool?[a.Length + 1, b.Length + 1];
        return Match(0, 0);

        bool Match(int i, int j)
        {
            if (seen[i, j] is { } known) return known;
            var result =
                i == a.Length && j == b.Length
                || i < a.Length && a[i] == '*' && (Match(i + 1, j) || j < b.Length && Match(i, j + 1))
                || j < b.Length && b[j] == '*' && (Match(i, j + 1) || i < a.Length && Match(i + 1, j))
                || i < a.Length && j < b.Length && a[i] != '*' && a[i] == b[j] && Match(i + 1, j + 1);
            seen[i, j] = result;
            return result;
        }
    }
}

/// <param name="PartId">Phần bị lỗi, hoặc null khi lỗi thuộc cả bảng.</param>
public sealed record TeamProblem(string? PartId, string Text);

/// <summary>Kiểm tra bảng phân công bằng code, không nhờ AI. Lời báo viết cho cả người dùng lẫn trưởng nhóm đọc.</summary>
public static class TeamPlanValidator
{
    public const int MinParts = 2, MaxParts = 5;

    /// <param name="findTool">Tìm công cụ theo mã. Trả về null nếu không giao việc cho công cụ đó được.</param>
    public static List<TeamProblem> Check(TeamPlan plan, string folder, Func<string, IAiTool?> findTool)
    {
        var problems = new List<TeamProblem>();
        if (plan.Parts.Count == 0 && plan.Advice is not null) return problems; // trưởng nhóm khuyên dùng chế độ khác

        if (plan.Parts.Count is < MinParts or > MaxParts)
            problems.Add(new(null, T($"Phải chia thành {MinParts} đến {MaxParts} phần, bảng này có {plan.Parts.Count} phần.")));
        foreach (var same in plan.Parts.GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            problems.Add(new(same.Key, T($"Mã phần \"{same.Key}\" bị dùng {same.Count()} lần.")));

        foreach (var part in plan.Parts) CheckPart(plan, part, folder, findTool, problems);
        CheckOverlaps(plan, folder, problems);
        CheckContract(plan, folder, problems);

        if (plan.Entry is { } entry)
        {
            if (FilePattern.Normalize(folder, entry) is not { } file || file.Contains('*'))
                problems.Add(new(null, T($"File chính phải là đường dẫn tương đối trong dự án: {entry}")));
            else if (!plan.Parts.SelectMany(p => p.Files).Concat(plan.SharedFiles).Any(f => FilePattern.Overlaps(f, file)) && !File.Exists(Path.Combine(folder, file)))
                problems.Add(new(null, T($"File chính {entry} chưa có và không phần nào phụ trách.")));
        }
        return problems;
    }

    private static void CheckPart(TeamPlan plan, TeamPart part, string folder, Func<string, IAiTool?> findTool, List<TeamProblem> problems)
    {
        void Add(string text) => problems.Add(new(part.Id, text));
        var name = Name(part);
        if (part.Id.Length == 0) Add(T("Có phần thiếu mã."));
        if (part.Title.Trim().Length == 0) Add(T($"Phần \"{part.Id}\" chưa có tên."));
        if (part.Tasks.Count == 0) Add(T($"{name} chưa có việc cần làm."));
        if (part.Files.Count == 0) Add(T($"{name} chưa có file phụ trách."));
        foreach (var file in part.Files) if (PathProblem(folder, file) is { } problem) Add($"{name}: {problem}");

        if (findTool(part.Choice.ToolId) is not { } tool) Add(T($"{name}: không giao được cho \"{part.Choice.ToolId}\"."));
        else if (part.Role == TaskRole.Image && !tool.CanGenerateImages) Add(T($"{name}: {tool.DisplayName} không tạo được ảnh."));

        if (part.Role != TaskRole.Image) return;
        foreach (var file in part.Files)
        {
            var assets = plan.Contract.Assets.Where(a => a.Provider == part.Id && FilePattern.Overlaps(file, a.Path)).ToList();
            if (assets.Count == 0) Add(T($"{name}: quy ước chưa ghi ảnh nào cho {file}."));
            foreach (var asset in assets.Where(a => a.Width is < 16 or > 4096 || a.Height is < 16 or > 4096))
                Add(T($"{name}: {asset.Path} phải có kích thước từ 16 đến 4096."));
            foreach (var asset in assets.Where(a => Path.GetExtension(a.Path).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg")))
                Add(T($"{name}: {asset.Path} phải là .png hoặc .jpg."));
        }
    }

    private static string? PathProblem(string folder, string file)
    {
        if (FilePattern.Normalize(folder, file) is not { } path) return T($"{file} không phải đường dẫn tương đối nằm trong dự án.");
        return path.Split('/').FirstOrDefault(FolderScanner.SkippedFolders.Contains) is { } skipped
            ? T($"{file} nằm trong thư mục {skipped}, nơi không được sao lưu.")
            : null;
    }

    /// <summary>Mỗi file chỉ thuộc một phần, hoặc thuộc nhóm chỉ trưởng nhóm được sửa.</summary>
    private static void CheckOverlaps(TeamPlan plan, string folder, List<TeamProblem> problems)
    {
        foreach (var file in plan.SharedFiles) if (PathProblem(folder, file) is { } problem) problems.Add(new(null, T($"File dùng chung: {problem}")));
        for (var i = 0; i < plan.Parts.Count; i++)
        {
            var part = plan.Parts[i];
            foreach (var file in part.Files)
            {
                foreach (var other in plan.Parts.Skip(i + 1))
                    foreach (var clash in other.Files.Where(f => FilePattern.Overlaps(file, f)))
                        problems.Add(new(other.Id, T($"{Name(part)} và {Name(other)} cùng phụ trách {Both(file, clash)}.")));
                foreach (var clash in plan.SharedFiles.Where(f => FilePattern.Overlaps(file, f)))
                    problems.Add(new(part.Id, T($"{Name(part)} phụ trách {Both(file, clash)}, nhưng đây là file dùng chung chỉ trưởng nhóm được sửa.")));
            }
        }
    }

    private static string Both(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase) ? a : T($"{a} (trùng với {b})");

    private static void CheckContract(TeamPlan plan, string folder, List<TeamProblem> problems)
    {
        void CheckIds(string what, string provider, IEnumerable<string> users)
        {
            if (plan.Find(provider) is null) problems.Add(new(null, T($"Quy ước {what}: không có phần \"{provider}\" để cung cấp.")));
            foreach (var id in users.Where(u => plan.Find(u) is null)) problems.Add(new(null, T($"Quy ước {what}: không có phần \"{id}\" để dùng.")));
        }

        foreach (var item in plan.Contract.Interfaces) CheckIds(item.Name, item.Provider, item.UsedBy);
        foreach (var same in plan.Contract.Interfaces.GroupBy(i => i.Name).Where(g => g.Count() > 1))
            problems.Add(new(null, T($"Quy ước {same.Key} bị ghi {same.Count()} lần. Mỗi thứ dùng chung chỉ có một bên cung cấp.")));

        foreach (var asset in plan.Contract.Assets)
        {
            CheckIds(asset.Path, asset.Provider, []);
            if (PathProblem(folder, asset.Path) is { } problem) problems.Add(new(null, T($"Quy ước ảnh: {problem}")));
            else if (asset.Path.Contains('*')) problems.Add(new(null, T($"Quy ước ảnh {asset.Path}: phải ghi đúng tên từng ảnh.")));
            else if (plan.Find(asset.Provider) is { } part && !part.Files.Any(f => FilePattern.Overlaps(f, asset.Path)))
                problems.Add(new(part.Id, T($"Quy ước cần {asset.Path}, nhưng {Name(part)} không phụ trách file này.")));
        }
        foreach (var same in plan.Contract.Assets.GroupBy(a => a.Path, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            problems.Add(new(null, T($"Ảnh {same.Key} bị ghi {same.Count()} lần trong quy ước.")));
        var images = plan.Contract.Assets.Count(a => plan.Find(a.Provider)?.Role == TaskRole.Image);
        if (images > AiJson.MaxImages) problems.Add(new(null, T($"Tối đa {AiJson.MaxImages} ảnh cần tạo, bảng này có {images}.")));
    }

    private static string Name(TeamPart part) => T($"Phần \"{(part.Title.Trim().Length > 0 ? part.Title.Trim() : part.Id)}\"");
}
