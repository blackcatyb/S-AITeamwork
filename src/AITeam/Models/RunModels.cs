namespace AITeam.Models;

// ----- Trạng thái thư mục và thay đổi -----

public enum ChangeKind { New, Modified, Deleted }

/// <summary>Một file thay đổi trong lần chạy. Path là đường dẫn tương đối, dùng dấu "/".</summary>
/// <param name="AfterHash">Mã băm ngay sau khi chạy xong, để biết người dùng có tự sửa thêm không.</param>
/// <param name="By">Tên AI đã tạo hoặc sửa file, chỉ biết ở chế độ Chia nhóm.</param>
public sealed record FileChange(string Path, ChangeKind Kind, string? AfterHash = null, string? By = null);

/// <param name="Hash">Null khi lần chạy không sao lưu.</param>
public sealed record FileEntry(string Path, long Size, DateTime ModifiedUtc, string? Hash = null);

/// <summary>Danh sách file và thư mục tại một thời điểm.</summary>
public sealed record FolderState(List<FileEntry> Files, List<string> Folders)
{
    public long TotalSize => Files.Sum(f => f.Size);
}

public sealed class Snapshot
{
    public Guid RunId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;

    /// <summary>False khi người dùng chọn không sao lưu: chỉ biết file nào đổi, không khôi phục được.</summary>
    public bool HasContent { get; set; }

    public FolderState State { get; set; } = new([], []);
}

// ----- Lần chạy -----

/// <summary>Waiting: chờ duyệt kế hoạch. Incomplete: đã chạy hết các bước nhưng còn lỗi hoặc thiếu ảnh.</summary>
public enum RunStatus { Running, Done, Failed, Stopped, Waiting, Incomplete }

/// <summary>Sổ ghi các lần chạy của dự án, dùng cho hoàn tác.</summary>
public sealed class RunRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConversationId { get; set; }
    public string Title { get; set; } = "";
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.Now;
    public RunStatus Status { get; set; } = RunStatus.Running;
    public List<FileChange> Changes { get; set; } = [];
    public bool Undone { get; set; }

    /// <summary>Thư mục do lần chạy này tạo ra, để hoàn tác bỏ đi khi đã trống.</summary>
    public List<string> NewFolders { get; set; } = [];

    public bool HasBackup { get; set; }

    /// <summary>
    /// Lần chạy Chia nhóm: Changes được ghi ngay khi chép từng file và chỉ gồm file do ứng dụng chép,
    /// nên không được tính lại bằng cách so sánh cả thư mục.
    /// </summary>
    public bool IsTeam { get; set; }
}

/// <summary>Part và Merge chỉ có ở chế độ Chia nhóm: một phần việc, và bước ghép sản phẩm.</summary>
public enum StepKind { Backup, Plan, Code, Images, Review, Fix, Part, Merge }

/// <summary>Blocked: chờ phần khác xong trước, chỉ còn trong dữ liệu của bản 1.13 trở về trước. Deciding: chờ người dùng quyết định.</summary>
public enum StepState { Waiting, Running, Done, Failed, Stopped, NotRun, Blocked, Deciding }

public sealed class RunStep
{
    public StepKind Kind { get; set; }

    /// <summary>Vòng sửa lỗi: 0 là lần đầu.</summary>
    public int Round { get; set; }

    /// <summary>Mã phần việc hoặc TeamRun.LeadId, ở chế độ Chia nhóm khi Kind là Part, Merge hoặc Fix.</summary>
    public string? PartId { get; set; }

    public string Name { get; set; } = "";
    public string Worker { get; set; } = "";

    /// <summary>Con số đếm được thật, ví dụ "3/12" ảnh.</summary>
    public string? Progress { get; set; }

    public StepState State { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
}

/// <summary>Một dòng trong "Xem chi tiết".</summary>
/// <param name="PartId">Mã phần việc mà dòng này thuộc về, ở chế độ Chia nhóm.</param>
public sealed record RunDetail(string Text, string? Output = null, string? PartId = null);

/// <summary>Nội dung khối tiến độ trong hội thoại, được lưu cùng cuộc trò chuyện.</summary>
public sealed class RunInfo
{
    public Guid RunId { get; set; }
    public RunStatus Status { get; set; } = RunStatus.Running;
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset? FinishedAt { get; set; }
    public List<RunStep> Steps { get; set; } = [];
    public List<RunDetail> Details { get; set; } = [];
    public string Summary { get; set; } = "";

    /// <summary>File chính để mở, đường dẫn tương đối.</summary>
    public string? Product { get; set; }

    /// <summary>Thời gian đã chạy trước khi dừng lại chờ duyệt kế hoạch.</summary>
    public TimeSpan Worked { get; set; }

    /// <summary>Đã dừng vì người dùng gửi tin nhắn đổi hướng. Việc được làm tiếp ở khối sau.</summary>
    public bool Redirected { get; set; }

