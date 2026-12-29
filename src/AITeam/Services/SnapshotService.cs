using System.IO;
using AITeam.Models;

namespace AITeam.Services;

public enum UndoAction { Remove, Restore }

/// <param name="EditedByUser">File đã khác so với lúc chạy xong, nghĩa là người dùng đã tự sửa.</param>
public sealed record UndoItem(string Path, UndoAction Action, bool EditedByUser);

/// <summary>Các bản sao lưu của một dự án, mới nhất nằm đầu, và chỗ chúng chiếm trên ổ đĩa.</summary>
/// <param name="Sizes">Dung lượng thật của từng nội dung trong kho, theo mã băm.</param>
public sealed record ProjectBackups(IReadOnlyList<Snapshot> Items, IReadOnlyDictionary<string, long> Sizes)
{
    public long Total => Sizes.Values.Sum();

    /// <summary>Phần chỉ các bản này dùng, tức là phần giảm được khi bỏ chúng cùng lúc.</summary>
    public long FreedBy(IReadOnlySet<Guid> runs) =>
        SnapshotService.Hashes(Items.Where(i => runs.Contains(i.RunId)))
            .Except(SnapshotService.Hashes(Items.Where(i => !runs.Contains(i.RunId))))
            .Sum(h => Sizes.GetValueOrDefault(h));
}

/// <summary>
/// Sao lưu dự án trước mỗi lần chạy và hoàn tác. Nội dung file được lưu theo mã băm,
/// nên file không đổi giữa các lần chạy chỉ chiếm chỗ một lần.
/// </summary>
/// <param name="recycle">Đưa các file vào Thùng rác.</param>
public sealed class SnapshotService(AppPaths paths, Action<IReadOnlyList<string>> recycle)
{
    public const int Keep = 5;
    public const long AskAboveBytes = 500L * 1024 * 1024;

    /// <summary>Ghi bản sao lưu. Bản kê được ghi sau cùng, nên bản dở dang không bao giờ bị dùng nhầm.</summary>
    /// <exception cref="ToolException">Có file không sao lưu được. Khi đó không được chạy AI.</exception>
    public Snapshot Create(Guid projectId, Guid runId, string folder, FolderState state, bool withContent, CancellationToken cancel)
    {
        var snapshot = new Snapshot { RunId = runId, HasContent = withContent, State = state };
        if (withContent)
        {
            var files = new List<FileEntry>(state.Files.Count);
            foreach (var file in state.Files)
            {
                cancel.ThrowIfCancellationRequested();
                try
                {
                    files.Add(file with { Hash = Store(projectId, Path.Combine(folder, file.Path)) });
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    throw new ToolException(T($"Không sao lưu được {file.Path}: {e.Message} Chưa chạy AI để tránh mất file. ")
                        + T("Hãy đóng chương trình đang mở file này hoặc giải phóng ổ đĩa rồi thử lại."));
                }
            }
            snapshot.State = state with { Files = files };
        }
        JsonStore.Save(paths.Snapshot(projectId, runId), snapshot);
        return snapshot;
    }

    public Snapshot? Load(Guid projectId, Guid runId) => JsonStore.Load<Snapshot>(paths.Snapshot(projectId, runId));

    /// <summary>Lưu nội dung file vào kho và trả về mã băm.</summary>
    private string Store(Guid projectId, string file)
    {
        var hash = FolderScanner.Hash(file);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var blob = paths.Blob(projectId, hash);
            if (File.Exists(blob)) return hash;
            Directory.CreateDirectory(Path.GetDirectoryName(blob)!);
            var temp = $"{blob}.{Guid.NewGuid():N}.tmp";
            try
            {
                using (var source = FolderScanner.OpenShared(file))
                using (var target = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                {
                    source.CopyTo(target);
                    target.Flush(flushToDisk: true);
                }
                var copied = FolderScanner.Hash(temp);
                if (copied == hash)
                {
                    JsonStore.ReplaceFile(temp, blob);
                    return hash;
                }
                hash = copied; // file vừa đổi trong lúc chép: làm lại theo nội dung mới
            }
            finally
            {
                File.Delete(temp);
            }
        }
        throw new IOException(T("File đang thay đổi liên tục."));
    }

