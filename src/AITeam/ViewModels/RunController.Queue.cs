using AITeam.Models;

namespace AITeam.ViewModels;

/// <summary>
/// Hàng chờ. Mỗi cuộc trò chuyện giữ tối đa một yêu cầu chờ, lưu cùng cuộc đó nên tắt ứng dụng không mất.
/// Gửi thêm khi chính cuộc đó đang chạy thì nội dung được gộp vào yêu cầu chờ. Xem thêm RunController.FollowUp.cs.
/// Yêu cầu tiếp theo chỉ tự chạy khi việc trước kết thúc bình thường. Bị dừng hoặc lỗi thì cả hàng chờ tạm giữ,
/// vì thư mục dự án có thể đang dở dang. Mở lại ứng dụng cũng không tự chạy, để không tốn hạn mức ngoài ý muốn.
/// </summary>
public sealed partial class RunController
{
    private bool _closed;

    private IEnumerable<ConversationViewModel> Queued =>
        main.Projects.SelectMany(p => p.Conversations).Where(c => c.Queued is not null).OrderBy(c => c.Queued!.At);

    /// <summary>Có yêu cầu sẽ tự chạy sau việc hiện tại.</summary>
    public bool HasQueue => Queued.Any(c => !c.IsQueuePaused);

    /// <summary>Tắt ứng dụng: dừng việc đang chạy và không chạy tiếp hàng chờ.</summary>
    public void Close()
    {
        _closed = true;
        Stop();
    }

    /// <summary>Cuộc khác đang chạy: hỏi có xếp hàng không, rồi chuyển nội dung đang gõ vào hàng chờ.</summary>
    private async Task AskQueueAsync(ConversationViewModel conversation)
    {
        if (Running == conversation) return;
        while (_chaining && Running is null) await Task.Delay(10); // đang chuyển sang việc kế tiếp, chỉ mất một nhịp
        if (!IsBusy || Running == conversation)
        {
            await SendAsync(conversation);
            return;
        }
        if (Running is not { } running)
        {
            dialogs.Ask(T("Đang có việc chạy"), T("Đang hoàn tác. Hãy chờ xong rồi gửi."), T("Đã hiểu"));
            return;
        }
        if (conversation.Queued is not null)
        {
            dialogs.Ask(T("Đã có yêu cầu chờ"), T("Cuộc trò chuyện này đã có một yêu cầu đang chờ. Bấm Bỏ khỏi hàng chờ để sửa yêu cầu đó, rồi gửi lại."), T("Đã hiểu"));
            return;
        }
        if (dialogs.Ask(T("Đang có việc chạy"),
                T($"\"{running.Title}\" đang chạy. Mỗi lúc chỉ chạy một yêu cầu.\n\nXếp hàng chờ thì yêu cầu này tự chạy khi đến lượt, bằng công cụ đang chọn lúc đó."),
                T("Xếp hàng chờ"), T("Hủy")) != 0) return;

        SetFirstTitle(conversation, conversation.Draft);
        conversation.Queued = TakeDraft(conversation);
        conversation.IsQueuePaused = false;
        UpdateQueue();
        main.SaveDrafts();
        if (!IsBusy) await RunQueuedAsync(conversation); // việc kia vừa xong trong lúc hộp thoại đang mở
    }

    /// <summary>Lấy nội dung đang gõ làm một yêu cầu, và xóa ô nhập.</summary>
    private static QueuedRequest TakeDraft(ConversationViewModel conversation)
    {
        var request = new QueuedRequest
        {
            Text = conversation.Draft.Trim(),
            Attachments = [.. conversation.Attachments.Select(a => a.Path)],
            Mode = conversation.Model.Mode
        };
        conversation.Draft = "";
        conversation.Attachments.Clear();
        return request;
    }

    /// <summary>Nút "Chạy yêu cầu này" ở một yêu cầu đang tạm giữ.</summary>
    public Task RunQueuedAsync(ConversationViewModel conversation)
    {
        if (conversation.Queued is null) return Task.CompletedTask;
        conversation.IsQueuePaused = false;
        if (!IsBusy) return GuardAsync(conversation, cancel => SendAsync(conversation, conversation.Queued, cancel));
        UpdateQueue();
        return Task.CompletedTask;
    }

    /// <summary>Bỏ khỏi hàng chờ và đưa nội dung về ô nhập, đặt trước phần đang gõ dở.</summary>
    public void CancelQueued(ConversationViewModel conversation)
    {
        if (conversation.Queued is not { } request || _starting == request) return;
        conversation.Queued = null;
        ReturnToDraft(conversation, request.Text, request.Attachments);
        UpdateQueue();
    }

    private ConversationViewModel? NextQueued() => _closed ? null : Queued.FirstOrDefault(c => !c.IsQueuePaused && !WaitsForPlan(c));

    /// <summary>Tin nhắn gửi tiếp trong lúc lập kế hoạch không được tự bỏ kế hoạch đang chờ duyệt.</summary>
    private static bool WaitsForPlan(ConversationViewModel conversation) =>
        conversation.Queued is { FollowsRun: true } && conversation.Messages.OfType<RunViewModel>().LastOrDefault()?.Info.Status == RunStatus.Waiting;

    /// <summary>Kế hoạch mà yêu cầu này đang chờ đã bị bỏ, nên để người dùng tự bấm chạy.</summary>
    private void PauseFollowUp(ConversationViewModel conversation)
    {
        if (conversation.Queued is { FollowsRun: true }) conversation.IsQueuePaused = true;
        UpdateQueue();
    }

    private void PauseQueue()
    {
        foreach (var conversation in Queued) conversation.IsQueuePaused = true;
        UpdateQueue();
    }

    /// <summary>Viết lại dòng trạng thái của từng yêu cầu chờ.</summary>
    public void UpdateQueue()
    {
        var ahead = 0;
        foreach (var conversation in Queued.ToList())
        {
            if (conversation.IsQueuePaused) conversation.QueueText = T("Yêu cầu đang tạm giữ, chưa chạy");
            else if (WaitsForPlan(conversation)) conversation.QueueText = T("Tự chạy sau khi bạn duyệt và làm xong kế hoạch ở trên");
            else
            {
                conversation.QueueText = ahead == 0 ? T("Đang chờ tới lượt, sẽ chạy tiếp theo") : T($"Đang chờ tới lượt, phía trước còn {ahead} yêu cầu chờ");
                ahead++;
            }
        }
    }
}
