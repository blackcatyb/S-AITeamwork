using System.IO;
using AITeam.Models;
using AITeam.Services;

namespace AITeam.ViewModels;

/// <summary>Phần làm việc với file: mở, xem khác biệt, hoàn tác và đính kèm.</summary>
public sealed partial class RunController
{
    // ----- Mở file và xem khác biệt -----

    public string? Product(ConversationViewModel conversation) =>
        conversation.Messages.OfType<RunViewModel>().LastOrDefault(r => r.HasProduct)?.Info.Product;

    public void OpenFile(string folder, string path)
    {
        if (ProjectFolder.ResolveInside(folder, path) is not { } full || !File.Exists(full))
        {
            dialogs.Ask(T("Không mở được file"), T($"Không còn thấy {path} trong thư mục dự án."), T("Đã hiểu"));
            return;
        }
        if (!ProductFinder.IsExecutable(full))
        {
            dialogs.OpenFile(full);
            return;
        }
        var message = T($"Mở {path} nghĩa là chạy nó trên máy của bạn. Chỉ chạy khi bạn tin file này.");
        if (LineDiff.IsText(full))
        {
            var answer = dialogs.Ask(T("File chạy được"), message, T("Xem nội dung"), T("Chạy"), T("Hủy"));
            if (answer == 0) dialogs.ViewText(full);
            else if (answer == 1) dialogs.OpenFile(full);
        }
        else if (dialogs.Ask(T("File chạy được"), message, T("Hủy"), T("Chạy")) == 1) dialogs.OpenFile(full);
    }

    public void ShowDiff(ConversationViewModel conversation, FileChange change)
    {
        if (Running == conversation)
        {
            dialogs.Ask(T("Đang chạy"), T("Xem khác biệt được sau khi chạy xong."), T("Đã hiểu"));
            return;
        }
        if (Latest(conversation) is { } record) ShowDiff(conversation, record, change);
    }

    private void ShowDiff(ConversationViewModel conversation, RunRecord record, FileChange change)
    {
        var project = conversation.Project.Model;
        try
        {
            string[]? before = [], after = [];
            if (change.Kind != ChangeKind.New)
            {
                var hash = _snapshots.Load(project.Id, record.Id)?.State.Files
                    .Find(f => f.Path.Equals(change.Path, StringComparison.OrdinalIgnoreCase))?.Hash;
                if (hash is null || !File.Exists(paths.Blob(project.Id, hash)))
                {
                    dialogs.Ask(T("Không còn bản cũ"), T("Không có bản sao lưu của lần chạy này để so sánh. Ứng dụng chỉ giữ 5 bản gần nhất."), T("Đã hiểu"));
                    return;
                }
                before = LineDiff.ReadLines(paths.Blob(project.Id, hash));
            }
            if (ProjectFolder.ResolveInside(project.Folder, change.Path) is { } file && File.Exists(file)) after = LineDiff.ReadLines(file);
            if (before is null || after is null)
            {
                dialogs.Ask(T("Không so sánh được"), T($"{change.Path} không phải file chữ hoặc quá lớn để so sánh."), T("Đã hiểu"));
                return;
            }
            dialogs.ShowDiff(change.Path, T($"{FileRow.KindName(change.Kind)}. So với trước lần chạy lúc {record.StartedAt.ToLocalTime():HH:mm dd/MM}."), LineDiff.Compare(before, after));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            dialogs.Ask(T("Không đọc được file"), e.Message, T("Đã hiểu"));
        }
    }

    // ----- Hoàn tác -----

    /// <summary>Hoàn tác theo thứ tự các lần chạy của cả dự án, vì các cuộc trò chuyện dùng chung file.</summary>
    public static RunRecord? UndoTarget(IEnumerable<RunRecord> runs) => runs.LastOrDefault(r => !r.Undone && r.Changes.Count > 0);

    private static RunRecord? UndoTarget(ProjectViewModel project) => UndoTarget(project.Runs);

    public Task<ProjectBackups> MeasureBackupsAsync(Project project) => Task.Run(() => _snapshots.Measure(project.Id));

