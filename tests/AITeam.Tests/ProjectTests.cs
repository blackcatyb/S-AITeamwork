using System.Diagnostics;
using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;
using AITeam.ViewModels;

namespace AITeam.Tests;

public class ProjectTests
{
    [Theory]
    [InlineData("Game nối hình")]
    [InlineData("web.v2")]
    public void Ten_hop_le(string name) => Assert.Null(ProjectFolder.CheckName(name));

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("a/b")]
    [InlineData("a:b")]
    [InlineData("con")]
    [InlineData("LPT1.txt")]
    [InlineData("..")]
    public void Ten_khong_hop_le(string name) => Assert.NotNull(ProjectFolder.CheckName(name));

    public static TheoryData<string> BlockedFolders() => new(
        @"C:\",
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) + @"\",
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
        @"C:\Users",
        @"C:\Windows\Temp",
        @"C:\Program Files\X",
        @"C:\Program Files (x86)",
        @"C:\Users\..\Windows",
        "tuong-doi");

    [Theory]
    [MemberData(nameof(BlockedFolders))]
    public void Thu_muc_bi_cam(string folder) => Assert.NotNull(ProjectFolder.CheckFolder(folder));

    [Fact]
    public void Thu_muc_con_cua_Documents_thi_duoc() =>
        Assert.Null(ProjectFolder.CheckFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Dự án")));

    [Fact]
    public void Duong_dan_phai_nam_trong_du_an()
    {
        using var temp = new TempFolder();
        var root = temp.Sub("dự án");
        temp.Sub("dự án 2");
        Assert.Equal(Path.Combine(root, "assets", "1.png"), ProjectFolder.ResolveInside(root, "assets/1.png"));
        Assert.Null(ProjectFolder.ResolveInside(root, "../ngoài.txt"));
        Assert.Null(ProjectFolder.ResolveInside(root, @"a\..\..\dự án 2\x.txt"));
        Assert.Null(ProjectFolder.ResolveInside(root, @"C:\Windows\win.ini"));
        Assert.Null(ProjectFolder.ResolveInside(root, "a.txt:an"));
        Assert.Null(ProjectFolder.ResolveInside(root, ""));
    }

    [Fact]
    public void Junction_ra_ngoai_thi_bi_chan()
    {
        using var temp = new TempFolder();
        var root = temp.Sub("goc");
        var link = Path.Combine(root, "lien-ket");
        CreateJunction(link, temp.Sub("ngoai"));
        var toWindows = Path.Combine(temp.Path, "win");
        CreateJunction(toWindows, Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        try
        {
            Assert.Null(ProjectFolder.ResolveInside(root, "lien-ket/x.txt"));
            Assert.NotNull(ProjectFolder.CheckFolder(toWindows));
        }
        finally
        {
            Directory.Delete(link); // chỉ xóa liên kết, không đụng tới đích
            Directory.Delete(toWindows);
        }
    }

    private static void CreateJunction(string link, string target)
    {
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true, UseShellExecute = false })!;
        process.WaitForExit();
        Assert.True(Directory.Exists(link));
    }

    [Theory]
    [InlineData("làm game\nnối hình", "Làm game nối hình")]
    [InlineData("   ", "Trò chuyện mới")]
    public void Dat_ten_tu_yeu_cau(string request, string title) => Assert.Equal(title, ProjectStore.MakeTitle(request));

    [Fact]
    public void Ten_dai_thi_cat_o_khoang_trang()
    {
        var title = ProjectStore.MakeTitle("làm cho tôi một trang web bán hàng thật đẹp có giỏ hàng và thanh toán");
        Assert.True(title.Length <= 41);
        Assert.EndsWith("…", title);
    }

    [Fact]
    public void File_json_hong_duoc_giu_lai_va_khong_lam_mat_cuoc_khac()
    {
        using var temp = new TempFolder();
        var paths = new AppPaths(temp.Path);
        var store = new ProjectStore(paths);
        var project = Guid.NewGuid();
        store.SaveConversation(new Conversation { ProjectId = project, Title = "Còn tốt" });
        File.WriteAllText(paths.Conversation(project, Guid.NewGuid()), "{ hỏng");

        Assert.Equal("Còn tốt", Assert.Single(store.LoadConversations(project)).Title);
        Assert.Single(Directory.GetFiles(paths.Conversations(project), "*.hong"));
        Assert.Empty(Directory.GetFiles(paths.Conversations(project), "*.tmp"));
    }

    internal static MainViewModel CreateMain(AppPaths paths, FakeDialogs dialogs)
    {
        var settings = JsonStore.Load<AppSettings>(paths.Settings) ?? new AppSettings();
        var catalog = new ModelCatalog(paths);
        catalog.LoadFile();
        return new MainViewModel(paths, settings, new ProjectStore(paths), catalog, ToolFactory.Create(paths, settings, mock: true, TimeSpan.FromMilliseconds(5)),
            new LoginService(_ => { }), new QuotaService(paths), dialogs, isMock: true, dialogs.Recycle);
    }

    [Fact]
    public Task Cac_cuoc_tro_chuyen_khong_lan_nhau_va_con_nguyen_khi_mo_lai() => Ui.Run(async () =>
    {
        using var temp = new TempFolder();
        var paths = new AppPaths(temp.Sub("dữ liệu"));
        var folder = temp.Sub("Game nối hình");
        var main = CreateMain(paths, new FakeDialogs());
        await main.OpenFolderAsync(folder);
        await main.RefreshToolsAsync();
        var first = main.Current!;
        var project = Assert.Single(main.Projects);

        first.IsFast = true;
        first.Draft = "làm game";
        await main.SendAsync();
        first.Draft = "đang gõ dở";
        main.Roles[0].SelectedTool = main.Tools.Single(t => t.Tool.Id == "codex");

        await main.NewConversationAsync(project);
        var second = main.Current!;
        Assert.NotSame(first, second);
        Assert.Empty(second.Messages);
        Assert.Equal("", second.Draft);
        Assert.Equal("codex", second.Model.Choices.Code.ToolId); // dùng lại lựa chọn gần nhất

        main.Roles[0].SelectedTool = main.Tools.Single(t => t.Tool.Id == "claude");
        Assert.Equal("codex", first.Model.Choices.Code.ToolId);
        main.Close();

        var reopened = CreateMain(paths, new FakeDialogs());
        await reopened.StartAsync();
        var conversations = Assert.Single(reopened.Projects).Conversations;
        Assert.Equal(2, conversations.Count);
        var saved = conversations.Single(c => c.Model.Id == first.Model.Id);
        Assert.Equal("Làm game", saved.Title);
        Assert.Equal("đang gõ dở", saved.Draft);
        Assert.Equal("làm game", saved.Messages[0].Text);
        Assert.Equal("codex", saved.Model.Choices.Code.ToolId);
        Assert.Equal(MockTool.SampleFolder, Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(folder)))); // chỉ có file mẫu, không có dữ liệu của ứng dụng
    });

    [Fact]
    public Task Xoa_cuoc_tro_chuyen_va_bo_du_an_khong_dung_toi_file() => Ui.Run(async () =>
    {
        using var temp = new TempFolder();
        var paths = new AppPaths(temp.Sub("data"));
        var folder = temp.Sub("web");
        File.WriteAllText(Path.Combine(folder, "index.html"), "x");
        var dialogs = new FakeDialogs();
        var main = CreateMain(paths, dialogs);
        await main.OpenFolderAsync(folder);
        await main.RefreshToolsAsync();
        var project = main.Projects[0];
        main.Current!.Draft = "một";
        await main.SendAsync();
        await main.NewConversationAsync(project);

        dialogs.Answer = 1; // Hủy
        main.DeleteConversation(main.Current!);
        Assert.Equal(2, project.Conversations.Count);

        dialogs.Answer = 0;
        main.Current!.Draft = "chưa lưu";
        main.DeleteConversation(main.Current!);
        Assert.Single(project.Conversations);
        Assert.Single(new ProjectStore(paths).LoadConversations(project.Model.Id));

        main.RemoveProject(project);
        Assert.Empty(main.Projects);
        Assert.True(File.Exists(Path.Combine(folder, "index.html")));

        await main.OpenFolderAsync(folder); // mở lại thì thấy lịch sử cũ
        Assert.Equal("Một", Assert.Single(main.Projects[0].Conversations).Title);
    });
}
