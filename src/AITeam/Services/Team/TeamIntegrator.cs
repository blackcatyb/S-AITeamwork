using System.IO;
using System.Text.RegularExpressions;
using AITeam.Models;

namespace AITeam.Services;

/// <summary>Kiểm tra sản phẩm bằng code, không tốn hạn mức, trước khi nhờ trưởng nhóm ghép và trước khi rà soát.</summary>
public static partial class TeamIntegrator
{
    private const int MaxProblems = 40;

    /// <param name="files">Các file đã đổi trong lần chạy, để tìm chỗ trỏ tới file không có.</param>
    /// <returns>Những điều chưa ổn, viết cho cả người dùng lẫn AI đọc.</returns>
    public static List<string> Check(string folder, TeamRun run, IEnumerable<string> files)
    {
        var problems = new List<string>();
        foreach (var part in run.Plan.Parts.Where(p => run.Part(p.Id).State == StepState.Done && p.Role != TaskRole.Image))
        {
            foreach (var file in part.Files.Where(f => !f.Contains('*') && Path.HasExtension(f)))
            {
                if (Size(folder, file) is not { } size) problems.Add(T($"{file}: chưa có, thuộc phần \"{part.Title}\"."));
                else if (size == 0) problems.Add(T($"{file}: file rỗng, thuộc phần \"{part.Title}\"."));
            }
            if (run.Part(part.Id).Files.Count == 0 && part.Files.All(f => f.Contains('*'))) problems.Add(T($"Phần \"{part.Title}\" không tạo hay sửa file nào."));
        }
        foreach (var asset in run.Plan.Contract.Assets.Where(a => run.Plan.Find(a.Provider) is { } p && run.Part(p.Id).State == StepState.Done))
            if (CheckImage(folder, asset) is { } problem) problems.Add($"{asset.Path}: {problem}");

        if (run.Plan.Entry is { } entry && Size(folder, entry) is null) problems.Add(T($"{entry}: chưa có file chính để mở."));
        foreach (var file in files.Concat(run.Plan.Entry is { } main ? [main] : []).Distinct(StringComparer.OrdinalIgnoreCase))
            foreach (var missing in MissingLinks(folder, file)) problems.Add(T($"{file}: trỏ tới {missing}, nhưng không có file này."));
        return [.. problems.Distinct().Take(MaxProblems)];
    }

    private static long? Size(string folder, string file) =>
        ProjectFolder.ResolveInside(folder, file) is { } path && File.Exists(path) ? new FileInfo(path).Length : null;

    private static string? CheckImage(string folder, ContractAsset asset)
    {
        if (Size(folder, asset.Path) is null) return T("chưa có ảnh này.");
        if (Path.GetExtension(asset.Path).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp")) return null; // loại Windows không chắc đọc được
        if (ImageFiles.Measure(ProjectFolder.ResolveInside(folder, asset.Path)!) is not { } size) return T("không mở được như một ảnh.");
        // Ảnh AI vẽ được thu nhỏ giữ tỉ lệ, nên chỉ cần một chiều vừa khung là đúng.
        var fits = asset.Width <= 0 || asset.Height <= 0
            || size.Width <= asset.Width && size.Height <= asset.Height && (size.Width == asset.Width || size.Height == asset.Height);
        return fits ? null : T($"kích thước {size.Width}×{size.Height}, quy ước là {asset.Width}×{asset.Height}.");
    }

    /// <summary>Các file được nhắc tới trong HTML, CSS và JavaScript mà không có trong dự án.</summary>
    internal static List<string> MissingLinks(string folder, string file)
    {
        var pattern = Path.GetExtension(file).ToLowerInvariant() switch
        {
            ".html" or ".htm" => HtmlLink(),
            ".css" => CssLink(),
            ".js" or ".mjs" => ScriptLink(),
            _ => null
        };
        if (pattern is null || ProjectFolder.ResolveInside(folder, file) is not { } path || !File.Exists(path) || FileCheck.TryReadText(path) is not { } text) return [];
        var here = Path.GetDirectoryName(path)!;
        return [.. pattern.Matches(text).Select(m => m.Groups[1].Value.Trim()).Where(IsLocal).Select(link => link.Split('?', '#')[0])
            .Where(link => link.Length > 0 && Path.HasExtension(link) && !Exists(folder, here, link)).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Bỏ qua địa chỉ mạng, dữ liệu nhúng và chỗ do mẫu hoặc JavaScript điền vào.</summary>
    private static bool IsLocal(string link) => !link.StartsWith("//") && !link.Contains(':') && link.IndexOfAny(['{', '$', '<', '+', '*', '|']) < 0;

    private static bool Exists(string folder, string here, string link)
    {
        link = Uri.UnescapeDataString(link);
        // Đường dẫn bắt đầu bằng "/" tính từ gốc trang, mà gốc có thể là thư mục chứa file chính.
        string[] roots = link.StartsWith('/') ? [folder, here] : [here];
        return roots.Any(root => ProjectFolder.ResolveInside(folder, Path.Combine(root, link.TrimStart('/'))) is { } path && File.Exists(path));
    }

    [GeneratedRegex("""\b(?:src|href)\s*=\s*["']([^"']+)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlLink();

    [GeneratedRegex("""url\(\s*["']?([^"')]+)["']?\s*\)""", RegexOptions.IgnoreCase)]
    private static partial Regex CssLink();

    [GeneratedRegex("""\b(?:from|import)\s*\(?\s*["'](\.{1,2}/[^"']+)["']""")]
    private static partial Regex ScriptLink();
}
