using System.IO;
using System.Text;
using AITeam.Models;
using AITeam.Tools;

namespace AITeam.Services;

/// <summary>AI phụ trách một việc: công cụ, mô hình và mức đã chọn.</summary>
public sealed record AiWorker(IAiTool Tool, ToolChoice Choice, ModelInfo? Model);

/// <summary>Mọi thứ cần để xử lý một yêu cầu.</summary>
public sealed record RunSetup
{
    public required Project Project { get; init; }
    public required RunJob Job { get; init; }
    public required AiWorker Code { get; init; }

    /// <summary>Null nếu bỏ qua việc tạo ảnh.</summary>
    public AiWorker? Image { get; init; }

    /// <summary>Null nếu bỏ qua việc rà soát.</summary>
    public AiWorker? Review { get; init; }

    /// <summary>Phiên của công cụ viết code trong cuộc trò chuyện này, hoặc null.</summary>
    public string? SessionId { get; init; }

    /// <summary>Tóm tắt hội thoại, chỉ gửi khi không có phiên để tiếp tục.</summary>
    public string? Summary { get; init; }

    /// <summary>Giới hạn cho mỗi lượt gọi AI.</summary>
    public required TimeSpan Limit { get; init; }

    /// <summary>Quyền của AI, chốt lúc bắt đầu chạy.</summary>
    public ProjectAccess Access { get; init; }

    /// <summary>Tổng số vòng sửa lỗi được phép.</summary>
    public int FixLimit { get; init; }

    public string Folder => Project.Folder;
}

/// <param name="State">Trạng thái thư mục vừa quét.</param>
public sealed record RunBackup(RunRecord Record, FolderState State, bool WithContent);

/// <summary>Những gì Pipeline báo ra trong lúc chạy. Được gọi từ luồng nền, có thể từ hai việc song song.</summary>
public sealed class RunCallbacks
{
    /// <summary>Bước, vòng, trạng thái và con số đếm được, ví dụ "3/12".</summary>
    public Action<StepKind, int, StepState, string?> Step { get; init; } = (_, _, _, _) => { };
    public Action<StepKind, AiEvent> Event { get; init; } = (_, _) => { };
    /// <summary>Sắp gọi một công cụ, để đếm mức đã tốn.</summary>
    public Action<AiWorker> Calling { get; init; } = _ => { };
    public Action<StepKind, string> Current { get; init; } = (_, _) => { };
    public Action<StepKind, string> Detail { get; init; } = (_, _) => { };
    public Action<List<FileChange>> FilesChanged { get; init; } = _ => { };
    public Action<RunJob> JobChanged { get; init; } = _ => { };
    public Action<Review> Reviewed { get; init; } = _ => { };

    // Chế độ Chia nhóm: bước nào, của phần nào.
    public Action<StepKind, string, AiEvent> PartEvent { get; init; } = (_, _, _) => { };
    public Action<StepKind, string, string> PartCurrent { get; init; } = (_, _, _) => { };
    public Action<string, string> PartDetail { get; init; } = (_, _) => { };
    public Action<TeamRun> TeamChanged { get; init; } = _ => { };

    /// <summary>Một phần đang sửa lỗi rà soát: mã phần, vòng, trạng thái.</summary>
    public Action<string, int, StepState> TeamFix { get; init; } = (_, _, _) => { };
}

/// <param name="Problem">Lời báo cho người dùng, null khi thành công.</param>
public sealed record RunOutcome(RunStatus Status, List<FileChange> Changes, string? Problem = null, string? Detail = null)
{
    /// <summary>Những lượt gọi đã dừng vì hết hạn mức.</summary>
    public List<QuotaStop> Quotas { get; init; } = [];
}

/// <summary>Kết quả một lượt gọi AI. Problem là null khi thành công.</summary>
public sealed record AiAnswer(string Text, RunResult Result, string? SessionId, string? Problem = null)
{
    /// <summary>Công cụ đã trả lời.</summary>
    public string ToolId { get; init; } = "";

    /// <summary>Null khi lượt này không dừng vì hết hạn mức.</summary>
    public QuotaStop? Quota => Result.Failure == RunFailure.OutOfQuota ? new QuotaStop("", ToolId, Result.ResetsAt, DateTimeOffset.Now) : null;

    /// <param name="retry">Việc người dùng cần làm để thử lại.</param>
    public AiAnswer BadFormat(AiWorker worker, string what, string problem, string retry) => this with
    {
        Problem = T($"{worker.Tool.DisplayName} trả về {what} sai định dạng hai lần. Hãy {retry}, hoặc chọn công cụ hay mô hình khác."),
        Result = new RunResult { Failure = RunFailure.BadOutput, Detail = problem }
    };
}

