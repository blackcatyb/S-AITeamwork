using System.Text.Json;
using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;
using AITeam.ViewModels;

namespace AITeam.Tests;

public class ParsingTests
{
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("Đang khởi động...")]
    [InlineData("{\"type\":")]
    [InlineData("[1,2]")]
    [InlineData("42")]
    public void Dong_khong_phai_doi_tuong_json_thi_bo_qua(string? line) => Assert.False(JsonLines.TryParse(line, out _));

    [Fact]
    public void Doc_dung_tieng_Viet_va_chiu_duoc_truong_thieu()
    {
        Assert.True(JsonLines.TryParse("\uFEFF{\"ten\":\"Nối hình\",\"so\":null}\r", out var json));
        Assert.Equal("Nối hình", json.GetText("ten"));
        Assert.Null(json.Get("so"));
        Assert.Null(json.GetNumber("ten"));
        Assert.Null(json.Get("ten")!.Value.Get("con"));
    }

    [Fact]
    public void Codex_doi_phan_da_dung_thanh_con_lai_va_lay_ten_chu_ky_tu_so_phut()
    {
        var windows = QuotaMath.FromCodex(Json("""
            {"rateLimits":{"limitId":"codex","primary":{"usedPercent":28,"windowDurationMins":300,"resetsAt":1799025192},
             "secondary":{"usedPercent":60,"windowDurationMins":10080,"resetsAt":null}}}
            """));
        Assert.Equal(["5 giờ", "7 ngày"], windows.Select(w => w.Name));
        Assert.Equal([72, 40], windows.Select(w => w.RemainingPercent));
        Assert.Equal(1799025192, windows[0].ResetsAt!.Value.ToUnixTimeSeconds());
        Assert.Null(windows[1].ResetsAt);
    }

    [Fact]
    public void Codex_thieu_so_lieu_thi_khong_doan()
    {
        Assert.Empty(QuotaMath.FromCodex(Json("""{"rateLimits":{"primary":null,"secondary":{"windowDurationMins":300}}}""")));
        Assert.Empty(QuotaMath.FromCodex(Json("{}")));
    }

    [Fact]
    public void Codex_nhieu_nhom_thi_ghi_ten_nhom()
    {
        var windows = QuotaMath.FromCodex(Json("""
            {"rateLimitsByLimitId":{"codex":{"limitId":"codex","primary":{"usedPercent":0,"windowDurationMins":10080}},
             "x":{"limitId":"x","limitName":"Spark","primary":{"usedPercent":100,"windowDurationMins":60}}}}
            """));
        Assert.Equal(["codex · 7 ngày", "Spark · 1 giờ"], windows.Select(w => w.Name));
    }

    [Fact]
    public void Claude_doi_phan_da_dung_thanh_con_lai()
    {
        const string output = """
            {"type":"system","subtype":"init"}
            {"type":"assistant","usage_report":{"rate_limits":{"limits":[{"kind":"session","percent":4,"resets_at":"2026-12-28T11:30:00+00:00"},{"kind":"weekly_all","percent":21,"resets_at":null},{"kind":"kiểu mới","percent":9},{"kind":"session"}]}}}
            {"type":"result","num_turns":0}
            """;
        var windows = ClaudeTool.ParseUsage(output);
        Assert.Equal([("5 giờ", 96d), ("7 ngày", 79d)], windows.Select(w => (w.Name, w.RemainingPercent)));
        Assert.Equal(DateTimeOffset.Parse("2026-12-28T11:30:00Z"), windows[0].ResetsAt);
        Assert.Empty(ClaudeTool.ParseUsage("Unknown command: /usage"));
    }

    [Theory]
    [InlineData(1799025192d, 1799025192L)]      // giây
    [InlineData(1799025192000d, 1799025192L)]   // mili giây
    public void Nhan_ra_giay_va_mili_giay(double value, long seconds) =>
        Assert.Equal(seconds, QuotaMath.FromUnix(value)!.Value.ToUnixTimeSeconds());

    [Fact]
    public void Khong_doc_duoc_han_muc_thi_ghi_khong_ro_chu_khong_phai_0()
    {
        var line = Assert.Single(ToolCardViewModel.Describe(Quota.Unknown("lý do")));
        Assert.Contains("Không rõ", line.Text);
        Assert.DoesNotContain("0%", line.Text);
        Assert.False(line.HasBar); // không rõ thì không vẽ thanh
    }

    [Fact]
    public void Thanh_han_muc_ve_dung_phan_con_lai()
    {
        var today = DateTime.Today;
        var lines = ToolCardViewModel.Describe(new Quota
        {
            Source = QuotaSource.Live,
            Windows = [new("5 giờ", 72.9, today.AddHours(23)), new("7 ngày", 16, today.AddDays(2).AddHours(9)), new("Tháng", 0, today.AddDays(20)), new("Khác", 20, null)]
        });
        var weekday = today.AddDays(2).DayOfWeek is var d && d == DayOfWeek.Sunday ? "CN" : $"T{(int)d + 1}";
        Assert.Equal(["5 giờ: còn 72%", "7 ngày: sắp hết, còn 16%", "Tháng: sắp hết, còn 0%", "Khác: còn 20%"], lines.Select(l => l.Text));
        Assert.Equal([72, 16, 0, 20], lines.Select(l => l.Percent!.Value));
        Assert.Equal([false, true, true, false], lines.Select(l => l.IsLow));
        Assert.Equal(["đặt lại 23:00", $"đặt lại {weekday} 09:00", $"đặt lại 00:00 {today.AddDays(20):dd/MM}", ""], lines.Select(l => l.Reset));
    }

    [Fact]
    public void Han_muc_da_luu_bo_chu_ky_qua_gio_dat_lai()
    {
        var now = DateTimeOffset.Now;
        var last = new Quota { Source = QuotaSource.Live, Windows = [new("5 giờ", 3, now.AddMinutes(-1)), new("7 ngày", 50, now.AddDays(1))] };
        var cached = QuotaService.FromCache(last, now)!;
        Assert.Equal("7 ngày", Assert.Single(cached.Windows).Name);
        Assert.Equal(QuotaSource.Cached, cached.Source);
        Assert.Null(QuotaService.FromCache(last, now.AddDays(2)));
    }

    [Fact]
    public void Trang_thai_dang_nhap_Claude()
    {
        Assert.Equal(AuthState.LoggedOut, ClaudeTool.ParseStatus(new(1, "{\n \"loggedIn\": false,\n \"authMethod\": \"none\"\n}", "")).State);
        Assert.Equal(AuthState.LoggedIn, ClaudeTool.ParseStatus(new(0, "{\"loggedIn\": true}", "")).State);
        Assert.Equal(AuthState.Unknown, ClaudeTool.ParseStatus(new(0, "lỗi lạ", "")).State);
    }

    [Fact]
    public void Tai_khoan_Codex()
    {
        Assert.Equal(AuthState.LoggedOut, CodexTool.ParseAccount(Json("""{"account":null}""")).State);
        Assert.Equal(AuthState.LoggedOut, CodexTool.ParseAccount(Json("""{"account":{"type":"apiKey"}}""")).State);
        Assert.Equal("a@b.vn", CodexTool.ParseAccount(Json("""{"account":{"type":"chatgpt","email":"a@b.vn"}}""")).Account);
    }

    [Fact]
    public void Mo_hinh_Codex_an_muc_persistent()
    {
        var model = Assert.Single(CodexTool.ParseModels(Json("""
            {"data":[{"model":"gpt-x","displayName":"GPT X","isDefault":true,"defaultReasoningEffort":"medium",
             "supportedReasoningEfforts":[{"reasoningEffort":"low"},{"reasoningEffort":"ultra"},{"reasoningEffort":"persistent"}]},{"la":1}]}
            """)));
        Assert.Equal(["low", "ultra"], model.Efforts);
        Assert.True(model.IsDefault);
    }

    [Fact]
    public void Mo_hinh_Antigravity_gop_theo_muc()
    {
        var models = AntigravityTool.ParseModels("""
            Available models:
            gemini-4-neon-xhigh   Gemini Neon (XHigh)
            gemini-4-neon-low     Gemini Neon (Low)
            gemini-4-neon-medium  Gemini Neon (Medium)
            gemini-pro-orchestrator  Orchestrator
            """);
        Assert.Equal(["gemini-4-neon", "gemini-pro-orchestrator"], models.Select(m => m.Id));
        Assert.Equal("Gemini Neon", models[0].Name);
        Assert.Equal(["low", "medium", "xhigh"], models[0].Efforts);
        Assert.Equal("medium", models[0].DefaultEffort);
        Assert.False(models[1].EffortInName);
    }

    [Fact]
    public void Doc_loi_nhac_dang_nhap()
    {
        var text = LoginText.Clean("\u001b[1mVisit:\u001b[0m https://claude.ai/oauth?x=1&y=2\nPaste code here > ");
        Assert.Equal("https://claude.ai/oauth?x=1&y=2", LoginText.FindUrl(text)!.AbsoluteUri);
        Assert.True(LoginText.AsksForCode(text));
        Assert.Null(LoginText.FindUrl("https://claude.ai/oau")); // chưa in hết
        Assert.False(LoginText.AsksForCode("Opening browser to sign in"));
    }
}
