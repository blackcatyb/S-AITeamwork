using System.IO;
using AITeam.Models;
using Microsoft.Win32;

namespace AITeam.Services;

/// <param name="Root">Thư mục dữ liệu sẽ dùng.</param>
/// <param name="CopyFrom">Nơi cũ cần chép sang trước khi dùng, hoặc null nếu không phải chép.</param>
public sealed record DataPlan(string Root, string? CopyFrom);

/// <summary>
/// Nhớ thư mục dữ liệu đang dùng. Đường dẫn ghi trong registry của riêng người dùng (HKCU),
/// vì không thể ghi trong chính thư mục có thể bị đổi chỗ.
/// </summary>
public sealed class DataLocation(string key, string oldRoot, string defaultRoot)
{
    public const string FolderName = "S-AI Teamwork";
    private const string FolderValue = "DataFolder", MoveValue = "MoveDataTo", LanguageValue = "Language";

    /// <summary>Không chép: thư mục tạm và dữ liệu giả lập.</summary>
    private static readonly string[] Skipped = ["temp", "image-work", "work", "gia-lap"];

    public string Key { get; } = key;
    public string OldRoot { get; } = oldRoot;

    public static DataLocation ForUser() => new(@"Software\S-AITeamwork",
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AITeam"), ChooseDefault());

    /// <summary>Dùng khi thử nghiệm, để không đụng tới dữ liệu và registry thật.</summary>
    public static DataLocation ForTest(string home) =>
        new(@"Software\S-AITeamwork-ThuNghiem", Path.Combine(home, "cu"), Path.Combine(home, "moi", FolderName));

    /// <summary>Ổ D nếu có, rồi đến ổ cứng khác không chứa Windows. Máy chỉ có một ổ thì dùng thư mục người dùng, nằm ngoài AppData.</summary>
    private static string ChooseDefault()
    {
        var system = Path.GetPathRoot(Environment.SystemDirectory)!;
        var drive = DriveInfo.GetDrives()
            .Where(d => d is { DriveType: DriveType.Fixed, IsReady: true } && !d.Name.Equals(system, StringComparison.OrdinalIgnoreCase))
            .OrderBy(d => d.Name.StartsWith('D') ? 0 : 1).ThenBy(d => d.Name).FirstOrDefault();
        return drive is null
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), FolderName)
            : Path.Combine(drive.Name, "AppData", FolderName);
    }

    public string Current => Read(FolderValue) ?? defaultRoot;

    /// <summary>
    /// Bản sao của lựa chọn trong Cài đặt, để các hộp thoại hiện trước khi tìm thấy dữ liệu cũng đúng ngôn ngữ.
    /// Bộ cài ghi giá trị đầu tiên.
    /// </summary>
    public string? Language
    {
        get
        {
            using var item = Registry.CurrentUser.OpenSubKey(Key);
            return item?.GetValue(LanguageValue) as string;
        }
        set
        {
            using var item = Registry.CurrentUser.CreateSubKey(Key);
            item.SetValue(LanguageValue, value ?? L.Vietnamese);
        }
    }

    /// <summary>Bản trước chỉ có tiếng Việt, nên máy đã có dữ liệu mà chưa chọn thì giữ tiếng Việt.</summary>
    public static string ChooseLanguage(string? inSettings, string? inRegistry, bool hasData) =>
        L.IsKnown(inSettings) ? inSettings! : L.IsKnown(inRegistry) ? inRegistry! : hasData ? L.Vietnamese : L.Guess();

    /// <summary>Việc cần làm khi mở ứng dụng: chuyển theo yêu cầu trong Cài đặt, hoặc chuyển từ nơi lưu của bản cũ.</summary>
    public DataPlan Plan()
    {
        var saved = Read(FolderValue);
        if (Read(MoveValue) is { } wanted) return new DataPlan(wanted, HasData(wanted) || !HasData(Current) ? null : Current);
        if (saved is not null) return new DataPlan(saved, null);
        return new DataPlan(defaultRoot, HasData(defaultRoot) || !HasData(OldRoot) ? null : OldRoot);
    }

    /// <summary>Ghi nhớ thư mục đã dùng được, và bỏ yêu cầu chuyển.</summary>
    public void Use(string root)
    {
        using var item = Registry.CurrentUser.CreateSubKey(Key);
        item.SetValue(FolderValue, root);
        item.DeleteValue(MoveValue, throwOnMissingValue: false);
    }

    /// <summary>Chuyển trong lần mở sau, vì lúc đang chạy thì các file đang được dùng.</summary>
    public void MoveNextTime(string root)
    {
        using var item = Registry.CurrentUser.CreateSubKey(Key);
        item.SetValue(MoveValue, root);
    }

    public void CancelMove()
    {
        using var item = Registry.CurrentUser.CreateSubKey(Key);
        item.DeleteValue(MoveValue, throwOnMissingValue: false);
    }

    private string? Read(string name)
    {
        using var item = Registry.CurrentUser.OpenSubKey(Key);
        return item?.GetValue(name) is string { Length: > 0 } path && Path.IsPathFullyQualified(path) ? path : null;
    }

    public static bool HasData(string root) =>
        File.Exists(Path.Combine(root, "projects.json")) || File.Exists(Path.Combine(root, "settings.json"));

    /// <summary>Thư mục người dùng chọn đã có nhiều thứ khác thì tạo một thư mục con riêng.</summary>
    public static string FitChoice(string picked)
    {
        picked = Path.TrimEndingDirectorySeparator(Path.GetFullPath(picked));
        var isOwn = Path.GetFileName(picked).Equals(FolderName, StringComparison.OrdinalIgnoreCase) || HasData(picked);
        return isOwn ? picked : Path.Combine(picked, FolderName);
    }

    /// <summary>Trả về lời báo lỗi, hoặc null nếu chuyển tới đó được.</summary>
    public static string? CheckTarget(string target, string current)
    {
        if (ProjectFolder.CheckFolder(target) is not null) return T("Không lưu được vào thư mục này. Hãy chọn thư mục khác.");
        foreach (var hidden in new[] { Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData })
            if (ProjectFolder.IsInside(target, Environment.GetFolderPath(hidden))) return T("Hãy chọn nơi nằm ngoài thư mục AppData của Windows.");
        if (ProjectFolder.IsInside(target, current) || ProjectFolder.IsInside(current, target))
            return T("Nơi mới không được nằm trong nơi cũ, hoặc ngược lại.");
        if (ProjectFolder.HasContent(target) && !HasData(target)) return T($"Thư mục {target} đang chứa thứ khác. Hãy chọn thư mục trống.");
        try
        {
            var existed = Directory.Exists(target);
            Directory.CreateDirectory(target);
            var writable = ProjectFolder.CanWrite(target);
            if (!existed) Directory.Delete(target);
            return writable ? null : T("Không có quyền ghi vào thư mục này.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return T("Không có quyền ghi vào thư mục này."); }
    }

    /// <summary>
    /// Chép toàn bộ sang nơi mới, không động tới nơi cũ. Chép vào thư mục tạm cạnh nơi mới và kiểm tra trước,
    /// nên hỏng giữa chừng thì nơi mới vẫn như chưa có gì.
    /// </summary>
    /// <exception cref="ToolException">Không chép được đủ.</exception>
    public static void Copy(string source, string target)
    {
        var staging = $"{target}.dang-chep-{Guid.NewGuid():N}";
        try
        {
            Directory.CreateDirectory(staging);
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(source, file);
                if (Skipped.Contains(relative.Split(Path.DirectorySeparatorChar)[0], StringComparer.OrdinalIgnoreCase)) continue;
                var copy = Path.Combine(staging, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(file, copy);
                if (new FileInfo(copy).Length != new FileInfo(file).Length) throw new IOException(T($"Chép thiếu {relative}"));
            }

            // File JSON ở gốc là dấu hiệu "đã có dữ liệu", nên chuyển sau cùng.
            Directory.CreateDirectory(target);
            foreach (var folder in Directory.GetDirectories(staging)) Directory.Move(folder, Path.Combine(target, Path.GetFileName(folder)));
            foreach (var file in Directory.GetFiles(staging)) File.Move(file, Path.Combine(target, Path.GetFileName(file)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ToolException(T($"Không chuyển được dữ liệu sang {target}: {e.Message}"));
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } // chỉ là bản chép của chính hàm này
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}

/// <summary>Mục "Khởi động cùng Windows", nằm trong khóa Run của riêng người dùng. Người dùng thấy và tắt được trong Task Manager.</summary>
public sealed class StartupEntry(string key, string program)
{
    private const string Name = "S-AITeamwork";
    public const string Argument = "--autostart";

    private string Command => $"\"{program}\" {Argument}";

    public bool IsOn
    {
        get
        {
            using var run = Registry.CurrentUser.OpenSubKey(key);
            return run?.GetValue(Name) is string;
        }
    }

    public void Set(bool on)
    {
        using var run = Registry.CurrentUser.CreateSubKey(key);
        if (on) run.SetValue(Name, Command);
        else run.DeleteValue(Name, throwOnMissingValue: false);
    }

    /// <summary>File .exe đã bị chuyển chỗ thì sửa lại đường dẫn.</summary>
    public void Repair()
    {
        if (IsOn) Set(true);
    }
}
