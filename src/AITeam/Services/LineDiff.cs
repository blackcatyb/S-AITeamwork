using System.IO;
using System.Text;

namespace AITeam.Services;

public enum DiffKind { Same, Added, Removed, Gap }

public sealed record DiffLine(DiffKind Kind, string Text)
{
    /// <summary>Dấu đầu dòng, để không chỉ phân biệt bằng màu.</summary>
    public string Mark => Kind switch { DiffKind.Added => "+", DiffKind.Removed => "−", _ => " " };
}

/// <summary>So sánh hai bản của một file theo từng dòng.</summary>
public static class LineDiff
{
    private const int Context = 3;
    private const long MaxCells = 4_000_000;
    private const long MaxBytes = 2 * 1024 * 1024;

    /// <summary>Đọc file chữ. Trả về null nếu file quá lớn hoặc không phải file chữ.</summary>
    public static string[]? ReadLines(string file)
    {
        if (new FileInfo(file).Length > MaxBytes) return null;
        using var stream = FolderScanner.OpenShared(file);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var text = reader.ReadToEnd();
        return text.Contains('\0') ? null : text.Replace("\r\n", "\n").Split('\n');
    }

    /// <summary>File chữ là file không có ký tự rỗng trong 4 KB đầu.</summary>
    public static bool IsText(string file)
    {
        try
        {
            using var stream = FolderScanner.OpenShared(file);
            var buffer = new byte[4096];
            var count = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            return !buffer.AsSpan(0, count).Contains((byte)0);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Chỉ giữ vài dòng quanh chỗ thay đổi, phần giống nhau ở giữa được rút gọn.</summary>
    public static List<DiffLine> Compare(string[] before, string[] after)
    {
        var start = 0;
        while (start < before.Length && start < after.Length && before[start] == after[start]) start++;
        var end = 0;
        while (end < before.Length - start && end < after.Length - start && before[^(end + 1)] == after[^(end + 1)]) end++;

        var lines = before.Take(start).Select(l => new DiffLine(DiffKind.Same, l)).ToList();
        lines.AddRange(Middle(before[start..^end], after[start..^end]));
        lines.AddRange(before[^end..].Select(l => new DiffLine(DiffKind.Same, l)));
        return Shorten(lines);
    }

    /// <summary>Dãy con chung dài nhất. Phần khác nhau quá lớn thì coi như thay cả đoạn.</summary>
    private static IEnumerable<DiffLine> Middle(string[] a, string[] b)
    {
        if ((long)a.Length * b.Length > MaxCells)
            return a.Select(l => new DiffLine(DiffKind.Removed, l)).Concat(b.Select(l => new DiffLine(DiffKind.Added, l)));

        var common = new int[a.Length + 1, b.Length + 1];
        for (var x = a.Length - 1; x >= 0; x--)
            for (var y = b.Length - 1; y >= 0; y--)
                common[x, y] = a[x] == b[y] ? common[x + 1, y + 1] + 1 : Math.Max(common[x + 1, y], common[x, y + 1]);

        var result = new List<DiffLine>();
        int i = 0, j = 0;
        while (i < a.Length || j < b.Length)
        {
            if (i < a.Length && j < b.Length && a[i] == b[j]) { result.Add(new(DiffKind.Same, a[i++])); j++; }
            else if (i < a.Length && (j == b.Length || common[i + 1, j] >= common[i, j + 1])) result.Add(new(DiffKind.Removed, a[i++]));
            else result.Add(new(DiffKind.Added, b[j++]));
        }
        return result;
    }

    private static List<DiffLine> Shorten(List<DiffLine> lines)
    {
        var near = new bool[lines.Count];
        for (var i = 0; i < lines.Count; i++)
            if (lines[i].Kind != DiffKind.Same)
                for (var k = Math.Max(0, i - Context); k <= Math.Min(lines.Count - 1, i + Context); k++) near[k] = true;

        var result = new List<DiffLine>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (near[i]) { result.Add(lines[i]); continue; }
            var from = i;
            while (i + 1 < lines.Count && !near[i + 1]) i++;
            result.Add(new DiffLine(DiffKind.Gap, T($"… {i - from + 1} dòng không đổi")));
        }
        return result;
    }
}
