using System.IO;
using AITeam.Models;
using AITeam.Services;
using AITeam.ViewModels;

namespace AITeam.Tests;

/// <summary>Tóm tắt thay đổi ở lần mở đầu sau khi cập nhật.</summary>
public sealed class WhatsNewTests
{
    private const string Guide = """
        # Hướng dẫn
        **9.9.9** (chỗ khác)
        - không phải lịch sử

        ## Lịch sử cập nhật

        **1.3.0** (3/1/2027)
        - Ba **đậm**
        - Ba nữa
        <!-- ảnh: team-assign-vi.png | Bảng phân công -->

        **1.2.0** (2/1/2027)
        - Hai

        **1.1.0** (1/1/2027)
        - Một

        **1.0.0**: bản đầu tiên.

        ## Tự build
        - không lấy
        """;

    private static readonly IReadOnlyList<VersionNotes> History = VersionHistory.Parse(Guide, english: false);

    [Fact]
    public void Doc_dung_phan_lich_su()
    {
        Assert.Equal(["1.3.0", "1.2.0", "1.1.0", "1.0.0"], History.Select(v => v.Version.ToString()));
        Assert.Equal(("(3/1/2027)", 3), (History[0].Date, History[0].Lines.Count));
        Assert.Empty(History[^1].Lines);
    }

    [Theory]
    [InlineData("1.2.0", "1.3.0", "1.3.0")]
    [InlineData("1.1.0", "1.3.0", "1.3.0 1.2.0")] // bỏ qua một bản thì vẫn thấy đủ
    [InlineData("1.1.0", "1.2.0", "1.2.0")]
    [InlineData(null, "1.3.0", "1.3.0")]
    [InlineData("1.3.0", "1.3.0", "")]
    [InlineData("1.3.0", "1.2.0", "")]            // quay về bản cũ
    [InlineData("1.3.0", "1.4.0", "")]            // chưa viết lịch sử
    [InlineData("1.2.0", "Không rõ", "")]
    public void Chon_dung_nhung_ban_vua_nang_cap(string? previous, string current, string expected)
    {
        var text = VersionHistory.Summary(History, previous, current);
        Assert.Equal(expected, string.Join(' ', Markdown.Parse(text ?? "").Where(b => b.Kind == MdKind.Heading).Select(b => b.Text.Split(' ')[1])));
        Assert.Equal(expected.Length == 0, text is null);
    }

    [Fact]
    public void Nhay_qua_nhieu_ban_thi_chi_hien_nam_ban_va_noi_ro()
    {
        var many = Enumerable.Range(1, 9).Reverse().Select(i => new VersionNotes(new Version(1, i, 0), "", ["- x"])).ToList();
        var text = VersionHistory.Summary(many, "1.1.0", "1.9.0")!;
        Assert.Equal(5, text.Split("### ").Length - 1);
        Assert.Contains("Lịch sử cập nhật", text);
    }

    /// <summary>Hai file hướng dẫn phải có cùng các bản, và bản đang build phải có trong đó, nếu không người dùng cập nhật xong không thấy gì.</summary>
    [Fact]
    public void Hai_huong_dan_co_du_va_giong_nhau_cac_ban()
    {
        var (vietnamese, english) = (VersionHistory.Load(false), VersionHistory.Load(true));
        Assert.Equal(vietnamese.Select(v => (v.Version, v.Lines.Count)), english.Select(v => (v.Version, v.Lines.Count)));
        Assert.Equal(vietnamese.Select(v => v.Version).OrderDescending(), vietnamese.Select(v => v.Version));
        Assert.Contains(vietnamese, v => v.Version == Version.Parse(AboutInfo.Version) && v.Lines.Count > 0);
    }

    private static MainViewModel Open(TempFolder temp, FakeDialogs dialogs, Action<AppSettings> set)
    {
        var paths = new AppPaths(temp.Sub("dữ liệu"));
        var settings = JsonStore.Load<AppSettings>(paths.Settings) ?? new AppSettings();
        set(settings);
        JsonStore.Save(paths.Settings, settings);
        return ProjectTests.CreateMain(paths, dialogs);
    }

