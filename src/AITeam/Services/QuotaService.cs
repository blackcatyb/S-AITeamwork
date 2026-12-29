using System.Globalization;
using System.IO;
using System.Text.Json;
using AITeam.Models;
using AITeam.Tools;

namespace AITeam.Services;

/// <summary>Đọc hạn mức và giữ số gần nhất. Không bao giờ thay số không đọc được bằng 0%.</summary>
public sealed class QuotaService(AppPaths paths)
{
    private readonly Lock _gate = new();

    public async Task<Quota> RefreshAsync(IAiTool tool, CancellationToken cancel = default)
    {
        Quota quota;
        try
        {
            quota = await tool.GetQuotaAsync(cancel);
        }
        catch (ToolException e)
        {
            quota = Quota.Unknown(e.Message);
        }

        lock (_gate)
        {
            var saved = Load();
            if (quota.Source == QuotaSource.Live && quota.Windows.Count > 0)
            {
                saved[tool.Id] = quota;
                Save(saved);
                return quota;
            }
            return saved.TryGetValue(tool.Id, out var last) ? FromCache(last, DateTimeOffset.Now) ?? quota : quota;
        }
    }

    /// <summary>Xóa số đã lưu khi đăng xuất, vì lần sau có thể là tài khoản khác.</summary>
    public void Forget(string toolId)
    {
        lock (_gate)
        {
            var saved = Load();
            if (saved.Remove(toolId)) Save(saved);
        }
    }

    /// <summary>Bỏ chu kỳ đã qua giờ đặt lại, vì con số cũ không còn đúng.</summary>
    public static Quota? FromCache(Quota last, DateTimeOffset now)
    {
        var windows = last.Windows.Where(w => w.ResetsAt is null || w.ResetsAt > now).ToList();
        return windows.Count == 0 ? null : last with { Windows = windows, Source = QuotaSource.Cached };
    }

    private Dictionary<string, Quota> Load() => JsonStore.Load<Dictionary<string, Quota>>(paths.Quota) ?? [];

    private void Save(Dictionary<string, Quota> quotas)
    {
        try { JsonStore.Save(paths.Quota, quotas); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // chỉ là bộ nhớ đệm
    }
}

/// <summary>Đổi số liệu của từng hãng về phần còn lại.</summary>
public static class QuotaMath
{
    public static double RemainingFromUsed(double used) => Math.Clamp(100 - used, 0, 100);

    /// <summary>Nhận cả giây lẫn mili giây. Số giây của năm 5138 mới vượt ngưỡng này.</summary>
    public static DateTimeOffset? FromUnix(double? value) => value switch
    {
        null or <= 0 => null,
        > 100_000_000_000_000 => null,
        > 100_000_000_000 => DateTimeOffset.FromUnixTimeMilliseconds((long)value).ToLocalTime(),
        _ => DateTimeOffset.FromUnixTimeSeconds((long)value).ToLocalTime()
    };

    public static string WindowName(double? minutes) => minutes switch
    {
        null or <= 0 => T("Hạn mức"),
        >= 1440 when minutes % 1440 == 0 => T($"{minutes / 1440:0} ngày"),
        >= 60 when minutes % 60 == 0 => T($"{minutes / 60:0} giờ"),
        _ => T($"{minutes:0} phút")
    };

    /// <summary>Kết quả của Codex <c>account/rateLimits/read</c>: trả về phần đã dùng.</summary>
    public static List<QuotaWindow> FromCodex(JsonElement result)
    {
        var limits = new List<JsonElement>();
        if (result.Get("rateLimitsByLimitId") is { ValueKind: JsonValueKind.Object } byId)
            limits.AddRange(byId.EnumerateObject().Select(p => p.Value).Where(v => v.ValueKind == JsonValueKind.Object));
        if (limits.Count == 0 && result.Get("rateLimits") is { } single) limits.Add(single);

        var windows = new List<QuotaWindow>();
        foreach (var limit in limits)
        {
            var prefix = limits.Count > 1 && (limit.GetText("limitName") ?? limit.GetText("limitId")) is { } name ? name + " · " : "";
            foreach (var key in new[] { "primary", "secondary" })
            {
                if (limit.Get(key) is not { } window || window.GetNumber("usedPercent") is not { } used) continue;
                windows.Add(new QuotaWindow(prefix + WindowName(window.GetNumber("windowDurationMins")),
                    RemainingFromUsed(used), FromUnix(window.GetNumber("resetsAt"))));
            }
        }
        return windows;
    }

    /// <summary>Kết quả của <c>agy usage --json</c>: trả về phần còn lại, từ 0 đến 1.</summary>
    public static List<QuotaWindow> FromAntigravity(JsonElement result)
    {
        var windows = new List<QuotaWindow>();
        if (result.Get("command")?.Get("data")?.Get("groups") is not { ValueKind: JsonValueKind.Array } groups) return windows;
        foreach (var group in groups.EnumerateArray())
        {
            if (group.Get("buckets") is not { ValueKind: JsonValueKind.Array } buckets) continue;
            var prefix = groups.GetArrayLength() > 1 && group.GetText("name") is { } name ? name + " · " : "";
            foreach (var bucket in buckets.EnumerateArray())
            {
                if (bucket.GetNumber("remaining_fraction") is not { } left || left is < 0 or > 1) continue;
                var window = bucket.GetText("window") == "weekly" ? T("7 ngày") : bucket.GetText("name") ?? T("Hạn mức");
                windows.Add(new QuotaWindow(prefix + window, left * 100, ReadTime(bucket.GetText("reset_time"))));
            }
        }
        return windows;
    }

    /// <summary>Trường <c>usage_report.rate_limits</c> của Claude: trả về phần đã dùng, từ 0 đến 100.</summary>
    public static List<QuotaWindow> FromClaude(JsonElement rateLimits)
    {
        var windows = new List<QuotaWindow>();
        if (rateLimits.Get("limits") is not { ValueKind: JsonValueKind.Array } limits) return windows;
        foreach (var limit in limits.EnumerateArray())
        {
            // Hạn mức riêng của từng mô hình chưa rõ cách ghi tên, nên chưa hiện.
            var name = limit.GetText("kind") switch { "session" => T("5 giờ"), "weekly_all" => T("7 ngày"), _ => null };
            if (name is null || limit.GetNumber("percent") is not { } used) continue;
            windows.Add(new QuotaWindow(name, RemainingFromUsed(used), ReadTime(limit.GetText("resets_at"))));
        }
        return windows;
    }

    private static DateTimeOffset? ReadTime(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, out var time) ? time.ToLocalTime() : null;
}
