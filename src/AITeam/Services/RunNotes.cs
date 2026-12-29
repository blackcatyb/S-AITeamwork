using AITeam.Models;

namespace AITeam.Services;

/// <summary>Viết mức đã tốn của một công cụ thành lời. Chỉ nói con số đọc được từ hãng, không đọc được thì ghi "Không rõ".</summary>
public static class UsageText
{
    public static string Describe(ToolUsage usage)
    {
        var windows = usage.After.Select(after => usage.Before.Find(b => b.Name == after.Name) is { } before ? Describe(before, after) : null).OfType<string>().ToList();
        return T($"{usage.Name}: {usage.Calls} lượt gọi. {(windows.Count == 0 ? T("Hạn mức: Không rõ") : T("Hạn mức ") + string.Join(", ", windows))}.");
    }

    private static string Describe(QuotaWindow before, QuotaWindow after)
    {
        double old = Math.Round(before.RemainingPercent), now = Math.Round(after.RemainingPercent);
        return old == now ? T($"{after.Name} vẫn còn {now}%")
            : now > old ? T($"{after.Name} vừa được đặt lại, còn {now}%")
            : T($"{after.Name} còn {old}% → {now}%");
    }
}

/// <summary>Tìm bước chạy lâu hơn hẳn các bước khác, để nhắc người dùng chọn mức nhẹ hơn cho lần sau.</summary>
public static class SlowStep
{
    private const double MinRatio = 3;

    /// <summary>Ở chế độ Chia nhóm chỉ so các phần với nhau, vì ghép và rà soát là việc khác hẳn.</summary>
    public static (RunStep Step, double Ratio)? Find(IReadOnlyList<RunStep> steps)
    {
        var team = steps.Any(s => s.Kind == StepKind.Part);
        var timed = steps.Where(s => s.State == StepState.Done && (team ? s.Kind == StepKind.Part : s.Kind is StepKind.Code or StepKind.Images or StepKind.Review or StepKind.Fix)
                && s.StartedAt is not null && s.FinishedAt > s.StartedAt)
            .OrderBy(Time).ToList();
        if (timed.Count < 2) return null;
        var slow = timed[^1];
        var usual = Time(timed[(timed.Count - 1) / 2]);
        var ratio = Time(slow).TotalSeconds / Math.Max(usual.TotalSeconds, 1);
        return Time(slow) >= TimeSpan.FromMinutes(team ? 3 : 5) && ratio >= MinRatio ? (slow, ratio) : null;
    }

    public static string Describe(RunStep step, double ratio, string tool, string? effort)
    {
        var time = Time(step);
        var lower = effort is null ? "low" : Lower(effort);
        var advice = lower is null ? T("Mức đang dùng đã là thấp nhất, nên lần sau hãy thử chia việc này nhỏ hơn.")
            : T($"Nếu việc này nhỏ, lần sau hãy thử mức {EffortLevels.DisplayName(lower)} cho {tool} để nhanh hơn và đỡ tốn hạn mức.");
        return T($"\"{step.Name}\" mất {(int)time.TotalMinutes} phút {time.Seconds} giây, lâu gấp khoảng {ratio:0} lần {(step.Kind == StepKind.Part ? T("các phần khác") : T("các bước khác"))}. {advice}");
    }

    private static string? Lower(string effort) =>
        EffortLevels.Standard.TakeWhile(l => l.Id != effort).LastOrDefault()?.Id;

    private static TimeSpan Time(RunStep step) => step.FinishedAt!.Value - step.StartedAt!.Value;
}
