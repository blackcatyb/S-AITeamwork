namespace AITeam.Services;

/// <summary>Gợi ý việc làm tiếp. AI viết chúng trong một khối riêng ở cuối câu trả lời, ứng dụng tách ra thành nút bấm.</summary>
public static class NextIdeas
{
    public const string Open = "<goi-y>", Close = "</goi-y>";
    private const int Max = 3, MaxLength = 160;

    /// <summary>Lời nhờ AI gợi ý, đặt cuối câu lệnh.</summary>
    public const string Ask = $"""


        Cuối câu trả lời, thêm đúng một khối như sau với 2 hoặc 3 việc nên làm tiếp cho chính sản phẩm này. Mỗi việc là một câu yêu cầu ngắn, viết như lời người dùng nhờ bạn. Ứng dụng tự tách khối này ra, nên đừng nhắc đến nó.
        {Open}
        - Thêm âm thanh khi nối đúng
        {Close}
        """;

    /// <summary>Bỏ khối gợi ý khỏi câu trả lời. Dùng được cả khi AI mới viết tới giữa khối.</summary>
    public static (string Text, List<string> Ideas) Split(string answer)
    {
        var start = answer.IndexOf(Open, StringComparison.OrdinalIgnoreCase);
        if (start < 0) return (HidePartial(answer), []);
        var body = answer[(start + Open.Length)..];
        var end = body.IndexOf(Close, StringComparison.OrdinalIgnoreCase);
        var after = end < 0 ? "" : body[(end + Close.Length)..].TrimEnd();
        return (answer[..start].TrimEnd() + after, Clean((end < 0 ? body : body[..end]).Split('\n')));
    }

    public static List<string> Clean(IEnumerable<string> lines) =>
        [.. lines.Select(l => l.Trim().TrimStart('-', '*', '•', ' ').Trim('"', ' ')).Where(l => l.Length is > 0 and <= MaxLength && l[0] != '<').Distinct().Take(Max)];

    /// <summary>Đang viết dở dấu mở khối thì giấu phần dở đó, để màn hình không nháy chữ lạ.</summary>
    private static string HidePartial(string text)
    {
        for (var length = Math.Min(Open.Length - 1, text.Length); length > 0; length--)
            if (text.EndsWith(Open[..length], StringComparison.OrdinalIgnoreCase)) return text[..^length];
        return text;
    }
}
