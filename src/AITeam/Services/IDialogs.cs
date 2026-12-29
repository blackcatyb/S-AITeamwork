using AITeam.Models;
using AITeam.ViewModels;

namespace AITeam.Services;

public sealed record NewProjectResult(string Name, string Folder);

/// <summary>Các hộp thoại mà ViewModel cần. Tách riêng để kiểm thử không phải mở cửa sổ.</summary>
public interface IDialogs
{
    /// <summary>Tạo xong thư mục mới trả về kết quả, hoặc null nếu người dùng hủy.</summary>
    NewProjectResult? NewProject(AppSettings settings);

    string? PickFolder(string title);

    /// <summary>Trả về vị trí nút được bấm trong <paramref name="buttons"/>, hoặc -1 nếu đóng hộp thoại.</summary>
    int Ask(string title, string message, params string[] buttons);

    string? AskText(string title, string label, string value);

    void ShowSettings(BackupListViewModel backups, AppUpdateViewModel update);

    /// <summary>Có cửa sổ phụ đang mở, ví dụ Cài đặt, nên chưa nên đóng ứng dụng.</summary>
    bool HasOpenWindow { get; }

    /// <summary>Cửa sổ chính đang nằm dưới khay hoặc thu nhỏ, người dùng không nhìn thấy.</summary>
    bool IsOutOfSight { get; }

    /// <summary>Chạy bộ cài đã kiểm tra rồi tắt ứng dụng. Trả về false nếu người dùng chọn không tắt, ném ToolException nếu không chạy được.</summary>
    bool StartInstaller(string file);

    /// <summary>Chạy bộ cài lúc ứng dụng đang thoát, cài xong không mở lại.</summary>
    void StartInstallerOnExit(string file);

    void OpenFolder(string folder);

    void OpenWebPage(Uri page);

    /// <summary>Mở bằng ứng dụng mặc định của Windows. Với file chạy được thì đây là chạy nó.</summary>
    void OpenFile(string file);

    /// <summary>Xem nội dung bằng Notepad, không chạy file.</summary>
    void ViewText(string file);

    IReadOnlyList<string> PickFiles(string title);

    void ShowDiff(string title, string note, IReadOnlyList<DiffLine> lines);

    /// <summary>Đọc một đoạn dài viết theo Markdown.</summary>
    void ShowText(string title, string markdown);

    /// <summary>Sửa bảng phân công. Trả về false nếu người dùng hủy.</summary>
    bool EditTeam(TeamEditViewModel edit);

    /// <summary>Chạy xong khi cửa sổ không ở phía trước thì nháy biểu tượng, không giành tiêu điểm.</summary>
    void NotifyFinished();

    /// <summary>Hiện thông báo của Windows, chỉ khi cửa sổ không ở phía trước.</summary>
    void Notify(string text);

    /// <summary>Đưa cửa sổ lên trước, hoặc nháy biểu tượng nếu Windows không cho.</summary>
    void BringToFront();
}
