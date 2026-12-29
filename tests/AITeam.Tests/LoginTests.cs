using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;
using AITeam.ViewModels;

namespace AITeam.Tests;

public class LoginTests
{
    private static MockTool Tool(MockScenario scenario) =>
        new(new ClaudeTool(new AppPaths(Path.GetTempPath()), () => null), false, [new("5 giờ", 72, null)], [])
        {
            Delay = TimeSpan.FromMilliseconds(5),
            Scenario = scenario
        };

    private static LoginService Service(double seconds = 5) => new(_ => { })
    {
        Timeout = TimeSpan.FromSeconds(seconds),
        PollInterval = TimeSpan.FromMilliseconds(20)
    };

    [Fact]
    public async Task Dang_nhap_thanh_cong() =>
        Assert.Equal(LoginOutcome.Success, (await Service().RunAsync(Tool(MockScenario.LoggedOut), _ => { }, default)).Outcome);

    [Fact]
    public async Task Bi_tu_choi_thi_bao_ly_do()
    {
        var result = await Service().RunAsync(Tool(MockScenario.LoginFailed), _ => { }, default);
        Assert.Equal(LoginOutcome.Failed, result.Outcome);
        Assert.Contains("từ chối", result.Problem);
    }

    [Fact]
    public async Task Qua_thoi_gian() =>
        Assert.Equal(LoginOutcome.TimedOut, (await Service(0.2).RunAsync(Tool(MockScenario.LoginTimeout), _ => { }, default)).Outcome);

    [Fact]
    public async Task Nguoi_dung_huy()
    {
        using var cancel = new CancellationTokenSource(100);
        Assert.Equal(LoginOutcome.Cancelled, (await Service().RunAsync(Tool(MockScenario.LoginTimeout), _ => { }, cancel.Token)).Outcome);
    }

    [Theory]
    [InlineData("https://claude.ai/oauth", true)]
    [InlineData("https://auth.claude.ai/x", true)]
    [InlineData("http://claude.ai/oauth", false)]
    [InlineData("https://claude.ai.xau.com/", false)]
    [InlineData("https://xauclaude.ai/", false)]
    [InlineData("https://claude.ai@xau.com/", false)]
    [InlineData("https://claude.ai:8443/", false)]
    public void Chi_mo_ten_mien_chinh_thuc(string url, bool allowed) =>
        Assert.Equal(allowed, LoginService.IsAllowed(new Uri(url), ["claude.ai"]));

    [Fact]
    public async Task The_tai_khoan_di_het_luong_dang_nhap()
    {
        using var temp = new TempFolder();
        var paths = new AppPaths(temp.Path);
        var dialogs = new FakeDialogs();
        var card = new ToolCardViewModel(Tool(MockScenario.LoggedOut), Service(), new QuotaService(paths), new ModelCatalog(paths), dialogs);
        await card.RefreshAsync();
        Assert.Equal(CardState.LoggedOut, card.State);

        card.LoginCommand.Execute(null);
        Assert.True(card.IsWaiting);
        for (var i = 0; i < 200 && dialogs.BroughtToFront == 0; i++) await Task.Delay(20);
        Assert.Equal(CardState.LoggedIn, card.State);
        Assert.Equal("5 giờ: còn 72%", card.QuotaLines[0].Text);
        Assert.Equal(1, dialogs.BroughtToFront);
    }

    [Fact]
    public async Task Chua_cai_thi_hien_huong_dan()
    {
        using var temp = new TempFolder();
        var paths = new AppPaths(temp.Path);
        var card = new ToolCardViewModel(Tool(MockScenario.NotInstalled), Service(), new QuotaService(paths), new ModelCatalog(paths), new FakeDialogs());
        await card.RefreshAsync();
        Assert.True(card.IsNotInstalled);
        Assert.False(card.CanLogin);
    }
}
