using AITeam.Tools;

namespace AITeam.Tests;

/// <summary>Dữ liệu thật của Antigravity CLI 1.6.4.</summary>
public class AntigravityRealTests
{
    [Fact]
    public void Doc_danh_sach_mo_hinh_ngan_bang_tab()
    {
        var models = AntigravityTool.ParseModels("""
            Fetching available models...
            gemini-helium-high	Gemini Helium (High)
            gemini-helium-low	Gemini Helium (Low)
            gemini-4-hydrogen-medium	Gemini Hydrogen (Medium)
            """);
        Assert.Equal(["Gemini Helium", "Gemini Hydrogen"], models.Select(m => m.Name));
        Assert.Equal(["low", "high"], models[0].Efforts);
    }

    [Fact]
    public void Doc_han_muc()
    {
        const string bucket = """{"id":"gemini-weekly","name":"Weekly Limit Remaining","window":"weekly","remaining_fraction":0.84,"reset_time":"2027-01-04T06:42:10Z"}""";
        static string Usage(string buckets) =>
            """{"status":"SUCCESS","command":{"name":"usage","data":{"groups":[{"name":"Gemini Models","buckets":[""" + buckets + "]}]}}}";

        var window = Assert.Single(AntigravityTool.ParseUsage(Usage(bucket)));
        Assert.Equal(("7 ngày", 84d), (window.Name, Math.Round(window.RemainingPercent, 6)));
        Assert.Equal(DateTimeOffset.Parse("2027-01-04T06:42:10Z"), window.ResetsAt);

        foreach (var bad in new[] { "", "không phải JSON", "[]", "{}", Usage(""), Usage("{}"), Usage("""{"remaining_fraction":84}""") })
            Assert.Empty(AntigravityTool.ParseUsage(bad)); // không rõ thì không hiện số
    }
}
