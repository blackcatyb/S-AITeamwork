using System.IO;
using AITeam.Models;
using AITeam.Services;

namespace AITeam.ViewModels;

/// <summary>Chế độ Chia nhóm, từ lúc bắt đầu làm: chạy các phần, ghép, rà soát, và các nút của từng phần.</summary>
public sealed partial class RunController
{
    /// <summary>Người dùng chọn giữ bản nào của một file.</summary>
    private sealed record Decision(string PartId, string Path, bool UseAi);

    private TeamPipeline? _team;

    /// <summary>
    /// Chạy mọi phần đang chờ trong bảng. Làm lại hay làm tiếp cũng vào đây, và dùng chung một bản sao lưu với lần đầu,
    /// nên cả lần chạy Chia nhóm chỉ là một lần hoàn tác.
    /// </summary>
    /// <param name="isAutomatic">Tự làm tiếp khi có lại hạn mức, lúc người dùng có thể không ngồi trước máy.</param>
    private async Task RunTeamAsync(ConversationViewModel conversation, RunViewModel view, TeamRun run, Decision? decision, CancellationToken cancel, bool isAutomatic = false)
    {
        var project = conversation.Project;
        var job = view.Info.Job!;
        var existing = Record(conversation, view);
        if (await PrepareRunAsync(conversation, job, run, existing, isAutomatic, cancel) is not { } folder) return;

        var workers = run.Plan.Parts.Append(run.Find(TeamRun.LeadId)!).Select(p => (p.Id, Worker: Worker(p.Choice)))
            .Where(p => p.Worker is not null).ToDictionary(p => p.Id, p => p.Worker!);
        // Đã hết số vòng mà vẫn còn lỗi, nghĩa là người dùng bấm sửa tiếp: cho thêm vòng mới.
        var limit = main.Settings.FixRounds;
        if (run.Verdict?.Blocking().Any() == true && run.FixRounds >= limit) limit = run.FixRounds + Math.Max(1, limit);
        var setup = Setup(conversation, job with { Runs = [.. job.Runs.Union([view.Info.RunId])] }, Worker(run.Lead) ?? workers.Values.First())
            with { Review = Worker(run.Review), FixLimit = limit };
        var backup = existing is null ? NewBackup(conversation, view, setup.Job, folder) : null;
        var record = existing ?? backup!.Record;
        record.IsTeam = true;

        view.Info.Job = setup.Job;
        view.Resume();
        conversation.DropErrorsAfter(view); // lỗi của lần trước không còn đúng
        if (backup is not null) view.Step(StepKind.Backup, 0, "S-AITeamwork").State = StepState.Running;
        view.BeginTeam(run, choice => Worker(choice) is { } worker ? Describe(worker) : choice.ToolId);
        AttachAll(conversation);
        _ = view.LoadThumbsAsync(project.Folder);
        conversation.IsDirty = true;
        main.SaveDrafts();

        var outcome = await FollowAsync(conversation, view, setup, backup?.Record, async callbacks =>
        {
            var original = folder.State;
            if (backup is not null)
            {
                var (snapshot, failed) = await Pipeline.BackupAsync(setup, backup, callbacks, cancel);
                if (snapshot is null) return failed!;
                original = snapshot.State;
            }
            else if (await Task.Run(() => _snapshots.Load(project.Model.Id, record.Id)) is { } saved) original = saved.State;

            var backups = run.Plan.Parts.Select(p => p.Backup).Append(run.LeadBackup).Append(run.ReviewBackup).OfType<ToolChoice>().Distinct().ToDictionary(c => c, Worker);
            var work = new TeamWork(setup, workers, record, original) { Backup = choice => IsReady(choice.ToolId) ? backups.GetValueOrDefault(choice) : null };
            using var team = new TeamPipeline(work, run, paths, () => store.SaveRun(project.Model.Id, record), recycle, callbacks);
            if (decision is not null) team.Decide(decision.PartId, decision.Path, decision.UseAi);
            _team = team;
            try { return await Task.Run(() => team.RunAsync(cancel), CancellationToken.None); }
            finally { _team = null; }
        });

        ShowTeamOutcome(conversation, view, record, outcome);
    }

