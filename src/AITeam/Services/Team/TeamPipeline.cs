using System.Collections.Concurrent;
using System.IO;
using AITeam.Models;

namespace AITeam.Services;

/// <summary>Những gì cần để làm các phần của một bảng phân công.</summary>
/// <param name="Base">Dự án, yêu cầu và giới hạn thời gian. Code là trưởng nhóm.</param>
/// <param name="Workers">AI phụ trách, theo mã phần.</param>
/// <param name="Record">Sổ hoàn tác. Cả lần chạy Chia nhóm chỉ dùng một sổ, kể cả khi làm lại từng phần.</param>
/// <param name="Original">Trạng thái dự án trước lần chạy.</param>
public sealed record TeamWork(RunSetup Base, IReadOnlyDictionary<string, AiWorker> Workers, RunRecord Record, FolderState Original)
{
    /// <summary>AI dự phòng dùng được ngay lúc này, hoặc null khi nó chưa đăng nhập hay cũng đã hết hạn mức. Được gọi từ luồng nền.</summary>
    public Func<ToolChoice, AiWorker?> Backup { get; init; } = _ => null;
}

/// <summary>
/// Cho các phần làm việc song song, mỗi phần trong một bản sao riêng, rồi chép đúng file của phần đó về dự án.
/// Đủ các phần thì ghép, rà soát và trả lỗi về đúng phần (xem TeamPipeline.Finish.cs).
/// Trạng thái được báo ra sau mỗi thay đổi để ứng dụng lưu lại.
/// </summary>
public sealed partial class TeamPipeline : IDisposable
{
    private static string Retry => T("bấm Làm lại phần này");

    private readonly TeamWork _work;
    private readonly ConcurrentDictionary<string, AiWorker> _workers; // đổi được trong lúc chạy
    private readonly AppPaths _paths;
    private readonly RunCallbacks _callbacks;
    private readonly ProjectWriter _writer;
    private readonly TeamScheduler _scheduler;
    private readonly Action _save;
    private readonly Lock _lock = new();
    private TeamRun _run;
    private Func<StepState>? _leadDecision;

    /// <param name="save">Ghi sổ hoàn tác xuống ổ đĩa.</param>
    public TeamPipeline(TeamWork work, TeamRun run, AppPaths paths, Action save, Action<IReadOnlyList<string>> recycle, RunCallbacks callbacks)
    {
        (_work, _run, _paths, _callbacks, _save) = (work, run, paths, callbacks, save);
        _workers = new ConcurrentDictionary<string, AiWorker>(work.Workers);
        if (work.Base.Review is { } reviewer) _workers[TeamRun.ReviewId] = reviewer;
        _writer = new ProjectWriter(work.Base.Folder, work.Original, work.Record, save, recycle, callbacks.FilesChanged);
        _scheduler = new TeamScheduler(run.Plan.Parts, run.Parts.ToDictionary(p => p.Id, p => p.State), WorkAsync,
            (id, state) => Update(id, p => p with { State = state }));
    }

    // ----- Người dùng ra lệnh trong lúc chạy. Trả về false khi lần chạy đã kết thúc. -----

    public bool Stop(string id) => _scheduler.Stop(id);

    /// <summary>Các phần đang được làm. Sang bước ghép thì không còn ra lệnh cho từng phần được nữa.</summary>
    public bool IsWorking => !_scheduler.IsClosed;

    public bool Redo(string id) => _scheduler.Redo(id, () => Change(run => run.Redo(id)));

    /// <summary>Làm tiếp một phần đang dở, trong lúc các phần còn lại vẫn chạy.</summary>
    public bool Continue(string id) => _scheduler.Redo(id, () => Change(run => run.Resume(id)));

    /// <summary>Người dùng bấm chờ hoặc thôi chờ một AI hết hạn mức.</summary>
    public void Wait(string toolId, bool on) => Change(run => run.Wait(toolId, on));

    /// <summary>Người dùng giao một phần đang dừng cho AI khác làm tiếp, trong lúc các phần còn lại vẫn chạy.</summary>
    public bool Assign(string id, AiWorker worker) => _scheduler.Redo(id, () =>
    {
        _workers[id] = worker;
        Change(run => run.Assign(id, worker.Choice).Resume(id));
    });

