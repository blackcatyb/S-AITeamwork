using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;

namespace AITeam.ViewModels;

/// <summary>Chế độ Chia nhóm, bước phân công: nhờ trưởng nhóm lập bảng, cho xem, sửa và chia lại. Chưa bước nào ở đây ghi file vào dự án.</summary>
public sealed partial class RunController
{
    private static string TeamKept => T("Bảng phân công cũ vẫn được giữ nguyên.");

    /// <param name="Block">Khối đang chờ duyệt.</param>
    /// <param name="Current">Bảng theo những gì người dùng vừa sửa.</param>
    private sealed record Replan(TeamViewModel Block, TeamPlan Current, string Wish);

    private async Task SendTeamAsync(ConversationViewModel conversation, QueuedRequest? queued, CancellationToken cancel)
    {
        var job = NewJob(conversation, queued) with { IsTeam = true };
        if (await PrepareTeamAsync(conversation, job, conversation.Model.Choices.Lead, cancel) is not { } setup) return;
        TakeRequest(conversation, job, queued);
        await PlanTeamAsync(conversation, AddRun(conversation, job), setup, null, cancel);
    }

    /// <summary>Bước này chỉ đọc, nên chỉ cần trưởng nhóm dùng được và thư mục đọc được. Trả về null nếu không chạy.</summary>
    private async Task<RunSetup?> PrepareTeamAsync(ConversationViewModel conversation, RunJob job, ToolChoice choice, CancellationToken cancel, bool isAutomatic = false)
    {
        if (RequiredWorker(choice, job) is not { } lead) return null;
        if (!isAutomatic && !AskQuota([lead])) return null;
        if (await CheckFolderAsync(conversation, askBackup: false, cancel) is null) return null;
        cancel.ThrowIfCancellationRequested();
        return Setup(conversation, job, lead);
    }

    /// <param name="replan">Khác null khi chia lại một bảng đang có. Chia lại không được thì giữ bảng cũ.</param>
    private async Task PlanTeamAsync(ConversationViewModel conversation, RunViewModel view, RunSetup setup, Replan? replan, CancellationToken cancel)
    {
        var step = view.Step(StepKind.Plan, view.Steps.Count(s => s.Kind == StepKind.Plan), Describe(setup.Code));
        step.State = StepState.Running;
        step.Current = T("Đang khởi động");

        var choices = conversation.Model.Choices;
        var tools = main.Tools.Where(t => t.State == CardState.LoggedIn).Select(t => t.Tool).ToList();
        var request = new TeamPlanRequest(tools, choices, replan?.Current, replan?.Wish);
        TeamPlan? plan = null;
        AiAnswer? answer = null;
        try { (plan, answer) = await FollowAsync(conversation, view, setup, null, callbacks => TeamPlanner.PlanAsync(setup, request, callbacks, cancel)); }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        RefreshQuota(setup.Code);

        if (plan is null)
        {
            if (answer?.Result.Detail is { } detail) view.AddDetail(T("Lời báo của công cụ"), detail);
            if (answer is null) step.State = StepState.Stopped;
            if (replan is not null) view.Finish(RunStatus.Waiting, TeamKept, null);
            else
            {
                view.Info.Quotas = [.. new[] { answer?.Quota }.OfType<QuotaStop>()];
                view.Finish(answer is null ? RunStatus.Stopped : RunStatus.Failed, T("Chưa có bảng phân công nên chưa thay đổi file nào."), null);
            }
            if (answer?.Problem is { } problem) conversation.Add(new ChatMessage { Kind = MessageKind.Error, Text = problem });
            TellFinished(conversation, view);
            return;
        }

        // Chia lại thì phần nào còn giữ mã cũ vẫn giữ AI dự phòng đã chọn.
        if (replan is not null) plan = plan with { Parts = [.. plan.Parts.Select(p => p with { Backup = replan.Current.Find(p.Id)?.Backup })] };
        step.State = StepState.Done;
        if (replan is not null) replan.Block.Run = replan.Block.Run with { Plan = plan };
        else
        {
            var team = new TeamRun
            {
                Plan = plan,
                Lead = setup.Code.Choice,
                Review = TeamPlanner.PickReviewer(plan, setup.Code.Choice, choices.Review, [.. tools.Select(t => t.Id)])
            };
            conversation.Add(new ChatMessage { Kind = MessageKind.Team, Team = team }, before: view);
        }
        view.Finish(RunStatus.Waiting, "", null);
        TellFinished(conversation, view);
    }