    /// <summary>Hỏi và kiểm tra trước khi chạy. Chỉ xét những AI sắp phải làm. Trả về null nếu không chạy.</summary>
    private async Task<(FolderState State, bool Backup)?> PrepareRunAsync(ConversationViewModel conversation, RunJob job, TeamRun run, RunRecord? existing, bool isAutomatic, CancellationToken cancel)
    {
        var project = conversation.Project;
        if (existing is not null && project.Runs.SkipWhile(r => r != existing).Skip(1).LastOrDefault(r => !r.Undone && r.Changes.Count > 0) is { } later)
        {
            Ask(T("Không làm tiếp được"), T($"Dự án đã có lần chạy mới hơn: \"{later.Title}\" lúc {later.StartedAt.ToLocalTime():HH:mm dd/MM}. ")
                + T("Hãy hoàn tác lần đó trước, hoặc gửi một yêu cầu mới."), T("Đã hiểu"));
            return null;
        }
        if (ProjectFolder.IsInside(paths.Root, project.Folder))
        {
            Ask(T("Không chạy được"), T("Nơi lưu dữ liệu của ứng dụng đang nằm trong thư mục dự án. Hãy đổi nơi lưu dữ liệu trong Cài đặt."), T("Đã hiểu"));
            return null;
        }

        var upcoming = run.Upcoming();
        var choices = upcoming.Select(p => p.Choice).ToList();
        // Mọi phần rồi sẽ xong, hoặc người dùng cho ghép thiếu, thì chạy tiếp tới bước ghép và rà soát.
        if (run.IsPartial || run.Parts.All(p => p.State is StepState.Done or StepState.Deciding || upcoming.Any(u => u.Id == p.Id)))
            choices.AddRange([run.Lead, run.Review, .. (run.Verdict?.Blocking() ?? []).Select(i => run.Find(i.Part ?? "")?.Choice).OfType<ToolChoice>()]);
        var workers = new List<AiWorker>();
        foreach (var choice in choices.Distinct())
        {
            // File đính kèm mà AI này không đọc được thì không gửi cho nó, nên không cần kiểm tra ở đây.
            if (RequiredWorker(choice, job with { Attachments = [] }) is not { } worker) return null;
            workers.Add(worker);
        }
        if (!isAutomatic && !AskQuota(workers)) return null;
        if (await CheckFolderAsync(conversation, askBackup: existing is null, cancel) is not { } folder) return null;

        var needed = folder.State.TotalSize * Math.Max(1, upcoming.Count(p => p.Role != TaskRole.Image));
        if (needed > 0 && PartWorkspace.SpaceWarning(needed, FreeSpace(paths.Root)) is { } warning
            && Ask(T("Bản sao lớn"), T($"{warning}\n\nChế độ Chia nhóm cần cho mỗi phần viết code một bản sao của dự án."), T("Vẫn chạy"), T("Hủy")) != 0) return null;
        cancel.ThrowIfCancellationRequested();
        return folder;
    }

    private static long? FreeSpace(string folder)
    {
        try { return new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; } // ví dụ thư mục mạng
    }

    private static void ReceivePart(ConversationViewModel conversation, RunViewModel view, StepKind step, string part, AiEvent item)
    {
        if (item is Activity activity) view.Receive(step, activity, part);
        else if (item is AnswerStarted) view.SetCurrent(step, T("Đang viết tóm tắt"), part);
        conversation.IsDirty = true;
    }

    /// <summary>Một phần đang sửa lỗi rà soát. Mỗi phần một dòng riêng trong khối tiến độ.</summary>
    private void ShowFix(ConversationViewModel conversation, RunViewModel view, string part, int round, StepState state)
    {
        var worker = Worker(view.Info.Team!.Find(part)!.Choice);
        var step = view.Step(StepKind.Fix, round, worker is null ? "" : Describe(worker), part);
        if (worker is not null && state == StepState.Running) step.Worker = Describe(worker); // có thể vừa giao cho AI khác
        if (step.State != state) step.State = state;
        if (worker is not null && state is StepState.Done or StepState.Failed) RefreshQuota(worker!);
        conversation.IsDirty = true;
    }

