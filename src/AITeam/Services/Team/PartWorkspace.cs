using System.IO;
using AITeam.Models;

namespace AITeam.Services;

/// <summary>Bản sao riêng của dự án cho một phần. AI chỉ được ghi trong bản sao này.</summary>
public sealed class PartWorkspace
{
    /// <summary>Quá mức này, hoặc ổ đĩa còn trống ít hơn mức này sau khi chép, thì phải hỏi người dùng.</summary>
    public const long AskAboveBytes = 1024L * 1024 * 1024;

    private readonly FolderState _start;
    private readonly Dictionary<string, string?> _hashes;

    private PartWorkspace(string folder, FolderState start)
    {
        (Folder, _start) = (folder, start);
        _hashes = start.Files.ToDictionary(f => f.Path, f => f.Hash, StringComparer.OrdinalIgnoreCase);
    }

    public string Folder { get; }

    /// <summary>Bản sao có việc làm dở từ lần trước.</summary>
    public bool IsContinued { get; private init; }

    /// <summary>Trạng thái lúc chép, để ngay cạnh bản sao. Nhờ nó mà mở lại vẫn biết AI đã đổi gì.</summary>
    private static string StateFile(string folder) => folder + ".json";

    /// <summary>Mở lại bản sao đang làm dở. Trả về null nếu không còn.</summary>
    public static PartWorkspace? Open(string folder) =>
        Directory.Exists(folder) && JsonStore.Load<FolderState>(StateFile(folder)) is { } start ? new PartWorkspace(folder, start) { IsContinued = true } : null;

    /// <summary>Chép dự án và ghi lại mã băm từng file. Bản sao cũ ở cùng chỗ bị thay thế.</summary>
    /// <param name="wanted">Chỉ chép những file này. Null thì chép tất cả.</param>
    public static PartWorkspace Create(string project, string folder, Func<string, bool>? wanted, CancellationToken cancel)
    {
        Delete(folder);
        if (Directory.Exists(folder)) throw new IOException(T("bản sao cũ của phần này còn đang được mở"));
        Directory.CreateDirectory(folder);
        var state = FolderScanner.Scan(project, cancel);
        var files = new List<FileEntry>();
        if (wanted is null) foreach (var name in state.Folders) Directory.CreateDirectory(Path.Combine(folder, name));
        foreach (var file in state.Files.Where(f => wanted is null || wanted(f.Path)))
        {
            cancel.ThrowIfCancellationRequested();
            var target = Path.Combine(folder, file.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            try
            {
                using var from = FolderScanner.OpenShared(Path.Combine(project, file.Path));
                using var to = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
                from.CopyTo(to);
            }
            catch (FileNotFoundException) { continue; } // vừa bị xóa trong lúc chép
            files.Add(file with { Hash = FolderScanner.Hash(target) });
        }
        var start = new FolderState(files, state.Folders);
        JsonStore.Save(StateFile(folder), start);
        return new PartWorkspace(folder, start);
    }

    /// <summary>AI đã đổi gì so với lúc chép.</summary>
    public List<FileChange> Changes() => FolderScanner.Compare(_start, Folder, deep: true);

    /// <summary>Mã băm của file gốc lúc chép, null nếu khi đó chưa có file.</summary>
    public string? StartHash(string path) => _hashes.GetValueOrDefault(path);

    /// <summary>Đây là bản chép của ứng dụng, không phải file của người dùng. Không xóa được thì để lần sau.</summary>
    public static void Delete(string folder)
    {
        try
        {
            File.Delete(StateFile(folder)); // xóa trước, để bản sao xóa dở không bị mở lại
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Lời hỏi khi các bản sao quá lớn hoặc ổ đĩa sắp đầy, hoặc null nếu không cần hỏi.</summary>
    /// <param name="free">Chỗ trống trên ổ đĩa, null khi không đọc được.</param>
    public static string? SpaceWarning(long needed, long? free)
    {
        static string Megabytes(long bytes) => $"{Math.Max(1, bytes / 1024 / 1024):N0} MB";
        if (free is { } left && left - needed < AskAboveBytes)
            return T($"Các bản sao riêng cần khoảng {Megabytes(needed)}, mà ổ đĩa chứa dữ liệu ứng dụng chỉ còn trống {Megabytes(left)}.");
        return needed > AskAboveBytes ? T($"Các bản sao riêng cần khoảng {Megabytes(needed)} trên ổ đĩa, sẽ được dọn khi làm xong.") : null;
    }
}
