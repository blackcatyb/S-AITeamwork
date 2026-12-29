using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Markup;

namespace AITeam.Localization;

/// <summary>
/// Đổi ngôn ngữ giao diện. Chữ trong mã nguồn viết bằng tiếng Việt và cũng là khóa tra trong en.json,
/// nên thiếu bản dịch thì vẫn hiện tiếng Việt chứ không hiện mã.
/// Dùng T("...") hoặc T($"...") trong C#, {l:T '...'} trong XAML. Ngôn ngữ được chọn một lần khi mở ứng dụng.
/// </summary>
public static partial class L
{
    public const string Vietnamese = "vi", English = "en";
    private static Dictionary<string, string>? _table;

    public static bool IsEnglish => _table is not null;

    /// <summary>Tiếng Việt giữ cách viết ngày, số theo Windows như trước.</summary>
    public static CultureInfo Culture => IsEnglish ? CultureInfo.GetCultureInfo("en-US") : CultureInfo.CurrentCulture;

    public static void Use(string language) => _table = language == English ? Load(English) : null;

    /// <summary>Máy đặt vùng hoặc ngôn ngữ là Việt Nam thì dùng tiếng Việt, còn lại dùng tiếng Anh.</summary>
    public static string Guess() =>
        CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == Vietnamese || CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == Vietnamese
        || CultureInfo.CurrentCulture.TwoLetterISOLanguageName == Vietnamese || RegionInfo.CurrentRegion.TwoLetterISORegionName == "VN" ? Vietnamese : English;

    public static bool IsKnown(string? language) => language is Vietnamese or English;

    public static string T(string text) => _table?.GetValueOrDefault(text) ?? text;

    public static string T(TranslatedText text) => Render(T(text.Key), text.Values, Culture);

    internal static Dictionary<string, string> Load(string language)
    {
        using var file = typeof(L).Assembly.GetManifestResourceStream(language + ".json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(file)!;
    }

    /// <summary>Điền giá trị vào mẫu. {0|file|files} chọn số ít hoặc số nhiều theo giá trị thứ 0.</summary>
    internal static string Render(string template, object?[] values, CultureInfo culture)
    {
        template = Plural().Replace(template, m =>
            m.Groups[values[int.Parse(m.Groups[1].Value)] is IConvertible count and not string && Convert.ToDouble(count) == 1 ? 2 : 3].Value);
        return string.Format(culture, template, values);
    }

    [GeneratedRegex(@"\{(\d+)\|([^|{}]*)\|([^|{}]*)\}")] private static partial Regex Plural();
}

/// <summary>Nhận chuỗi $"..." và tách thành mẫu câu có {0}, {1} cùng các giá trị, để tra được bản dịch.</summary>
[InterpolatedStringHandler]
public sealed class TranslatedText(int literalLength, int formattedCount)
{
    private readonly StringBuilder _key = new(literalLength + formattedCount * 3);
    private readonly List<object?> _values = new(formattedCount);

    public string Key => _key.ToString();
    public object?[] Values => [.. _values];

    public void AppendLiteral(string text) => _key.Append(text.Replace("{", "{{").Replace("}", "}}"));

    public void AppendFormatted<TValue>(TValue value, string? format = null)
    {
        _key.Append('{').Append(_values.Count);
        if (format is not null) _key.Append(':').Append(format);
        _key.Append('}');
        _values.Add(value);
    }
}

/// <summary>Chữ trong XAML: Text="{l:T 'Cài đặt'}".</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension(string text) : MarkupExtension
{
    [ConstructorArgument("text")] public string Text { get; } = text;

    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Text);
}