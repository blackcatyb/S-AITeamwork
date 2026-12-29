using System.Text;
using System.Text.RegularExpressions;
using AITeam.Models;

namespace AITeam.Services;

/// <summary>Đổi sự kiện của công cụ thành câu dễ đọc.</summary>
public static partial class ActivityMapper
{
    /// <summary>Dòng "việc đang làm" trong khối tiến độ.</summary>
    public static string Current(Activity item) => item.Kind switch
    {
        ActivityKind.Thinking => T("Đang suy nghĩ"),
        ActivityKind.Read => T($"Đang đọc {File(item)}"),
        ActivityKind.Search => T("Đang tìm trong dự án"),
        ActivityKind.Create => T($"Đang tạo {File(item)}"),
        ActivityKind.Edit => T($"Đang sửa {File(item)}"),
        ActivityKind.Write => T($"Đang ghi {File(item)}"),
        ActivityKind.Delete => T($"Đang xóa {File(item)}"),
        ActivityKind.Command => T("Đang chạy lệnh"),
        ActivityKind.Web => T("Đang tìm trên web"),
        ActivityKind.Test => T($"Đang thử sản phẩm: {TestAction(item.Target)}"),
        _ => T("Đang xử lý")
    };

    /// <summary>Dòng trong "Xem chi tiết" khi thao tác đã kết thúc.</summary>
    public static string Finished(Activity item)
    {
        var text = item.Kind switch
        {
            ActivityKind.Read => T($"Đọc {File(item)}"),
            ActivityKind.Search => item.Target is null ? T("Tìm trong dự án") : T($"Tìm trong dự án: {item.Target}"),
            ActivityKind.Create => T($"Tạo {File(item)}"),
            ActivityKind.Edit => T($"Sửa {File(item)}"),
            ActivityKind.Write => T($"Ghi {File(item)}"),
            ActivityKind.Delete => T($"Xóa {File(item)}"),
            ActivityKind.Command => T($"Chạy lệnh: {ShortCommand(item.Target ?? "")}"),
            ActivityKind.Web => item.Target is null ? T("Tìm trên web") : T($"Tìm trên web: {item.Target}"),
            ActivityKind.Test => T($"Thử sản phẩm: {TestAction(item.Target)}"),
            _ => item.Target is null ? T("Thao tác khác") : T($"Dùng công cụ {item.Target}")
        };
        return item.State == ActivityState.Failed ? T($"{text} (không thành công)") : text;
    }

    /// <summary>Tên thao tác của nhóm công cụ kiểm thử, xem TestServer.</summary>
    private static string TestAction(string? tool) => tool switch
    {
        "open_app" => T("mở sản phẩm"),
        "screenshot" => T("xem màn hình"),
        "list_elements" => T("đọc các nút và chữ"),
        "click" => T("bấm chuột"),
        "type_text" => T("gõ chữ"),
        "press_key" => T("bấm phím"),
        "scroll" => T("cuộn trang"),
        "close_app" => T("đóng sản phẩm"),
        _ => T("thao tác khác")
    };

    /// <summary>Bỏ phần gọi PowerShell hoặc cmd bọc bên ngoài, gộp thành một dòng ngắn.</summary>
    public static string ShortCommand(string command)
    {
        const int limit = 100;
        var inner = ShellPrefix().Replace(command, "");
        var text = Spaces().Replace(Unquote(inner) ?? inner.Trim('"', '\'', ' ', '\n'), " ").Trim();
        return text.Length <= limit ? text : text[..limit].TrimEnd() + "…";
    }

    /// <summary>
    /// Bỏ dấu nháy bọc ngoài. Codex nối nhiều đoạn nháy đơn và nháy kép thành một cụm.
    /// Trả về null nếu không phải đúng một cụm được bọc nháy.
    /// </summary>
    private static string? Unquote(string text)
    {
        text = text.Trim();
        if (text.Length == 0 || text[0] is not ('"' or '\'')) return null;
        var result = new StringBuilder();
        char? quote = null;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == quote) quote = null;
            else if (quote is null && c is ('"' or '\'')) quote = c;
            else if (quote is null && char.IsWhiteSpace(c)) return null;
            else if (quote != '\'' && c == '\\' && i + 1 < text.Length && text[i + 1] is ('"' or '\\' or '$' or '`')) result.Append(text[++i]);
            else result.Append(c);
        }
        return quote is null ? result.ToString() : null;
    }

    [GeneratedRegex(@"^\s*""?[^""]*?\b(powershell|pwsh|cmd)(\.exe)?""?\s+(-NoProfile\s+|-NonInteractive\s+)*(-Command|-c|/c)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex ShellPrefix();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    private static string File(Activity item) => item.Target ?? "file";

    /// <summary>Tóm tắt số file thay đổi, ví dụ "2 file mới, 1 file đã sửa".</summary>
    public static string Count(IReadOnlyCollection<FileChange> changes)
    {
        if (changes.Count == 0) return T("Không có file nào thay đổi");
        var parts = new[] { (ChangeKind.New, T("file mới")), (ChangeKind.Modified, T("file đã sửa")), (ChangeKind.Deleted, T("file đã xóa")) }
            .Select(p => (Count: changes.Count(c => c.Kind == p.Item1), p.Item2)).Where(p => p.Count > 0);
        return string.Join(", ", parts.Select(p => $"{p.Count} {p.Item2}"));
    }

    /// <summary>Lời báo lỗi cho người dùng: chuyện gì xảy ra và cần làm gì.</summary>
    /// <param name="retry">Cách thử lại, ví dụ "gửi lại yêu cầu".</param>
    public static string Explain(RunResult result, string tool, string retry) => result.Failure switch
    {
        RunFailure.NotLoggedIn => T($"{tool} chưa đăng nhập. Bấm Đăng nhập ở cột trái để tiếp tục trên trình duyệt, rồi {retry}."),
        RunFailure.OutOfQuota => T($"{tool} đã hết hạn mức.")
            + (result.ResetsAt is { } at ? T($" Hạn mức được đặt lại lúc {at.ToLocalTime():HH:mm dd/MM}.") : "")
            + T($" Hãy chờ, hoặc chọn công cụ khác ở dưới ô nhập, rồi {retry}."),
        RunFailure.SessionMissing => T($"{tool} không mở lại được cuộc trò chuyện trước. Hãy {retry}."),
        RunFailure.BadOutput => T($"{tool} trả về kết quả không đọc được. Hãy {retry}; nếu vẫn lỗi, cập nhật công cụ này."),
        RunFailure.Incomplete => T($"{tool} dừng giữa chừng, chưa làm xong việc. Hãy {retry}."),
        _ => T($"{tool} dừng vì có lỗi. Mở Xem chi tiết để biết lý do, rồi {retry}.")
    };
}
