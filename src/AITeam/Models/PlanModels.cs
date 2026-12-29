namespace AITeam.Models;

/// <summary>Kế hoạch do AI lập, đã được kiểm tra trước khi dùng.</summary>
public sealed record Plan
{
    public string Summary { get; init; } = "";
    public string ProductType { get; init; } = "other";

    /// <summary>File chính để mở, đường dẫn tương đối.</summary>
    public string? Entry { get; init; }

    public IReadOnlyList<string> CodeTasks { get; init; } = [];
    public IReadOnlyList<PlannedImage> Images { get; init; } = [];
    public IReadOnlyList<string> Acceptance { get; init; } = [];
}

public sealed record PlannedImage(string File, int Width, int Height, bool Transparent, string Description);

public enum Severity { High, Medium, Low }

/// <param name="Part">Chỉ có ở chế độ Chia nhóm: phần phụ trách sửa lỗi này.</param>
public sealed record ReviewIssue(Severity Severity, string? File, string Problem, string? Suggestion, string? Part = null);

public sealed record Review(IReadOnlyList<ReviewIssue> Issues)
{
    /// <summary>Lỗi phải sửa. Lỗi nhẹ chỉ là góp ý.</summary>
    public IEnumerable<ReviewIssue> Blocking() => Issues.Where(i => i.Severity != Severity.Low);
}

/// <summary>
/// Yêu cầu và những phần đã làm xong, được lưu cùng khối tiến độ để chạy lại từ đúng bước bị hỏng.
/// Không sửa tại chỗ mà tạo bản mới bằng "with", nên luồng nền và giao diện dùng chung được.
/// </summary>
public sealed record RunJob
{
    public string Request { get; init; } = "";
    public IReadOnlyList<string> Attachments { get; init; } = [];

    /// <summary>Người dùng đã hoàn tác trước yêu cầu này, nên AI phải đọc lại file.</summary>
    public bool Reverted { get; init; }

    /// <summary>Lượt viết code hoặc sửa lỗi trước đó dừng giữa chừng, nên AI phải làm nốt từ các file đang có.</summary>
    public bool Resumes { get; init; }

    /// <summary>Yêu cầu của chế độ Chia nhóm. Bảng phân công nằm ở tin nhắn riêng, vì người dùng còn sửa.</summary>
    public bool IsTeam { get; init; }

    /// <summary>Các tin nhắn đổi hướng người dùng gửi trong lúc AI đang làm, cũ nhất nằm đầu.</summary>
    public IReadOnlyList<string> Steers { get; init; } = [];

    /// <summary>Nhờ AI gợi ý việc làm tiếp ở cuối câu trả lời.</summary>
    public bool WantsIdeas { get; init; }

    public Plan? Plan { get; init; }
    public bool SkipImages { get; init; }
    public bool SkipReview { get; init; }

    public bool CodeDone { get; init; }
    public IReadOnlyList<string> ImagesDone { get; init; } = [];

    /// <summary>Kết quả rà soát mới nhất. Null khi chưa rà soát, hoặc vừa sửa xong nên phải rà soát lại.</summary>
    public Review? Review { get; init; }

    /// <summary>Số vòng sửa lỗi đã làm.</summary>
    public int FixRounds { get; init; }

    /// <summary>Các file đã thay đổi từ đầu yêu cầu, qua mọi lần chạy lại.</summary>
    public IReadOnlyList<string> Files { get; init; } = [];

    /// <summary>Các lần chạy đã ghi file cho yêu cầu này. Hoàn tác một lần thì không chạy tiếp được nữa.</summary>
    public IReadOnlyList<Guid> Runs { get; init; } = [];

    public bool NeedsCode() => !CodeDone && Plan is not null && Plan.CodeTasks.Count + Steers.Count > 0;

    public List<PlannedImage> MissingImages() =>
        Plan is null || SkipImages ? [] : [.. Plan.Images.Where(i => !ImagesDone.Contains(i.File, StringComparer.OrdinalIgnoreCase))];
}
