using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using AITeam.Localization;
using AITeam.Models;
using AITeam.Services;

namespace AITeam.Tests;

public sealed partial class LocalizationTests
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
    private static readonly Dictionary<string, string> English = L.Load(L.English);

    private static string Source([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "AITeam"));

    private static IEnumerable<string> Files(string pattern) => Directory.EnumerateFiles(Source(), pattern, SearchOption.AllDirectories)
        .Where(f => !f.Contains(@"\bin\") && !f.Contains(@"\obj\"));

    [Fact]
    public void Every_text_in_xaml_goes_through_translation()
    {
        var problems = new List<string>();
        foreach (var file in Files("*.xaml"))
        {
            var text = Comment().Replace(File.ReadAllText(file), "");
            foreach (Match m in XamlKey().Matches(text))
            {
                var key = WebUtility.HtmlDecode(m.Groups[1].Value.Replace(@"\'", "'"));
                if (!English.ContainsKey(key)) problems.Add($"{Path.GetFileName(file)}: thiếu bản dịch \"{key}\"");
            }
            foreach (Match m in Attribute().Matches(text))
                if (Accents().IsMatch(m.Groups[2].Value) && !m.Groups[2].Value.Contains("{l:T") && m.Groups[1].Value != "GroupName"
                    && m.Groups[2].Value is not ("Tiếng Việt" or "Ngôn ngữ / Language")) problems.Add($"{Path.GetFileName(file)}: chưa dùng l:T \"{m.Groups[2].Value}\"");
        }
        Assert.Empty(problems);
    }

    /// <summary>Nút Hướng dẫn trỏ tới file trên GitHub, nên file đó phải còn trong thư mục docs.</summary>
    [Theory]
    [InlineData(false, "HUONG-DAN.md", "# Hướng dẫn")]
    [InlineData(true, "USER-GUIDE.md", "# S-AITeamwork user guide")]
    public void Guide_button_opens_the_page_in_the_current_language(bool english, string name, string title)
    {
        var page = AboutInfo.Guide(english);
        Assert.Equal(Uri.UriSchemeHttps, page.Scheme);
        Assert.EndsWith("/docs/" + name, page.AbsolutePath);
        Assert.StartsWith(title, File.ReadAllText(Path.Combine(Source(), "..", "..", "docs", name)));
    }

    /// <summary>Trang Kết nối tài khoản AI: người mới mở được hướng dẫn khi chưa có dự án nào.</summary>
    [Fact]
    public Task Guide_opens_before_any_project_exists() => Ui.Run(() =>
    {
        using var temp = new TempFolder();
        var dialogs = new FakeDialogs();
        var main = ProjectTests.CreateMain(new AppPaths(temp.Sub("dữ liệu")), dialogs);
        Assert.Empty(main.Projects);
        Assert.True(main.GuideCommand.CanExecute(null));
        main.GuideCommand.Execute(null);
        Assert.Equal(AboutInfo.Guide(english: false), Assert.Single(dialogs.Pages));
        return Task.CompletedTask;
    });

    [Fact]
    public void Every_plain_text_in_code_has_a_translation()
    {
        var problems = Files("*.cs").Where(f => Path.GetFileName(f) != "L.cs").SelectMany(f => CodeKey().Matches(File.ReadAllText(f)).Select(m => Regex.Unescape(m.Groups[1].Value)))
            .Where(k => !English.ContainsKey(k)).Distinct();
        Assert.Empty(problems);
    }

    /// <summary>Dòng còn chữ có dấu mà không gọi T thì rất có thể là chữ mới thêm quên dịch.</summary>
    [Fact]
    public void View_models_have_no_untranslated_text()
    {
        var problems = Files("*.cs").Where(f => f.Contains(@"\ViewModels\") || f.Contains(@"\Views\") || Path.GetDirectoryName(f) == Source())
            .SelectMany(f => File.ReadAllLines(f).Select((line, i) => (File: $"{Path.GetFileName(f)}:{i + 1}", Text: line.Split(" // ")[0].Trim())))
            .Where(l => !l.Text.StartsWith("//") && Accents().IsMatch(l.Text) && l.Text.Contains('"') && !l.Text.Contains("T(\"") && !l.Text.Contains("T($\""));
        Assert.Empty(problems);
    }

    [Fact]
    public void Translations_keep_every_placeholder_and_can_be_filled()
    {
        foreach (var (key, value) in English)
        {
            Assert.Equal(Holes(key), Holes(value));
            var count = Holes(key).Select(int.Parse).DefaultIfEmpty(-1).Max() + 1;
            var isTemplate = count > 0;
            if (isTemplate) L.Render(value, [.. Enumerable.Range(0, count).Select(object (i) => key.Contains($"{{{i}:HH") || key.Contains($"{{{i}:yyyy") ? DateTime.Now : 2)], Us);
            Assert.Equal(key.Length - key.TrimStart(' ', '\n').Length, value.Length - value.TrimStart(' ', '\n').Length);
            Assert.Equal(key.Length - key.TrimEnd(' ', '\n').Length, value.Length - value.TrimEnd(' ', '\n').Length);
        }

        static List<string> Holes(string text) => [.. Hole().Matches(text).Select(m => m.Groups[1].Value).Distinct().Order()];
    }

    [Theory]
    [InlineData(1, "1 file copied into the project")]
    [InlineData(3, "3 files copied into the project")]
    public void Plural_follows_the_number(int count, string expected) =>
        Assert.Equal(expected, L.Render(English["{0} file đã chép vào dự án"], [count], Us));

    [Fact]
    public void Interpolated_text_becomes_a_key_with_numbered_holes()
    {
        var name = "a{b}";
        TranslatedText text = $"Đã {{x}} {name} lúc {new DateTime(2026, 3, 5, 14, 7, 0):HH:mm}";
        Assert.Equal("Đã {{x}} {0} lúc {1:HH:mm}", text.Key);
        Assert.Equal("Đã {x} a{b} lúc 14:07", L.T(text));
    }

    [Theory]
    [InlineData("en", "vi", true, "en")] // lựa chọn trong Cài đặt thắng
    [InlineData(null, "en", false, "en")] // bộ cài đã ghi
    [InlineData(null, null, true, "vi")] // bản cũ chỉ có tiếng Việt
    [InlineData("xx", "yy", true, "vi")]
    public void Language_is_chosen_in_order(string? settings, string? registry, bool hasData, string expected) =>
        Assert.Equal(expected, DataLocation.ChooseLanguage(settings, registry, hasData));

    [Fact]
    public void Default_title_is_known_in_both_languages()
    {
        Assert.True(Conversation.IsDefaultTitle("Trò chuyện mới"));
        Assert.True(Conversation.IsDefaultTitle(English["Trò chuyện mới"]));
        Assert.False(Conversation.IsDefaultTitle("Làm game"));
    }

    [Fact]
    public void Ai_is_told_to_answer_in_english_only_when_chosen()
    {
        Assert.Equal("", PromptTemplates.ReplyLanguage(english: false));
        Assert.Contains("write in English", PromptTemplates.ReplyLanguage(english: true));
    }

    [GeneratedRegex("(?s)<!--.*?-->")] private static partial Regex Comment();
    [GeneratedRegex(@"\{l:T '((?:[^'\\]|\\.)*)'\}")] private static partial Regex XamlKey();
    [GeneratedRegex(@"([\w.:]+)=""([^""]*)""")] private static partial Regex Attribute();
    [GeneratedRegex(@"\bT\(""((?:[^""\\]|\\.)*)""\)")] private static partial Regex CodeKey();
    [GeneratedRegex(@"(?<!\{)\{(\d+)")] private static partial Regex Hole();
    [GeneratedRegex("[\u00C0-\u00D6\u00D8-\u00F6\u00F8-\u01B0\u1EA0-\u1EF9]")] private static partial Regex Accents();
}