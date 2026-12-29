using System.Collections.Concurrent;
using System.IO;
using System.Windows.Input;
using AITeam.Models;
using AITeam.Services;

namespace AITeam.ViewModels;

/// <summary>Gửi yêu cầu cho AI, duyệt kế hoạch, theo dõi, dừng và chạy lại. Mỗi lúc chỉ có một việc trong toàn ứng dụng.</summary>
public sealed partial class RunController(MainViewModel main, AppPaths paths, ProjectStore store, ModelCatalog catalog, IDialogs dialogs,
    Action<IReadOnlyList<string>> recycle) : ObservableObject
{
    private static readonly TimeSpan MockLimit = TimeSpan.FromSeconds(15);
    private const long MaxAttachment = 25 * 1024 * 1024;

    private readonly SnapshotService _snapshots = new(paths, recycle);
    private Pipeline? _pipeline;
    private CancellationTokenSource? _cancel;
    private ConversationViewModel? _running;
    private bool _undoing;

    private Pipeline Pipeline => _pipeline ??= new Pipeline(paths, store, _snapshots);

    /// <summary>Cuộc trò chuyện đang chạy, hoặc null.</summary>
    public ConversationViewModel? Running
    {
        get => _running;
        private set
        {
            if (_running is { } old) old.IsRunning = false;
            _running = value;
            if (value is not null) value.IsRunning = true;
            Refresh();
        }
    }

    /// <summary>Còn chuỗi việc nối nhau (chuyển hướng, hàng chờ). Giữa hai việc không được coi là rảnh, nếu không việc khác có thể chen vào chạy chồng lên.</summary>
    private bool _chaining;

    public bool IsBusy => Running is not null || _undoing || _chaining;

    public void Stop()
    {
        DropRedirect();
        _cancel?.Cancel();
    }

    // ----- Ba cách bắt đầu: gửi yêu cầu, duyệt kế hoạch, chạy lại bước hỏng -----

    public Task SendAsync(ConversationViewModel conversation)
    {
        if (conversation.Draft.Trim().Length == 0) return Task.CompletedTask;
        if (Running == conversation)
        {
            FollowUp(conversation);
            return Task.CompletedTask;
        }
        return GuardAsync(conversation, cancel => SendAsync(conversation, null, cancel));
    }

    /// <param name="queued">Yêu cầu lấy từ hàng chờ. Null thì lấy nội dung đang gõ.</param>
    private Task SendAsync(ConversationViewModel conversation, QueuedRequest? queued, CancellationToken cancel)
    {
        _starting = queued;
        return (queued?.Mode ?? conversation.Model.Mode) switch
        {
            RunMode.Fast => SendFastAsync(conversation, queued, cancel),
            RunMode.Team => SendTeamAsync(conversation, queued, cancel),
            _ => SendFullAsync(conversation, queued, cancel)
        };
    }

    private Task ApproveAsync(ConversationViewModel conversation, RunViewModel view) => GuardAsync(conversation, async cancel =>
    {
        if (view.Info is not { Status: RunStatus.Waiting, Job: { } job }) return;
        if (await PrepareAsync(conversation, job, cancel) is not { } ready) return;
        view.Resume();
        AttachAll(conversation);
        await WriteFullAsync(conversation, view, ready, cancel);
    });

    private Task ContinueAsync(ConversationViewModel conversation, RunViewModel old) => GuardAsync(conversation, cancel => ContinueAsync(conversation, old, false, cancel));

    /// <summary>Giữ các bước đã xong, chạy tiếp từ bước hỏng trong một khối mới có bản sao lưu riêng.</summary>
    /// <param name="isAutomatic">Tự làm tiếp khi có lại hạn mức: không hỏi lại những gì người dùng đã trả lời ở lần trước.</param>
    private async Task ContinueAsync(ConversationViewModel conversation, RunViewModel old, bool isAutomatic, CancellationToken cancel)
    {
        if (old.ContinueCommand is null) return;
        bool? withBackup = isAutomatic ? Record(conversation, old)?.HasBackup : null;
        if (old.Info.FastJob is { } fast)
        {
            await StartFastAsync(conversation, fast with { Resumes = true }, null, cancel, isContinued: true, isAutomatic, withBackup);
            return;
        }
        if (old.Info.Job is not { } job) return;
        if (old.Info.Team is { } team)
        {
            await RunTeamAsync(conversation, old, team.Continue(), null, cancel);
            return;
        }
        if (job.IsTeam)
        {
            if (await PrepareTeamAsync(conversation, job, conversation.Model.Choices.Lead, cancel, isAutomatic) is { } lead) await PlanTeamAsync(conversation, AddRun(conversation, job), lead, null, cancel);
            return;
        }
        if (job.Plan is null)
        {
            if (await PreparePlanAsync(conversation, job, cancel, isAutomatic) is { } setup) await PlanAsync(conversation, AddRun(conversation, setup.Job), setup, cancel);
            return;
        }
        job = job with { Resumes = old.Info.Steps.Any(s => s is { Kind: StepKind.Code or StepKind.Fix, State: StepState.Failed or StepState.Stopped }) };
        if (await PrepareAsync(conversation, job, cancel, isAutomatic, withBackup) is not { } ready) return;
        var done = old.Info.Steps.Where(s => s.State == StepState.Done && s.Kind != StepKind.Backup);
        await WriteFullAsync(conversation, AddRun(conversation, ready.Setup.Job, done), ready, cancel);
    }

    /// <summary>Chỉ cho một việc chạy. Xong bình thường thì chạy tiếp hàng chờ.</summary>
    private async Task GuardAsync(ConversationViewModel conversation, Func<CancellationToken, Task> work)
    {
        if (IsBusy)
        {
            await AskQueueAsync(conversation);
            return;
        }
        _chaining = true;
        try
        {
            var finished = await RunOneAsync(conversation, work);
            while (true)
            {
                if (_redirect is { } redirect)
                {
                    _redirect = null;
                    finished = await RunOneAsync(redirect.Conversation, cancel => RedirectAsync(redirect, cancel));
                    continue;
                }
                if (!finished) PauseQueue();
                if (NextQueued() is not { } next)
                {
                    UpdateQueue();
                    return;
                }
                finished = await RunOneAsync(next, cancel => SendAsync(next, next.Queued, cancel));
            }
        }
        catch
        {
            DropRedirect();
            PauseQueue();
            throw;
        }
        finally
        {
            _chaining = false;
            Refresh();
        }
    }

    /// <summary>Chạy một việc và luôn trả giao diện về trạng thái rảnh khi xong. Trả về false nếu bị dừng hoặc lỗi.</summary>
    private async Task<bool> RunOneAsync(ConversationViewModel conversation, Func<CancellationToken, Task> work)
    {
        var before = conversation.Messages.OfType<RunViewModel>().LastOrDefault();
        var statusBefore = before?.Info.Status;
        var refused = false;
        using var cancel = _cancel = new CancellationTokenSource();
        Running = conversation;
        UpdateQueue();
        try
        {
            await work(cancel.Token);
        }
        catch (OperationCanceledException) // dừng lúc đang chuẩn bị, chưa ghi gì vào dự án
        {
            foreach (var view in conversation.Messages.OfType<RunViewModel>().Where(v => v.IsRunning)) view.Finish(RunStatus.Stopped, T("Đã dừng trước khi ghi file."), null);
        }
        finally
        {
            refused = _starting is not null; // yêu cầu chờ chưa được nhận, ví dụ người dùng bấm Hủy ở một hộp thoại
            _starting = null;
            _cancel = null;
            _resumed = false;
            Running = null;
            AttachAll(conversation);
            ShowLatestFiles(conversation);
            conversation.IsDirty = true;
            main.SaveDrafts();
        }
        if (cancel.IsCancellationRequested || refused) return false;
        var last = conversation.Messages.OfType<RunViewModel>().LastOrDefault();
        var nothingRan = last == before && last?.Info.Status == statusBefore; // người dùng bấm Hủy ở một hộp thoại
        if (!nothingRan && last!.Info.Team is { } team && !(team.IsAllDone && team.IsFinished)) return false; // chưa ghép và rà soát xong thì dự án đang dở dang
        return nothingRan || last!.Info.Status is RunStatus.Done or RunStatus.Incomplete or RunStatus.Waiting;
    }

    /// <summary>Hỏi khi đang chuẩn bị chạy. Người dùng có thể đang xem cuộc khác, nên phải nói rõ là cuộc nào.</summary>
    private int Ask(string title, string message, params string[] buttons)
    {
        if (Running is not { } running || running == main.Current) return dialogs.Ask(title, message, buttons);
        dialogs.NotifyFinished();
        return dialogs.Ask(title, T($"Yêu cầu đến lượt ở \"{running.Title}\":\n\n{message}"), buttons);
    }

    // ----- Chế độ Nhanh -----

    private Task SendFastAsync(ConversationViewModel conversation, QueuedRequest? queued, CancellationToken cancel) =>
        StartFastAsync(conversation, NewJob(conversation, queued), queued, cancel);

    /// <param name="isContinued">Làm tiếp yêu cầu cũ, nên không thêm tin nhắn mới của người dùng.</param>
    /// <param name="withBackup">Lựa chọn sao lưu của lần trước. Null thì hỏi khi thư mục lớn.</param>
    private async Task StartFastAsync(ConversationViewModel conversation, RunJob job, QueuedRequest? queued, CancellationToken cancel,
        bool isContinued = false, bool isAutomatic = false, bool? withBackup = null)
    {
        if (CodeWorker(conversation, job) is not { } code) return;
        if (!isAutomatic && !AskQuota([code])) return;
        if (await CheckFolderAsync(conversation, askBackup: true, cancel, withBackup) is not { } folder) return;
        cancel.ThrowIfCancellationRequested();

        var setup = Setup(conversation, job, code);
        if (!isContinued) TakeRequest(conversation, job, queued);
        var view = AddRun(conversation, null);
        view.Info.FastJob = job;
        view.Step(StepKind.Backup, 0, "S-AITeamwork").State = StepState.Running;
        view.Step(StepKind.Code, 0, Describe(code));
        var backup = NewBackup(conversation, view, job, folder);
        var outcome = await FollowAsync(conversation, view, setup, backup.Record, callbacks => Pipeline.RunFastAsync(setup, backup, callbacks, cancel));
        await ShowOutcomeAsync(conversation, view, setup, backup, outcome);
    }

    // ----- Chế độ Đầy đủ -----

    private async Task SendFullAsync(ConversationViewModel conversation, QueuedRequest? queued, CancellationToken cancel)
    {
        var job = NewJob(conversation, queued);
        if (await PreparePlanAsync(conversation, job, cancel) is not { } setup) return;
        TakeRequest(conversation, job, queued);
        await PlanAsync(conversation, AddRun(conversation, setup.Job), setup, cancel);
    }

    /// <summary>Kiểm tra trước khi lập kế hoạch. Trả về null nếu không chạy.</summary>
    private async Task<RunSetup?> PreparePlanAsync(ConversationViewModel conversation, RunJob job, CancellationToken cancel, bool isAutomatic = false)
    {
        if (CodeWorker(conversation, job) is not { } code) return null;
        // Báo sớm nếu chưa rà soát được, thay vì để đến khi viết code xong.
        if (!TryOptional(conversation, TaskRole.Review, out var review, isAutomatic && job.SkipReview)) return null;
        if (!isAutomatic && !AskQuota([code])) return null;
        if (await CheckFolderAsync(conversation, askBackup: false, cancel) is null) return null;
        cancel.ThrowIfCancellationRequested();
        return Setup(conversation, job with { SkipReview = review is null }, code);
    }

    private async Task PlanAsync(ConversationViewModel conversation, RunViewModel view, RunSetup setup, CancellationToken cancel)
    {
        view.Step(StepKind.Plan, 0, Describe(setup.Code)).State = StepState.Running;
        view.SetCurrent(StepKind.Plan, T("Đang khởi động"));
        Plan? plan = null;
        AiAnswer? answer = null;
        try { (plan, answer) = await FollowAsync(conversation, view, setup, null, callbacks => Pipeline.PlanAsync(setup, callbacks, cancel)); }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        RefreshQuota(setup.Code);

        if (plan is null)
        {
            if (answer?.Result.Detail is { } detail) view.AddDetail(T("Lời báo của công cụ"), detail);
            view.Info.Quotas = [.. new[] { answer?.Quota }.OfType<QuotaStop>()];
            view.Finish(answer is null ? RunStatus.Stopped : RunStatus.Failed, T("Chưa có kế hoạch nên chưa thay đổi file nào."), null);
            if (answer?.Problem is { } problem) conversation.Add(new ChatMessage { Kind = MessageKind.Error, Text = problem });
            TellFinished(conversation, view);
            return;
        }

        view.Steps[^1].State = StepState.Done;
        var job = setup.Job with { Plan = plan };
        view.Info.Job = job;
        conversation.Add(new ChatMessage { Kind = MessageKind.Plan, Plan = plan }, before: view);
        if (main.Settings.AutoRunPlan && await PrepareAsync(conversation, job, cancel) is { } ready)
        {
            await WriteFullAsync(conversation, view, ready, cancel);
            return;
        }
        view.Finish(RunStatus.Waiting, "", null);
        TellFinished(conversation, view);
    }

    private sealed record Ready(RunSetup Setup, FolderState State, bool WithBackup);

    /// <summary>Kiểm tra trước khi ghi file. Dùng công cụ đang chọn lúc này, nên người dùng đổi được trước khi chạy lại.</summary>
    private async Task<Ready?> PrepareAsync(ConversationViewModel conversation, RunJob job, CancellationToken cancel, bool isAutomatic = false, bool? withBackup = null)
    {
        if (CodeWorker(conversation, job) is not { } code) return null;
        AiWorker? image = null;
        if (job.Plan!.Images.Count > job.ImagesDone.Count && !TryOptional(conversation, TaskRole.Image, out image, isAutomatic && job.SkipImages)) return null;
        if (!TryOptional(conversation, TaskRole.Review, out var review, isAutomatic && job.SkipReview)) return null;
        if (!isAutomatic && !AskQuota([code, image, review])) return null;
        if (await CheckFolderAsync(conversation, askBackup: true, cancel, withBackup) is not { } folder) return null;
        cancel.ThrowIfCancellationRequested();

        job = job with { SkipImages = image is null && job.Plan.Images.Count > job.ImagesDone.Count, SkipReview = review is null };
        // Đã hết số vòng mà vẫn còn lỗi, nghĩa là người dùng bấm sửa tiếp: cho thêm vòng mới.
        var limit = main.Settings.FixRounds;
        if (job.Review?.Blocking().Any() == true && job.FixRounds >= limit) limit = job.FixRounds + Math.Max(1, limit);
        return new Ready(Setup(conversation, job, code) with { Image = image, Review = review, FixLimit = limit }, folder.State, folder.Backup);
    }

    private async Task WriteFullAsync(ConversationViewModel conversation, RunViewModel view, Ready ready, CancellationToken cancel)
    {
        var setup = ready.Setup;
        var backup = NewBackup(conversation, view, setup.Job, (ready.State, ready.WithBackup));
        var job = setup.Job with { Runs = [.. setup.Job.Runs, backup.Record.Id] };
        setup = setup with { Job = job };
        view.Info.Job = job;

        view.Step(StepKind.Backup, 0, "S-AITeamwork").State = StepState.Running;
        if (job.NeedsCode()) view.Step(StepKind.Code, 0, Describe(setup.Code));
        if (setup.Image is not null && job.MissingImages().Count > 0) view.Step(StepKind.Images, 0, Describe(setup.Image));
        if (setup.Review is not null && job.Review is null) view.Step(StepKind.Review, job.FixRounds, Describe(setup.Review));
        _ = view.LoadThumbsAsync(setup.Folder); // hiện sẵn các ô trống
        var outcome = await FollowAsync(conversation, view, setup, backup.Record, callbacks => Pipeline.RunFullAsync(setup, backup, callbacks, cancel));
        view.Info.Job = view.Info.Job! with { Files = [.. job.Files.Union(outcome.Changes.Select(c => c.Path), StringComparer.OrdinalIgnoreCase)] };
        await ShowOutcomeAsync(conversation, view, setup, backup, outcome);
    }

    // ----- Chuẩn bị -----

    private RunJob NewJob(ConversationViewModel conversation, QueuedRequest? queued) => new()
    {
        Request = queued?.Text ?? conversation.Draft.Trim(),
        Attachments = [.. queued?.Attachments ?? conversation.Attachments.Select(a => a.Path)],
        Reverted = conversation.Model.FilesReverted,
        WantsIdeas = main.Settings.SuggestNext
    };

    private RunSetup Setup(ConversationViewModel conversation, RunJob job, AiWorker code) => new()
    {
        Project = conversation.Project.Model,
        Job = job,
        Code = code,
        Access = conversation.Project.Access,
        SessionId = conversation.Model.Sessions.GetValueOrDefault(code.Tool.Id),
        Summary = PromptTemplates.Summarize(conversation.Model.Messages),
        Limit = main.IsMock ? MockLimit : TimeSpan.FromMinutes(main.Settings.StepTimeoutMinutes)
    };

    private static void SetFirstTitle(ConversationViewModel conversation, string request)
    {
        if (conversation.Messages.Count == 0 && Conversation.IsDefaultTitle(conversation.Title)) conversation.Title = ProjectStore.MakeTitle(request.Trim());
    }

    /// <summary>Từ đây chắc chắn chạy: chuyển yêu cầu thành tin nhắn và bỏ nó khỏi ô nhập hoặc hàng chờ.</summary>
    private void TakeRequest(ConversationViewModel conversation, RunJob job, QueuedRequest? queued)
    {
        SetFirstTitle(conversation, job.Request);
        foreach (var waiting in conversation.Messages.OfType<RunViewModel>().Where(v => v.Info.Status == RunStatus.Waiting))
            waiting.Abandon(T("Kế hoạch này đã bỏ vì có yêu cầu mới."));
        conversation.Add(new ChatMessage { Kind = MessageKind.User, Text = queued?.Text ?? job.Request, Attachments = [.. queued?.Attachments ?? job.Attachments] });
        conversation.ShowIdeas([]);
        _starting = null;
        if (queued is not null)
        {
            if (conversation.Queued == queued) conversation.Queued = null;
        }
        else
        {
            conversation.Draft = "";
            conversation.Attachments.Clear();
        }
        main.MoveToTop(conversation);
    }

    private RunViewModel AddRun(ConversationViewModel conversation, RunJob? job, IEnumerable<RunStep>? done = null)
    {
        var info = new RunInfo { RunId = Guid.NewGuid(), Job = job, Steps = [.. done ?? []] };
        var view = (RunViewModel)conversation.Add(new ChatMessage { Kind = MessageKind.Run, Run = info });
        AttachAll(conversation);
        conversation.ShowFiles([]);
        main.SaveDrafts();
        return view;
    }

    private static RunBackup NewBackup(ConversationViewModel conversation, RunViewModel view, RunJob job, (FolderState State, bool Backup) folder) =>
        new(new RunRecord { Id = view.Info.RunId, ConversationId = conversation.Model.Id, Title = ProjectStore.MakeTitle(job.Request) }, folder.State, folder.Backup);

    private ToolCardViewModel? Card(ToolChoice choice) => main.Tools.FirstOrDefault(t => t.Tool.Id == choice.ToolId);

    private AiWorker? Worker(ToolChoice choice) => Card(choice) is { } card ? new AiWorker(card.Tool, choice, catalog.Find(choice)) : null;

    private AiWorker? CodeWorker(ConversationViewModel conversation, RunJob job) => RequiredWorker(conversation.Model.Choices.Code, job);

    /// <summary>Công cụ viết code hoặc trưởng nhóm là bắt buộc. Trả về null nếu chưa dùng được.</summary>
    private AiWorker? RequiredWorker(ToolChoice choice, RunJob job)
    {
        if (Worker(choice) is not { } worker) return null;
        if (ToolProblem(Card(worker.Choice)!) is { } problem)
        {
            Ask(T("Chưa chạy được"), problem, T("Đã hiểu"));
            return null;
        }
        if (job.Attachments.FirstOrDefault(f => !File.Exists(f) || !worker.Tool.CanReadAttachment(f)) is not { } unreadable) return worker;
        Ask(T("File đính kèm"), T($"{worker.Tool.DisplayName} không đọc được {Path.GetFileName(unreadable)}. Hãy bỏ file này hoặc chọn công cụ khác."), T("Đã hiểu"));
        return null;
    }

    /// <summary>Tạo ảnh và rà soát bỏ qua được. Trả về false nếu người dùng hủy; worker là null nếu chọn bỏ qua.</summary>
    /// <param name="isSkipped">Lần trước người dùng đã chọn bỏ qua việc này, nên không hỏi lại.</param>
    private bool TryOptional(ConversationViewModel conversation, TaskRole role, out AiWorker? worker, bool isSkipped = false)
    {
        worker = null;
        if (isSkipped) return true;
        worker = Worker(conversation.Model.Choices.Get(role));
        var problem = worker is null ? T("Chưa chọn công cụ cho việc này.") : ToolProblem(Card(worker.Choice)!);
        if (problem is null) return true;
        worker = null;
        return role == TaskRole.Image
            ? Ask(T("Chưa tạo ảnh được"), T($"Kế hoạch có ảnh cần tạo. {problem}"), T("Chạy không tạo ảnh"), T("Hủy")) == 0
            : Ask(T("Chưa rà soát được"), T($"Chế độ Đầy đủ có bước rà soát. {problem}"), T("Chạy không rà soát"), T("Hủy")) == 0;
    }

    private static string? ToolProblem(ToolCardViewModel card) => card.State switch
    {
        CardState.LoggedIn => null,
        CardState.NotInstalled => T($"{card.Name} chưa cài trên máy này. Bấm Hướng dẫn cài đặt ở cột trái, hoặc chọn công cụ khác."),
        CardState.Checking => T($"Đang kiểm tra {card.Name}. Hãy đợi vài giây rồi thử lại."),
        CardState.Installing => T($"{card.Name} đang được cài hoặc cập nhật. Hãy chờ xong rồi thử lại."),
        CardState.Problem => $"{card.Name}: {card.StatusText}",
        _ => T($"{card.Name} chưa đăng nhập. Bấm Đăng nhập ở cột trái để tiếp tục trên trình duyệt.")
    };

    private bool AskQuota(IEnumerable<AiWorker?> workers)
    {
        var low = workers.OfType<AiWorker>().Select(w => Card(w.Choice)!).Distinct().Where(c => c.IsQuotaLow).ToList();
        return low.Count == 0 || Ask(T("Sắp hết hạn mức"),
            T($"{string.Join(", ", low.Select(c => $"{c.Name} ({c.QuotaLines.First(l => l.IsLow).Text})"))}. AI có thể dừng giữa chừng."), T("Vẫn chạy"), T("Hủy")) == 0;
    }

    /// <summary>Đọc thư mục, cảnh báo file nhạy cảm và hỏi khi thư mục quá lớn. Trả về null nếu không chạy.</summary>
    /// <param name="withBackup">Đã biết có sao lưu hay không từ lần trước. Null thì hỏi khi thư mục lớn.</param>
    private async Task<(FolderState State, bool Backup)?> CheckFolderAsync(ConversationViewModel conversation, bool askBackup, CancellationToken cancel, bool? withBackup = null)
    {
        var project = conversation.Project.Model;
        FolderState state;
        try
        {
            if (await Task.Run(() => ProjectFolder.CheckFolder(project.Folder), cancel) is { } problem) throw new IOException(problem);
            state = await Task.Run(() => FolderScanner.Scan(project.Folder, cancel), cancel);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            conversation.Project.CheckFolder();
            Ask(T("Không đọc được thư mục dự án"), T($"{e.Message}\n\nChưa chạy AI vì không sao lưu được."), T("Đã hiểu"));
            return null;
        }
        if (!AskSecrets(project, state)) return null;
        if (!askBackup || state.TotalSize <= SnapshotService.AskAboveBytes) return (state, true);
        if (withBackup is { } decided) return (state, decided);
        return Ask(T("Thư mục lớn"),
            T($"Thư mục dự án có {state.TotalSize / 1024 / 1024:N0} MB. Sao lưu sẽ tốn thêm chừng đó dung lượng và mất thời gian.\n\nNếu không sao lưu, lần chạy này không hoàn tác được."),
            T("Sao lưu rồi chạy"), T("Chạy không sao lưu"), T("Hủy")) switch
        {
            0 => (state, true),
            1 => (state, false),
            _ => null
        };
    }

    private bool AskSecrets(Project project, FolderState state)
    {
        var secrets = FolderScanner.FindSecrets(state).Except(project.AcceptedSecrets, StringComparer.OrdinalIgnoreCase).ToList();
        if (secrets.Count == 0) return true;
        var answer = Ask(T("Thư mục có file nhạy cảm"),
            T("Các file sau có thể chứa mật khẩu hoặc khóa riêng. AI có thể đọc và gửi nội dung về máy chủ của hãng:\n\n")
            + string.Join("\n", secrets.Select(s => "• " + s)) + T("\n\nNên chuyển chúng ra khỏi thư mục trước khi chạy."), T("Vẫn chạy"), T("Hủy"));
        if (answer != 0) return false;
        project.AcceptedSecrets.AddRange(secrets);
        main.SaveProjects();
        return true;
    }

    private string Describe(AiWorker worker)
    {
        var choice = worker.Choice;
        var model = catalog.For(choice.ToolId).FirstOrDefault(m => m.Id == choice.Model)?.Name ?? choice.Model;
        return worker.Tool.DisplayName + (model is null ? "" : $" / {model}") + $" · {EffortLevels.DisplayName(choice.Effort)}";
    }

    // ----- Theo dõi -----

    /// <summary>Chạy một việc nền và đưa sự kiện của nó lên giao diện cho đến khi xong.</summary>
    private async Task<TResult> FollowAsync<TResult>(ConversationViewModel conversation, RunViewModel view, RunSetup setup, RunRecord? record, Func<RunCallbacks, Task<TResult>> start)
    {
        var queue = new ConcurrentQueue<Action>();
        AnswerViewModel? answer = null;
        var text = "";

        void Receive(StepKind step, AiEvent item)
        {
            // Kế hoạch và rà soát trả về JSON, được hiện thành khối riêng. Chỉ bước viết code và sửa lỗi mới nói với người dùng.
            var talks = step is StepKind.Code or StepKind.Fix;
            switch (item)
            {
                case SessionStarted session when talks || step == StepKind.Plan:
                    conversation.Model.Sessions[setup.Code.Tool.Id] = session.SessionId;
                    break;
                case AnswerStarted when talks:
                    FlushAnswer();
                    text = "";
                    answer = null; // chỉ tạo tin nhắn khi có chữ
                    view.SetCurrent(step, T("Đang trả lời"));
                    break;
                case AnswerStarted when step != StepKind.Images:
                    view.SetCurrent(step, step == StepKind.Plan && setup.Job.IsTeam ? T("Đang viết bảng phân công") : step == StepKind.Plan ? T("Đang viết kế hoạch") : T("Đang viết kết quả rà soát"));
                    break;
                case AnswerText part when talks:
                    text += part.Text;
                    break;
                case Activity activity:
                    view.Receive(step, activity);
                    break;
            }
            conversation.IsDirty = true;
        }

        void FlushAnswer()
        {
            var (shown, ideas) = NextIdeas.Split(text);
            if (ideas.Count > 0) view.Ideas = ideas;
            if (string.IsNullOrWhiteSpace(shown) || answer?.Text == shown) return;
            answer ??= (AnswerViewModel)conversation.Add(new ChatMessage { Kind = MessageKind.Assistant }, before: view);
            answer.Text = shown;
        }

        void ShowStep(StepKind kind, int round, StepState state, string? progress)
        {
            if (kind == StepKind.Backup && record is not null) conversation.Project.Runs.Add(record);
            var worker = kind switch { StepKind.Images => setup.Image, StepKind.Review => setup.Review, _ => setup.Code };
            var step = view.Step(kind, round, worker is null ? "" : Describe(worker));
            if (step.State != state) step.State = state;
            if (progress is not null) step.Progress = progress;
            if (state == StepState.Running && step.Current.Length == 0) step.Current = T("Đang khởi động");
            if (kind != StepKind.Backup && worker is not null && state is StepState.Done or StepState.Failed) RefreshQuota(worker!);
            conversation.IsDirty = true;
        }

        var callbacks = new RunCallbacks
        {
            Step = (kind, round, state, progress) => queue.Enqueue(() => ShowStep(kind, round, state, progress)),
            Event = (step, item) => queue.Enqueue(() => Receive(step, item)),
            Calling = worker => queue.Enqueue(() => CountCall(view, worker)),
            Current = (step, line) => queue.Enqueue(() => view.SetCurrent(step, line)),
            Detail = (step, line) => queue.Enqueue(() => view.AddDetail(line, null, step)),
            PartEvent = (step, part, item) => queue.Enqueue(() => ReceivePart(conversation, view, step, part, item)),
            PartCurrent = (step, part, line) => queue.Enqueue(() => view.SetCurrent(step, line, part)),
            TeamFix = (part, round, state) => queue.Enqueue(() => ShowFix(conversation, view, part, round, state)),
            PartDetail = (part, line) => queue.Enqueue(() => view.AddDetail(line, null, StepKind.Part, part)),
            TeamChanged = run => queue.Enqueue(() => ShowTeam(conversation, view, run)),
            FilesChanged = changes => queue.Enqueue(() => conversation.ShowFiles(changes)),
            JobChanged = job => queue.Enqueue(() =>
            {
                view.Info.Job = job;
                conversation.IsDirty = true;
                _ = view.LoadThumbsAsync(setup.Folder);
            }),
            Reviewed = review => queue.Enqueue(() =>
            {
                var errors = review.Blocking().Count();
                if (view.Steps.LastOrDefault(s => s.Kind == StepKind.Review) is { } step) step.Progress = errors == 0 ? T("không có lỗi") : T($"tìm thấy {errors} lỗi");
                FlushAnswer(); // câu trả lời của bước trước phải nằm trên kết quả rà soát
                conversation.Add(new ChatMessage { Kind = MessageKind.Review, Review = review }, before: view);
            })
        };

        view.Ideas = [];
        var running = start(callbacks);
        try
        {
            while (true)
            {
                // Sự kiện đến từ luồng nền. Gom lại mỗi 0,1 giây để giao diện không bị vẽ lại quá nhiều.
                var done = running.IsCompleted;
                while (queue.TryDequeue(out var action)) action();
                FlushAnswer();
                view.Tick();
                if (done) break;
                await Task.WhenAny(running, Task.Delay(100, CancellationToken.None));
            }
            _ = MeasureAsync(conversation, view);
            return await running;
        }
        catch (Exception e) when (!running.IsCanceled)
        {
            // Không được để AI chạy tiếp khi ứng dụng đã thôi theo dõi nó.
            Stop();
            await running.ContinueWith(_ => { }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            view.Finish(RunStatus.Failed, T("Có lỗi ngoài dự kiến."), null);
            conversation.Add(new ChatMessage { Kind = MessageKind.Error, Text = T($"Có lỗi ngoài dự kiến: {e.Message}") });
            throw; // App ghi nhật ký và hiện lỗi
        }
    }

    private async Task ShowOutcomeAsync(ConversationViewModel conversation, RunViewModel view, RunSetup setup, RunBackup backup, RunOutcome outcome)
    {
        if (outcome.Detail is not null) view.AddDetail(T("Lời báo của công cụ"), outcome.Detail);
        var folder = setup.Folder;
        var job = view.Info.Job;
        var product = job?.Plan?.Entry is { } entry && File.Exists(Path.Combine(folder, entry)) ? entry
            : outcome.Changes.Count == 0 ? null
            : await Task.Run(() => ProductFinder.Find(folder, outcome.Changes));
        product ??= Product(conversation) is { } last && File.Exists(Path.Combine(folder, last)) ? last : null; // lần sửa tiếp thì file chính vẫn như cũ

        var summary = ActivityMapper.Count(outcome.Changes) + ".";
        if (!backup.WithContent) summary += T(" Lần chạy này không có bản sao lưu nên không hoàn tác được.");
        if (job is not null) summary += Remaining(job);
        view.Info.Quotas = outcome.Quotas;
        view.Finish(outcome.Status, summary, product);
        if (outcome.Problem is not null) conversation.Add(new ChatMessage { Kind = MessageKind.Error, Text = outcome.Problem });
        if (outcome.Status is RunStatus.Done or RunStatus.Incomplete)
        {
            conversation.Model.FilesReverted = false;
            conversation.ShowIdeas(view.Ideas);
            ShowSlowStep(view, step => (step.Kind switch { StepKind.Images => setup.Image, StepKind.Review => setup.Review, _ => setup.Code })?.Choice);
        }

        TellFinished(conversation, view);
        if (outcome.Status == RunStatus.Failed)
            foreach (var worker in new[] { setup.Code, setup.Image, setup.Review }.OfType<AiWorker>()) _ = Card(worker.Choice)!.RefreshAsync();
    }

    /// <summary>Kết quả rà soát và những phần còn thiếu, để không báo là xong trọn vẹn khi chưa phải.</summary>
    private static string Remaining(RunJob job)
    {
        var text = job.SkipReview ? T(" Không rà soát.")
            : job.Review is not { } review ? ""
            : review.Blocking().Count() is var count and > 0 ? T($" Rà soát còn {count} lỗi chưa sửa.")
            : T(" Rà soát đạt.");
        if (job.SkipImages) return text + T(" Không tạo ảnh.");
        var missing = job.MissingImages();
        return missing.Count == 0 ? text : T($"{text} Còn thiếu ảnh: {string.Join(", ", missing.Select(i => i.File))}.");
    }

    private void RefreshQuota(AiWorker worker) => _ = Card(worker.Choice)?.RefreshQuotaAsync();

    // ----- Lịch sử -----

    /// <summary>Đọc các lần chạy của dự án và xử lý lần chạy dở khi ứng dụng bị tắt đột ngột.</summary>
    public Task<List<RunRecord>> LoadRunsAsync(Project project) => Task.Run(() =>
    {
        var runs = store.LoadRuns(project.Id);
        Pipeline.Recover(project, runs);
        return runs;
    });

    /// <summary>Gắn nút và danh sách file cho các khối tiến độ của một cuộc vừa được đọc từ ổ đĩa.</summary>
    public void Restore(ConversationViewModel conversation)
    {
        foreach (var view in conversation.Messages.OfType<RunViewModel>())
        {
            if (view.IsRunning)
            {
                var changes = Record(conversation, view)?.Changes ?? [];
                view.Finish(RunStatus.Stopped, T($"Ứng dụng đã tắt khi đang chạy. {ActivityMapper.Count(changes)}."), null, interrupted: true);
                conversation.IsDirty = true;
            }
        }
        AttachAll(conversation);
        ShowLatestFiles(conversation);
    }

    /// <summary>Gắn lại nút cho mọi khối. Chỉ khối cuối cùng mới duyệt hoặc chạy lại được.</summary>
    private void AttachAll(ConversationViewModel conversation)
    {
        var views = conversation.Messages.OfType<RunViewModel>().ToList();
        foreach (var view in views) Attach(conversation, view);

        var last = views.LastOrDefault();
        var undone = conversation.Project.Runs.Where(r => r.Undone).Select(r => r.Id).ToHashSet();
        foreach (var view in views)
        {
            // Đã hoàn tác thì các bước "đã xong" không còn trong thư mục, nên không chạy tiếp từ đó được.
            var canContinue = view == last && view.Info.Status is RunStatus.Failed or RunStatus.Stopped or RunStatus.Incomplete
                && !undone.Contains(view.Info.RunId)
                && (view.Info.Job is { } job ? !job.Runs.Any(undone.Contains) : view.Info is { FastJob: not null, Quotas.Count: > 0 })
                && (view.Info.Team is not { } team || team.Continue().CanContinue);
            AttachParts(conversation, view, isLast: view == last, isUndone: undone.Contains(view.Info.RunId));
            if (view.Info.Team is null) AttachWait(conversation, view, canContinue);
            view.ContinueCommand = !canContinue ? null : new RelayCommand(() => ContinueAsync(conversation, view), () => !IsBusy && !conversation.Project.IsMissing);
        }

        foreach (var plan in conversation.Messages.OfType<PlanViewModel>())
        {
            var run = conversation.Messages.Skip(conversation.Messages.IndexOf(plan)).OfType<RunViewModel>().FirstOrDefault();
            var waiting = run is { Info.Status: RunStatus.Waiting } && run == last;
            plan.ApproveCommand = !waiting ? null : new RelayCommand(() => ApproveAsync(conversation, run!), () => !IsBusy && !conversation.Project.IsMissing);
            plan.EditCommand = !waiting ? null : new RelayCommand(() => EditRequest(conversation, run!), () => !IsBusy);
        }
        AttachTeams(conversation, last);
        AttachReviews(conversation, last, isUndone: last is not null && undone.Contains(last.Info.RunId));
    }

    /// <summary>Bỏ kế hoạch và đưa yêu cầu về ô nhập, đặt trước phần người dùng đang gõ dở.</summary>
    private void EditRequest(ConversationViewModel conversation, RunViewModel view)
    {
        var job = view.Info.Job!;
        view.Abandon(T("Kế hoạch này đã bỏ để sửa yêu cầu."));
        AttachAll(conversation);
        ReturnToDraft(conversation, job.Request, job.Attachments);
        PauseFollowUp(conversation);
    }

    private void ReturnToDraft(ConversationViewModel conversation, string request, IEnumerable<string> attachments)
    {
        conversation.Draft = conversation.Draft.Length == 0 ? request : $"{request}\n{conversation.Draft}";
        foreach (var file in attachments.Where(File.Exists)) conversation.AddAttachment(file);
        conversation.RefreshAge();
        main.RequestFocus();
    }

    private static RunRecord? Record(ConversationViewModel conversation, RunViewModel view) =>
        conversation.Project.Runs.Find(r => r.Id == view.Info.RunId);

    private void Attach(ConversationViewModel conversation, RunViewModel view)
    {
        view.OpenProductCommand = new RelayCommand(() => OpenFile(conversation.Project.Folder, view.Info.Product!));
        view.ReuseCommand = new RelayCommand(() =>
        {
            var index = conversation.Messages.IndexOf(view);
            if (conversation.Messages.Take(index).LastOrDefault(m => m.Kind == MessageKind.User) is not { } request) return;
            conversation.Draft = request.Text;
            foreach (var file in request.Model.Attachments.Where(File.Exists)) conversation.AddAttachment(file);
            main.RequestFocus();
        }, () => conversation.Draft.Length == 0);
        if (Record(conversation, view) is not { } record) return;
        view.IsUndone = record.Undone;
        _ = view.LoadThumbsAsync(conversation.Project.Folder);
        view.ShowFiles(record.Changes, change => ShowDiff(conversation, record, change), () => main.IsFilePanelVisible = true);
    }

    private static RunRecord? Latest(ConversationViewModel conversation) =>
        conversation.Project.Runs.LastOrDefault(r => r.ConversationId == conversation.Model.Id && !r.Undone && r.Changes.Count > 0);

    private void ShowLatestFiles(ConversationViewModel conversation)
    {
        conversation.ShowFiles(Latest(conversation)?.Changes ?? []);
        Refresh();
    }

    private void Refresh()
    {
        main.RaiseRunState();
        CommandManager.InvalidateRequerySuggested();
    }
}
