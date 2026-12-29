namespace AITeam.Models;

/// <summary>Một phần việc, giao cho một AI làm trong phạm vi file của nó.</summary>
public sealed record TeamPart
{
    /// <summary>Mã ngắn do trưởng nhóm đặt, ví dụ "logic".</summary>
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";

    /// <summary>Viết code hoặc tạo ảnh.</summary>
    public TaskRole Role { get; init; }
    public ToolChoice Choice { get; init; } = new();

    /// <summary>AI người dùng chọn sẵn để làm tiếp khi AI chính hết hạn mức. Null thì chờ hoặc hỏi người dùng.</summary>
    public ToolChoice? Backup { get; init; }

    /// <summary>Đường dẫn tương đối. Dấu * thay cho bất kỳ chữ nào, kể cả thư mục con.</summary>
    public IReadOnlyList<string> Files { get; init; } = [];
    public IReadOnlyList<string> Tasks { get; init; } = [];
    public IReadOnlyList<string> Acceptance { get; init; } = [];
}
