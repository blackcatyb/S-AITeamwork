namespace AITeam.Models;

/// <summary>Một dự án gắn với đúng một thư mục trên máy.</summary>
public sealed class Project
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Folder { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public bool IsExpanded { get; set; } = true;

    /// <summary>Đã bỏ khỏi danh sách. Vẫn giữ lại để mở lại thư mục là thấy lịch sử cũ.</summary>
    public bool Removed { get; set; }

    /// <summary>Các file có thể chứa mật khẩu mà người dùng đã được cảnh báo và đồng ý, để không hỏi lại mỗi lần.</summary>
    public List<string> AcceptedSecrets { get; set; } = [];

    public ProjectAccess Access { get; set; }
}

/// <summary>
/// Quyền của AI trong thư mục dự án, do người dùng chọn cho từng dự án.
/// Edit: chỉ tạo và sửa file. Full: thêm quyền chạy lệnh trong thư mục. Test: thêm quyền mở sản phẩm và thao tác chuột, bàn phím để thử.
/// </summary>
public enum ProjectAccess { Edit, Full, Test }

/// <summary>Gửi tin nhắn khi AI đang làm việc trong chính cuộc đó. Queue: chờ xong rồi làm. Steer: dừng việc đang làm và đổi hướng ngay.</summary>
public enum FollowUp { Queue, Steer }

/// <summary>Các loại việc mà người dùng chọn AI riêng. Lead (trưởng nhóm) chỉ dùng ở chế độ Chia nhóm.</summary>
public enum TaskRole { Code, Image, Review, Lead }

/// <summary>Team là chế độ Chia nhóm.</summary>
public enum RunMode { Full, Fast, Team }

/// <summary>Công cụ, mô hình và mức sử dụng cho một việc. Null nghĩa là "Mặc định".</summary>
public sealed record ToolChoice
{
    public string ToolId { get; init; } = "";
    public string? Model { get; init; }
    public string? Effort { get; init; }
}

public sealed class RoleChoices
{
    public ToolChoice Code { get; set; } = new() { ToolId = "claude" };
    public ToolChoice Image { get; set; } = new() { ToolId = "codex" };
    public ToolChoice Review { get; set; } = new() { ToolId = "antigravity" };

    public ToolChoice Lead { get; set; } = new() { ToolId = "claude", Effort = "high" };

    public ToolChoice Get(TaskRole role) => role switch
    {
        TaskRole.Code => Code,
        TaskRole.Image => Image,
        TaskRole.Lead => Lead,
        _ => Review
    };

    public void Set(TaskRole role, ToolChoice choice)
    {
        switch (role)
        {
            case TaskRole.Code: Code = choice; break;
            case TaskRole.Image: Image = choice; break;
            case TaskRole.Lead: Lead = choice; break;
            default: Review = choice; break;
        }
    }

    /// <summary>ToolChoice không đổi được sau khi tạo, nên chỉ cần chép tham chiếu.</summary>
    public RoleChoices Copy() => new() { Code = Code, Image = Image, Review = Review, Lead = Lead };
}

public enum MessageKind { User, Assistant, Notice, Error, Run, Plan, Review, Team }

public sealed class ChatMessage
{
    public MessageKind Kind { get; set; }
    public string Text { get; set; } = "";
    public DateTimeOffset At { get; set; } = DateTimeOffset.Now;

    /// <summary>File gửi kèm: đường dẫn bản chép trong dữ liệu của ứng dụng.</summary>
    public List<string> Attachments { get; set; } = [];

    /// <summary>Chỉ có khi Kind là Run.</summary>
    public RunInfo? Run { get; set; }

    /// <summary>Chỉ có khi Kind là Plan.</summary>
    public Plan? Plan { get; set; }

    /// <summary>Chỉ có khi Kind là Review.</summary>
    public Review? Review { get; set; }

    /// <summary>Chỉ có khi Kind là Team.</summary>
    public TeamRun? Team { get; set; }
}

/// <summary>Yêu cầu đã gửi khi một việc khác đang chạy, chờ tới lượt.</summary>
public sealed class QueuedRequest
{
    public string Text { get; set; } = "";
    public List<string> Attachments { get; set; } = [];
    public RunMode Mode { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.Now;

    /// <summary>Gửi lúc chính cuộc này đang chạy, nên phải chờ cả kế hoạch của nó được duyệt và làm xong.</summary>
    public bool FollowsRun { get; set; }
}

/// <summary>Một cuộc trò chuyện. Mỗi cuộc được lưu trong một file JSON riêng.</summary>
public sealed class Conversation
{
    private const string VietnameseTitle = "Trò chuyện mới";
    public static string DefaultTitle => T("Trò chuyện mới");

