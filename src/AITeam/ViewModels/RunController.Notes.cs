using AITeam.Models;
using AITeam.Services;

namespace AITeam.ViewModels;

/// <summary>Những điều nói thêm sau một lần chạy: mức đã tốn, bước chạy lâu, và sửa theo góp ý nhỏ.</summary>
public sealed partial class RunController
{
    private Task _firstReadings = Task.CompletedTask;

    /// <summary>Đếm lượt gọi. Lần gọi đầu của mỗi công cụ thì đọc luôn hạn mức để có số "trước khi chạy".</summary>
    private void CountCall(RunViewModel view, AiWorker worker)
    {
        var usage = view.Info.Usage.Find(u => u.ToolId == worker.Tool.Id);
        if (usage is null)
        {
            view.Info.Usage.Add(usage = new ToolUsage { ToolId = worker.Tool.Id, Name = worker.Tool.DisplayName });
            _firstReadings = Task.WhenAll(_firstReadings, ReadAsync(usage.ToolId, windows => usage.Before = windows));
        }
        usage.Calls++;
        usage.Measured = false;
    }

    /// <summary>Đọc lại hạn mức sau khi chạy. Chạy nền, vì hỏi hãng có thể mất vài giây.</summary>
    private async Task MeasureAsync(ConversationViewModel conversation, RunViewModel view)
    {
        await _firstReadings;
        await Task.WhenAll(view.Info.Usage.Where(u => !u.Measured).Select(async usage =>
        {
            await ReadAsync(usage.ToolId, windows => usage.After = windows);
            usage.Measured = true;
        }));
        view.RefreshUsage();
        conversation.IsDirty = true;
    }

    /// <summary>Số đã lưu từ trước không dùng để so sánh được, nên chỉ nhận số vừa đọc trực tiếp.</summary>
    private async Task ReadAsync(string toolId, Action<List<QuotaWindow>> save)
    {
        if (FindCard(toolId) is { } card && await card.RefreshQuotaAsync() is { Source: QuotaSource.Live } quota) save([.. quota.Windows]);
        else save([]);
    }

    private static void ShowSlowStep(RunViewModel view, Func<RunStep, ToolChoice?> choice)
    {
        if (SlowStep.Find(view.Info.Steps) is not var (step, ratio)) return;
        view.SlowHint = SlowStep.Describe(step, ratio, step.Worker.Split(" / ")[0].Split(" · ")[0], choice(step)?.Effort);
    }

    // ----- Sửa theo góp ý nhỏ -----

    /// <summary>Chỉ kết quả rà soát mới nhất, của lần chạy cuối và chưa hoàn tác, mới chọn sửa được.</summary>
    private void AttachReviews(ConversationViewModel conversation, RunViewModel? last, bool isUndone)
    {
        var reviews = conversation.Messages.OfType<ReviewViewModel>().ToList();
        var newest = reviews.LastOrDefault();
        var previous = last is null ? -1 : conversation.Messages.Take(conversation.Messages.IndexOf(last)).OfType<RunViewModel>().LastOrDefault() is { } run ? conversation.Messages.IndexOf(run) : -1;
        var usable = newest is { HasMinor: true } && !isUndone && last is { Info.Status: RunStatus.Done or RunStatus.Incomplete }
            && conversation.Messages.IndexOf(newest) > previous;
        foreach (var review in reviews)
            review.FixCommand = usable && review == newest
                ? new RelayCommand(() => FixMinorAsync(conversation, review), () => !IsBusy && !conversation.Project.IsMissing && review.Selected.Any()) : null;
    }

    /// <summary>Gửi các góp ý đã chọn như một yêu cầu Nhanh, nên có bản sao lưu và hoàn tác riêng.</summary>
    private Task FixMinorAsync(ConversationViewModel conversation, ReviewViewModel review)
    {
        var request = new QueuedRequest { Text = MinorFix.Request(review.Selected), Mode = RunMode.Fast };
        return GuardAsync(conversation, cancel => SendFastAsync(conversation, request, cancel));
    }
}
