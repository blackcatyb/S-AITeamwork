using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;
using AITeam.ViewModels;

namespace AITeam.Tests;

public class EffortTests
{
    private static readonly AppPaths Paths = new(Path.GetTempPath());

    [Theory]
    [InlineData("high", "low,medium,high", "high")]
    [InlineData("xhigh", "low,medium,high", "high")]
    [InlineData("ultra", "low,max", "max")]
    [InlineData("low", "medium,high", null)]
    [InlineData("max", "", null)]
    [InlineData(null, "low", null)]
    public void Doi_mo_hinh_thi_lay_muc_thap_hon_gan_nhat(string? wanted, string supported, string? expected) =>
        Assert.Equal(expected, EffortLevels.Fit(wanted, supported.Split(',', StringSplitOptions.RemoveEmptyEntries)));

    [Fact]
    public void Mac_dinh_thi_khong_truyen_tham_so()
    {
        foreach (var tool in ToolFactory.Create(Paths, new AppSettings(), mock: false))
            Assert.Empty(tool.BuildModelArguments(new ToolChoice { ToolId = tool.Id }, null));
    }

    [Theory]
    [InlineData("claude")]
    [InlineData("codex")]
    public void Ghep_mo_hinh_va_muc_thanh_tham_so(string id)
    {
        var tool = ToolFactory.Create(Paths, new AppSettings(), mock: false).Single(t => t.Id == id);
        Assert.Equal(["--model", "m-1", "--effort", "high"], tool.BuildModelArguments(new() { ToolId = id, Model = "m-1", Effort = "high" }, null));
    }

    [Fact]
    public void Antigravity_ghep_muc_vao_ten_mo_hinh()
    {
        var tool = new AntigravityTool(Paths, () => null);
        var model = new ModelInfo { Id = "gemini-4-neon", Efforts = ["low", "medium"], DefaultEffort = "medium", EffortInName = true };
        Assert.Equal(["--model", "gemini-4-neon-low"], tool.BuildModelArguments(new() { Model = model.Id, Effort = "low" }, model));
        Assert.Equal(["--model", "gemini-4-neon-medium"], tool.BuildModelArguments(new() { Model = model.Id }, model));
    }

    [Theory]
    [InlineData("--dangerously-skip-permissions")]
    [InlineData("a & calc")]
    [InlineData("a\"b")]
    [InlineData("a%PATH%")]
    public void Ten_mo_hinh_la_bi_tu_choi(string name) =>
        Assert.Throws<ToolException>(() => new ClaudeTool(Paths, () => null).BuildModelArguments(new() { Model = name }, null));

    [Fact]
    public async Task Bang_chon_chi_hien_muc_duoc_ho_tro_va_bao_khi_doi_muc()
    {
        using var temp = new TempFolder();
        var paths = new AppPaths(temp.Path);
        var catalog = new ModelCatalog(paths);
        catalog.LoadFile();
        var tools = ToolFactory.Create(paths, new AppSettings(), mock: true);
        foreach (var tool in tools) await catalog.RefreshAsync(tool);
        var dialogs = new FakeDialogs();
        var cards = tools.Select(t => new ToolCardViewModel(t, new LoginService(_ => { }), new QuotaService(paths), catalog, dialogs)).ToList();

        ToolChoice? saved = null;
        var picker = new RoleChoiceViewModel(TaskRole.Code, cards, catalog, (_, choice) => saved = choice);
        picker.Load(new ToolChoice { ToolId = "claude", Model = "claude-opus-5-6", Effort = "max" });
        Assert.Contains(picker.Efforts, e => e.Id == "max");

        Assert.Equal(["Mặc định", "Thấp", "Trung bình", "Cao", "Cao hơn", "Tối đa"], picker.Efforts.Select(e => e.Name));
        Assert.Equal(EffortLevels.Recommended, picker.Efforts.Single(e => e.Id == "medium").Tag);
        Assert.True(picker.Efforts.Single(e => e.Id == "max") is { Tag: "Mức sử dụng từ 5× trở lên", IsCostly: true });

        // Để mô hình Mặc định vẫn chọn được mức, và chỉ truyền tham số mức.
        picker.SelectedModel = picker.Models.Single(m => m.Id is null);
        Assert.Equal([null, "low", "medium", "high", "xhigh", "max"], picker.Efforts.Select(e => e.Id));
        Assert.Equal(["--effort", "max"], new ClaudeTool(paths, () => null).BuildModelArguments(saved!, null));

        // Mô hình lạ thì chưa rõ có mức nào.
        picker.CustomModel = "mo-hinh-la";
        picker.UseCustomModelCommand.Execute(null);
        Assert.Null(saved!.Effort);
        Assert.Equal([null], picker.Efforts.Select(e => e.Id));
        Assert.NotEmpty(picker.Notice);

        var image = new RoleChoiceViewModel(TaskRole.Image, cards, catalog, (_, _) => { });
        Assert.Equal(["codex"], image.Tools.Select(t => t.Tool.Id));
    }

    [Fact]
    public void File_mo_hinh_da_sua_thi_khong_bi_thay()
    {
        using var temp = new TempFolder();
        var paths = new AppPaths(temp.Path);
        const string mine = """{ "claude": [ { "id": "cua-toi", "name": "Của tôi", "efforts": [] } ] }""";
        File.WriteAllText(paths.Models, mine);
        var catalog = new ModelCatalog(paths);
        catalog.LoadFile();
        Assert.Equal(mine, File.ReadAllText(paths.Models));
        Assert.Equal("cua-toi", Assert.Single(catalog.For("claude")).Id);
    }
}