using AITeam.Models;
using AITeam.Services;

namespace AITeam.ViewModels;

/// <summary>
/// Gửi tiếp khi AI đang làm việc trong chính cuộc này: chờ lượt, hoặc chuyển hướng.
/// Các CLI không nhận thêm tin nhắn giữa chừng, nên chuyển hướng là dừng lượt đang chạy rồi làm tiếp ngay trong cùng phiên,
/// kèm yêu cầu gốc và tin nhắn mới. File đã ghi được giữ lại, và khối mới có bản sao lưu riêng.
/// </summary>
public sealed partial class RunController
{
    private sealed record Redirect(ConversationViewModel Conversation, QueuedRequest Message);

    private Redirect? _redirect;

    /// <summary>Yêu cầu chờ đang được chuẩn bị chạy, chưa thành tin nhắn.</summary>
    private QueuedRequest? _starting;


    /// <summary>Chế độ Chia nhóm có nhiều AI làm song song, mỗi AI một phiên riêng, nên chỉ chờ lượt được.</summary>
    public bool CanSteer(ConversationViewModel conversation) =>
        Running == conversation && _redirect is null && !_closed && _cancel is { IsCancellationRequested: false }
        && conversation.Messages.OfType<RunViewModel>().LastOrDefault() is { IsRunning: true, Info.Job: not { IsTeam: true } };

    private void FollowUp(ConversationViewModel conversation)
    {
        if (main.Settings.FollowUp == Models.FollowUp.Steer && CanSteer(conversation))
        {
            Steer(conversation, TakeDraft(conversation));
            return;
        }
        if (conversation.Queued is { } old)
        {
            if (old == _starting) return; // đang chuẩn bị chạy chính yêu cầu đó, để nguyên ô nhập
            if (conversation.IsQueuePaused) // có thể là yêu cầu cũ từ lần mở trước, không tự gộp để khỏi chạy ngoài ý muốn
            {
                dialogs.Ask(T("Đã có yêu cầu chờ"), T("Cuộc trò chuyện này có một yêu cầu đang tạm giữ. Hãy bấm Chạy yêu cầu này hoặc Bỏ khỏi hàng chờ trước, rồi gửi lại."), T("Đã hiểu"));
                return;
            }
        }
        var next = TakeDraft(conversation);
        next.FollowsRun = true;
        if (conversation.Queued is { } waiting)
        {
            next.Text = $"{waiting.Text}\n\n{next.Text}";
            next.Attachments = [.. waiting.Attachments.Union(next.Attachments)];
            next.Mode = waiting.Mode;
            next.At = waiting.At;
        }
        conversation.Queued = next;
        conversation.IsQueuePaused = false;
        UpdateQueue();
        main.SaveDrafts();
    }

    /// <summary>Nút "Chuyển hướng ngay" ở yêu cầu đang chờ.</summary>
    public void SteerQueued(ConversationViewModel conversation)
    {
        if (!CanSteer(conversation) || conversation.Queued is not { } message) return;
        conversation.Queued = null;
        UpdateQueue();
        Steer(conversation, message);
    }

    private void Steer(ConversationViewModel conversation, QueuedRequest message)
    {
        _redirect = new Redirect(conversation, message);
        _cancel?.Cancel(); // GuardAsync thấy _redirect thì làm tiếp ngay khi AI đã dừng hẳn
        Refresh();
    }

    /// <summary>Người dùng bấm Dừng trước khi kịp chuyển hướng: trả tin nhắn về ô nhập.</summary>
    private void DropRedirect()
    {
        if (_redirect is not { } redirect) return;
        _redirect = null;
        ReturnToDraft(redirect.Conversation, redirect.Message.Text, redirect.Message.Attachments);
    }

    private async Task RedirectAsync(Redirect redirect, CancellationToken cancel)
    {
        var (conversation, message) = redirect;
        _starting = message;
        try
        {
            var old = conversation.Messages.OfType<RunViewModel>().Last();
            if (old.Info.Status == RunStatus.Done) // vừa làm xong trước khi kịp dừng, nên đây là một yêu cầu mới
            {
                await SendAsync(conversation, message, cancel);
                return;
            }

            var job = (old.Info.Job ?? old.Info.FastJob!) with { CodeDone = false, Review = null, FixRounds = 0, SkipReview = false, SkipImages = false };
            job = job with { Steers = [.. job.Steers, message.Text], Attachments = [.. job.Attachments.Union(message.Attachments)] };
            if (old.Info.Job is null)
            {
                old.MarkRedirected();
                await StartFastAsync(conversation, job, message, cancel);
            }
            // Chưa có kế hoạch, hoặc kế hoạch vừa lập xong mà chưa được duyệt: lập lại theo hướng mới.
            else if (job.Plan is null || old.Info.Status == RunStatus.Waiting)
            {
                if (await PreparePlanAsync(conversation, job with { Plan = null }, cancel) is not { } setup) return;
                TakeRequest(conversation, setup.Job, message);
                old.MarkRedirected();
                await PlanAsync(conversation, AddRun(conversation, setup.Job), setup, cancel);
            }
            else
            {
                if (await PrepareAsync(conversation, job, cancel) is not { } ready) return;
                TakeRequest(conversation, ready.Setup.Job, message);
                old.MarkRedirected();
                var plan = old.Info.Steps.Where(s => s is { State: StepState.Done, Kind: StepKind.Plan });
                await WriteFullAsync(conversation, AddRun(conversation, ready.Setup.Job, plan), ready, cancel);
            }
        }
        finally
        {
            if (_starting == message) ReturnToDraft(conversation, message.Text, message.Attachments); // người dùng bấm Hủy ở một hộp thoại
        }
    }
}