    /// <summary>Người dùng chọn giữ bản nào của một file bị sửa trong lúc chạy.</summary>
    public bool Decide(string id, string path, bool useAi)
    {
        if (id != TeamRun.LeadId) return _scheduler.Quick(id, () => Task.Run(() => DecideNow(_run.Plan.Find(id)!, path, useAi)));
        _leadDecision = () => DecideNow(_run.Find(id)!, path, useAi); // bước ghép chỉ hỏi khi lần chạy trước đã nghỉ, nên gọi trước RunAsync
        return true;
    }

    // ----- Chạy -----

    public async Task<RunOutcome> RunAsync(CancellationToken cancel)
    {
        var record = _work.Record;
        (record.IsTeam, record.Status) = (true, RunStatus.Running);
        _save();
        await _scheduler.RunAsync(cancel);
        if (_leadDecision is { } decide)
        {
            var state = await Task.Run(decide, CancellationToken.None);
            Update(TeamRun.LeadId, p => p with { State = state });
        }

        string? problem = null;
        if (_run.CanFinish && !cancel.IsCancellationRequested)
        {
            try { problem = await FinishAsync(cancel); }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        }

        if (_run is { IsAllDone: true, IsDeciding: false }) PartWorkspace.Delete(_paths.Team(record.Id));
        record.Status = cancel.IsCancellationRequested ? RunStatus.Stopped
            : _run.Parts.All(p => p.State == StepState.Failed) && record.Changes.Count == 0 ? RunStatus.Failed
            : _run is { IsAllDone: true, IsFinished: true } && !_run.Verdict!.Blocking().Any() ? RunStatus.Done
            : RunStatus.Incomplete;
        _save();
        return new RunOutcome(record.Status, [.. record.Changes], problem);
    }

    private void Update(string id, Func<PartProgress, PartProgress> change) => Change(run => run.With(id, change));

    private void Change(Func<TeamRun, TeamRun> change)
    {
        lock (_lock)
        {
            _run = change(_run);
            _callbacks.TeamChanged(_run);
        }
    }

    /// <summary>
    /// Việc này vừa dừng vì hết hạn mức mà người dùng đã chọn sẵn AI dự phòng: giao cho AI đó làm nốt.
    /// Trả về false khi không có AI dự phòng dùng được, lúc đó phần này dừng lại như thường.
    /// </summary>
    private bool UseBackup(string id, CancellationToken cancel)
    {
        if (cancel.IsCancellationRequested || !_run.Quotas.Any(q => q.Id == id) || _run.Backup(id) is not { } choice) return false;
        var old = _workers[id];
        if (choice.ToolId == old.Tool.Id || _work.Backup(choice) is not { } next) return false;
        _workers[id] = next;
        Change(run => run.UseBackup(id));
        var note = T($"{old.Tool.DisplayName} hết hạn mức, chuyển cho AI dự phòng {next.Tool.DisplayName}");
        if (id == TeamRun.ReviewId) _callbacks.Detail(StepKind.Review, note);
        else _callbacks.PartDetail(id, note);
        return true;
    }

    private StepState Fail(TeamPart part, string problem)
    {
        Update(part.Id, p => p with { Problem = problem });
        _callbacks.PartDetail(part.Id, problem);
        return StepState.Failed;
    }

    private string CopyFolder(TeamPart part) => _paths.TeamPart(_work.Record.Id, _run.IndexOf(part.Id), part.Id);

    private string By(TeamPart part) => _workers.TryGetValue(part.Id, out var worker) ? worker.Tool.DisplayName : part.Choice.ToolId;

    /// <summary>Trưởng nhóm được sửa mọi file khi ghép. Các phần chỉ được sửa file của mình.</summary>
    private static bool Owns(TeamPart part, string path) => part.Role == TaskRole.Lead || part.Files.Any(f => FilePattern.Covers(f, path));

    private static StepKind Kind(TeamPart part) => part.Role == TaskRole.Lead ? StepKind.Merge : StepKind.Part;

    private Task<StepState> WorkAsync(TeamPart part, CancellationToken cancel) => WorkAsync(part, cancel, copy =>
        part.Role == TaskRole.Image ? PaintAsync(part, copy, cancel) : WriteAsync(part, copy, AiTask.Part, job => TeamPrompts.Part(job, _run.Plan, part), cancel));

    private async Task<StepState> WorkAsync(TeamPart part, CancellationToken cancel, Func<PartWorkspace, Task<StepState>> work)
    {
        var state = await WorkOnceAsync(part, cancel, work);
        while (state == StepState.Failed && UseBackup(part.Id, cancel)) state = await WorkOnceAsync(part, cancel, work);
        return state;
    }

