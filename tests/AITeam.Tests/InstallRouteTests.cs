using System.Diagnostics;
using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;
using AITeam.ViewModels;

namespace AITeam.Tests;

/// <summary>Cài công cụ trên máy không có winget: Microsoft Store trước, lệnh của hãng sau, luôn hỏi trước.</summary>
public sealed class InstallRouteTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly FakeDialogs _dialogs = new();

    public void Dispose() => _temp.Dispose();

    private List<MockTool> Tools(MockScenario scenario, double delay = 1)
    {
        var tools = ToolFactory.Create(new AppPaths(_temp.Path), new AppSettings(), mock: true, TimeSpan.FromMilliseconds(delay)).Cast<MockTool>().ToList();
        foreach (var tool in tools) tool.Scenario = scenario;
        return tools;
    }

    /// <summary>Winget cho sẵn kết quả và ghi lại đã được gọi những gì.</summary>
    private sealed class FakeWinget(bool ready, bool repairs, bool store) : IWinget
    {
        public List<string> Calls { get; } = [];
        public bool HasStore => store;
        public TimeSpan CheckEvery => TimeSpan.FromMilliseconds(1);
        public Task<bool> IsReadyAsync(CancellationToken cancel) => Task.FromResult(ready || Calls.Contains("store"));
        public Task<bool> RepairAsync(CancellationToken cancel) { Calls.Add("sửa"); return Task.FromResult(repairs); }
        public void OpenStore() => Calls.Add("store");
    }

    private async Task<string> ChooseAsync(FakeWinget winget)
    {
        var route = new InstallRoute(winget, _dialogs.Ask, _ => { }, _ => { });
        string way;
        try { way = (await route.ChooseAsync(Tools(MockScenario.NoStore), CancellationToken.None)).ToString(); }
        catch (OperationCanceledException) { way = "hủy"; }
        return $"{way}: {string.Join(", ", winget.Calls)}; hỏi {_dialogs.Asked.Count}";
    }

    [Fact]
    public async Task Co_winget_hoac_bat_lai_duoc_thi_khong_hoi_gi()
    {
        Assert.Equal("Winget: ; hỏi 0", await ChooseAsync(new FakeWinget(true, false, true)));
        Assert.Equal("Winget: sửa; hỏi 0", await ChooseAsync(new FakeWinget(false, true, true)));
    }

    [Theory]
    [InlineData(0, 1, "Winget: sửa, store; hỏi 1")]
    [InlineData(1, 0, "VendorCommand: sửa; hỏi 2")]
    [InlineData(1, 1, "hủy: sửa; hỏi 2")]
    [InlineData(2, 0, "hủy: sửa; hỏi 1")]
    [InlineData(-1, 0, "hủy: sửa; hỏi 1")]
    public async Task Co_Store_thi_hoi_Store_truoc(int store, int vendor, string expected)
    {
        _dialogs.Answers[InstallRoute.StoreTitle] = store;
        _dialogs.Answers[InstallRoute.VendorTitle] = vendor;
        Assert.Equal(expected, await ChooseAsync(new FakeWinget(false, false, true)));
    }

    [Theory]
    [InlineData(0, "VendorCommand: sửa; hỏi 1")]
    [InlineData(1, "hủy: sửa; hỏi 1")]
    [InlineData(-1, "hủy: sửa; hỏi 1")]
    public async Task Khong_co_Store_thi_cho_xem_lenh_cua_hang_roi_moi_chay(int answer, string expected)
    {
        _dialogs.Answer = answer;
        Assert.Equal(expected, await ChooseAsync(new FakeWinget(false, false, false)));
        Assert.Equal([InstallRoute.VendorTitle], _dialogs.Asked);
        foreach (var tool in Tools(MockScenario.NoStore)) Assert.Contains(tool.VendorCommand, _dialogs.Messages[0]);
    }

    [Fact]
    public void Lenh_dung_nhu_tai_lieu_cua_hang() => Assert.Equal(
        ["irm https://claude.ai/install.ps1 | iex", "irm https://chatgpt.com/codex/install.ps1 | iex", "irm https://antigravity.google/cli/install.ps1 | iex"],
        ToolFactory.Create(new AppPaths(_temp.Path), new AppSettings(), mock: false).Select(t => t.VendorCommand));

    [Theory]
    [InlineData(MockScenario.NoWinget, "Máy chưa có winget")]
    [InlineData(MockScenario.NoStore, "Dùng lệnh cài của hãng")]
    public Task The_cong_cu_cai_xong(MockScenario scenario, string asked) => Ui.Run(async () =>
    {
        var paths = new AppPaths(_temp.Path);
        var card = new ToolCardViewModel(Tools(scenario)[0], new LoginService(_ => { }), new QuotaService(paths), new ModelCatalog(paths), _dialogs);
        await card.RefreshAsync();
        card.InstallCommand.Execute(null);
        for (var i = 0; i < 300 && card.State != CardState.LoggedOut; i++) await Task.Delay(10);
        Assert.Equal(CardState.LoggedOut, card.State);
        Assert.Equal(asked, _dialogs.Asked[1]); // câu đầu là hỏi có cài không
    });

    [Fact]
    public Task Dang_cho_Store_thi_huy_duoc() => Ui.Run(async () =>
    {
        var paths = new AppPaths(_temp.Path);
        var card = new ToolCardViewModel(Tools(MockScenario.NoWinget, delay: 100)[0], new LoginService(_ => { }), new QuotaService(paths), new ModelCatalog(paths), _dialogs);
        await card.RefreshAsync();
        card.InstallCommand.Execute(null);
        for (var i = 0; i < 300 && !card.StatusText.Contains("Microsoft Store"); i++) await Task.Delay(10);
        card.CancelInstallCommand.Execute(null);
        for (var i = 0; i < 300 && card.StatusText != "Đã hủy cài đặt."; i++) await Task.Delay(10);
        Assert.Equal((CardState.NotInstalled, "Đã hủy cài đặt."), (card.State, card.StatusText));
    });

    [Theory]
    [InlineData(MockScenario.NoWinget, 0, "Đã cài xong")]
    [InlineData(MockScenario.NoStore, 0, "Đã cài xong")]
    [InlineData(MockScenario.NoStore, 1, "Chưa cài")]
    public Task Bo_cai_chi_hoi_mot_lan_cho_ca_ba(MockScenario scenario, int answer, string status) => Ui.Run(async () =>
    {
        _dialogs.Answer = answer;
        var setup = new ToolSetupViewModel(Tools(scenario), _dialogs.Ask);
        await setup.CheckAsync();
        await setup.RunAsync();
        Assert.All(setup.Items, i => Assert.Equal(status, i.Status));
        Assert.Single(_dialogs.Asked);
        Assert.True(setup is { IsFinished: true, CanCancel: false });
    });

    [Fact]
    public async Task Cua_so_PowerShell_tra_ve_ma_thoat_va_khong_co_khoa_API()
    {
        Environment.SetEnvironmentVariable("GOOGLE_API_KEY", "gia-tri-thu");
        try
        {
            var work = _temp.Sub("làm việc");
            Assert.Equal(7, await VisibleTerminal.RunAsync("if ($env:GOOGLE_API_KEY) { exit 1 }; exit 7", work, CancellationToken.None));
            // Cùng kiểu lồng một lớp như khi chạy lệnh của hãng.
            Assert.Equal(5, await VisibleTerminal.RunAsync("powershell.exe -NoProfile -Command '\"exit 5\" | iex'; exit $LASTEXITCODE", work, CancellationToken.None));
        }
        finally { Environment.SetEnvironmentVariable("GOOGLE_API_KEY", null); }
    }

    [Fact]
    public void Nhan_ra_goi_co_va_khong_co_tren_may()
    {
        Assert.False(Winget.HasPackage("Khong.CoThat_8wekyb3d8bbwe"));
        var hasStore = Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", "Microsoft.WindowsStore_8wekyb3d8bbwe"));
        if (hasStore) Assert.True(Winget.HasPackage("Microsoft.WindowsStore_8wekyb3d8bbwe"));
    }
}