/// <summary>Bao quanh mỗi lần chạy: sao lưu trước, theo dõi file trong lúc chạy, ghi sổ khi xong.</summary>
public sealed class Pipeline(AppPaths paths, ProjectStore store, SnapshotService snapshots)
{
    /// <summary>Chế độ Nhanh: một AI làm thẳng.</summary>
    public Task<RunOutcome> RunFastAsync(RunSetup setup, RunBackup backup, RunCallbacks callbacks, CancellationToken cancel) =>
        WithBackupAsync(setup, backup, callbacks, async _ =>
        {
            callbacks.Step(StepKind.Code, 0, StepState.Running, null);
            var caller = new AiCaller(setup, callbacks, T("gửi lại yêu cầu"), cancel);
            var answer = await caller.TalkAsync(StepKind.Code, AiTask.Write, summary => PromptTemplates.Fast(setup.Job, summary), setup.Job.Attachments);
            var problem = answer.Quota is null ? answer.Problem : ActivityMapper.Explain(answer.Result, setup.Code.Tool.DisplayName, T("bấm Làm tiếp"));
            return new RunOutcome(problem is null ? RunStatus.Done : RunStatus.Failed, [], problem, answer.Result.Detail) { Quotas = [.. new[] { answer.Quota }.OfType<QuotaStop>()] };
        }, cancel);

    /// <summary>Bước lập kế hoạch: chỉ đọc nên không cần sao lưu. Trả về kế hoạch, hoặc lời báo lỗi.</summary>
    public static Task<(Plan? Plan, AiAnswer Answer)> PlanAsync(RunSetup setup, RunCallbacks callbacks, CancellationToken cancel) =>
        Task.Run(() => FullRun.PlanAsync(setup, callbacks, cancel), CancellationToken.None);

    /// <summary>Phần ghi file của chế độ Đầy đủ. Bắt đầu từ bước chưa xong đầu tiên trong setup.Job.</summary>
    public Task<RunOutcome> RunFullAsync(RunSetup setup, RunBackup backup, RunCallbacks callbacks, CancellationToken cancel) =>
        WithBackupAsync(setup, backup, callbacks, snapshot => new FullRun(setup, callbacks, snapshot.State, paths.ImageWork, cancel).WorkAsync(), cancel);

