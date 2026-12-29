using System.IO;
using System.Runtime.InteropServices;

namespace AITeam.Services;

/// <summary>Kiểm tra tên dự án, thư mục dự án và các đường dẫn nằm trong đó.</summary>
public static class ProjectFolder
{
    private static readonly string[] ReservedNames =
        ["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(1, 9).SelectMany(i => new[] { $"COM{i}", $"LPT{i}" })];

    /// <summary>Trả về lời báo lỗi, hoặc null nếu tên hợp lệ.</summary>
    public static string? CheckName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return T("Hãy nhập tên dự án.");
        name = name.Trim();
        var bad = name.Where(c => Path.GetInvalidFileNameChars().Contains(c)).Distinct().ToArray();
        if (bad.Length > 0)
        {
            var shown = string.Join(" ", bad.Where(c => !char.IsControl(c)));
            return shown.Length > 0 ? T($"Windows không cho dùng ký tự này trong tên: {shown}") : T("Tên có ký tự không hợp lệ.");
        }
        if (name.EndsWith('.')) return T("Tên không được kết thúc bằng dấu chấm.");
        if (ReservedNames.Contains(name.Split('.')[0].TrimEnd(), StringComparer.OrdinalIgnoreCase))
            return T($"\"{name}\" là tên Windows dành riêng. Hãy chọn tên khác.");
        return name.Length > 100 ? T("Tên dài quá 100 ký tự.") : null;
    }

    /// <summary>Kiểm tra thư mục dự án cuối cùng. Trả về lời báo lỗi, hoặc null nếu dùng được.</summary>
    public static string? CheckFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder)) return T("Đường dẫn thư mục không hợp lệ.");

        string full;
        string real;
        try
        {
            full = Normalize(folder);
            real = ResolveLinks(full);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return T("Không đọc được đường dẫn này. Hãy chọn thư mục khác.");
        }

        // Kiểm tra cả đường dẫn thật, để không lách được bằng junction hay liên kết tượng trưng.
        return CheckPlainFolder(full) ?? (Same(full, real) ? null : CheckPlainFolder(real));
    }

    private static string? CheckPlainFolder(string path)
    {
        if (Same(path, Normalize(Path.GetPathRoot(path)!)))
            return T("Không dùng được cả ổ đĩa làm dự án. Hãy chọn một thư mục bên trong.");

        foreach (var (blocked, label) in PersonalFolders())
            if (IsInside(blocked, path)) // chính thư mục đó, hoặc thư mục cha chứa nó
                return T($"Không dùng được thư mục này làm dự án vì nó là hoặc chứa {label}. Hãy chọn một thư mục con.");

        foreach (var blocked in SystemFolders())
            if (IsInside(path, blocked) || IsInside(blocked, path))
                return T("Không dùng được thư mục hệ thống của Windows. Hãy chọn nơi khác.");
        return null;
    }

    /// <summary>
    /// Chuẩn hóa đường dẫn do AI trả về. Trả về null nếu nó ra ngoài thư mục dự án,
    /// kể cả qua "..", đường dẫn tuyệt đối, liên kết tượng trưng hay junction.
    /// </summary>
    public static string? ResolveInside(string root, string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            var full = Path.GetFullPath(path, Normalize(root));
            if (full.IndexOf(':', 2) >= 0) return null; // luồng dữ liệu phụ của NTFS, ví dụ "a.txt:an"
            if (!IsInside(full, Normalize(root))) return null;
            return IsInside(ResolveLinks(full), ResolveLinks(Normalize(root))) ? full : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    public static bool IsInside(string path, string root)
    {
        path = Normalize(path);
        root = Normalize(root);
        return Same(path, root)
            || path.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    public static bool Same(string a, string b) => string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    public static bool HasContent(string folder) => Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any();

    /// <summary>Thử tạo một file tạm rồi xóa ngay để biết có quyền ghi không.</summary>
    public static bool CanWrite(string folder)
    {
        try
        {
            var probe = Path.Combine(folder, $".aiteam-{Guid.NewGuid():N}.tmp");
            using var _ = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>Đi từng cấp thư mục và thay mỗi liên kết bằng đích thật. Phần chưa tồn tại được giữ nguyên.</summary>
    private static string ResolveLinks(string path)
    {
        var root = Path.GetPathRoot(path)!;
        var current = root;
        foreach (var part in path[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (info.LinkTarget is not null && info.ResolveLinkTarget(returnFinalTarget: true) is { } target)
                current = Normalize(target.FullName);
        }
        return Normalize(current);
    }

    private static IEnumerable<(string Path, string Label)> PersonalFolders()
    {
        (string, string)[] all =
        [
            (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Desktop"),
            (Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Documents"),
            (DownloadsFolder(), "Downloads"), // có thể đã được chuyển sang ổ khác
            (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"), "Downloads"),
            (Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), T("thư mục người dùng"))
        ];
        return all.Where(f => f.Item1.Length > 0);
    }

    private static IEnumerable<string> SystemFolders() =>
        new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        }.Where(f => f.Length > 0);

    private static string DownloadsFolder()
    {
        var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        if (SHGetKnownFolderPath(ref id, 0, 0, out var pointer) != 0)
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        try { return Marshal.PtrToStringUni(pointer) ?? ""; }
        finally { Marshal.FreeCoTaskMem(pointer); }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, nint token, out nint path);
}
