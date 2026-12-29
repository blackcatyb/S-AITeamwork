using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;
using AITeam.ViewModels;

namespace AITeam.Tests;

/// <summary>Nhận ra công cụ hỏng hoặc cài dở, và nút Cài lại.</summary>
public sealed class ReinstallTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    /// <summary>Công cụ tìm trong các file cho sẵn, để thử việc nhận ra bản hỏng.</summary>
    private sealed class LocalCli(AppPaths paths, string? manual, params string[] files) : CliTool(paths, () => manual)
    {
        public override string Id => "gia";
        public override string DisplayName => "CLI giả";
        public override Uri InstallPage => new("https://vidu.vn");
        public override IReadOnlyList<string> LoginHosts => [];
        protected override string CommandName => "s-ai-khong-co-that";
        protected override string PackageId => "Gia.Cli";
        protected override Uri VendorScript => new("https://vidu.vn/install.ps1");
        protected override IEnumerable<string> KnownLocations() => files;
        public string Bundled { get; init; } = "Z:\\khong-co.exe";
        protected override string BundledFile => Bundled;
        protected override Task<AuthStatus> ReadAuthStatusAsync(CancellationToken cancel) => Task.FromResult(new AuthStatus(AuthState.LoggedOut));
        public override Task LoginAsync(Action<LoginUpdate> onUpdate, CancellationToken cancel) => throw new NotSupportedException();
        public override Task LogoutAsync(CancellationToken cancel = default) => throw new NotSupportedException();
        public override Task<Quota> GetQuotaAsync(CancellationToken cancel = default) => throw new NotSupportedException();
        public override bool CanReadAttachment(string file) => false;
        protected override IRunParser CreateParser(RunRequest request) => throw new NotSupportedException();
        protected override IReadOnlyList<string> BuildRunArguments(RunRequest request) => throw new NotSupportedException();
    }

    private string Write(string name, string text)
    {
        var file = Path.Combine(_temp.Path, name);
        File.WriteAllText(file, text);
        return file;
    }

    [Fact]
    public async Task Bo_qua_ban_hong_neu_con_ban_chay_duoc()
    {
        var paths = new AppPaths(_temp.Sub("dữ liệu"));
        var cut = Write("do-dang.exe", "tải dở"); // không phải chương trình hợp lệ
        var failing = Write("hong.cmd", "@exit /b 3");
        var good = Write("tot.cmd", "@echo 1.2.3");

        var found = await new LocalCli(paths, null, cut, failing, good).DetectAsync();
        Assert.Equal((true, "1.2.3", good, false), (found.Installed, found.Version, found.Path, found.Broken));

        found = await new LocalCli(paths, null, failing, cut).DetectAsync();
        Assert.Equal((false, true), (found.Installed, found.Broken));
        Assert.Contains("(mã 3)", found.Problem);

        Assert.False((await new LocalCli(paths, null).DetectAsync()).Broken); // chưa cài, không phải hỏng
        Assert.False((await new LocalCli(paths, cut, good).DetectAsync()).Broken); // file tự chọn thì cài lại không sửa được
    }

    [Fact]
    public async Task Ban_kem_bo_cai_chi_dung_khi_may_khong_co_ban_nao_chay_duoc()
    {
        var paths = new AppPaths(_temp.Sub("dữ liệu"));
        var bundled = Write("kem.cmd", "@echo 2.0.0");
        var own = Write("rieng.cmd", "@echo 1.2.3");
        var broken = Enumerable.Range(1, 5).Select(i => Write($"hong{i}.cmd", "@exit /b 3")).ToArray();

        Assert.Equal(own, (await new LocalCli(paths, null, own) { Bundled = bundled }.DetectAsync()).Path);
        Assert.Equal(bundled, (await new LocalCli(paths, null) { Bundled = bundled }.DetectAsync()).Path);
        Assert.Equal(bundled, (await new LocalCli(paths, null, broken) { Bundled = bundled }.DetectAsync()).Path);
        Assert.False((await new LocalCli(paths, null).DetectAsync()).Installed);
    }

    [Fact]
    public void Chi_cai_de_khi_cai_lai()
    {
        Assert.DoesNotContain("--force", CliTool.InstallArguments("Gia.Cli", force: false));
        Assert.Contains("--force", CliTool.InstallArguments("Gia.Cli", force: true));
        Assert.DoesNotContain(CliTool.InstallArguments("Gia.Cli", force: true), a => a.Contains("ignore-security-hash"));
    }

    private async Task<(MockTool Tool, ToolCardViewModel Card, FakeDialogs Dialogs)> BrokenCardAsync(int answer, double delay = 5)
    {
        var paths = new AppPaths(_temp.Path);
        var tool = (MockTool)ToolFactory.Create(paths, new AppSettings(), mock: true, TimeSpan.FromMilliseconds(delay))[0];
        tool.Scenario = MockScenario.Broken;
        var dialogs = new FakeDialogs { Answer = answer };
        var card = new ToolCardViewModel(tool, new LoginService(_ => { }), new QuotaService(paths), new ModelCatalog(paths), dialogs);
        await card.RefreshAsync();
        Assert.True(card is { IsBroken: true, CanLogin: false, IsNotInstalled: false, ShowStatusLine: true });
        return (tool, card, dialogs);
    }

    [Fact]
    public async Task Cai_lai_xong_thi_dung_duoc()
    {
        var (_, card, dialogs) = await BrokenCardAsync(answer: 0);
        card.InstallCommand.Execute(null);
        for (var i = 0; i < 300 && card.State != CardState.LoggedIn; i++) await Task.Delay(10);
        Assert.Equal((CardState.LoggedIn, false), (card.State, card.IsBroken));
        Assert.Single(dialogs.Asked);
    }

    [Fact]
    public async Task Khong_dong_y_hoac_huy_thi_van_con_nut_Cai_lai()
    {
        var (_, card, _) = await BrokenCardAsync(answer: 1);
        card.InstallCommand.Execute(null);
        Assert.True(card.IsBroken);

        (_, card, _) = await BrokenCardAsync(answer: 0, delay: 30);
        card.InstallCommand.Execute(null);
        Assert.True(card is { IsInstalling: true, IsBroken: false });
        card.CancelInstallCommand.Execute(null);
        for (var i = 0; i < 300 && card.StatusText != "Đã hủy cài đặt."; i++) await Task.Delay(10);
        Assert.Equal((true, "Đã hủy cài đặt."), (card.IsBroken, card.StatusText));
    }

    [Fact]
    public async Task Thu_lai_chi_kiem_tra_lai()
    {
        var (tool, card, dialogs) = await BrokenCardAsync(answer: 0);
        tool.Scenario = MockScenario.Normal;
        card.LoginCommand.Execute(null);
        for (var i = 0; i < 300 && card.State != CardState.LoggedIn; i++) await Task.Delay(10);
        Assert.Equal(CardState.LoggedIn, card.State);
        Assert.Empty(dialogs.Asked);
    }
}