    /// <summary>Mức đã tốn của từng công cụ.</summary>
    public List<ToolUsage> Usage { get; set; } = [];

    /// <summary>Lời nhắc khi có một bước chạy lâu hơn hẳn các bước khác, hoặc rỗng.</summary>
    public string SlowHint { get; set; } = "";

    /// <summary>Yêu cầu và phần đã xong, để chạy lại từng bước. Null ở chế độ Nhanh.</summary>
    public RunJob? Job { get; set; }

    /// <summary>Yêu cầu của chế độ Nhanh, để đổi hướng hoặc làm tiếp. Null ở chế độ khác và trong dữ liệu của bản cũ.</summary>
    public RunJob? FastJob { get; set; }

    /// <summary>Chế độ Nhanh và Đầy đủ: những lượt gọi đã dừng vì hết hạn mức. Chế độ Chia nhóm giữ trong Team.</summary>
    public List<QuotaStop> Quotas { get; set; } = [];

    /// <summary>Bảng phân công đang làm và trạng thái từng phần. Null khi chưa bấm Bắt đầu làm, hoặc ở chế độ khác.</summary>
    public TeamRun? Team { get; set; }
}

/// <summary>Số lượt gọi một công cụ và hạn mức còn lại trước, sau lần chạy.</summary>
public sealed class ToolUsage
{
    public string ToolId { get; set; } = "";
    public string Name { get; set; } = "";
    public int Calls { get; set; }

    /// <summary>Đã đọc xong hạn mức sau lần chạy.</summary>
    public bool Measured { get; set; }

    /// <summary>Rỗng khi không đọc được. Khi đó phải ghi "Không rõ", không được đoán.</summary>
    public List<QuotaWindow> Before { get; set; } = [];
    public List<QuotaWindow> After { get; set; } = [];
}

// ----- Trao đổi với công cụ AI -----

/// <summary>Part: làm hoặc sửa một phần việc trong bản sao riêng. Merge: trưởng nhóm ghép hoặc sửa chỗ nối, cũng trong bản sao.</summary>
public enum AiTask { Write, Plan, Review, Image, Fix, TeamPlan, Part, Merge }

public sealed record RunRequest
{
    public AiTask Task { get; init; }

    /// <summary>Lập kế hoạch và rà soát không được sửa file.</summary>
    public bool IsReadOnly => Task is AiTask.Plan or AiTask.Review or AiTask.TeamPlan;

    public required string Prompt { get; init; }
    public required string Folder { get; init; }
    public required ToolChoice Choice { get; init; }
    public ModelInfo? Model { get; init; }

    /// <summary>Mã phiên cần tiếp tục, hoặc null để mở phiên mới.</summary>
    public string? SessionId { get; init; }

    public IReadOnlyList<string> Attachments { get; init; } = [];

    /// <summary>Quyền người dùng cho phép. Bước chỉ đọc và bước vẽ ảnh luôn là Edit.</summary>
    public ProjectAccess Access { get; init; }

    public bool CanRun => Access != ProjectAccess.Edit;
    public bool CanTest => Access == ProjectAccess.Test;
}

/// <summary>Sự kiện chung mà mọi công cụ phát ra trong lúc chạy.</summary>
public abstract record AiEvent;

public sealed record SessionStarted(string SessionId) : AiEvent;

/// <summary>Bắt đầu một đoạn trả lời mới.</summary>
public sealed record AnswerStarted : AiEvent;

public sealed record AnswerText(string Text) : AiEvent;

/// <summary>Test: mở sản phẩm và thao tác trên cửa sổ của nó.</summary>
public enum ActivityKind { Thinking, Read, Search, Create, Edit, Write, Delete, Command, Web, Test, Other }

public enum ActivityState { Started, Done, Failed }

/// <param name="Id">Để ghép lúc bắt đầu với lúc kết thúc của cùng một thao tác.</param>
/// <param name="Target">Đường dẫn file hoặc câu lệnh, tùy loại.</param>
public sealed record Activity(string Id, ActivityKind Kind, ActivityState State, string? Target = null, string? Output = null) : AiEvent;

public enum RunFailure { None, NotLoggedIn, OutOfQuota, SessionMissing, BadOutput, Incomplete, Other }

public sealed record RunResult
{
    public RunFailure Failure { get; init; }

    /// <summary>Lời báo lỗi của CLI, chỉ hiện trong "Xem chi tiết".</summary>
    public string? Detail { get; init; }

    /// <summary>Giờ hạn mức được đặt lại, nếu CLI cho biết.</summary>
    public DateTimeOffset? ResetsAt { get; init; }

    /// <summary>Số thao tác bị từ chối vì vượt quyền được cấp.</summary>
    public int DeniedActions { get; init; }

    /// <summary>Ảnh mà công cụ tự lưu ngoài thư mục làm việc, mới nhất nằm đầu.</summary>
    public IReadOnlyList<string> Images { get; init; } = [];
}
