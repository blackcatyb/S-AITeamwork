using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;
using AITeam.ViewModels;
using Microsoft.Win32;

namespace AITeam.Tests;

/// <summary>Chuyển nơi lưu dữ liệu, khởi động cùng Windows. Dùng khóa registry riêng, xóa sau khi thử.</summary>
public sealed class DataLocationTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly string _key = $@"Software\S-AITeamwork-KiemThu-{Guid.NewGuid():N}";
    private readonly string _old, _new;
    private readonly DataLocation _location;

    public DataLocationTests()
    {
        _old = Path.Combine(_temp.Path, "cũ");
        _new = Path.Combine(_temp.Path, "mới", DataLocation.FolderName);
        _location = new DataLocation(_key, _old, _new);
    }

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_key, throwOnMissingSubKey: false);
        _temp.Dispose();
    }

    private static void Write(string root, string name, string text)
    {
        var file = Path.Combine(root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    [Fact]
    public void May_moi_thi_dung_ngay_noi_mac_dinh() => Assert.Equal(new DataPlan(_new, null), _location.Plan());

    [Fact]
    public void Ban_cu_co_du_lieu_thi_chep_sang_va_giu_nguyen_noi_cu()
    {
        Write(_old, "projects.json", "[]");
        Write(_old, @"projects\a\conversations\1.json", "trò chuyện");
        Write(_old, @"snapshots\a\files\ab\abc", "sao lưu");
        Write(_old, @"temp\rac.txt", "x");
        Write(_old, @"gia-lap\projects.json", "[]");

        var plan = _location.Plan();
        Assert.Equal(new DataPlan(_new, _old), plan);
        DataLocation.Copy(_old, _new);
        _location.Use(_new);

        Assert.Equal("trò chuyện", File.ReadAllText(Path.Combine(_new, @"projects\a\conversations\1.json")));
        Assert.Equal("sao lưu", File.ReadAllText(Path.Combine(_new, @"snapshots\a\files\ab\abc")));
        Assert.False(Directory.Exists(Path.Combine(_new, "temp")) || Directory.Exists(Path.Combine(_new, "gia-lap")));
        Assert.True(File.Exists(Path.Combine(_old, @"projects\a\conversations\1.json")));
        Assert.Single(Directory.GetDirectories(Path.GetDirectoryName(_new)!)); // không sót thư mục chép dở
        Assert.Equal(new DataPlan(_new, null), _location.Plan()); // lần sau không chép lại
    }

    [Fact]
    public void Chep_hong_thi_noi_moi_van_trong_va_noi_cu_con_nguyen()
    {
        Write(_old, "projects.json", "[]");
        Write(_old, "settings.json", "{}");
        using (new FileStream(Path.Combine(_old, "settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Throws<ToolException>(() => DataLocation.Copy(_old, _new));
        Assert.False(DataLocation.HasData(_new));
        Assert.Empty(Directory.GetDirectories(Path.GetDirectoryName(_new)!));
        Assert.Equal(new DataPlan(_new, _old), _location.Plan()); // lần sau thử lại
    }

    [Fact]
    public void Doi_noi_luu_trong_Cai_dat_thi_chep_o_lan_mo_sau()
    {
        Write(_new, "projects.json", "[]");
        _location.Use(_new);
        var other = Path.Combine(_temp.Path, "khác", DataLocation.FolderName);
        _location.MoveNextTime(other);
        Assert.Equal(_new, _location.Current);
        Assert.Equal(new DataPlan(other, _new), _location.Plan());

        Write(other, "projects.json", "[]"); // nơi mới đã có dữ liệu thì dùng luôn, không chép đè
        Assert.Equal(new DataPlan(other, null), _location.Plan());

        _location.CancelMove();
        Assert.Equal(new DataPlan(_new, null), _location.Plan());
    }

    [Fact]
    public void Kiem_tra_noi_duoc_chon()
    {
        var picked = _temp.Sub("đã có đồ");
        Write(picked, "anh.txt", "x");
        Assert.Equal(Path.Combine(picked, DataLocation.FolderName), DataLocation.FitChoice(picked));
        Assert.Equal(_new, DataLocation.FitChoice(_new));

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Assert.NotNull(DataLocation.CheckTarget(Path.Combine(local, "x"), _new)); // không cho quay lại AppData
        Assert.NotNull(DataLocation.CheckTarget(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "x"), _new));
    }

    [Fact]
    public void Khoi_dong_cung_Windows()
    {
        var entry = new StartupEntry(_key + @"\Run", @"D:\Phần mềm\S-AITeamwork.exe");
        Assert.False(entry.IsOn);
        entry.Repair();
        Assert.False(entry.IsOn); // chưa bật thì không tự thêm
        entry.Set(true);
        Assert.True(entry.IsOn);

        new StartupEntry(_key + @"\Run", @"E:\Chỗ mới\S-AITeamwork.exe").Repair();
        using (var run = Registry.CurrentUser.OpenSubKey(_key + @"\Run"))
            Assert.Equal("\"E:\\Chỗ mới\\S-AITeamwork.exe\" --autostart", run!.GetValue("S-AITeamwork"));
        entry.Set(false);
        Assert.False(entry.IsOn);
    }

    [Fact]
    public void Gioi_thieu_du_bay_dong()
    {
        Assert.Equal(["Phần mềm", "Phiên bản", "Nhà phát triển", "Thông tin liên hệ", "Tính năng chính", "Yêu cầu hệ thống", "Loại bản quyền"],
            AboutInfo.Lines.Select(l => l.Name));
        Assert.Matches(@"^\d+\.\d+\.\d+$", AboutInfo.Version);
    }

    [Theory]
    [InlineData(0, CardState.LoggedOut)]
    [InlineData(1, CardState.NotInstalled)]
    public async Task Cai_tu_dong_chi_chay_khi_nguoi_dung_dong_y(int answer, CardState expected)
    {
        var paths = new AppPaths(_temp.Path);
        var tool = (MockTool)ToolFactory.Create(paths, new AppSettings(), mock: true, TimeSpan.FromMilliseconds(5))[0];
        tool.Scenario = MockScenario.NotInstalled;
        var dialogs = new FakeDialogs { Answer = answer };
        var card = new ToolCardViewModel(tool, new LoginService(_ => { }), new QuotaService(paths), new ModelCatalog(paths), dialogs);
        await card.RefreshAsync();
        Assert.True(card.IsNotInstalled);
        card.InstallCommand.Execute(null);
        for (var i = 0; i < 200 && card.State != expected; i++) await Task.Delay(10);
        Assert.Equal(expected, card.State);
        Assert.Single(dialogs.Asked);
    }

    [Fact]
    public async Task Huy_duoc_khi_dang_tai_va_cai_lai_duoc()
    {
        var paths = new AppPaths(_temp.Path);
        var tool = (MockTool)ToolFactory.Create(paths, new AppSettings(), mock: true, TimeSpan.FromMilliseconds(30))[0];
        tool.Scenario = MockScenario.NotInstalled;
        var card = new ToolCardViewModel(tool, new LoginService(_ => { }), new QuotaService(paths), new ModelCatalog(paths), new FakeDialogs { Answer = 0 });
        await card.RefreshAsync();
        Assert.False(card.CancelInstallCommand.CanExecute(null));

        card.InstallCommand.Execute(null);
        Assert.True(card.IsInstalling);
        Assert.True(card.CancelInstallCommand.CanExecute(null));
        card.CancelInstallCommand.Execute(null);
        for (var i = 0; i < 300 && card.StatusText != "Đã hủy cài đặt."; i++) await Task.Delay(10);
        Assert.Equal((CardState.NotInstalled, "Đã hủy cài đặt."), (card.State, card.StatusText));
        Assert.Equal(MockScenario.NotInstalled, tool.Scenario);

        // Cài lại: sang bước chép file thì nút Hủy bị khóa, bấm cũng không dừng.
        card.InstallCommand.Execute(null);
        for (var i = 0; i < 300 && !card.StatusText.StartsWith("Đã tải xong"); i++) await Task.Delay(10);
        Assert.True(card.IsInstalling);
        Assert.False(card.CancelInstallCommand.CanExecute(null));
        card.CancelInstallCommand.Execute(null);
        for (var i = 0; i < 300 && card.State != CardState.LoggedOut; i++) await Task.Delay(10);
        Assert.Equal(CardState.LoggedOut, card.State);
    }

    [Fact]
    public void Bam_nut_chon_viec_lan_nua_thi_dong()
    {
        var paths = new AppPaths(_temp.Path);
        var role = new RoleChoiceViewModel(TaskRole.Code, [], new ModelCatalog(paths), (_, _) => { });
        role.OpenCommand.Execute(null);
        Assert.True(role.IsOpen);
        role.OpenCommand.Execute(null);
        Assert.False(role.IsOpen);
    }
}