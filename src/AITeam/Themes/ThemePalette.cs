using System.Windows.Media;
using AITeam.Models;

namespace AITeam.Themes;

/// <summary>
/// Một chủ đề gồm ba màu. Các màu còn lại (chữ, viền, nền nhạt) được tính từ ba màu này,
/// sao cho chữ luôn đủ rõ dù người dùng tự chọn màu nào. Màu đỏ (dừng) và cam (hoàn tác) không đổi theo chủ đề.
/// </summary>
/// <param name="Main">Nút tạo mới, thanh hạn mức, liên kết.</param>
/// <param name="Action">Nút gửi, mở, đăng nhập.</param>
/// <param name="Background">Nền cửa sổ.</param>
public sealed record ThemePalette(string Id, string Name, Color Main, Color Action, Color Background)
{
    public const string CustomId = "tu-chon";

    public static ThemePalette Default => Of("mac-dinh", T("Mặc định"), "#7C3AED", "#1D5FD3", "#FAFAFA");

    public static IReadOnlyList<ThemePalette> Presets =>
    [
        Default,
        Of("oai-huong", T("Oải hương"), "#C9B6F2", "#A9C9F5", "#F6F2FD"),
        Of("hong-phan", T("Hồng phấn"), "#F5B5CE", "#C7B8F0", "#FEF2F7"),
        Of("dao", T("Đào"), "#F9BFA0", "#F3B4C3", "#FFF5EF"),
        Of("troi-xanh", T("Trời xanh"), "#A8CFF2", "#BBC0F5", "#F0F7FD"),
        Of("kem-bo", T("Kem bơ"), "#F3D98B", "#F2BFA0", "#FFFBEE"),
        Of("bac-ha", T("Bạc hà"), "#A5DCC4", "#A9D3EE", "#F0FAF5"),
    ];

    /// <summary>Chủ đề đang lưu. Không đọc được (file cài đặt bị sửa tay) thì về mặc định.</summary>
    public static ThemePalette From(AppSettings settings) =>
        (settings.Theme == CustomId ? CustomFrom(settings) : Presets.FirstOrDefault(p => p.Id == settings.Theme)) ?? Default;

    /// <summary>Bộ màu tự chọn đã lưu, có thể còn đó dù đang dùng chủ đề khác.</summary>
    public static ThemePalette? CustomFrom(AppSettings settings) =>
        settings.CustomTheme is { } c && Parse(c.Main) is { } main && Parse(c.Action) is { } action && Parse(c.Background) is { } background
            ? Custom(main, action, background)
            : null;

    public static ThemePalette Custom(Color main, Color action, Color background) => new(CustomId, T("Tự chọn"), main, action, background);

    public void SaveTo(AppSettings settings)
    {
        settings.Theme = Id;
        if (Id == CustomId) settings.CustomTheme = new CustomTheme(Hex(Main), Hex(Action), Hex(Background));
    }

    /// <summary>Các màu thay cho bộ màu mặc định, theo tên trong Colors.Light.xaml và tên màu nền của WPF.</summary>
    public IReadOnlyDictionary<string, Color> Colors(bool dark)
    {
        var strong = dark ? White : Black; // hướng làm đậm để nổi trên nền
        var window = dark ? Tone(Background, 0.12) : Lighten(Background, 0.8);
        var side = dark ? Tone(Background, 0.09) : Lighten(Mix(window, Main, 0.14), 0.72);
        var hardest = dark ? window : side; // nền khó nổi hơn trong hai nền
        var colors = new Dictionary<string, Color>
        {
            ["SolidBackgroundFillColorBaseBrush"] = window,
            ["SolidBackgroundFillColorSecondaryBrush"] = side,
            ["LinkText"] = Reach(Ink(Main), strong, hardest, 4.5),
        };
        Add("Violet", Main);
        Add("Blue", Action);
        return colors;

        Color Ink(Color color) => dark ? color : Vivid(color);

        void Add(string name, Color fill)
        {
            var text = Contrast(Black, fill) > Contrast(White, fill) ? Black : White;
            var soft = Mix(window, fill, dark ? 0.2 : 0.35);
            colors[name + "Fill"] = fill;
            colors[name + "Line"] = Contrast(fill, hardest) >= 3 ? fill : Reach(Ink(fill), strong, hardest, 3);
            colors[name + "Text"] = Reach(Mix(text == Black ? Vivid(fill) : fill, text, 0.6), text, fill, 4.5);
            colors[name + "SoftFill"] = soft;
            colors[name + "SoftLine"] = Reach(Mix(window, fill, 0.7), strong, hardest, 2.2);
            colors[name + "SoftText"] = Reach(Ink(fill), strong, soft, 5.5);
        }
    }

