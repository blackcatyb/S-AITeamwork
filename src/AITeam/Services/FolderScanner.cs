using System.IO;
using System.Security.Cryptography;
using AITeam.Models;

namespace AITeam.Services;

/// <summary>Liệt kê file trong thư mục dự án và so sánh với trạng thái trước khi chạy.</summary>
public static class FolderScanner
{
    /// <summary>Không sao lưu và không theo dõi các thư mục này, ở mọi cấp.</summary>
    public static readonly HashSet<string> SkippedFolders =
        new(StringComparer.OrdinalIgnoreCase) { ".git", "node_modules", "bin", "obj", "vendor" };

    /// <summary>Không đi theo liên kết, vì đích của nó có thể nằm ngoài dự án.</summary>
    /// <exception cref="IOException">Có thư mục không đọc được.</exception>
    public static FolderState Scan(string root, CancellationToken cancel = default)
    {
        var files = new List<FileEntry>();
        var folders = new List<string>();
        var pending = new Stack<DirectoryInfo>([new DirectoryInfo(root)]);
        while (pending.TryPop(out var folder))
        {
            cancel.ThrowIfCancellationRequested();
            foreach (var item in folder.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
            {
                if (item.Attributes.HasFlag(FileAttributes.ReparsePoint) && item.LinkTarget is not null) continue;
                var path = Path.GetRelativePath(root, item.FullName).Replace('\\', '/');
                if (item is FileInfo file) files.Add(new FileEntry(path, file.Length, file.LastWriteTimeUtc));
                else if (!SkippedFolders.Contains(item.Name))
                {
                    folders.Add(path);
                    pending.Push((DirectoryInfo)item);
                }
            }
        }
        return new FolderState(files, folders);
    }

    /// <param name="deep">
    /// True: đọc nội dung mọi file để chắc chắn, dùng khi chạy xong. False: chỉ nhìn kích thước và giờ sửa, dùng khi đang chạy.
    /// </param>
    public static List<FileChange> Compare(FolderState before, string root, bool deep, CancellationToken cancel = default)
    {
        var now = Scan(root, cancel).Files.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
        var changes = new List<FileChange>();
        foreach (var old in before.Files)
        {
            cancel.ThrowIfCancellationRequested();
            if (!now.Remove(old.Path, out var current))
            {
                changes.Add(new FileChange(old.Path, ChangeKind.Deleted));
                continue;
            }
            var looksSame = current.Size == old.Size && current.ModifiedUtc == old.ModifiedUtc;
            if (deep && old.Hash is not null)
            {
                var hash = TryHash(root, old.Path);
                if (hash != old.Hash) changes.Add(new FileChange(old.Path, ChangeKind.Modified, hash));
            }
            else if (!looksSame) changes.Add(new FileChange(old.Path, ChangeKind.Modified));
        }
        foreach (var added in now.Values)
            changes.Add(new FileChange(added.Path, ChangeKind.New, deep ? TryHash(root, added.Path) : null));
        return [.. changes.OrderBy(c => c.Kind).ThenBy(c => c.Path, StringComparer.CurrentCultureIgnoreCase)];
    }

    public static string Hash(string file)
    {
        using var stream = OpenShared(file);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    /// <summary>Đọc được cả khi chương trình khác đang mở file.</summary>
    public static FileStream OpenShared(string file) =>
        new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);

    private static string? TryHash(string root, string path)
    {
        try { return Hash(Path.Combine(root, path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Các file có thể chứa mật khẩu hoặc khóa riêng.</summary>
    public static List<string> FindSecrets(FolderState state) =>
    [
        .. state.Files.Select(f => f.Path).Where(path =>
        {
            var name = path[(path.LastIndexOf('/') + 1)..].ToLowerInvariant();
            if (name is ".env.example" or ".env.sample" or ".env.template") return false;
            return name == ".env" || name.StartsWith(".env.")
                || name is "id_rsa" or "id_ed25519" or "id_ecdsa" or "credentials.json" or "auth.json"
                || Path.GetExtension(name) is ".pem" or ".key" or ".pfx" or ".p12" or ".ppk" or ".kdbx";
        })
    ];
}

/// <summary>Theo dõi thư mục trong lúc chạy và báo danh sách thay đổi mới nhất.</summary>
public sealed class FolderWatcher : IDisposable
{
    private readonly FileSystemWatcher _watcher;
    private readonly CancellationTokenSource _stop = new();
    private volatile bool _dirty;

    public FolderWatcher(FolderState before, string root, Action<List<FileChange>> onChanged)
    {
        _watcher = new FileSystemWatcher(root)
        {
            IncludeSubdirectories = true,
            InternalBufferSize = 64 * 1024,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
        };
        void Mark(object sender, EventArgs e) => _dirty = true;
        _watcher.Created += Mark;
        _watcher.Changed += Mark;
        _watcher.Deleted += Mark;
        _watcher.Renamed += Mark;
        _watcher.Error += (_, _) => _dirty = true; // tràn bộ đệm: quét lại là đủ, không mất thay đổi nào
        _watcher.EnableRaisingEvents = true;
        _ = Task.Run(() => LoopAsync(before, root, onChanged));
    }

    /// <summary>Gom các thay đổi dồn dập, mỗi nửa giây quét nhiều nhất một lần.</summary>
    private async Task LoopAsync(FolderState before, string root, Action<List<FileChange>> onChanged)
    {
        try
        {
            while (true)
            {
                await Task.Delay(500, _stop.Token);
                if (!_dirty) continue;
                _dirty = false;
                try { onChanged(FolderScanner.Compare(before, root, deep: false, _stop.Token)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _dirty = true; } // file đang được ghi, thử lại sau
            }
        }
        catch (OperationCanceledException) { }
    }

    public void Dispose()
    {
        _watcher.Dispose();
        _stop.Cancel();
    }
}