    /// <summary>Lưu ngay sau mỗi thay đổi, để ứng dụng tắt giữa chừng vẫn mở lại đúng trạng thái.</summary>
    private void ShowTeam(ConversationViewModel conversation, RunViewModel view, TeamRun run)
    {
        var before = view.Info.Team!;
        view.ShowTeam(run);
        ShowWaits(conversation, view); // có việc vừa hết hạn mức, hoặc việc đang chờ vừa được giao cho AI khác
        _ = TellQuotaAsync(conversation, view, [.. run.Quotas.Where(q => !before.Quotas.Any(b => b.ToolId == q.ToolId))]);
        foreach (var part in run.Parts.Append(run.Merge).Where(p => p.State != before.Part(p.Id).State && p.State is StepState.Done or StepState.Failed))
            _ = CheckQuotaAsync(view, run.Find(part.Id)!.Choice);
        _ = view.LoadThumbsAsync(conversation.Project.Folder);
        conversation.IsDirty = true;
        main.SaveDrafts();
    }

    private void ShowTeamOutcome(ConversationViewModel conversation, RunViewModel view, RunRecord record, RunOutcome outcome)
    {
        if (outcome.Status == RunStatus.Stopped) Wait(conversation, view, null, false); // đã bấm Dừng thì không tự chạy lại
        var run = view.Info.Team!;
        var entry = run.Plan.Entry is { } file && File.Exists(Path.Combine(conversation.Project.Folder, file)) ? run.Plan.Entry : null;
        var summary = T($"{run.DoneCount}/{run.Parts.Count} phần đã xong. {ActivityMapper.Count(record.Changes)}.");
        if (!record.HasBackup) summary += T(" Lần chạy này không có bản sao lưu nên không hoàn tác được.");
        if (run.Merge.State != StepState.Done && run.Parts.Any(p => p.Result is { } r && (r.Requests.Count > 0 || r.ContractProblems.Count > 0) || p.OutOfScope.Count > 0))
            summary += T(" Có phần để lại lưu ý cho trưởng nhóm, bấm vào tên phần để xem.");
        if (run.Proposal is not null) summary += T(" Trưởng nhóm muốn đổi quy ước chung trước khi ghép, hãy chọn ở dưới.");
        if (run.IsFinished)
        {
            var left = run.Verdict!.Blocking().Count();
            summary += left > 0 ? T($" Rà soát còn {left} lỗi chưa sửa.") : run.FixRounds > 0 ? T($" Rà soát đạt sau {run.FixRounds} vòng sửa.") : T(" Rà soát đạt.");
            if (!run.IsAllDone) summary += T(" Sản phẩm còn thiếu phần chưa làm xong.");
            if (run.Checks.Count > 0) summary += T($" Ứng dụng tự kiểm tra còn thấy {run.Checks.Count} điểm nên xem lại.");
            conversation.Add(new ChatMessage { Kind = MessageKind.Assistant, Text = TeamText.Summary(run, id => FindCard(id)?.Name ?? id) }, before: view);
            conversation.ShowIdeas(run.Merge.Result?.Next ?? []);
        }
        view.Finish(outcome.Status, summary, entry);
        ShowSlowStep(view, step => run.Find(step.PartId ?? "")?.Choice);
        if (outcome.Detail is not null) view.AddDetail(T("Lời báo của công cụ"), outcome.Detail);
        if (outcome.Problem is not null) conversation.Add(new ChatMessage { Kind = MessageKind.Error, Text = outcome.Problem });
        if (record.Changes.Count > 0) conversation.Model.FilesReverted = false;
        TellFinished(conversation, view);
        foreach (var part in run.Parts.Append(run.Merge).Where(p => p.State == StepState.Failed)) _ = Card(run.Find(part.Id)!.Choice)?.RefreshAsync();
        foreach (var stop in run.Quotas) _ = CheckQuotaAsync(view, run.Find(stop.Id)!.Choice);
    }

    // ----- Nút của từng phần -----