    /// <summary>Giữ 5 bản gần nhất, xóa nội dung không còn bản nào dùng tới.</summary>
    public void Prune(Guid projectId)
    {
        var folder = paths.Snapshots(projectId);
        if (!Directory.Exists(folder)) return;
        var all = Directory.GetFiles(folder, "*.json").Select(f => (File: f, Snapshot: JsonStore.Load<Snapshot>(f)))
            .Where(s => s.Snapshot is not null).OrderByDescending(s => s.Snapshot!.CreatedAt).ToList();
        foreach (var old in all.Skip(Keep)) File.Delete(old.File);

        var used = all.Take(Keep).SelectMany(s => s.Snapshot!.State.Files).Select(f => f.Hash).OfType<string>().ToHashSet();
        var blobs = paths.Blobs(projectId);
        if (!Directory.Exists(blobs)) return;
        foreach (var blob in Directory.EnumerateFiles(blobs, "*", SearchOption.AllDirectories).ToList())
            if (!used.Contains(Path.GetFileName(blob))) File.Delete(blob);
    }

    // ----- Xem dung lượng và bỏ bớt -----

    internal static HashSet<string> Hashes(IEnumerable<Snapshot> snapshots) =>
        [.. snapshots.SelectMany(s => s.State.Files).Select(f => f.Hash).OfType<string>()];

    public ProjectBackups Measure(Guid projectId)
    {
        var folder = paths.Snapshots(projectId);
        if (!Directory.Exists(folder)) return new ProjectBackups([], new Dictionary<string, long>());
        var items = Directory.GetFiles(folder, "*.json").Select(JsonStore.Load<Snapshot>).OfType<Snapshot>().OrderByDescending(s => s.CreatedAt).ToList();
        var blobs = new DirectoryInfo(paths.Blobs(projectId));
        return new ProjectBackups(items, blobs.Exists
            ? blobs.EnumerateFiles("*", SearchOption.AllDirectories).ToDictionary(f => f.Name, f => f.Length)
            : new Dictionary<string, long>());
    }

    /// <summary>
    /// Đưa bản sao lưu vào Thùng rác. Mỗi bản thành một thư mục có tên file thật, gồm những file mà các bản còn lại không giữ,
    /// để khi lấy lại từ Thùng rác vẫn mở được. Không bỏ được thì trả mọi thứ về chỗ cũ.
    /// </summary>
    /// <param name="onDiscarded">Gọi ngay sau từng bản, để sổ ghi đúng cả khi bản kế tiếp bị lỗi.</param>
    public void Discard(Guid projectId, string name, IReadOnlySet<Guid> runs, Action<Guid> onDiscarded)
    {
        var left = Measure(projectId).Items.ToList();
        foreach (var snapshot in left.Where(s => runs.Contains(s.RunId)).ToList())
        {
            left.Remove(snapshot);
            DiscardOne(projectId, name, snapshot, keep: Hashes(left));
            onDiscarded(snapshot.RunId);
        }
    }

    private void DiscardOne(Guid projectId, string name, Snapshot snapshot, HashSet<string> keep)
    {
        var safeName = string.Join("_", name.Split(Path.GetInvalidFileNameChars()));
        if (safeName.Length > 40) safeName = safeName[..40];
        var bin = Path.Combine(paths.Discarded, T($"Sao lưu {safeName.Trim()} {snapshot.CreatedAt.ToLocalTime():yyyy-MM-dd HH.mm.ss}"));
        if (Directory.Exists(bin)) bin += $" {Guid.NewGuid().ToString("N")[..6]}";
        var moved = new List<(string From, string To)>();

        void Move(string from, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Move(from, to);
            moved.Add((from, to));
        }

        try
        {
            Move(paths.Snapshot(projectId, snapshot.RunId), Path.Combine(bin, "ban-ke.json")); // bản kê đi trước, nên bản dở dang không bị dùng nhầm
            foreach (var file in snapshot.State.Files.Where(f => f.Hash is not null && !keep.Contains(f.Hash)).DistinctBy(f => f.Hash))
            {
                var blob = paths.Blob(projectId, file.Hash!);
                if (File.Exists(blob)) Move(blob, Path.Combine(bin, "file", file.Path));
            }
            recycle([bin]);
            if (Directory.Exists(bin)) throw new ToolException(T("Windows chưa đưa được bản sao lưu vào Thùng rác. Bản này vẫn còn nguyên."));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ToolException)
        {
            foreach (var (from, to) in Enumerable.Reverse(moved))
                if (File.Exists(to)) File.Move(to, from);
            if (Directory.Exists(bin) && !Directory.EnumerateFiles(bin, "*", SearchOption.AllDirectories).Any()) Directory.Delete(bin, recursive: true);
            if (e is ToolException) throw;
            throw new ToolException(T($"Chưa bỏ được bản sao lưu: {e.Message}"));
        }
    }

