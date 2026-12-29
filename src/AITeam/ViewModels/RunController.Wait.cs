using AITeam.Models;
using AITeam.Services;

namespace AITeam.ViewModels;

/// <summary>Khi một việc dừng dở: giao cho AI khác, hoặc tự làm tiếp khi hạn mức được đặt lại. Giao riêng từng bước chỉ có ở chế độ Chia nhóm.</summary>
public sealed partial class RunController
{
    private static readonly TimeSpan WaitPoll = TimeSpan.FromMilliseconds(500);

    /// <summary>Các khối còn làm tiếp được và có việc dừng vì hết hạn mức. Giờ hẹn được lưu cùng cuộc trò chuyện nên tắt rồi mở lại vẫn còn.</summary>
    private readonly List<(ConversationViewModel Conversation, RunViewModel View)> _stuck = [];
    private bool _watching;

    /// <summary>Lần chạy này có việc được tự làm tiếp sau khi hết hạn mức, để báo khi xong.</summary>
    private bool _resumed;
    private readonly Dictionary<string, DateTimeOffset> _told = [];

    /// <summary>Chờ thêm một chút sau giờ hãng báo, vì đồng hồ hai bên có thể lệch.</summary>
    public TimeSpan QuotaMargin { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Hãng không báo giờ đặt lại thì cứ chừng này thử lại một lần.</summary>
    public TimeSpan QuotaRetry { get; set; } = TimeSpan.FromMinutes(30);

    private StepActions StepActionsFor(ConversationViewModel conversation, RunViewModel view) => new(
        (kind, id, choice) => AssignAsync(conversation, view, kind, id, choice),
        PickOther, ResumeAt, IsWaiting,
        (tool, on) => Wait(conversation, view, tool, on),
        () => CanAct(conversation));

    private ToolCardViewModel? FindCard(string toolId) => main.Tools.FirstOrDefault(t => t.Tool.Id == toolId);

    // ----- Giao cho AI khác -----

    /// <summary>Chọn sẵn một AI khác đang dùng được. Người dùng vẫn phải bấm nút giao việc, ứng dụng không tự đổi AI.</summary>
    private RoleChoiceViewModel PickOther(TaskRole role, ToolChoice current, Action<ToolChoice> changed)
    {
        var picker = new RoleChoiceViewModel(role, main.Tools, catalog, (_, choice) => changed(choice));
        var other = picker.Tools.Where(t => t.Tool.Id != current.ToolId && t.IsLoggedIn).OrderBy(t => t.IsQuotaLow).FirstOrDefault();
        var start = other is null ? current : new ToolChoice { ToolId = other.Tool.Id };
        picker.Load(start);
        changed(start);
        return picker;
    }

    private async Task AssignAsync(ConversationViewModel conversation, RunViewModel view, StepKind kind, string id, ToolChoice choice)
    {
        if (Running == conversation)
        {
            if (RequiredWorker(choice, view.Info.Job! with { Attachments = [] }) is { } worker && AskQuota([worker])) _team?.Assign(id, worker);
            return;
        }
        var run = view.Info.Team!.Assign(id, choice);
        await AgainAsync(conversation, view, kind is StepKind.Part or StepKind.Merge ? run.Resume(id) : run);
    }

    // ----- Chờ hạn mức -----

    private bool IsWaiting(QuotaStop stop) => stop.Wait ?? (main.Settings.AutoResume && stop.StoppedAt != default);

    /// <summary>Lúc làm tiếp được. Giờ đã qua từ trước khi dừng thì không tin được, coi như không biết.</summary>
    private (DateTimeOffset At, bool IsKnown) ResumeAt(QuotaStop stop) =>
        new[] { stop.ResetsAt, FindCard(stop.ToolId)?.BlockedUntil }.FirstOrDefault(t => t > stop.StoppedAt) is { } at ? (at, true) : (stop.StoppedAt + QuotaRetry, false);

    private void Wait(ConversationViewModel conversation, RunViewModel view, string? toolId, bool on)
    {
        if (Running == conversation && toolId is not null && _team is { } team)
        {
            team.Wait(toolId, on); // nhóm đang chạy giữ bản mới nhất, và sẽ báo lại qua ShowTeam
            return;
        }
        view.Wait(toolId, on);
        conversation.IsDirty = true;
        ShowWaits(conversation, view);
    }

    /// <summary>Gắn dòng chờ hạn mức cho một khối của chế độ Nhanh hoặc Đầy đủ.</summary>
    private void AttachWait(ConversationViewModel conversation, RunViewModel view, bool canContinue)
    {
        var usable = canContinue && view.Quotas.Count > 0;
        view.StepActions = usable ? StepActionsFor(conversation, view) : null;
        if (usable) ShowWaits(conversation, view);
        else DropWaits(conversation, view);
    }

    private void DropWaits(ConversationViewModel conversation, RunViewModel view)
    {
        if (_stuck.RemoveAll(s => s.View == view) > 0) MarkWaiting(conversation);
    }

    /// <summary>Dự án vừa bị bỏ khỏi danh sách thì không tự chạy gì trong đó nữa.</summary>
    public void DropWaits(ProjectViewModel project) => _stuck.RemoveAll(s => s.Conversation.Project == project);

    /// <summary>Theo dõi khối này nếu nó có việc dừng vì hạn mức, rồi vẽ lại các nút.</summary>
    private void ShowWaits(ConversationViewModel conversation, RunViewModel view)
    {
        _stuck.RemoveAll(s => s.View == view);
        if (view.Quotas.Count > 0) _stuck.Add((conversation, view));
        MarkWaiting(conversation);
        view.RefreshSteps();
        if (!_watching && Waiting().Count > 0) _ = WatchAsync();
    }

    private void MarkWaiting(ConversationViewModel conversation) =>
        conversation.IsWaitingQuota = _stuck.Any(s => s.Conversation == conversation && s.View.Quotas.Any(IsWaiting));

    /// <summary>Lựa chọn trong Cài đặt có thể vừa đổi.</summary>
    public void RefreshWaits() { foreach (var (conversation, view) in _stuck.ToList()) ShowWaits(conversation, view); }

    /// <summary>
    /// Những AI đang được chờ. Chế độ Chia nhóm có một giờ hẹn cho mỗi AI. Hai chế độ kia chạy lại mọi bước còn thiếu cùng lúc,
    /// nên phải chờ tới khi AI nào cũng có lại hạn mức.
    /// </summary>
    private List<(ConversationViewModel Conversation, RunViewModel View, List<string> Tools, DateTimeOffset At)> Waiting() =>
        [.. _stuck.SelectMany(s => s.View.Quotas.Where(IsWaiting).GroupBy(q => s.View.Info.Team is null ? "" : q.ToolId)
            .Select(g => (s.Conversation, s.View, g.Select(q => q.ToolId).Distinct().ToList(), g.Max(q => ResumeAt(q).At))))];

    /// <summary>AI này dùng được ngay, theo những gì ứng dụng đang biết. Cũng được gọi từ luồng nền.</summary>
    private bool IsReady(string toolId) => FindCard(toolId) is { State: CardState.LoggedIn } card && !(card.BlockedUntil > DateTimeOffset.Now);

    /// <summary>Xem đồng hồ đều đặn thay vì hẹn một lần, để vẫn đúng khi máy ngủ rồi thức dậy.</summary>
    private async Task WatchAsync()
    {
        _watching = true;
        try
        {
            while (!_closed && Waiting().Count > 0)
            {
                await Task.Delay(WaitPoll);
                foreach (var (conversation, view, tools, at) in Waiting().Where(w => w.At + QuotaMargin <= DateTimeOffset.Now))
                {
                    // Dự án khác đang chạy, nhóm này đang ghép, hoặc AI chưa sẵn sàng: chờ thêm, không hiện hộp thoại nào.
                    if (_closed || IsBusy && !(Running == conversation && _team?.IsWorking == true)) continue;
                    if (tools.Any(t => FindCard(t)?.State != CardState.LoggedIn) || conversation.Project.IsMissing) continue;
                    if (main.Tools.Any(t => t.State == CardState.Checking)) continue; // vừa mở ứng dụng, các AI khác trong lần chạy có thể chưa kiểm tra xong
                    ResumeStuck(conversation, view, tools);
                }
            }
        }
        finally { _watching = false; }
    }

    private void ResumeStuck(ConversationViewModel conversation, RunViewModel view, List<string> tools)
    {
        var (run, toolId) = (view.Info.Team, tools[0]);
        if (Running == conversation && run is not null)
        {
            _resumed = true;
            foreach (var part in run.Parts.Where(p => p.State == StepState.Failed && run.Quotas.Any(q => q.Id == p.Id && q.ToolId == toolId))) _team?.Continue(part.Id);
            return;
        }
        Wait(conversation, view, run is null ? null : toolId, false); // chưa chạy lại được, ví dụ người dùng bấm Hủy, thì không tự hỏi đi hỏi lại
        // Chạy như khi người dùng bấm nút, để lỗi ngoài dự kiến được ứng dụng bắt và hiện ra.
        new RelayCommand(() => GuardAsync(conversation, async cancel =>
        {
            _resumed = true;
            foreach (var tool in tools) await FindCard(tool)!.RefreshQuotaAsync(); // số đang lưu là số lúc hết
            cancel.ThrowIfCancellationRequested();
            if (run is not null) await RunTeamAsync(conversation, view, run.RetryQuota(toolId), null, cancel, isAutomatic: true);
            else await ContinueAsync(conversation, view, isAutomatic: true, cancel);
        })).Execute(null);
    }

    // ----- Thông báo của Windows -----

    /// <summary>Báo một AI vừa hết hạn mức và việc của nó sẽ ra sao. Nhiều phần cùng dừng vì một AI thì chỉ báo một lần.</summary>
    private async Task TellQuotaAsync(ConversationViewModel conversation, RunViewModel view, List<QuotaStop> stops)
    {
        if (!main.Settings.NotifyQuota) return;
        foreach (var group in stops.GroupBy(s => s.ToolId).ToList())
        {
            if (WasTold(group.Key)) continue;
            _told[group.Key] = DateTimeOffset.Now;
            if (FindCard(group.Key) is not { } card) continue;
            await card.RefreshQuotaAsync(); // giờ đặt lại có thể chỉ có ở đây
            if (_closed) return;

            var next = group.Select(s => view.Info.Team?.Find(s.Id)?.Choice.ToolId).FirstOrDefault(t => t is not null && t != group.Key);
            var what = T("Bấm để chọn chờ hoặc giao cho AI khác.");
            if (next is not null) what = T($"{FindCard(next)?.Name ?? next} đang làm tiếp thay.");
            else if (view.Quotas.FirstOrDefault(q => q.ToolId == group.Key) is { } stop && IsWaiting(stop))
                what = ResumeAt(stop) is var (at, isKnown) && isKnown ? T($"Sẽ tự làm tiếp lúc {QuotaWaitViewModel.Time(at)}.") : T($"Sẽ tự thử lại lúc {QuotaWaitViewModel.Time(at)}.");
            dialogs.Notify(T($"{card.Name} đã hết hạn mức ở \"{conversation.Title}\". {what}"));
        }
    }

    private bool WasTold(string toolId) => _told.TryGetValue(toolId, out var last) && DateTimeOffset.Now - last < TimeSpan.FromMinutes(1);

    /// <summary>Báo lần chạy đã kết thúc. Việc được tự làm tiếp thì luôn có thông báo, vì người dùng có thể đã đi làm việc khác.</summary>
    private void TellFinished(ConversationViewModel conversation, RunViewModel view)
    {
        if (_redirect is not null) return;
        if (view.Info.Team is null) _ = TellQuotaAsync(conversation, view, [.. view.Quotas]);
        if (main.Settings.NotifyQuota && view.Quotas.Any(q => WasTold(q.ToolId))) return; // vừa có thông báo hết hạn mức, không đè lên nó
        if (!main.Settings.NotifyQuota || !_resumed || view.Info.Status == RunStatus.Stopped)
        {
            dialogs.NotifyFinished();
            return;
        }
        dialogs.Notify($"\"{conversation.Title}\": " + view.Info.Status switch
        {
            RunStatus.Done => T("AI đã làm tiếp xong."),
            RunStatus.Waiting => T("AI đã lập xong kế hoạch, chờ bạn duyệt."),
            RunStatus.Incomplete => T("AI đã làm tiếp, nhưng sản phẩm chưa trọn vẹn."),
            _ => T("AI làm tiếp chưa được. Bấm để xem lý do.")
        });
    }

    /// <summary>Xem lại hạn mức sau khi một phần bị lỗi, vì giờ đặt lại có thể chỉ có ở đó.</summary>
    private async Task CheckQuotaAsync(RunViewModel view, ToolChoice choice)
    {
        if (Card(choice) is not { } card) return;
        await card.RefreshQuotaAsync();
        view.RefreshSteps();
    }
}
