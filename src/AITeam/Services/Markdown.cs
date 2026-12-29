using System.Text.RegularExpressions;

namespace AITeam.Services;

public enum MdKind { Paragraph, Heading, ListItem, Code, Table, Image }

/// <param name="Level">Cấp tiêu đề, hoặc độ thụt của mục danh sách.</param>
/// <param name="Marker">Dấu đầu mục ("•", "1."), tên ngôn ngữ của khối code, hoặc tên file ảnh có sẵn trong ứng dụng.</param>
public sealed record MdBlock(MdKind Kind, string Text, int Level = 0, string Marker = "");

public sealed record MdSpan(string Text, bool Bold = false, bool Code = false);

/// <summary>Đọc phần Markdown hay gặp trong câu trả lời của AI. Chỗ không nhận ra thì giữ nguyên chữ.</summary>
public static partial class Markdown
{
    /// <summary>Ảnh nhúng trong ứng dụng. Mọi địa chỉ ảnh khác, trên mạng hay trên máy, đều không được mở vì có thể do AI viết ra.</summary>
    public const string AppImage = "app:";

    public static List<MdBlock> Parse(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var blocks = new List<MdBlock>();
        var paragraph = new List<string>();

        void EndParagraph()
        {
            if (paragraph.Count > 0) blocks.Add(new MdBlock(MdKind.Paragraph, string.Join('\n', paragraph)));
            paragraph.Clear();
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.Trim();
            if (trimmed.StartsWith("```"))
            {
                EndParagraph();
                var code = new List<string>();
                while (++i < lines.Length && !lines[i].TrimStart().StartsWith("```")) code.Add(lines[i]);
                blocks.Add(new MdBlock(MdKind.Code, string.Join('\n', code), Marker: trimmed.Trim('`').Trim())); // chưa có dấu đóng thì vẫn hiện, vì chữ đang về dần
            }
            else if (trimmed.Length == 0) EndParagraph();
            else if (ImageLine().Match(trimmed) is { Success: true } image)
            {
                EndParagraph();
                blocks.Add(new MdBlock(MdKind.Image, image.Groups[1].Value, Marker: image.Groups[2].Value));
            }
            else if (HeadingLine().Match(trimmed) is { Success: true } heading)
            {
                EndParagraph();
                blocks.Add(new MdBlock(MdKind.Heading, heading.Groups[2].Value, heading.Groups[1].Length));
            }
            else if (ListLine().Match(line) is { Success: true } item)
            {
                EndParagraph();
                var marker = item.Groups[2].Value;
                blocks.Add(new MdBlock(MdKind.ListItem, item.Groups[3].Value, item.Groups[1].Length / 2, char.IsDigit(marker[0]) ? marker : "•"));
            }
            else if (trimmed.StartsWith('|') && i + 1 < lines.Length && TableRule().IsMatch(lines[i + 1]))
            {
                EndParagraph();
                var rows = new List<string> { trimmed };
                for (i++; i + 1 < lines.Length && lines[i + 1].TrimStart().StartsWith('|'); i++) rows.Add(lines[i + 1].Trim());
                blocks.Add(new MdBlock(MdKind.Table, string.Join('\n', rows)));
            }
            else paragraph.Add(trimmed);
        }
        EndParagraph();
        return blocks;
    }

    /// <summary>Các hàng của một khối bảng, hàng đầu là tiêu đề.</summary>
    public static List<string[]> Rows(MdBlock table) =>
        [.. table.Text.Split('\n').Select(r => r.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray())];

    /// <summary>Tách chữ đậm, chữ code và liên kết. Liên kết chỉ hiện thành chữ, không bấm được.</summary>
    public static List<MdSpan> Spans(string text)
    {
        var spans = new List<MdSpan>();
        var position = 0;
        foreach (Match match in Inline().Matches(text))
        {
            if (match.Index > position) spans.Add(new MdSpan(text[position..match.Index]));
            if (match.Groups["code"].Success) spans.Add(new MdSpan(match.Groups["code"].Value, Code: true));
            else if (match.Groups["bold"].Success) spans.Add(new MdSpan(match.Groups["bold"].Value.Replace("`", ""), Bold: true));
            else
            {
                var (label, target) = (match.Groups["label"].Value, match.Groups["target"].Value);
                var isWeb = target.StartsWith("http", StringComparison.OrdinalIgnoreCase); // liên kết tới file trên máy thì chỉ cần tên
                spans.Add(new MdSpan(isWeb && label != target ? $"{label} ({target})" : label.Trim('`')));
            }
            position = match.Index + match.Length;
        }
        if (position < text.Length) spans.Add(new MdSpan(text[position..]));
        return spans;
    }

    [GeneratedRegex(@"^!\[([^\]]*)\]\(" + AppImage + @"([a-z0-9-]+\.png)\)$")]
    private static partial Regex ImageLine();

    [GeneratedRegex(@"^(#{1,6})\s+(.+?)\s*#*$")]
    private static partial Regex HeadingLine();

    [GeneratedRegex(@"^(\s*)([-*+]|\d{1,3}[.)])\s+(.*)$")]
    private static partial Regex ListLine();

    [GeneratedRegex(@"^\s*\|?\s*:?-+:?\s*(\|\s*:?-+:?\s*)*\|?\s*$")]
    private static partial Regex TableRule();

    // Đường dẫn trên máy (C:\...) có thể chứa dấu cách và ngoặc, còn địa chỉ web thì không.
    [GeneratedRegex(@"`(?<code>[^`\n]+)`|\*\*(?<bold>[^*\n]+)\*\*|\[(?<label>[^\]\n]+)\]\((?:<(?<target>[^>\n]+)>|(?<target>(?:file:/*|/)?[A-Za-z]:[\\/](?:[^()\n]|\([^()\n]*\))+)|(?<target>[^)\s]+))\)")]
    private static partial Regex Inline();
}
