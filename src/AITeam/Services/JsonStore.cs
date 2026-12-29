using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AITeam.Services;

/// <summary>Đọc và ghi file JSON. Ghi ra file tạm rồi thay thế để không làm hỏng dữ liệu cũ.</summary>
public static class JsonStore
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // giữ tiếng Việt dễ đọc trong file
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>
    /// Trả về null nếu file chưa có hoặc hỏng. File hỏng được đổi tên thành ".hong" để không bị ghi đè mất.
    /// Lỗi đọc tạm thời (file đang bị khóa) vẫn ném ra, vì coi như "chưa có" sẽ làm mất dữ liệu.
    /// </summary>
    public static T? Load<T>(string path) where T : class
    {
        if (!File.Exists(path)) return null;
        var text = File.ReadAllText(path, Encoding.UTF8);
        try
        {
            return JsonSerializer.Deserialize<T>(text, Options);
        }
        catch (JsonException)
        {
            File.Move(path, $"{path}.{DateTime.Now:yyyyMMdd-HHmmss}.hong", overwrite: true);
            return null;
        }
    }

    public static void Save<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, value, Options);
            stream.Flush(flushToDisk: true);
        }
        ReplaceFile(temp, path);
    }

    /// <summary>Thay thế file. Phần mềm diệt virus có thể giữ file một thoáng, nên thử lại trong khoảng nửa giây.</summary>
    public static void ReplaceFile(string source, string target)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(source, target, overwrite: true);
                return;
            }
            catch (Exception e) when (attempt < 9 && (e is IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(50);
            }
        }
    }
}

/// <summary>Đọc JSON theo từng dòng. Dòng không phải đối tượng JSON thì bỏ qua an toàn.</summary>
public static class JsonLines
{
    public static bool TryParse(string? line, out JsonElement element)
    {
        element = default;
        if (string.IsNullOrWhiteSpace(line)) return false;
        try
        {
            using var document = JsonDocument.Parse(line.Trim().TrimStart('\uFEFF'));
            if (document.RootElement.ValueKind != JsonValueKind.Object) return false;
            element = document.RootElement.Clone();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Lấy trường con, trả về null nếu thiếu, là null hoặc cha không phải đối tượng.</summary>
    public static JsonElement? Get(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out var value)
        && value.ValueKind != JsonValueKind.Null
            ? value
            : null;

    public static string? GetText(this JsonElement element, string name) =>
        element.Get(name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    public static double? GetNumber(this JsonElement element, string name) =>
        element.Get(name) is { ValueKind: JsonValueKind.Number } value && value.TryGetDouble(out var number) ? number : null;
}
