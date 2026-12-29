namespace AITeam.Models;

/// <summary>Tính độ rộng cột trái và cột phải sao cho khung trò chuyện ở giữa luôn đủ chỗ.</summary>
public static class ColumnWidths
{
    public const double DefaultLeft = 260, MinLeft = 210, MaxLeft = 480;
    public const double DefaultRight = 230, MinRight = 180, MaxRight = 640;
    public const double MinMiddle = 380;

    /// <param name="total">Độ rộng cả cửa sổ.</param>
    /// <param name="left">Độ rộng người dùng muốn cho cột trái.</param>
    /// <param name="right">Độ rộng người dùng muốn cho cột phải, không dùng khi cột đang ẩn.</param>
    public static (double Left, double Right) Fit(double total, double left, double right, bool showRight)
    {
        left = Clamp(left, MinLeft, MaxLeft, DefaultLeft);
        right = showRight ? Clamp(right, MinRight, MaxRight, DefaultRight) : 0;

        // Cửa sổ hẹp lại thì thu cột phải trước, rồi mới đến cột trái.
        var over = left + right + MinMiddle - total;
        if (over > 0 && showRight)
        {
            var cut = Math.Min(over, right - MinRight);
            right -= cut;
            over -= cut;
        }
        if (over > 0) left = Math.Max(MinLeft, left - over);
        return (left, right);
    }

    /// <summary>Số trong file cài đặt có thể bị sửa sai, khi đó dùng mặc định.</summary>
    private static double Clamp(double value, double min, double max, double fallback) =>
        double.IsFinite(value) && value > 0 ? Math.Clamp(value, min, max) : fallback;
}