using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace AITeam.Services;

/// <param name="Lines">Các gạch đầu dòng, giữ nguyên Markdown. Ảnh minh họa, nếu có, là dòng cuối.</param>
public sealed record VersionNotes(Version Version, string Date, IReadOnlyList<string> Lines);

/// <summary>
/// Lịch sử cập nhật, lấy từ chính hai file hướng dẫn trong thư mục docs (được nhúng vào ứng dụng lúc build).
/// Ra bản mới thì chỉ cần viết ở đó. Mỗi bản có dạng "**1.20.0** (ngày)" rồi tới các dòng "- ".
/// Chức năng lớn thì thêm một dòng ẩn "&lt;!-- ảnh: ten-file.png | mô tả --&gt;", file nằm trong docs/images. GitHub không hiện dòng này, ứng dụng thì hiện ảnh.
/// </summary>
public static partial class VersionHistory
{
    private const int Most = 5;

    /// <summary>Mới nhất đứng đầu.</summary>
    public static IReadOnlyList<VersionNotes> Load(bool english)
    {
        using var source = typeof(VersionHistory).Assembly.GetManifestResourceStream(english ? "USER-GUIDE.md" : "HUONG-DAN.md")!;
        using var reader = new StreamReader(source);
        return Parse(reader.ReadToEnd(), english);
    }

    public static IReadOnlyList<VersionNotes> Parse(string guide, bool english)
    {
        var result = new List<VersionNotes>();
        var lines = guide.Replace("\r", "").Split('\n')
            .SkipWhile(l => l != (english ? "## Version history" : "## Lịch sử cập nhật")).Skip(1)
            .TakeWhile(l => !l.StartsWith("## "));
        List<string>? current = null;
        foreach (var line in lines)
        {
            if (Title().Match(line) is { Success: true } title)
                result.Add(new VersionNotes(Version.Parse(title.Groups[1].Value), title.Groups[2].Value, current = []));
            else if (line.StartsWith("- ")) current?.Add(line);
            else if (Picture().Match(line) is { Success: true } picture) current?.Add($"![{picture.Groups[2].Value}]({Markdown.AppImage}{picture.Groups[1].Value})");
        }
        return result;
    }

    /// <summary>
    /// Tóm tắt cho lần mở đầu sau khi cập nhật, dạng Markdown, gồm cả những bản bị bỏ qua ở giữa. Không có gì để hiện thì trả về null.
    /// </summary>
    /// <param name="previous">Bản dùng lần trước. Null khi bản đó chưa biết ghi lại số của mình, lúc đó chỉ hiện bản hiện tại.</param>
    public static string? Summary(IReadOnlyList<VersionNotes> history, string? previous, string current)
    {
        if (!Version.TryParse(current, out var now)) return null;
        var before = Version.TryParse(previous, out var old) ? old : null;
        var news = history.Where(v => v.Lines.Count > 0 && (before is null ? v.Version == now : v.Version > before && v.Version <= now)).ToList();
        if (news.Count == 0) return null;
        var text = Write(news.Take(Most));
        return news.Count > Most ? text + "\n\n" + T("Các bản cũ hơn có trong mục Lịch sử cập nhật của hướng dẫn sử dụng.") : text;
    }

    /// <summary>Toàn bộ lịch sử, để xem lại bất cứ lúc nào.</summary>
    public static string All(IReadOnlyList<VersionNotes> history) => Write(history.Where(v => v.Lines.Count > 0));

    /// <summary>
    /// Những dòng có đủ các từ đang tìm, không phân biệt hoa thường và dấu. Gõ số phiên bản thì hiện trọn bản đó.
    /// Dòng đầu nói luôn bản sớm nhất, vì thường tìm để biết chức năng có từ bản nào.
    /// </summary>
    public static string Search(IReadOnlyList<VersionNotes> history, string query)
    {
        var words = Plain(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return All(history);
        var number = query.Trim().TrimStart('v', 'V');
        var found = history
            .Select(v => $"{v.Version}.".StartsWith(number.TrimEnd('.') + ".", StringComparison.Ordinal) ? v : v with { Lines = [.. v.Lines.Where(Matches)] })
            .Where(v => v.Lines.Count > 0).ToList();
        if (found.Count == 0) return T("Không tìm thấy. Hãy thử từ khác hoặc ngắn hơn.");
        return T($"Tìm thấy ở {found.Count} phiên bản, sớm nhất là bản {found[^1].Version}.") + "\n\n" + Write(found);

        bool Matches(string line)
        {
            var text = Plain(line.StartsWith("![") ? line[..line.IndexOf(']')] : line); // không tìm trong tên file ảnh
            return words.All(text.Contains);
        }
    }

    /// <summary>Bỏ dấu, chữ hoa và ký hiệu Markdown để so sánh.</summary>
    private static string Plain(string text) =>
        string.Concat(text.Normalize(NormalizationForm.FormD).Where(c => c is not ('*' or '`') && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark))
            .ToLowerInvariant().Replace('đ', 'd').Replace('’', '\'');

    private static string Write(IEnumerable<VersionNotes> versions) =>
        string.Join("\n\n", versions.Select(v => $"### {T($"Bản {v.Version}")} {v.Date}\n{string.Join('\n', v.Lines)}"));

    [GeneratedRegex(@"^<!-- ảnh: ([a-z0-9-]+\.png) \| (.+?) -->$")] private static partial Regex Picture();
    [GeneratedRegex(@"^\*\*(\d+\.\d+\.\d+)\*\*\s*(\([^)]*\))?")] private static partial Regex Title();
}
