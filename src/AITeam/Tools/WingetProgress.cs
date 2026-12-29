using System.Globalization;
using System.Text.RegularExpressions;

namespace AITeam.Tools;

/// <summary>Một bước khi cài công cụ.</summary>
/// <param name="Downloading">True khi đang tải, dừng được. False khi đang chép vào máy, dừng thì hỏng bản cài.</param>
/// <param name="Amount">Số đã tải do winget báo, ví dụ "45,2 MB / 217 MB". Null khi chưa biết, không bao giờ là số đoán.</param>
public sealed record InstallProgress(bool Downloading, string? Amount = null);

/// <summary>
/// Đọc các dòng winget in ra mà không dựa vào ngôn ngữ: dòng có địa chỉ là bắt đầu tải một gói,
/// dòng chữ kế tiếp là đã tải xong gói đó, còn "3.00 MB / 10.1 MB" là số đã tải.
/// </summary>
public sealed partial class WingetProgress
{
    private bool _started, _downloading = true;
    private string _total = "";
    private double _done;

    /// <summary>Trả về bước mới, hoặc null nếu dòng này không cho biết gì thêm.</summary>
    public InstallProgress? Read(string line)
    {
        if (line.Contains("https://", StringComparison.OrdinalIgnoreCase))
        {
            (_started, _downloading, _total, _done) = (true, true, "", 0);
            return new InstallProgress(true);
        }

        if (Amount().Match(line) is { Success: true } match)
        {
            if (!_downloading) return null; // thanh tiến độ của bước chép file
            var (done, total) = (match.Groups[1].Value, match.Groups[2].Value);
            var bytes = Bytes(done);

            // Cửa sổ dòng lệnh có khi chỉ vẽ lại vài chữ số, nên số lùi lại hoặc lớn hơn tổng là số đọc thiếu.
            if (bytes == 0 || bytes > Bytes(total) || total == _total && bytes <= _done) return null;
            (_total, _done) = (total, bytes);
            return new InstallProgress(true, $"{done} / {total}".Replace('.', ','));
        }

        if (!_started || !Words().IsMatch(line)) return null; // các dòng giới thiệu gói trước khi tải
        _downloading = false;
        return new InstallProgress(false);
    }

    private static double Bytes(string text)
    {
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var scale = parts[1] switch { "KB" => 1e3, "MB" => 1e6, "GB" => 1e9, _ => 1 };
        return double.Parse(parts[0].Replace(',', '.'), CultureInfo.InvariantCulture) * scale;
    }

    [GeneratedRegex(@"(?<![\d.,])(\d+(?:[.,]\d+)? +[KMG]?B) */ *(\d+(?:[.,]\d+)? +[KMG]?B)\b")] private static partial Regex Amount();
    [GeneratedRegex(@"\p{L}{3,}")] private static partial Regex Words();
}
