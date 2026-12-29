using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;
using AITeam.ViewModels;

namespace AITeam.Tests;

/// <summary>Báo công cụ AI có bản mới, chỉ cập nhật khi người dùng bấm và đồng ý.</summary>
public sealed class UpdateTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly FakeDialogs _dialogs = new();

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData("2.1.355", "2.1.356")]
    [InlineData("2.1.99", "2.1.356")] // so theo số, không so theo chữ
    [InlineData("2.1.356", null)]
    [InlineData("2.2.0", null)] // tự cập nhật trước cả winget
    [InlineData("2.1.356-beta.1", null)]
    [InlineData("lạ", null)]
    public void Tim_ban_moi_hon(string current, string? expected) => Assert.Equal(expected,
        ToolVersions.Newer("Found Claude Code [Anthropic.ClaudeCode]\r\nPhiên bản\n-------\n2.1.355\r\n2.1.356\r\n9.0.0-beta\n2.1.4\n", current));

    [Fact]
    public void Danh_sach_trong_thi_khong_bao_gi() => Assert.Null(ToolVersions.Newer("No package found matching input criteria.", "1.0.0"));

    [Fact]
    public void Lenh_winget_khong_co_tuy_chon_bo_qua_kiem_tra()
    {
        Assert.Equal(["show", "--id", "Gia.Cli"], CliTool.VersionArguments("Gia.Cli").Take(3));
        var update = CliTool.UpdateArguments("Gia.Cli");
        Assert.Equal(["upgrade", "--id", "Gia.Cli", "--exact"], update.Take(4));
        Assert.DoesNotContain(update, a => a is "--force" or "--all" || a.Contains("hash"));
    }

    [Fact]
    public void Chi_nhan_ban_do_winget_cai()
    {
        var root = _temp.Sub("Packages");
        Assert.True(CliLocator.IsFromWinget(Path.Combine(root, "Gia.Cli_Nguon", "gia.exe"), "Gia.Cli", root));
        Assert.False(CliLocator.IsFromWinget(Path.Combine(root, "Gia.CliKhac_Nguon", "gia.exe"), "Gia.Cli", root));
        Assert.False(CliLocator.IsFromWinget(Path.Combine(_temp.Path, "npm", "gia.exe"), "Gia.Cli", root));
    }

    private async Task<(MockTool Tool, ToolCardViewModel Card)> CardAsync(bool busy = false, double delay = 1)
    {
        var paths = new AppPaths(_temp.Path);
        var tool = (MockTool)ToolFactory.Create(paths, new AppSettings(), mock: true, TimeSpan.FromMilliseconds(delay))[0];
        tool.Scenario = MockScenario.Outdated;
        var card = new ToolCardViewModel(tool, new LoginService(_ => { }), new QuotaService(paths), new ModelCatalog(paths), _dialogs) { IsRunBusy = () => busy };
        await card.RefreshAsync();
        for (var i = 0; i < 300 && !card.HasUpdate; i++) await Task.Delay(10);
        Assert.Equal((true, $"Có bản mới {MockTool.NewVersion}", CardState.LoggedIn), (card.HasUpdate, card.UpdateText, card.State));
        Assert.Empty(_dialogs.Asked); // chỉ báo, không hiện hộp thoại
        return (tool, card);
    }

    [Fact]
    public Task Dong_y_thi_cap_nhat_va_het_bao() => Ui.Run(async () =>
    {
        var (tool, card) = await CardAsync();
        card.UpdateCommand.Execute(null);
        Assert.True(card is { IsInstalling: true, HasUpdate: false });
        for (var i = 0; i < 300 && card.State != CardState.LoggedIn; i++) await Task.Delay(10);
        for (var i = 0; i < 300 && card.HasUpdate; i++) await Task.Delay(10);
        Assert.Equal((MockScenario.Normal, false), (tool.Scenario, card.HasUpdate));
        Assert.Single(_dialogs.Asked);
    });

    [Fact]
    public Task Khong_dong_y_thi_giu_nguyen() => Ui.Run(async () =>
    {
        _dialogs.Answer = 1;
        var (tool, card) = await CardAsync();
        card.UpdateCommand.Execute(null);
        Assert.Equal((MockScenario.Outdated, true, CardState.LoggedIn), (tool.Scenario, card.HasUpdate, card.State));
    });

    [Fact]
    public Task Dang_co_viec_chay_thi_khong_cap_nhat() => Ui.Run(async () =>
    {
        var (tool, card) = await CardAsync(busy: true);
        card.UpdateCommand.Execute(null);
        Assert.Equal((MockScenario.Outdated, CardState.LoggedIn), (tool.Scenario, card.State));
        Assert.Equal(["Đang có việc chạy"], _dialogs.Asked);
    });

    [Fact]
    public Task Huy_giua_chung_thi_van_con_bao_ban_moi() => Ui.Run(async () =>
    {
        var (tool, card) = await CardAsync(delay: 30);
        card.UpdateCommand.Execute(null);
        await Task.Delay(60);
        card.CancelInstallCommand.Execute(null);
        for (var i = 0; i < 300 && !(card.State == CardState.LoggedIn && card.HasUpdate); i++) await Task.Delay(10);
        Assert.Equal((MockScenario.Outdated, true), (tool.Scenario, card.HasUpdate));
        Assert.Single(_dialogs.Asked); // tự hủy thì không báo lỗi
    });

    [Fact]
    public Task Cong_cu_dang_cap_nhat_thi_khong_nhan_yeu_cau() => Ui.Run(async () =>
    {
        var main = ProjectTests.CreateMain(new AppPaths(_temp.Sub("dữ liệu")), _dialogs);
        main.Settings.LastMode = RunMode.Fast;
        await main.OpenFolderAsync(_temp.Sub("Dự án"));
        var card = main.Tools.Single(t => t.Tool.Id == main.Current!.Model.Choices.Code.ToolId);
        ((MockTool)card.Tool).Scenario = MockScenario.Outdated;
        await main.RefreshToolsAsync(checkUpdate: true);
        card.UpdateCommand.Execute(null);
        Assert.True(card.IsInstalling);
        main.Current!.Draft = "làm gì đó";
        await main.SendAsync();
        Assert.Contains("đang được cài hoặc cập nhật", _dialogs.Messages[^1]);
        Assert.False(main.Runs.IsBusy);
        main.Close();
    });
}