    // ----- Hoàn tác -----

    /// <summary>Xem cần làm gì để về trạng thái trước lần chạy. Chưa đụng tới file nào.</summary>
    public static List<UndoItem> Plan(Snapshot snapshot, RunRecord run, string folder)
    {
        var before = snapshot.State.Files.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
        var items = new List<UndoItem>();
        foreach (var change in run.Changes)
        {
            var file = Inside(folder, change.Path);
            var current = File.Exists(file) ? FolderScanner.Hash(file) : null;
            if (change.Kind == ChangeKind.New)
            {
                if (current is not null) items.Add(new UndoItem(change.Path, UndoAction.Remove, current != change.AfterHash));
                continue;
            }
            if (!before.TryGetValue(change.Path, out var old) || current == old.Hash) continue; // đã đúng như cũ
            var expected = change.Kind == ChangeKind.Deleted ? null : change.AfterHash;
            items.Add(new UndoItem(change.Path, UndoAction.Restore, current != expected));
        }
        return items;
    }

    /// <summary>
    /// Thực hiện hoàn tác và trả về các file không làm được. Chạy lại lần nữa vẫn an toàn.
    /// Bản người dùng đã sửa được đưa vào Thùng rác trước khi bị thay thế.
    /// </summary>
    public List<string> Undo(Guid projectId, Snapshot snapshot, RunRecord run, string folder, IReadOnlyList<UndoItem> items)
    {
        var failed = new List<string>();
        var before = snapshot.State.Files.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);

        // Kiểm tra đủ nội dung trước, để không hoàn tác nửa chừng.
        foreach (var item in items.Where(i => i.Action == UndoAction.Restore))
            if (before[item.Path].Hash is not { } hash || !File.Exists(paths.Blob(projectId, hash)))
                throw new ToolException(T($"Bản sao lưu thiếu file {item.Path}, nên chưa thay đổi gì."));

        var toRecycle = items.Where(i => i.Action == UndoAction.Remove || i.EditedByUser)
            .Select(i => (i.Path, Full: Inside(folder, i.Path))).Where(f => File.Exists(f.Full)).ToList();
        if (toRecycle.Count > 0) recycle([.. toRecycle.Select(f => f.Full)]);
        failed.AddRange(toRecycle.Where(f => File.Exists(f.Full)).Select(f => f.Path));

        foreach (var name in snapshot.State.Folders.Where(f => !Directory.Exists(Path.Combine(folder, f))))
        {
            try { Directory.CreateDirectory(Inside(folder, name)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed.Add(name); }
        }

        foreach (var item in items.Where(i => i.Action == UndoAction.Restore && !failed.Contains(i.Path)))
        {
            try { Restore(paths.Blob(projectId, before[item.Path].Hash!), before[item.Path], Inside(folder, item.Path)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed.Add(item.Path); }
        }

        RemoveNewEmptyFolders(run, folder);
        return failed;
    }

    private static void Restore(string blob, FileEntry old, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temp = $"{target}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.Copy(blob, temp);
            if (FolderScanner.Hash(temp) != old.Hash) throw new IOException(T("Bản sao lưu bị hỏng."));
            File.SetLastWriteTimeUtc(temp, old.ModifiedUtc);
            if (File.Exists(target)) File.SetAttributes(target, FileAttributes.Normal); // file chỉ đọc sẽ chặn việc thay thế
            JsonStore.ReplaceFile(temp, target);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>Bỏ thư mục do lần chạy tạo ra, chỉ khi nó đã trống.</summary>
    private static void RemoveNewEmptyFolders(RunRecord run, string folder)
    {
        foreach (var name in run.NewFolders.OrderByDescending(f => f.Length))
        {
            if (ProjectFolder.ResolveInside(folder, name) is not { } path) continue;
            try
            {
                if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // thư mục trống còn lại là vô hại
        }
    }

    private static string Inside(string folder, string path) =>
        ProjectFolder.ResolveInside(folder, path) ?? throw new ToolException(T($"Đường dẫn nằm ngoài thư mục dự án: {path}"));
}