    /// <summary>Tạo bản sao riêng và làm một việc trong đó. Mọi lỗi chỉ dừng việc này, các phần khác vẫn chạy.</summary>
    private async Task<StepState> WorkOnceAsync(TeamPart part, CancellationToken cancel, Func<PartWorkspace, Task<StepState>> work)
    {
        try
        {
            var copy = Copy(part, Kind(part), cancel);
            var state = await work(copy);
            if (state == StepState.Done) PartWorkspace.Delete(copy.Folder);
            return state;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { return StepState.Stopped; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ToolException) { return Fail(part, T($"Không chép được file: {e.Message}")); }
        catch (Exception e) { return Fail(part, T($"Có lỗi ngoài dự kiến: {e.Message}")); } // không để một phần làm hỏng cả lần chạy
    }

    private PartWorkspace Copy(TeamPart part, StepKind step, CancellationToken cancel)
    {
        var progress = _run.Part(part.Id);
        _callbacks.PartCurrent(step, part.Id, progress.Continues ? T("Đang mở lại phần làm dở") : T("Đang chuẩn bị bản sao riêng"));
        // Ảnh vẽ xong tấm nào đã chép về dự án tấm đó, nên phần tạo ảnh không có gì dở trong bản sao.
        if (progress.Continues && part.Role != TaskRole.Image && PartWorkspace.Open(CopyFolder(part)) is { } old)
        {
            var started = old.Changes().Count > 0;
            Update(part.Id, p => p with { Continues = false, StartedBy = started ? p.StartedBy : null });
            _callbacks.PartDetail(part.Id, started ? T("Làm tiếp từ các file đang dở") : T("Lần trước chưa ghi file nào, làm lại từ đầu"));
            return old;
        }
        // Sửa lỗi thì vẫn tiếp tục phiên đã làm phần này. Làm lại từ đầu thì mở phiên mới.
        Update(part.Id, p => p with { Continues = false, SessionId = step == StepKind.Fix ? p.SessionId : null, StartedBy = step == StepKind.Fix || part.Role == TaskRole.Image ? p.StartedBy : null });
        // AI vẽ ảnh không cần đọc dự án.
        var copy = _writer.Copy(CopyFolder(part), part.Role == TaskRole.Image ? path => Owns(part, path) : null, cancel);
        _callbacks.PartCurrent(step, part.Id, T("Đang khởi động"));
        return copy;
    }

    /// <param name="session">Phiên cần tiếp tục. Phiên không còn thì câu lệnh được gọi lại với tóm tắt khác null.</param>
    /// <param name="remember">Ghi mã phiên ngay khi có, để bị dừng giữa chừng vẫn làm tiếp được đúng phiên đó.</param>
    private AiCaller Caller(TeamPart part, string folder, StepKind step, CancellationToken cancel, string? session = null, bool remember = false)
    {
        ClearQuota(part.Id);
        var worker = _workers[part.Id];
        var setup = _work.Base with { Project = new Project { Folder = folder }, Code = worker, SessionId = session, Summary = "" };
        var callbacks = new RunCallbacks
        {
            Event = (_, item) =>
            {
                if (remember && item is SessionStarted started && _run.Part(part.Id).SessionId != started.SessionId) Update(part.Id, p => p with { SessionId = started.SessionId });
                _callbacks.PartEvent(step, part.Id, item);
            },
            Detail = (_, line) => _callbacks.PartDetail(part.Id, line),
            Calling = _callbacks.Calling
        };
        return new AiCaller(setup, callbacks, step == StepKind.Part ? Retry : RetryFinish, cancel);
    }

    private void ClearQuota(string id)
    {
        if (_run.Quotas.Any(q => q.Id == id)) Change(run => run.ClearQuota(id));
    }

    /// <summary>Lời báo cho người dùng. Hết hạn mức thì ghi lại, để người dùng chọn chờ hoặc giao cho AI khác.</summary>
    private string Explain(string id, AiWorker worker, AiAnswer answer)
    {
        if (answer.Result is not { Failure: RunFailure.OutOfQuota } result) return answer.Problem!;
        Change(run => run.WithQuota(id, worker.Tool.Id, result.ResetsAt));
        return T($"{worker.Tool.DisplayName} đã hết hạn mức.") + (result.ResetsAt is { } at ? T($" Hạn mức được đặt lại lúc {at.ToLocalTime():HH:mm dd/MM}.") : T(" Không rõ giờ đặt lại."))
            + T(" Bạn có thể chờ, hoặc giao cho AI khác làm tiếp.");
    }

    /// <summary>Ghi lời báo gốc của công cụ vào chi tiết và trả về lời báo cho người dùng.</summary>
    private string Explain(TeamPart part, AiAnswer answer)
    {
        if (answer.Result.Detail is { } detail) _callbacks.PartDetail(part.Id, T($"Lời báo của công cụ: {detail}"));
        return Explain(part.Id, _workers[part.Id], answer);
    }

    /// <summary>Yêu cầu gốc, chỉ kèm những file đính kèm mà AI này đọc được.</summary>
    private RunJob JobFor(AiWorker worker) =>
        _work.Base.Job with { Attachments = [.. _work.Base.Job.Attachments.Where(f => File.Exists(f) && worker.Tool.CanReadAttachment(f))] };

    // ----- Viết code: một phần, hoặc trưởng nhóm ghép -----

    private async Task<StepState> WriteAsync(TeamPart part, PartWorkspace copy, AiTask task, Func<RunJob, string> prompt, CancellationToken cancel)
    {
        var worker = _workers[part.Id];
        var session = copy.IsContinued ? _run.Part(part.Id).SessionId : null;
        var caller = Caller(part, copy.Folder, Kind(part), cancel, session, remember: true);
        var job = JobFor(worker);
        var answer = await caller.TalkAsync(Kind(part), task,
            fresh => session is not null && fresh is null ? TeamPrompts.Resume(part) : prompt(job) + TeamPrompts.Started(StartedFiles(part, copy)), job.Attachments);
        Update(part.Id, p => p with { SessionId = answer.SessionId ?? p.SessionId }); // hết hạn mức ngay từ đầu thì chưa có phiên mới
        if (answer.Problem is not null) return Fail(part, Explain(part, answer));

        var result = AiJson.ReadPart(answer.Text, out var problem);
        if (result is null && answer.SessionId is not null) // không có phiên thì hỏi lại sẽ thành làm lại từ đầu
        {
            _callbacks.PartDetail(part.Id, T("Phần tóm tắt sai định dạng, hỏi lại một lần. File đã làm vẫn được giữ."));
            answer = await caller.TalkAsync(Kind(part), task, _ => PromptTemplates.Reformat(problem) + T(" Không sửa thêm file nào."), []);
            if (answer.Problem is null) result = AiJson.ReadPart(answer.Text, out problem);
        }
        if (result is null) _callbacks.PartDetail(part.Id, T("Không có phần tóm tắt dùng được. File đã làm vẫn được chép."));
        Update(part.Id, p => p with { Result = result, Edits = AiJson.ReadEdits(answer.Text, copy.Folder) });
        return result is { Blocked: true } ? Fail(part, T($"{worker.Tool.DisplayName} báo chưa làm được phần này: {result.Summary}")) : Deliver(part, copy).State;
    }

    /// <summary>Các file lần làm dở đã đổi trong phạm vi của việc này. Rỗng khi bản sao vừa được tạo.</summary>
    private static List<string> StartedFiles(TeamPart part, PartWorkspace copy) => !copy.IsContinued ? []
        : [.. copy.Changes().Where(c => Owns(part, c.Path)).Select(c => c.Kind == ChangeKind.Deleted ? T($"{c.Path} (đã xóa)") : c.Path)];

    // ----- Phần tạo ảnh -----

    /// <summary>Mỗi ảnh một lượt gọi và được chép vào dự án ngay khi xong.</summary>
    private async Task<StepState> PaintAsync(TeamPart part, PartWorkspace copy, CancellationToken cancel)
    {
        var caller = Caller(part, copy.Folder, StepKind.Part, cancel);
        var missing = new List<string>();
        var state = StepState.Done;
        // Ảnh người dùng đã xóa thì coi như chưa có.
        Update(part.Id, p => p with { ImagesDone = [.. p.ImagesDone.Where(f => ImageFiles.Exists(_work.Base.Folder, f))] });
        foreach (var asset in _run.Plan.Contract.Assets.Where(a => a.Provider == part.Id && !_run.Part(part.Id).ImagesDone.Contains(a.Path, StringComparer.OrdinalIgnoreCase)))
        {
            var (problem, failed) = await PaintOneAsync(caller, StepKind.Part, part, asset, copy, "");
            if (failed is not null) return Fail(part, Explain(part, failed));
            if (problem is not null)
            {
                missing.Add(problem);
                continue;
            }
            state = Deliver(part, copy).State;
            Update(part.Id, p => p with { ImagesDone = [.. p.ImagesDone, asset.Path] });
        }
        if (missing.Count == 0) return state;
        var failure = Fail(part, T("Chưa tạo được ảnh. ") + string.Join(" ", missing));
        return state == StepState.Deciding ? state : failure;
    }

    /// <summary>Vẽ một ảnh vào bản sao riêng. Trả về lý do nếu không có ảnh dùng được, hoặc lượt gọi bị lỗi.</summary>
    /// <param name="note">Điều cần sửa so với ảnh cũ, rỗng khi vẽ lần đầu.</param>
    private async Task<(string? Problem, AiAnswer? Failed)> PaintOneAsync(AiCaller caller, StepKind step, TeamPart part, ContractAsset asset, PartWorkspace copy, string note)
    {
        _callbacks.PartCurrent(step, part.Id, T($"Đang tạo {asset.Path}"));
        var about = string.Join(". ", new[] { asset.Detail }.Concat(part.Tasks).Append(note).OfType<string>().Where(t => t.Length > 0).Select(t => t.TrimEnd('.')));
        var image = new PlannedImage(asset.Path, asset.Width, asset.Height, asset.Transparent, about);
        var (ready, problem, failed) = await ImageMaker.MakeAsync(caller, step, _workers[part.Id], image, new Plan { Summary = _run.Plan.Summary }, _paths.ImageWork);
        if (ready is not null) ImageFiles.Write(copy.Folder, asset.Path, ready.Bytes);
        if (failed is null) _callbacks.PartDetail(part.Id, problem ?? ImageMaker.Saved(asset.Path, ready!));
        return (problem, failed);
    }

    // ----- Chép về dự án -----

    /// <summary>Chép các file thuộc phần này. Gọi lại nhiều lần vẫn an toàn.</summary>
    private (StepState State, List<string> Files) Deliver(TeamPart part, PartWorkspace copy)
    {
        List<string> applied = [];
        List<FileChange> conflicts = [], outside = [];
        try
        {
            foreach (var change in copy.Changes())
            {
                if (!Owns(part, change.Path)) outside.Add(change);
                else if (_writer.Apply(copy.Folder, change, copy.StartHash(change.Path), By(part), force: false)) applied.Add(change.Path);
                else conflicts.Add(change);
            }
        }
        finally
        {
            Update(part.Id, p => p with { Files = [.. p.Files.Union(applied, StringComparer.OrdinalIgnoreCase)], Conflicts = conflicts, OutOfScope = [.. outside.UnionBy(p.OutOfScope, c => c.Path)] });
        }
        foreach (var change in outside.Take(20)) _callbacks.PartDetail(part.Id, T($"Không chép {change.Path} vì nằm ngoài phạm vi của phần này"));
        return (conflicts.Count > 0 ? StepState.Deciding : StepState.Done, applied);
    }

    private StepState DecideNow(TeamPart part, string path, bool useAi)
    {
        var progress = _run.Part(part.Id);
        if (progress.Conflicts.FirstOrDefault(c => c.Path == path) is not { } change) return progress.State;
        var folder = CopyFolder(part);
        try
        {
            if (useAi)
            {
                if (change.Kind != ChangeKind.Deleted && !File.Exists(Path.Combine(folder, change.Path)))
                {
                    Update(part.Id, p => p with { Conflicts = [] });
                    return Fail(part, T($"Bản {change.Path} của AI không còn. Hãy {Retry}."));
                }
                _writer.Apply(folder, change, null, By(part), force: true);
            }
            _callbacks.PartDetail(part.Id, useAi ? T($"Dùng bản của AI cho {path}, bản của bạn ở trong Thùng rác") : T($"Giữ bản của bạn cho {path}"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ToolException)
        {
            _callbacks.PartDetail(part.Id, T($"Chưa chép được {path}: {e.Message}"));
            return progress.State; // vẫn chờ người dùng, để chọn lại được
        }
        Update(part.Id, p => p with
        {
            Conflicts = [.. p.Conflicts.Where(c => c.Path != path)],
            Files = useAi ? [.. p.Files.Union([path], StringComparer.OrdinalIgnoreCase)] : p.Files
        });
        progress = _run.Part(part.Id);
        if (progress.Conflicts.Count > 0 || progress.State != StepState.Deciding) return progress.State;
        if (progress.Problem is not null) return StepState.Failed;
        PartWorkspace.Delete(folder);
        return StepState.Done;
    }

    public void Dispose() => _writer.Dispose();
}
