namespace AITeam.Models;

/// <param name="Broken">Có file trên máy nhưng không chạy được, nên cài lại có thể sửa được.</param>
public sealed record ToolDetection(bool Installed, string? Version = null, string? Path = null, string? Problem = null, bool Broken = false);

public enum AuthState { Unknown, LoggedOut, LoggedIn }

public sealed record AuthStatus(AuthState State, string? Account = null, string? Problem = null);

/// <summary>Mô hình và các mức sử dụng mà nó thật sự hỗ trợ.</summary>
public sealed record ModelInfo
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public List<string> Efforts { get; init; } = [];
    public string? DefaultEffort { get; init; }
    public bool IsDefault { get; init; }

    /// <summary>Lời lưu ý của hãng cho từng mức, ví dụ mức nào tốn nhiều hạn mức.</summary>
    public Dictionary<string, string> EffortNotes { get; init; } = [];

    /// <summary>True khi mức nằm sẵn trong tên, ví dụ "gemini-4-neon" + "-high".</summary>
    public bool EffortInName { get; init; }
}

public enum QuotaSource { Unavailable, Live, Cached }

/// <summary>Một chu kỳ hạn mức. Luôn là phần CÒN LẠI, từ 0 đến 100.</summary>
public sealed record QuotaWindow(string Name, double RemainingPercent, DateTimeOffset? ResetsAt);

public sealed record Quota
{
    public List<QuotaWindow> Windows { get; init; } = [];
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.Now;
    public QuotaSource Source { get; init; } = QuotaSource.Unavailable;

    /// <summary>Lý do không đọc được, viết cho người dùng.</summary>
    public string? Problem { get; init; }

    public static Quota Unknown(string problem) => new() { Problem = problem };
}

/// <summary>Thông tin CLI gửi ra trong lúc chờ đăng nhập.</summary>
/// <param name="Url">Trang đăng nhập, nếu CLI cho biết.</param>
/// <param name="SubmitCode">Khác null khi hãng yêu cầu dán mã xác nhận.</param>
public sealed record LoginUpdate(Uri? Url = null, Func<string, Task>? SubmitCode = null);

/// <summary>Lỗi có nội dung hiện thẳng được cho người dùng.</summary>
public sealed class ToolException(string message) : Exception(message);
