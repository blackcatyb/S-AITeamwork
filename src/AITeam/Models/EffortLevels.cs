namespace AITeam.Models;

/// <summary>Tên mức sử dụng thống nhất cho mọi công cụ.</summary>
public static class EffortLevels
{
    public sealed record Level(string Id, string Name, string Description);

    public static string DefaultName => T("Mặc định");
    public static string DefaultDescription => T("Dùng mức mặc định của mô hình");

    public static string Recommended => T("Được đề xuất");
    public static string CostlyNote => T("Rất tốn hạn mức");

    /// <summary>Xếp từ thấp đến cao.</summary>
    public static IReadOnlyList<Level> Standard =>
    [
        new("low", T("Thấp"), T("Nhanh, ít tốn hạn mức, hợp với việc nhỏ")),
        new("medium", T("Trung bình"), T("Hợp với phần lớn công việc")),
        new("high", T("Cao"), T("Suy nghĩ kỹ hơn, tốn hạn mức hơn")),
        new("xhigh", T("Cao hơn"), T("Cho việc khó và nhiều bước")),
        new("max", T("Tối đa"), T("Kỹ nhất, chậm nhất"))
    ];

    /// <summary>Mức có thể chạy rất lâu, không đưa vào bản này.</summary>
    public static bool IsHidden(string id) => id.Equals("persistent", StringComparison.OrdinalIgnoreCase);

    public static bool IsStandard(string id) => Rank(id) >= 0;

    public static string DisplayName(string? id)
    {
        if (string.IsNullOrEmpty(id)) return DefaultName;
        var level = Standard.FirstOrDefault(l => l.Id == id);
        return level?.Name ?? char.ToUpperInvariant(id[0]) + id[1..];
    }

    /// <summary>
    /// Khi đổi mô hình: giữ mức cũ nếu được hỗ trợ, nếu không thì lấy mức thấp hơn gần nhất.
    /// Trả về null (Mặc định) khi không có mức nào thấp hơn.
    /// </summary>
    public static string? Fit(string? wanted, IReadOnlyCollection<string> supported)
    {
        if (wanted is null || supported.Contains(wanted)) return wanted;
        var rank = Rank(wanted);
        if (rank < 0) rank = Standard.Count; // mức lạ như ultra nằm trên mức Tối đa
        for (var i = Math.Min(rank, Standard.Count) - 1; i >= 0; i--)
            if (supported.Contains(Standard[i].Id)) return Standard[i].Id;
        return null;
    }

    private static int Rank(string id)
    {
        for (var i = 0; i < Standard.Count; i++)
            if (Standard[i].Id == id) return i;
        return -1;
    }
}
