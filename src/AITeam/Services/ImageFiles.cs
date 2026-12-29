using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AITeam.Models;

namespace AITeam.Services;

/// <param name="Note">Điểm khác với kế hoạch, ví dụ không có nền trong suốt.</param>
public sealed record ReadyImage(byte[] Bytes, int Width, int Height, string? Note);

/// <summary>Kiểm tra ảnh do AI tạo và chuẩn bị bản ghi vào dự án.</summary>
public static class ImageFiles
{
    /// <summary>
    /// Đọc thử để chắc chắn là ảnh thật, thu nhỏ cho vừa kích thước trong kế hoạch (giữ tỉ lệ, không phóng to)
    /// rồi mã hóa lại theo đuôi file. Trả về null nếu file không phải ảnh.
    /// </summary>
    public static ReadyImage? Prepare(string source, PlannedImage plan)
    {
        try
        {
            BitmapSource image;
            using (var stream = FolderScanner.OpenShared(source))
                image = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];

            var scale = Math.Min(1, Math.Min((double)plan.Width / image.PixelWidth, (double)plan.Height / image.PixelHeight));
            if (scale < 1) image = new TransformedBitmap(image, new ScaleTransform(scale, scale));
            var note = plan.Transparent && !HasTransparentCorner(image) ? T("nền không trong suốt") : null;

            var png = Path.GetExtension(plan.File).Equals(".png", StringComparison.OrdinalIgnoreCase);
            BitmapEncoder encoder = png ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 90 };
            if (!png) image = new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0);
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var output = new MemoryStream();
            encoder.Save(output);
            return new ReadyImage(output.ToArray(), image.PixelWidth, image.PixelHeight, note);
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or IOException or UnauthorizedAccessException
            or COMException or ArgumentException or OverflowException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Kích thước thật của ảnh, null nếu không giải mã được.</summary>
    public static (int Width, int Height)? Measure(string file)
    {
        try
        {
            using var stream = FolderScanner.OpenShared(file);
            var image = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
            return (image.PixelWidth, image.PixelHeight);
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or IOException or UnauthorizedAccessException
            or COMException or ArgumentException or OverflowException or InvalidOperationException)
        {
            return null;
        }
    }

    private static bool HasTransparentCorner(BitmapSource image)
    {
        var pixels = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var right = pixels.PixelWidth - 1;
        var bottom = pixels.PixelHeight - 1;
        return new[] { (0, 0), (right, 0), (0, bottom), (right, bottom) }.Any(p =>
        {
            var pixel = new byte[4];
            pixels.CopyPixels(new Int32Rect(p.Item1, p.Item2, 1, 1), pixel, 4, 0);
            return pixel[3] < 255;
        });
    }

    /// <summary>Ghi ảnh vào dự án. Đường dẫn được kiểm tra lại ngay trước khi ghi.</summary>
    public static void Write(string folder, string file, byte[] bytes)
    {
        var target = ProjectFolder.ResolveInside(folder, file) ?? throw new IOException(T($"Đường dẫn ảnh nằm ngoài thư mục dự án: {file}"));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllBytes(target, bytes);
    }

    public static bool Exists(string folder, string file) => ProjectFolder.ResolveInside(folder, file) is { } path && File.Exists(path);

    /// <summary>Ảnh nhỏ để xem trước. Trả về null nếu file không còn hoặc không đọc được.</summary>
    public static BitmapSource? Thumbnail(string folder, string file, int height)
    {
        try
        {
            if (ProjectFolder.ResolveInside(folder, file) is not { } path || !File.Exists(path)) return null;
            using var stream = FolderScanner.OpenShared(path);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad; // đọc xong là buông file, để AI và người dùng vẫn sửa được
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.DecodePixelHeight = height;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze(); // đọc ở luồng nền, dùng ở luồng giao diện
            return image;
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or IOException or UnauthorizedAccessException
            or COMException or ArgumentException or OverflowException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Ảnh mới nhất trong thư mục làm việc của AI, sau đó đến ảnh công cụ tự lưu ở chỗ khác.</summary>
    public static IEnumerable<string> Candidates(string work, IEnumerable<string> saved) =>
        Directory.EnumerateFiles(work, "*", SearchOption.AllDirectories)
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp")
            .OrderByDescending(File.GetLastWriteTimeUtc).Concat(saved);
}
