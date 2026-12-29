using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;
using AITeam.ViewModels;

namespace AITeam.Tests;

/// <summary>Trang "Kết nối tài khoản AI" khi chưa có dự án.</summary>
public class ConnectTests
{
    private static (bool, bool, bool, bool) Page(MainViewModel main) => (main.ShowConnect, main.ShowPickPlace, main.HasConversation, main.ShowFilePanel);

    [Fact]
    public Task Chi_hien_khi_chua_co_du_an() => Ui.Run(async () =>
    {
        using var temp = new TempFolder();
        var main = ProjectTests.CreateMain(new AppPaths(temp.Sub("dữ liệu")), new FakeDialogs());
        var raised = new List<string?>();
        main.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        Assert.Equal((true, false, false, false), Page(main));

        await main.OpenFolderAsync(temp.Sub("Dự án"));
        Assert.Equal((false, false, true, true), Page(main));
        Assert.Contains(nameof(main.ShowConnect), raised);
        main.IsFilePanelVisible = false;
        Assert.False(main.ShowFilePanel);

        main.RemoveProject(main.Projects[0]);
        Assert.True(main.ShowConnect);
    });

    [Fact]
    public Task Moi_the_noi_ro_viec_phu_trach_va_trang_thai() => Ui.Run(async () =>
    {
        using var temp = new TempFolder();
        var main = ProjectTests.CreateMain(new AppPaths(temp.Sub("dữ liệu")), new FakeDialogs());
        await main.RefreshToolsAsync();
        Assert.Equal(["Claude", "ChatGPT", "Antigravity (Google)"], main.Tools.Select(t => t.FullName));
        Assert.Equal(["Viết code và sửa lỗi. 5 giờ: còn 72%", "Tạo hình ảnh. 7 ngày: còn 40%", "Rà soát sản phẩm"], main.Tools.Select(t => t.ConnectNote));
        Assert.Equal(["", "", "Chưa đăng nhập"], main.Tools.Select(t => t.ShortState));
        Assert.DoesNotContain(main.Tools, t => t.ShowStatusLine);

        ((MockTool)main.Tools[0].Tool).Scenario = MockScenario.NotInstalled;
        await main.Tools[0].RefreshAsync();
        Assert.Equal(("Viết code và sửa lỗi. Chưa cài trên máy này", "Chưa cài"), (main.Tools[0].ConnectNote, main.Tools[0].ShortState));
    });
}