    /// <summary>Độ tương phản theo chuẩn WCAG, từ 1 đến 21. Chữ thường cần ít nhất 4,5.</summary>
    public static double Contrast(Color a, Color b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static readonly Color White = Color.FromRgb(255, 255, 255);
    private static readonly Color Black = Color.FromRgb(0, 0, 0);

    private static ThemePalette Of(string id, string name, string main, string action, string background) =>
        new(id, name, Parse(main)!.Value, Parse(action)!.Value, Parse(background)!.Value);

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static Color? Parse(string? text) =>
        text is { Length: 7 } && text[0] == '#' && int.TryParse(text.AsSpan(1), System.Globalization.NumberStyles.AllowHexSpecifier, null, out var rgb)
            ? Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)
            : null;

    /// <summary>Làm màu nhạt tươi hơn. Pastel trộn thẳng với đen sẽ ra màu xám đục.</summary>
    private static Color Vivid(Color color)
    {
        double max = Math.Max(color.R, Math.Max(color.G, color.B)), min = Math.Min(color.R, Math.Min(color.G, color.B));
        if (max - min < 1) return color;
        var saturation = (max - min) / max;
        var boost = Math.Max(1, Math.Min(2.2, 0.6 / saturation)); // tươi quá thì hồng thành đỏ
        return Color.FromRgb(One(color.R), One(color.G), One(color.B));
        byte One(byte value) => (byte)Math.Round(max - (max - value) * boost);
    }

    /// <summary>Đẩy dần một màu về phía đen hoặc trắng cho đến khi đủ tương phản với nền.</summary>
    private static Color Reach(Color start, Color toward, Color against, double contrast)
    {
        for (var part = 0.0; part < 1; part += 0.04)
        {
            var color = Mix(start, toward, part);
            if (Contrast(color, against) >= contrast) return color;
        }
        return toward;
    }

    /// <summary>Nền sáng không được quá đậm, vì chữ trên nền là màu đen.</summary>
    private static Color Lighten(Color color, double luminance)
    {
        for (var part = 0.0; part < 1; part += 0.04)
            if (Luminance(Mix(color, White, part)) >= luminance) return Mix(color, White, part);
        return White;
    }

    /// <summary>Nền cho giao diện tối: giữ chút sắc của màu đã chọn ở độ sáng cho trước.</summary>
    private static Color Tone(Color color, double lightness)
    {
        double max = Math.Max(color.R, Math.Max(color.G, color.B)), min = Math.Min(color.R, Math.Min(color.G, color.B));
        if (max - min < 1) return Color.FromRgb(Level(0), Level(0), Level(0));
        const double saturation = 0.22;
        return Color.FromRgb(Level(Place(color.R)), Level(Place(color.G)), Level(Place(color.B)));

        double Place(byte value) => ((value - min) / (max - min) * 2 - 1) * saturation; // từ -saturation đến +saturation
        byte Level(double shift) => (byte)Math.Round(255 * lightness * (1 + shift));
    }

    private static Color Mix(Color a, Color b, double part)
    {
        return Color.FromRgb(One(a.R, b.R), One(a.G, b.G), One(a.B, b.B));
        byte One(byte x, byte y) => (byte)Math.Round(x + (y - x) * part);
    }

    private static double Luminance(Color c)
    {
        return 0.2126 * One(c.R) + 0.7152 * One(c.G) + 0.0722 * One(c.B);
        static double One(byte value)
        {
            var v = value / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
    }
}