    /// <summary>Không ném lỗi của công cụ: mọi trường hợp đều trả về kết quả kèm danh sách file đã đổi.</summary>
    private async Task<RunOutcome> WithBackupAsync(RunSetup setup, RunBackup backup, RunCallbacks callbacks,
        Func<Snapshot, Task<RunOutcome>> work, CancellationToken cancel)
    {
        var record = backup.Record;
        var (saved, failed) = await BackupAsync(setup, backup, callbacks, cancel);
        if (saved is not { } snapshot) return failed!;

        RunOutcome outcome;
        using (new FolderWatcher(snapshot.State, setup.Folder, callbacks.FilesChanged))
        {
            try { outcome = await Task.Run(() => work(snapshot), CancellationToken.None); }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { outcome = new RunOutcome(RunStatus.Stopped, []); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { outcome = new RunOutcome(RunStatus.Failed, [], T($"Không đọc hoặc ghi được file: {e.Message}")); }
        }

        var changes = await Task.Run(() => FinishRecord(setup.Project, record, snapshot, setup.Folder, outcome.Status));
        if (changes is null)
            return outcome with { Problem = T($"{outcome.Problem} Không đọc được thư mục dự án để liệt kê file thay đổi.").Trim() };
        return outcome with { Changes = changes };
    }

    /// <summary>Sao lưu dự án và ghi sổ trước khi có file nào thay đổi. Trả về bản sao lưu, hoặc lý do không chạy được.</summary>
    public async Task<(Snapshot? Snapshot, RunOutcome? Failed)> BackupAsync(RunSetup setup, RunBackup backup, RunCallbacks callbacks, CancellationToken cancel)
    {
        var record = backup.Record;
        Snapshot snapshot;
        try
        {
            record.HasBackup = backup.WithContent;
            snapshot = await Task.Run(() =>
            {
                var created = snapshots.Create(setup.Project.Id, record.Id, setup.Folder, backup.State, backup.WithContent, cancel);
                store.SaveRun(setup.Project.Id, record); // ghi sổ trước, để ứng dụng tắt giữa chừng vẫn hoàn tác được
                snapshots.Prune(setup.Project.Id);
                return created;
            }, cancel);
        }
        catch (OperationCanceledException) { return (null, new RunOutcome(RunStatus.Stopped, [])); }
        catch (ToolException e) { return (null, new RunOutcome(RunStatus.Failed, [], e.Message)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (null, new RunOutcome(RunStatus.Failed, [], T($"Không ghi được bản sao lưu nên chưa chạy AI: {e.Message}")));
        }
        callbacks.Step(StepKind.Backup, 0, StepState.Done, null);
        return (snapshot, null);
    }

    /// <summary>So sánh với trước khi chạy và ghi sổ. Trả về null nếu không đọc được thư mục.</summary>
    private List<FileChange>? FinishRecord(Project project, RunRecord record, Snapshot snapshot, string folder, RunStatus status)
    {
        try
        {
            record.Changes = FolderScanner.Compare(snapshot.State, folder, deep: true);
            record.NewFolders = [.. FolderScanner.Scan(folder).Folders.Except(snapshot.State.Folders, StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null; // sổ vẫn ghi "đang chạy", lần mở sau sẽ tính lại
        }
        record.Status = status;
        try { store.SaveRun(project.Id, record); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // sổ cũ còn đó, lần mở sau sẽ tính lại
        return record.Changes;
    }

    /// <summary>Lần chạy dở do ứng dụng bị tắt đột ngột: tính lại file thay đổi để vẫn hoàn tác được.</summary>
    public void Recover(Project project, IEnumerable<RunRecord> runs)
    {
        foreach (var record in runs.Where(r => r.Status == RunStatus.Running))
        {
            if (record.IsTeam)
            {
                record.Status = RunStatus.Stopped; // sổ đã được ghi ngay khi chép từng file
                store.SaveRun(project.Id, record);
                continue;
            }
            if (!Directory.Exists(project.Folder)) continue;
            if (snapshots.Load(project.Id, record.Id) is { } snapshot)
                FinishRecord(project, record, snapshot, project.Folder, RunStatus.Stopped);
        }
    }
}

/// <summary>Gọi AI, gom câu trả lời và đổi mọi loại lỗi thành lời báo. Chỉ ném lỗi khi người dùng bấm Dừng.</summary>
/// <param name="retry">Việc người dùng cần làm để thử lại, ghép vào lời báo lỗi.</param>
internal sealed class AiCaller(RunSetup setup, RunCallbacks callbacks, string retry, CancellationToken cancel)
{
    private string? _session = setup.SessionId;

    /// <summary>Nói chuyện với công cụ viết code trong phiên của cuộc trò chuyện. Phiên cũ không còn thì mở phiên mới kèm tóm tắt.</summary>
    public async Task<AiAnswer> TalkAsync(StepKind step, AiTask task, Func<string?, string> prompt, IReadOnlyList<string> attachments)
    {
        RunRequest Request(string? session) => new()
        {
            Task = task,
            Prompt = prompt(session is null ? setup.Summary : null),
            Folder = setup.Folder,
            Choice = setup.Code.Choice,
            Model = setup.Code.Model,
            SessionId = session,
            Attachments = attachments
        };
        var answer = await CallAsync(step, setup.Code, Request(_session));
        if (_session is not null && answer.Result.Failure == RunFailure.SessionMissing) answer = await CallAsync(step, setup.Code, Request(null));
        _session = answer.SessionId ?? _session;
        return answer;
    }

    /// <summary>
    /// Chỉ các bước ghi file mới được chạy lệnh. Một phần của chế độ Chia nhóm chưa phải là sản phẩm chạy được, nên không mở để thử.
    /// Công cụ không hỗ trợ thì tự lùi về mức thấp hơn.
    /// </summary>
    internal static ProjectAccess Allowed(AiTask task, IAiTool tool, ProjectAccess wanted)
    {
        if (task is not (AiTask.Write or AiTask.Fix or AiTask.Part or AiTask.Merge) || !tool.CanRunCommands) return ProjectAccess.Edit;
        return wanted == ProjectAccess.Test && (task == AiTask.Part || !tool.CanTestApps) ? ProjectAccess.Full : wanted;
    }

    public async Task<AiAnswer> CallAsync(StepKind step, AiWorker worker, RunRequest request)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        stop.CancelAfter(setup.Limit);
        var name = worker.Tool.DisplayName;
        var text = new StringBuilder();
        var access = Allowed(request.Task, worker.Tool, setup.Access);
        request = request with { Access = access, Prompt = request.Prompt + PromptTemplates.Access(access) + PromptTemplates.ReplyLanguage(L.IsEnglish) };
        callbacks.Calling(worker);
        string? session = null;

        void Receive(AiEvent item)
        {
            if (item is SessionStarted started) session = started.SessionId;
            else if (item is AnswerStarted) text.Append('\n');
            else if (item is AnswerText part) text.Append(part.Text);
            callbacks.Event(step, item);
        }

        AiAnswer Fail(string problem) => new(text.ToString(), new RunResult { Failure = RunFailure.Other }, session, problem);
        try
        {
            var result = await worker.Tool.RunAsync(request, Receive, stop.Token);
            if (result is { Failure: RunFailure.None, DeniedActions: > 0 })
                callbacks.Detail(step, T($"{result.DeniedActions} thao tác bị từ chối vì vượt quyền được cấp cho bước này."));
            return new AiAnswer(text.ToString(), result, session, result.Failure == RunFailure.None ? null : ActivityMapper.Explain(result, name, retry)) { ToolId = worker.Tool.Id };
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return Fail(T($"{name} chạy quá {setup.Limit.TotalMinutes:0.#} phút nên đã bị dừng. Bạn có thể tăng giới hạn trong Cài đặt hoặc chia nhỏ yêu cầu."));
        }
        catch (ToolException e)
        {
            return Fail(e.Message);
        }
    }
}
