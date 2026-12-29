using System.IO;
using System.Text;
using AITeam.Models;

namespace AITeam.Services;

/// <summary>
/// Những điều ứng dụng tự kiểm tra được về file, để báo cho bên rà soát.
/// Bước rà soát chỉ được đọc, nên AI hay xem file qua cửa sổ lệnh hiện sai dấu tiếng Việt rồi báo nhầm là file hỏng.
/// </summary>
public static class FileCheck
{
    private const long MaxText = 2 * 1024 * 1024;
    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private const int MaxContent = 60_000;

    /// <summary>
    /// Nội dung các file chữ, để AI không phải đọc qua cửa sổ lệnh. File nào làm vượt tổng số ký tự thì bỏ qua, AI tự đọc.
    /// </summary>
    public static List<(string File, string Text)> Contents(string folder, IEnumerable<string> files)
    {
        var result = new List<(string, string)>();
        var left = MaxContent;
        foreach (var file in files)
        {
            if (ProjectFolder.ResolveInside(folder, file) is not { } path || !File.Exists(path)) continue;
            try
            {
                if (new FileInfo(path).Length > MaxText || !LineDiff.IsText(path)) continue;
                var text = ReadText(path);
                if (text.Length > left) continue;
                left -= text.Length;
                result.Add((file, text));
            }
            catch (Exception e) when (e is DecoderFallbackException or IOException or UnauthorizedAccessException) { }
        }
        return result;
    }

    /// <summary>Nội dung file chữ UTF-8, null nếu quá lớn, không phải chữ hoặc không đọc được.</summary>
    internal static string? TryReadText(string path)
    {
        try { return new FileInfo(path).Length > MaxText || !LineDiff.IsText(path) ? null : ReadText(path); }
        catch (Exception e) when (e is DecoderFallbackException or IOException or UnauthorizedAccessException) { return null; }
    }

    private static string ReadText(string path)
    {
        using var stream = FolderScanner.OpenShared(path);
        using var reader = new StreamReader(stream, Strict);
        return reader.ReadToEnd();
    }

    public static List<string> Describe(string folder, IEnumerable<string> files, Plan plan)
    {
        var result = new List<string>();
        foreach (var file in files)
        {
            var image = plan.Images.FirstOrDefault(i => i.File.Equals(file, StringComparison.OrdinalIgnoreCase));
            if (Check(folder, file, image) is { } line) result.Add($"{file}: {line}");
        }
        return result;
    }

    private static string? Check(string folder, string file, PlannedImage? image)
    {
        if (ProjectFolder.ResolveInside(folder, file) is not { } path || !File.Exists(path)) return null;
        if (image is not null)
            return ImageFiles.Prepare(path, image) is { } ready
                ? T($"ảnh hợp lệ, giải mã được, {ready.Width}×{ready.Height}{(ready.Note is null ? "" : ", " + ready.Note)}")
                : T("không mở được như một ảnh");
        try
        {
            if (new FileInfo(path).Length > MaxText || !LineDiff.IsText(path)) return null;
            return ReadText(path).Contains('\uFFFD') ? T("có ký tự � nằm trong chính file") : T("chữ UTF-8 hợp lệ, không có ký tự hỏng");
        }
        catch (DecoderFallbackException) { return T("không phải UTF-8 hợp lệ"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