    private Task ReplanAsync(ConversationViewModel conversation, RunViewModel view, Replan replan) => GuardAsync(conversation, async cancel =>
    {
        if (view.Info is not { Status: RunStatus.Waiting, Job: { } job }) return;
        if (await PrepareTeamAsync(conversation, job, replan.Block.Run.Lead, cancel) is not { } setup) return;
        view.Resume();
        AttachAll(conversation);
        await PlanTeamAsync(conversation, view, setup, replan, cancel);
    });

    /// <summary>Gắn nút cho các khối phân công. Chỉ khối của lần chạy cuối, khi còn chờ duyệt, mới bấm được.</summary>
    private void AttachTeams(ConversationViewModel conversation, RunViewModel? last)
    {
        TeamViewModel? active = null;
        foreach (var team in conversation.Messages.OfType<TeamViewModel>().ToList())
        {
            team.Attach(main.Tools, catalog, main.Settings.FixRounds, dialogs.ShowText, () => conversation.IsDirty = true);
            var run = conversation.Messages.Skip(conversation.Messages.IndexOf(team)).OfType<RunViewModel>().FirstOrDefault();
            var waiting = run is { Info.Status: RunStatus.Waiting } && run == last;
            RelayCommand? When(Func<Task> work) => waiting ? new RelayCommand(work, () => !IsBusy && !conversation.Project.IsMissing) : null;
            RelayCommand? Do(Action work) => When(() => { work(); return Task.CompletedTask; });

            team.StartCommand = When(() => StartTeamAsync(conversation, run!, team));
            team.EditCommand = When(() => EditTeamAsync(conversation, run!, team));
            team.CancelCommand = Do(() => CancelTeam(conversation, run!));
            team.SwitchCommand = Do(() => SwitchMode(conversation, run!, team));
            team.ForceCommand = When(() => ReplanAsync(conversation, run!, new Replan(team, team.Plan, T("Tôi vẫn muốn chia nhóm. Hãy chia thành ít nhất 2 phần."))));
            if (waiting) active = team;
        }
        conversation.Team = active;
    }

    private IAiTool? FindTool(string id) => main.Tools.FirstOrDefault(t => t.Tool.Id == id)?.Tool;

    /// <summary>Kiểm tra lại cả bảng lần cuối rồi cho các phần làm việc.</summary>
    private async Task StartTeamAsync(ConversationViewModel conversation, RunViewModel view, TeamViewModel team)
    {
        var problems = TeamPlanValidator.Check(team.Plan with { Advice = null }, conversation.Project.Folder, FindTool).Select(p => p.Text)
            .Concat(team.Plan.Parts.Select(p => p.Choice).Append(team.Run.Lead).Append(team.Run.Review)
                .Select(Card).Distinct().Select(card => card is null ? T("Có dòng chưa chọn AI.") : ToolProblem(card)).OfType<string>())
            .ToList();
        if (problems.Count > 0) dialogs.Ask(T("Chưa bắt đầu được"), string.Join("\n", problems.Select(p => "• " + p)), T("Đã hiểu"));
        else await GuardAsync(conversation, cancel => RunTeamAsync(conversation, view, team.Run.Begin(), null, cancel));
    }

    private async Task EditTeamAsync(ConversationViewModel conversation, RunViewModel view, TeamViewModel team)
    {
        var edit = new TeamEditViewModel(team.Plan, conversation.Project.Folder, FindTool);
        if (!dialogs.EditTeam(edit)) return;
        if (edit.WantsReplan)
        {
            await ReplanAsync(conversation, view, new Replan(team, edit.Plan, edit.Wish.Trim()));
            return;
        }
        if (!edit.CanSave) return;
        team.Run = team.Run with { Plan = edit.Plan with { Advice = null } };
        conversation.IsDirty = true;
        main.SaveDrafts();
    }

    private void CancelTeam(ConversationViewModel conversation, RunViewModel view)
    {
        view.Abandon(T("Đã hủy bảng phân công. Chưa có file nào thay đổi."));
        AttachAll(conversation);
        conversation.RefreshAge();
        conversation.IsDirty = true;
        PauseFollowUp(conversation);
    }

    /// <summary>Theo lời khuyên của trưởng nhóm. Người dùng xem lại rồi tự bấm Gửi.</summary>
    private void SwitchMode(ConversationViewModel conversation, RunViewModel view, TeamViewModel team)
    {
        var mode = team.Plan.Advice!.Mode;
        var job = view.Info.Job!;
        view.Abandon(T($"Đã đổi sang chế độ {TeamViewModel.ModeName(mode)}. Chưa có file nào thay đổi."));
        AttachAll(conversation);
        conversation.Mode = mode;
        ReturnToDraft(conversation, job.Request, job.Attachments);
        PauseFollowUp(conversation);
    }
}
