using System.Reflection;

namespace AITeam.Models;

public sealed record AboutLine(string Name, string Text);

/// <summary>Thông tin ở thẻ Giới thiệu. Thêm chức năng mới thì cập nhật dòng "Tính năng chính" và README.</summary>
public static class AboutInfo
{
    /// <summary>Lấy từ file .exe. Script "Xuat ban.cmd" tự tăng số này mỗi lần xuất bản.</summary>
    public static string Version =>
        typeof(AboutInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? T("Không rõ");

    private const string Repository = "https://github.com/blackcatyb/S-AITeamwork";

    /// <summary>Trang hướng dẫn trên GitHub, theo ngôn ngữ ứng dụng đang dùng. Đổi tên file trong docs thì sửa cả ở đây.</summary>
    public static Uri Guide(bool english) => new($"{Repository}/blob/main/docs/{(english ? "USER-GUIDE.md" : "HUONG-DAN.md")}");

    /// <summary>Trang tải bộ cài mới nhất.</summary>
    public static Uri Releases => new($"{Repository}/releases/latest");

    public static IReadOnlyList<AboutLine> Lines =>
    [
        new(T("Phần mềm"), "S-AITeamwork"),
        new(T("Phiên bản"), Version),
        new(T("Nhà phát triển"), T("Vũ Hà Sơn")),
        new(T("Thông tin liên hệ"), "vuhason91@gmail.com"),
        new(T("Tính năng chính"), string.Join('\n',
            T("• Giao việc cho Claude, ChatGPT và Antigravity ngay trên thư mục trong máy"),
            T("• Chế độ Nhanh, và chế độ Đầy đủ: lập kế hoạch, viết code, tạo ảnh, rà soát, sửa lỗi"),
            T("• Chế độ Chia nhóm: trưởng nhóm AI phân công, bạn duyệt, mọi AI làm cùng lúc, rồi ghép, rà soát và sửa lỗi"),
            T("• AI hết hạn mức thì tự làm tiếp việc dở khi hạn mức được đặt lại, ở cả ba chế độ, có thông báo của Windows"),
            T("• Chọn sẵn AI dự phòng cho từng phần, hoặc giao phần đang dở cho AI khác làm nốt"),
            T("• Gửi tiếp khi AI đang làm: chờ lượt hoặc chuyển hướng, có gợi ý tin nhắn tiếp theo"),
            T("• Cho AI toàn quyền trong thư mục dự án, tự mở và thử sản phẩm khi bạn cho phép"),
            T("• Tự sao lưu trước mỗi lần chạy, xem thay đổi và hoàn tác"),
            T("• Xem hạn mức còn lại và mức đã tốn mỗi lần chạy, chọn mô hình và mức sử dụng cho từng việc"),
            T("• Tự khởi động cùng Windows, thu nhỏ và chạy nền dưới khay hệ thống, xếp hàng chờ"),
            T("• Cài công cụ AI chính hãng và đăng nhập ngay trong ứng dụng"),
            T("• Báo khi có bản mới, bấm Cập nhật để tải, kiểm tra và cài"),
            T("• Giao diện tiếng Việt và tiếng Anh"))),
        new(T("Yêu cầu hệ thống"), string.Join('\n',
            T("• Windows 10 (bản 1809 trở lên) hoặc Windows 11, 64-bit"),
            T("• RAM 4 GB, nên có 8 GB"),
            T("• Ổ cứng trống 2 GB cho ứng dụng và ba công cụ AI, chưa tính bản sao lưu dự án"),
            T("• Có Internet và tài khoản của ít nhất một hãng AI"))),
        new(T("Loại bản quyền"), T("Miễn phí, mã nguồn mở theo giấy phép MIT"))
    ];
}
