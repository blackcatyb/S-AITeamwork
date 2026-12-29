using AITeam.Models;

namespace AITeam.Tools;

/// <summary>
/// Giao diện chung cho mọi công cụ AI. Phần giao diện và quy trình chỉ dùng interface này,
/// không viết code riêng cho từng hãng. Lỗi có nội dung cho người dùng được ném dưới dạng ToolException.
/// </summary>
public interface IAiTool
{
    string Id { get; }
    string DisplayName { get; }

    /// <summary>Tên kèm hãng, dùng ở trang kết nối tài khoản.</summary>
    string FullName => DisplayName;

    /// <summary>Trang hướng dẫn cài đặt chính thức.</summary>
    Uri InstallPage { get; }

    /// <summary>Có cài tự động được không.</summary>
    bool CanInstall { get; }

    /// <summary>Tải và cài bản chính hãng. Chỉ gọi sau khi người dùng đồng ý.</summary>
    /// <param name="reinstall">Cài đè lên bản đang có, dùng khi bản đó bị hỏng.</param>
    /// <param name="onProgress">Có thể gọi từ luồng khác.</param>
    Task InstallAsync(bool reinstall, Action<InstallProgress> onProgress, CancellationToken cancel);

    /// <summary>
    /// Số phiên bản mới hơn bản đang dùng. Null khi đã mới nhất, không biết được, hoặc bản này không do winget cài.
    /// Chỉ xem, không tải. Gọi sau DetectAsync, không ném ToolException.
    /// </summary>
    Task<string?> FindUpdateAsync(CancellationToken cancel = default);

    /// <summary>Tải và thay bằng bản mới. Chỉ gọi sau khi người dùng đồng ý và không có việc nào đang chạy.</summary>
    Task UpdateAsync(Action<InstallProgress> onProgress, CancellationToken cancel);

    IWinget Winget { get; }

    /// <summary>Lệnh PowerShell cài đặt ghi trong tài liệu của hãng, dùng khi máy không có winget.</summary>
    string VendorCommand { get; }

    /// <summary>Chạy lệnh trên trong cửa sổ nhìn thấy được. Chỉ gọi sau khi người dùng đã xem lệnh và đồng ý.</summary>
    Task InstallByVendorAsync(CancellationToken cancel);

    /// <summary>Tên miền chính thức được phép mở khi đăng nhập.</summary>
    IReadOnlyList<string> LoginHosts { get; }

    bool OpensBrowserItself { get; }

    /// <summary>Lệnh trạng thái đủ nhẹ để hỏi lại trong lúc chờ đăng nhập.</summary>
    bool CanPollAuthStatus { get; }

    bool CanGenerateImages { get; }

    /// <summary>Chạy được lệnh trong thư mục dự án khi người dùng bật Toàn quyền.</summary>
    bool CanRunCommands { get; }

    /// <summary>Mở được sản phẩm và thao tác để thử, bằng nhóm công cụ kiểm thử của ứng dụng.</summary>
    bool CanTestApps { get; }

    /// <summary>Một câu nói rõ công cụ này được giữ trong thư mục dự án bằng cách nào, để người dùng cân nhắc trước khi bật Toàn quyền.</summary>
    string AccessNote { get; }

    Task<ToolDetection> DetectAsync(CancellationToken cancel = default);

    /// <summary>Không ném ToolException: lỗi được trả về ở AuthStatus.Problem.</summary>
    Task<AuthStatus> GetAuthStatusAsync(CancellationToken cancel = default);

    /// <summary>Chạy đến khi CLI kết thúc luồng đăng nhập. <paramref name="onUpdate"/> có thể được gọi từ luồng nền.</summary>
    Task LoginAsync(Action<LoginUpdate> onUpdate, CancellationToken cancel);

    Task LogoutAsync(CancellationToken cancel = default);

    Task<Quota> GetQuotaAsync(CancellationToken cancel = default);

    /// <summary>Trả về danh sách rỗng nếu CLI không liệt kê được mô hình.</summary>
    Task<IReadOnlyList<ModelInfo>> ListModelsAsync(CancellationToken cancel = default);

    /// <summary>Đổi lựa chọn mô hình và mức sử dụng thành tham số dòng lệnh.</summary>
    IReadOnlyList<string> BuildModelArguments(ToolChoice choice, ModelInfo? model);

    /// <summary>Công cụ có đọc được file đính kèm này không.</summary>
    bool CanReadAttachment(string file);

    /// <summary>
    /// Chạy một yêu cầu, ghi file trực tiếp trong thư mục dự án. <paramref name="onEvent"/> được gọi lần lượt từ luồng nền.
    /// Bị hủy thì mọi tiến trình con đã tắt trước khi OperationCanceledException được ném ra.
    /// </summary>
    Task<RunResult> RunAsync(RunRequest request, Action<AiEvent> onEvent, CancellationToken cancel);
}
