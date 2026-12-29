using System.IO;
using AITeam.Models;

namespace AITeam.Services;

/// <summary>
/// Chép kết quả của các phần vào dự án, mỗi lúc một phần. Mỗi thay đổi được ghi vào sổ hoàn tác trước khi chép,
/// nên ứng dụng bị tắt giữa chừng vẫn hoàn tác được. Chỉ những file ứng dụng chép mới vào sổ, file người dùng tự sửa thì không.
/// </summary>
/// <param name="original">Trạng thái dự án trước lần chạy, lấy từ bản sao lưu.</param>
/// <param name="save">Ghi sổ xuống ổ đĩa.</param>
/// <param name="recycle">Đưa file vào Thùng rác.</param>
public sealed class ProjectWriter(string folder, FolderState original, RunRecord record, Action save,
    Action<IReadOnlyList<string>> recycle, Action<List<FileChange>> changed) : IDisposable
{
    private readonly ReaderWriterLockSlim _lock = new(); // nhiều phần cùng đọc dự án được, nhưng khi chép vào thì chỉ một
    private readonly Dictionary<string, FileEntry> _original = original.Files.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);

    /// <summary>Chép dự án ra bản sao riêng, khi không có phần nào đang chép vào.</summary>
    public PartWorkspace Copy(string target, Func<string, bool>? wanted, CancellationToken cancel)
    {
        _lock.EnterReadLock();
        try { return PartWorkspace.Create(folder, target, wanted, cancel); }
        finally { _lock.ExitReadLock(); }
    }

    /// <summary>Chép một file, hoặc bỏ file mà AI đã xóa. Trả về false, và không đụng gì, nếu người dùng đã sửa file đó.</summary>
    /// <param name="startHash">Mã băm của file dự án khi phần này bắt đầu.</param>
    /// <param name="force">Người dùng đã chọn bản của AI. Bản của người dùng được đưa vào Thùng rác.</param>
    /// <exception cref="IOException">Không chép được, dự án giữ nguyên file cũ.</exception>
    public bool Apply(string source, FileChange change, string? startHash, string by, bool force)
    {
        var target = ProjectFolder.ResolveInside(folder, change.Path) ?? throw new IOException(T($"Đường dẫn nằm ngoài thư mục dự án: {change.Path}"));
        var from = Path.Combine(source, change.Path);
        var wanted = change.Kind == ChangeKind.Deleted ? null : FolderScanner.Hash(from);
        _lock.EnterWriteLock();
        try
        {
            var current = File.Exists(target) ? FolderScanner.Hash(target) : null;
            if (current == wanted) return true;
            var edited = IsEdited(change.Path, current, startHash);
            if (edited && !force) return false;
            if (edited && current is not null) Recycle(target, change.Path);

            Note(change.Path, wanted, by, target);
            if (wanted is null)
            {
                if (File.Exists(target)) Recycle(target, change.Path);
            }
            else Replace(from, target, wanted);

            // Trở về đúng như trước lần chạy thì không còn gì để hoàn tác.
            var restored = _original.TryGetValue(change.Path, out var before) ? before.Hash is not null && before.Hash == wanted : wanted is null;
            if (restored && record.Changes.RemoveAll(c => Same(c.Path, change.Path)) > 0) save();
            changed([.. record.Changes]);
            return true;
        }
        finally { _lock.ExitWriteLock(); }
    }

    /// <summary>File khác với lúc phần này bắt đầu, hoặc khác với bản cuối cùng mà ứng dụng biết.</summary>
    private bool IsEdited(string path, string? current, string? startHash)
    {
        if (current != startHash) return true;
        if (record.Changes.Find(c => Same(c.Path, path)) is { } applied) return current != applied.AfterHash;
        if (!_original.TryGetValue(path, out var before)) return current is not null;
        return before.Hash is not null && current != before.Hash; // không sao lưu thì không biết mã băm
    }

    private void Note(string path, string? hash, string by, string target)
    {
        var kind = !_original.ContainsKey(path) ? ChangeKind.New : hash is null ? ChangeKind.Deleted : ChangeKind.Modified;
        // File qua tay nhiều AI thì ghi đủ tên, ví dụ trưởng nhóm sửa tiếp file của một phần.
        if (record.Changes.Find(c => Same(c.Path, path))?.By is { } before && before != by)
            by = before.Split(", ").Contains(by) ? before : $"{before}, {by}";
        record.Changes.RemoveAll(c => Same(c.Path, path));
        record.Changes.Add(new FileChange(path, kind, hash, by));
        record.Changes.Sort((a, b) => a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind) : StringComparer.CurrentCultureIgnoreCase.Compare(a.Path, b.Path));
        for (var parent = Path.GetDirectoryName(target)!; !ProjectFolder.Same(parent, folder) && !Directory.Exists(parent); parent = Path.GetDirectoryName(parent)!)
        {
            var name = Path.GetRelativePath(folder, parent).Replace('\\', '/');
            if (!record.NewFolders.Contains(name, StringComparer.OrdinalIgnoreCase)) record.NewFolders.Add(name);
        }
        save();
    }

    private void Recycle(string file, string name)
    {
        recycle([file]);
        if (File.Exists(file)) throw new IOException(T($"Không đưa được {name} vào Thùng rác."));
    }

    /// <summary>Chép ra file tạm rồi thay thế, để không bao giờ có file dở dang.</summary>
    private static void Replace(string source, string target, string hash)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temp = $"{target}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.Copy(source, temp);
            if (FolderScanner.Hash(temp) != hash) throw new IOException(T("File của AI đang thay đổi."));
            File.SetAttributes(temp, FileAttributes.Normal);
            if (File.Exists(target)) File.SetAttributes(target, FileAttributes.Normal); // file chỉ đọc sẽ chặn việc thay thế
            JsonStore.ReplaceFile(temp, target);
        }
        finally { File.Delete(temp); }
    }

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    public void Dispose() => _lock.Dispose();
}