    /// <summary>Đưa các bản sao lưu vào Thùng rác và ghi vào sổ rằng các lần chạy đó không hoàn tác được nữa.</summary>
    public async Task DiscardBackupsAsync(Project project, IReadOnlyList<RunRecord> records, IReadOnlySet<Guid> chosen)
    {
        if (IsBusy) throw new ToolException(T("Đang có việc chạy. Hãy chờ xong rồi thử lại."));
        _undoing = true; // không cho lần chạy nào bắt đầu trong lúc này
        Refresh();
        try
        {
            await Task.Run(() => _snapshots.Discard(project.Id, project.Name, chosen, id =>
            {
                if (records.FirstOrDefault(r => r.Id == id) is not { } record) return;
                record.HasBackup = false;
                store.SaveRun(project.Id, record);
            }));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ToolException(e.Message);
        }
        finally
        {
            _undoing = false;
            Refresh();
        }
    }

    public bool CanUndo(ConversationViewModel conversation) =>
        !IsBusy && !conversation.Project.IsMissing && UndoTarget(conversation.Project) is { HasBackup: true } run && run.ConversationId == conversation.Model.Id;

    /// <summary>Lý do nút Hoàn tác không bấm được, hoặc chuỗi rỗng.</summary>
    public string UndoHint(ConversationViewModel conversation)
    {
        if (IsBusy || Latest(conversation) is null || UndoTarget(conversation.Project) is not { } run) return "";
        if (run.ConversationId != conversation.Model.Id)
        {
            var name = conversation.Project.Conversations.FirstOrDefault(c => c.Model.Id == run.ConversationId)?.Title ?? T("một cuộc đã xóa");
            return T($"Phải hoàn tác trước: \"{run.Title}\" lúc {run.StartedAt.ToLocalTime():HH:mm dd/MM}, trong {name}.");
        }
        return run.HasBackup ? "" : T("Lần chạy gần nhất không có bản sao lưu nên không hoàn tác được.");
    }