    [Fact]
    public Task Chi_hien_mot_lan_sau_khi_cap_nhat() => Ui.Run(() =>
    {
        using var temp = new TempFolder();
        var dialogs = new FakeDialogs();
        var main = Open(temp, dialogs, s => s.LastVersion = "1.0.0");
        main.ShowWhatsNew();
        main.ShowWhatsNew();
        Assert.Contains(AboutInfo.Version, Assert.Single(dialogs.Texts));
        Open(temp, dialogs, _ => { }).ShowWhatsNew(); // mở lại
        Assert.Single(dialogs.Texts);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(false, 0)] // vừa cài lần đầu: không có gì để so
    [InlineData(true, 1)]  // đã dùng bản cũ chưa biết ghi số phiên bản
    public Task Phan_biet_nguoi_moi_va_nguoi_nang_cap_tu_ban_cu(bool used, int shown) => Ui.Run(() =>
    {
        using var temp = new TempFolder();
        var dialogs = new FakeDialogs();
        var main = Open(temp, dialogs, s => s.PrivacyNoticeShown = used);
        main.ShowWhatsNew();
        Assert.Equal(shown, dialogs.Texts.Count);
        Assert.Equal(AboutInfo.Version, main.Settings.LastVersion);
        return Task.CompletedTask;
    });

    [Fact]
    public void Anh_minh_hoa_nam_dung_ban_va_chi_nhan_anh_cua_ung_dung()
    {
        var blocks = Markdown.Parse(VersionHistory.All(History));
        Assert.Equal(new MdBlock(MdKind.Image, "Bảng phân công", Marker: "team-assign-vi.png"), Assert.Single(blocks, b => b.Kind == MdKind.Image));
        string[] others = ["![a](https://example.com/a.png)", "![a](C:/a.png)", "![a](app:thu-muc/a.png)", "![a](a.png)"];
        Assert.All(others, text => Assert.DoesNotContain(Markdown.Parse(text), b => b.Kind == MdKind.Image));
    }

    /// <summary>Ảnh nêu trong lịch sử phải được nhúng vào ứng dụng, và đúng ngôn ngữ.</summary>
    [Theory]
    [InlineData(false, "-vi.png")]
    [InlineData(true, "-en.png")]
    public Task Moi_anh_trong_lich_su_deu_hien_duoc(bool english, string ending) => Ui.Run(() =>
    {
        var text = VersionHistory.All(VersionHistory.Load(english));
        var images = Markdown.Parse(text).Where(b => b.Kind == MdKind.Image).ToList();
        Assert.NotEmpty(images);
        Assert.All(images, i => Assert.EndsWith(ending, i.Marker));
        var view = new AITeam.Views.MarkdownView { Text = text };
        Assert.Equal(images.Count, view.Document.Blocks.OfType<System.Windows.Documents.BlockUIContainer>().Count());
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("đậm", "1.3.0")]
    [InlineData("DAM ba", "1.3.0")]          // không dấu, đảo thứ tự, chữ nằm trong dấu **
    [InlineData("phân công", "1.3.0")]       // mô tả của ảnh
    [InlineData("team-assign", "")]          // tên file ảnh thì không tính
    [InlineData("1.2", "1.2.0")]
    [InlineData("v1.2.0", "1.2.0")]
    [InlineData("  ", "1.3.0 1.2.0 1.1.0")]  // chưa gõ gì thì hiện tất cả
    [InlineData("không lấy", "")]
    public void Tim_trong_lich_su(string query, string expected) =>
        Assert.Equal(expected, string.Join(' ', Markdown.Parse(VersionHistory.Search(History, query)).Where(b => b.Kind == MdKind.Heading).Select(b => b.Text.Split(' ')[1])));

    [Fact]
    public void Tim_thi_noi_ban_som_nhat_va_chi_hien_dong_khop()
    {
        var history = VersionHistory.Parse("## Lịch sử cập nhật\n**1.3.0** (c)\n- sửa thông báo\n- việc khác\n**1.2.0** (b)\n- khác\n**1.1.0** (a)\n- thêm thông báo\n", english: false);
        var text = VersionHistory.Search(history, "thong bao");
        Assert.StartsWith("Tìm thấy ở 2 phiên bản, sớm nhất là bản 1.1.0.", text);
        Assert.DoesNotContain("khác", text);
    }
}