    /// <summary>Chưa được đặt tên. Tên có sẵn có thể được lưu từ lúc còn dùng ngôn ngữ khác.</summary>
    public static bool IsDefaultTitle(string title) => title == DefaultTitle || title == VietnameseTitle || title == EnglishTitle;
    private const string EnglishTitle = "New chat";

    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public string Title { get; set; } = DefaultTitle;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
    public string Draft { get; set; } = "";
    public RunMode Mode { get; set; } = RunMode.Full;
    public RoleChoices Choices { get; set; } = new();
    public List<ChatMessage> Messages { get; set; } = [];

    /// <summary>File đính kèm cho yêu cầu đang soạn.</summary>
    public List<string> Attachments { get; set; } = [];

    /// <summary>Các việc AI gợi ý làm tiếp sau lần chạy gần nhất.</summary>
    public List<string> Ideas { get; set; } = [];

    /// <summary>Yêu cầu của cuộc này đang nằm trong hàng chờ, hoặc null.</summary>
    public QueuedRequest? Queued { get; set; }

    /// <summary>Mã phiên của từng công cụ, để AI nhớ đúng cuộc trò chuyện này.</summary>
    public Dictionary<string, string> Sessions { get; set; } = [];

    /// <summary>Đã hoàn tác từ lần chạy trước, nên phải nhắc AI đọc lại file.</summary>
    public bool FilesReverted { get; set; }
}

/// <summary>Ba màu người dùng tự chọn, dạng #RRGGBB.</summary>
public sealed record CustomTheme(string Main, string Action, string Background);

/// <summary>Nền sáng hay tối.</summary>
public enum Brightness { System, Light, Dark }

public sealed class AppSettings
{
    /// <summary>"vi" hoặc "en", xem L. Null khi chưa chọn lần nào.</summary>
    public string? Language { get; set; }

    /// <summary>Mặc định theo cài đặt của Windows.</summary>
    public Brightness Brightness { get; set; }

    /// <summary>Mã chủ đề màu, xem ThemePalette.</summary>
    public string Theme { get; set; } = "mac-dinh";
    public CustomTheme? CustomTheme { get; set; }

    public string? LastParentFolder { get; set; }

    /// <summary>Đường dẫn CLI do người dùng tự chọn, theo mã công cụ.</summary>
    public Dictionary<string, string> ToolPaths { get; set; } = [];

    public int StepTimeoutMinutes { get; set; } = 20;

    /// <summary>Số vòng sửa lỗi sau khi rà soát, từ 0 đến 3.</summary>
    public int FixRounds { get; set; } = 2;

    /// <summary>AI hết hạn mức thì tự làm tiếp khi hạn mức được đặt lại, ở cả ba chế độ.</summary>
    public bool AutoResume { get; set; } = true;

    /// <summary>Thông báo của Windows khi một AI hết hạn mức và khi việc dở được làm tiếp xong.</summary>
    public bool NotifyQuota { get; set; } = true;

    /// <summary>Phiên bản ở lần mở gần nhất, để biết khi nào vừa cập nhật xong. Null với bản trước 1.20.0 hoặc khi mới cài.</summary>
    public string? LastVersion { get; set; }

    /// <summary>Mỗi ngày hỏi GitHub một lần xem ứng dụng có bản mới không. Chỉ báo, không tự tải.</summary>
    public bool NotifyNewVersion { get; set; } = true;

    public FollowUp FollowUp { get; set; }

    /// <summary>Nhờ AI gợi ý vài việc làm tiếp ở cuối câu trả lời.</summary>
    public bool SuggestNext { get; set; } = true;

    /// <summary>Lập kế hoạch xong thì chạy luôn, không chờ duyệt.</summary>
    public bool AutoRunPlan { get; set; }
    public RoleChoices LastChoices { get; set; } = new();
    public RunMode LastMode { get; set; } = RunMode.Full;
    public bool PrivacyNoticeShown { get; set; }
    public bool FilePanelVisible { get; set; } = true;

    /// <summary>Khi Windows tự mở ứng dụng lúc khởi động thì nằm sẵn dưới khay, không hiện cửa sổ.</summary>
    public bool StartInTray { get; set; } = true;

    /// <summary>Bấm nút thu nhỏ thì ẩn xuống khay hệ thống.</summary>
    public bool MinimizeToTray { get; set; }

    /// <summary>Bấm nút đóng thì chỉ ẩn cửa sổ, việc đang chạy vẫn tiếp tục.</summary>
    public bool KeepRunning { get; set; }

    /// <summary>Độ rộng hai cột bên, do người dùng kéo.</summary>
    public double SidebarWidth { get; set; } = ColumnWidths.DefaultLeft;
    public double FilePanelWidth { get; set; } = ColumnWidths.DefaultRight;
}