    public async Task UndoAsync(ConversationViewModel conversation)
    {
        if (!CanUndo(conversation)) return;
        var project = conversation.Project;
        var run = UndoTarget(project)!;
        _undoing = true;
        Refresh();
        try
        {
            if (await Task.Run(() => _snapshots.Load(project.Model.Id, run.Id)) is not { HasContent: true } snapshot)
            {
                dialogs.Ask(T("Không hoàn tác được"), T("Bản sao lưu của lần chạy này không còn. Ứng dụng chỉ giữ 5 bản gần nhất."), T("Đã hiểu"));
                return;
            }
            var items = await Task.Run(() => SnapshotService.Plan(snapshot, run, project.Folder));
            if (AskUndo(run, items) is not { } chosen) return;

            var failed = await Task.Run(() => _snapshots.Undo(project.Model.Id, snapshot, run, project.Folder, chosen));
            foreach (var other in project.Conversations.Where(c => c.Model.Sessions.Count > 0))
            {
                other.Model.FilesReverted = true;
                other.IsDirty = true;
            }
            if (failed.Count > 0)
            {
                dialogs.Ask(T("Chưa hoàn tác hết"), T($"Không khôi phục được:\n\n{string.Join("\n", failed.Select(f => "• " + f))}\n\nHãy đóng chương trình đang mở các file này rồi bấm Hoàn tác lần nữa."), T("Đã hiểu"));
                return;
            }
            run.Undone = true;
            store.SaveRun(project.Model.Id, run);
            if (conversation.Messages.OfType<RunViewModel>().FirstOrDefault(v => v.Info.RunId == run.Id) is { } view) view.IsUndone = true;
            var kept = items.Count - chosen.Count;
            conversation.Add(new ChatMessage
            {
                Kind = MessageKind.Notice,
                Text = T($"Đã hoàn tác \"{run.Title}\".") + (kept > 0 ? T($" Giữ lại {kept} file bạn đã tự sửa.") : "")
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ToolException)
        {
            dialogs.Ask(T("Không hoàn tác được"), e.Message, T("Đã hiểu"));
        }
        finally
        {
            _undoing = false;
            AttachAll(conversation);
            ShowLatestFiles(conversation);
            main.SaveDrafts();
        }
    }

    /// <summary>Trả về các file sẽ hoàn tác, hoặc null nếu người dùng hủy.</summary>
    private List<UndoItem>? AskUndo(RunRecord run, List<UndoItem> items)
    {
        static string Lines(IEnumerable<UndoItem> list) => string.Join("\n", list.Select(i => "• " + i.Path));
        var clean = items.Where(i => !i.EditedByUser).ToList();
        var edited = items.Where(i => i.EditedByUser).ToList();
        var parts = new List<string> { T($"Đưa thư mục về trước lần chạy \"{run.Title}\" lúc {run.StartedAt.ToLocalTime():HH:mm dd/MM}.") };
        var restore = clean.Where(i => i.Action == UndoAction.Restore).ToList();
        var remove = clean.Where(i => i.Action == UndoAction.Remove).ToList();
        if (restore.Count > 0) parts.Add(T($"Khôi phục bản cũ:\n{Lines(restore)}"));
        if (remove.Count > 0) parts.Add(T($"Đưa vào Thùng rác:\n{Lines(remove)}"));
        if (items.Count == 0) parts.Add(T("Các file đã đúng như trước lần chạy, không cần đổi gì."));
        if (edited.Count == 0) return dialogs.Ask(T("Hoàn tác"), string.Join("\n\n", parts), T("Hoàn tác"), T("Hủy")) == 0 ? clean : null;

        parts.Add(T($"CẢNH BÁO: bạn đã sửa các file sau kể từ lần chạy đó:\n{Lines(edited)}"));
        parts.Add(T("Nếu hoàn tác cả các file này, bản hiện tại sẽ vào Thùng rác."));
        return dialogs.Ask(T("Hoàn tác"), string.Join("\n\n", parts), T("Giữ file tôi đã sửa"), T("Hoàn tác tất cả"), T("Hủy")) switch
        {
            0 => clean,
            1 => items,
            _ => null
        };
    }

    // ----- Đính kèm -----

    /// <summary>Chép file vào dữ liệu của ứng dụng, để AI không đụng tới file gốc.</summary>
    public async Task AttachAsync(ConversationViewModel conversation, IEnumerable<string> files)
    {
        var card = main.Tools.FirstOrDefault(t => t.Tool.Id == conversation.Model.Choices.Code.ToolId);
        if (card is null) return;
        var problems = new List<string>();
        foreach (var file in files)
        {
            try
            {
                if (!File.Exists(file)) problems.Add(T($"{Path.GetFileName(file)}: chỉ đính kèm được file, không phải thư mục."));
                else if (new FileInfo(file).Length > MaxAttachment) problems.Add(T($"{Path.GetFileName(file)}: lớn hơn 25 MB."));
                else if (!card.Tool.CanReadAttachment(file)) problems.Add(T($"{Path.GetFileName(file)}: {card.Name} không đọc được loại file này."));
                else
                {
                    var target = AttachmentPath(conversation, Path.GetFileName(file));
                    await Task.Run(() => File.Copy(file, target));
                    conversation.AddAttachment(target);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { problems.Add($"{Path.GetFileName(file)}: {e.Message}"); }
        }
        if (problems.Count > 0) dialogs.Ask(T("Không đính kèm được"), string.Join("\n", problems), T("Đã hiểu"));
    }

    /// <summary>Ảnh dán từ bộ nhớ tạm.</summary>
    public void AttachImage(ConversationViewModel conversation, byte[] png)
    {
        var target = AttachmentPath(conversation, T("Ảnh dán.png"));
        File.WriteAllBytes(target, png);
        conversation.AddAttachment(target);
    }

    /// <summary>Trùng tên thì thêm số, để không đè lên file của tin nhắn trước.</summary>
    private string AttachmentPath(ConversationViewModel conversation, string name)
    {
        var folder = Directory.CreateDirectory(paths.Attachments(conversation.Model.Id)).FullName;
        var target = Path.Combine(folder, name);
        for (var i = 2; File.Exists(target); i++)
            target = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)} {i}{Path.GetExtension(name)}");
        return target;
    }
}