    /// <summary>Khối không còn làm tiếp được thì ẩn nút và dọn các bản sao riêng của nó.</summary>
    private void AttachParts(ConversationViewModel conversation, RunViewModel view, bool isLast, bool isUndone)
    {
        if (view.Info.Team is not { } run) return;
        var idle = isLast && !isUndone && !view.IsRunning;
        RelayCommand? When(bool usable, Func<Task> work) => idle && usable ? new RelayCommand(work, () => !IsBusy && !conversation.Project.IsMissing) : null;
        view.KeepContractCommand = When(run.Proposal is not null, () => AgainAsync(conversation, view, run.Settle(accept: false)));
        view.AcceptContractCommand = When(run.Proposal is not null, () => AgainAsync(conversation, view, run.Settle(accept: true)));
        view.MergePartialCommand = When(run.CanMergePartial, () => MergePartialAsync(conversation, view));
        if (isLast && !isUndone)
        {
            view.PartActions = new PartActions(id => _team?.Stop(id), id => RedoPartAsync(conversation, view, id),
                (id, path, useAi) => DecideAsync(conversation, view, new Decision(id, path, useAi)), (id, change) => ShowConflict(conversation, view, id, change),
                () => CanAct(conversation));
            view.StepActions = StepActionsFor(conversation, view);
            ShowWaits(conversation, view);
            return;
        }
        view.PartActions = null;
        view.StepActions = null;
        DropWaits(conversation, view);
        DeleteCopies(view);
    }

    /// <summary>Lúc này ra lệnh cho từng phần được không: nhóm đang làm các phần, hoặc ứng dụng đang rảnh.</summary>
    private bool CanAct(ConversationViewModel conversation) => Running == conversation ? _team?.IsWorking == true : !IsBusy && !conversation.Project.IsMissing;

    private void DeleteCopies(RunViewModel view) => _ = Task.Run(() => PartWorkspace.Delete(paths.Team(view.Info.RunId)));

    /// <summary>Cuộc trò chuyện sắp bị xóa.</summary>
    public void ForgetCopies(ConversationViewModel conversation)
    {
        foreach (var view in conversation.Messages.OfType<RunViewModel>().Where(v => v.Info.Team is not null))
        {
            DropWaits(conversation, view);
            DeleteCopies(view);
        }
    }

    private async Task RedoPartAsync(ConversationViewModel conversation, RunViewModel view, string id)
    {
        if (Running == conversation) _team?.Redo(id);
        else await AgainAsync(conversation, view, view.Info.Team!.Redo(id));
    }

    private Task AgainAsync(ConversationViewModel conversation, RunViewModel view, TeamRun run) =>
        GuardAsync(conversation, cancel => RunTeamAsync(conversation, view, run, null, cancel));

    private async Task MergePartialAsync(ConversationViewModel conversation, RunViewModel view)
    {
        var run = view.Info.Team!;
        if (run.IsPartial || dialogs.Ask(T("Ghép phần đã có"), TeamText.PartialWarning(run), T("Ghép phần đã có"), T("Hủy")) == 0)
            await AgainAsync(conversation, view, run.MergePartial());
    }

    private async Task DecideAsync(ConversationViewModel conversation, RunViewModel view, Decision decision)
    {
        if (Running == conversation) _team?.Decide(decision.PartId, decision.Path, decision.UseAi);
        else await GuardAsync(conversation, cancel => RunTeamAsync(conversation, view, view.Info.Team!, decision, cancel));
    }

    private void ShowConflict(ConversationViewModel conversation, RunViewModel view, string id, FileChange change)
    {
        var copy = Path.Combine(paths.TeamPart(view.Info.RunId, view.Info.Team!.IndexOf(id), id), change.Path);
        try
        {
            string[]? mine = [], theirs = [];
            if (ProjectFolder.ResolveInside(conversation.Project.Folder, change.Path) is { } file && File.Exists(file)) mine = LineDiff.ReadLines(file);
            if (File.Exists(copy)) theirs = LineDiff.ReadLines(copy);
            if (mine is null || theirs is null) dialogs.Ask(T("Không so sánh được"), T($"{change.Path} không phải file chữ hoặc quá lớn để so sánh."), T("Đã hiểu"));
            else dialogs.ShowDiff(change.Path, T("Từ bản của bạn sang bản của AI."), LineDiff.Compare(mine, theirs));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            dialogs.Ask(T("Không đọc được file"), e.Message, T("Đã hiểu"));
        }
    }
}
