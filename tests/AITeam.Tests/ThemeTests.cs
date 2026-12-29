using System.Windows.Media;
using AITeam.Models;
using AITeam.Themes;
using AITeam.ViewModels;

namespace AITeam.Tests;

public sealed class ThemeTests
{
    public static TheoryData<string, string, string> Palettes()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var p in ThemePalette.Presets.Skip(1)) data.Add(p.Main.ToString(), p.Action.ToString(), p.Background.ToString());
        // Người dùng có thể chọn bất kỳ màu nào, kể cả những bộ rất khó đọc.
        string[] hard = ["#FF000000", "#FFFFFFFF", "#FF808080", "#FFFF0000", "#FF00FF00", "#FF0000FF", "#FFFFFF00", "#FF7F3300"];
        foreach (var main in hard)
            foreach (var background in hard) data.Add(main, main, background);
        return data;
    }

    [Theory, MemberData(nameof(Palettes))]
    public void Chu_luon_doc_duoc_tren_moi_mau(string main, string action, string background)
    {
        var palette = ThemePalette.Custom(Read(main), Read(action), Read(background));
        foreach (var dark in new[] { false, true })
        {
            var colors = palette.Colors(dark);
            foreach (var window in new[] { colors["SolidBackgroundFillColorBaseBrush"], colors["SolidBackgroundFillColorSecondaryBrush"] })
            {
                Assert.True(ThemePalette.Contrast(dark ? Read("#FFFFFFFF") : Read("#FF1A1A1A"), window) >= 9, $"chữ thường trên {window}");
                Assert.True(ThemePalette.Contrast(colors["LinkText"], window) >= 4.5, $"liên kết trên {window}");
                Assert.True(ThemePalette.Contrast(colors["VioletLine"], window) >= 3, $"viền trên {window}");
            }
            foreach (var name in new[] { "Violet", "Blue", "VioletSoft", "BlueSoft" })
                Assert.True(ThemePalette.Contrast(colors[name + "Text"], colors[name + "Fill"]) >= 4.5, $"{name}, nền tối: {dark}");
        }
    }

    [Fact]
    public void Luu_va_doc_lai_duoc_chu_de()
    {
        var settings = new AppSettings();
        Assert.Equal(ThemePalette.Default, ThemePalette.From(settings));

        ThemePalette.Presets[2].SaveTo(settings);
        Assert.Equal(ThemePalette.Presets[2], ThemePalette.From(settings));

        var mine = ThemePalette.Custom(Read("#FF102030"), Read("#FF405060"), Read("#FFF0E0D0"));
        mine.SaveTo(settings);
        var json = System.Text.Json.JsonSerializer.Serialize(settings);
        Assert.Equal(mine, ThemePalette.From(System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json)!));
    }

    [Fact]
    public void File_cai_dat_hong_thi_ve_mac_dinh()
    {
        Assert.Equal(ThemePalette.Default, ThemePalette.From(new AppSettings { Theme = "không có" }));
        Assert.Equal(ThemePalette.Default, ThemePalette.From(new AppSettings { Theme = ThemePalette.CustomId }));
        Assert.Equal(ThemePalette.Default, ThemePalette.From(new AppSettings { Theme = ThemePalette.CustomId, CustomTheme = new("đỏ", "#12", "#GGGGGG") }));
    }

    [Fact]
    public void Tu_chon_bat_dau_tu_chu_de_dang_xem_va_huy_thi_ve_nhu_cu()
    {
        var settings = new AppSettings();
        var applied = new List<ThemePalette>();
        void Apply(ThemePalette palette, Brightness _) => applied.Add(palette);
        var picker = new ThemePickerViewModel(settings, Apply);

        picker.Selected = picker.Items[1];
        picker.Selected = picker.Items[^1];
        Assert.True(picker.IsCustom);
        Assert.Equal(ThemePalette.Presets[1].Main, applied[^1].Main);

        picker.Colors[0].Value = Read("#FF112233");
        Assert.Equal(Read("#FF112233"), applied[^1].Main);
        Assert.Equal(ThemePalette.Presets[1].Action, applied[^1].Action);

        picker.Cancel();
        Assert.Equal(ThemePalette.Default, applied[^1]);
        Assert.Equal(ThemePalette.Default, ThemePalette.From(settings));

        picker.Save(settings);
        picker = new ThemePickerViewModel(settings, Apply);
        Assert.True(picker.IsCustom);

        // Xem chủ đề khác rồi quay lại thì màu đã tự chọn vẫn còn.
        picker.Selected = picker.Items[2];
        picker.Save(settings);
        picker = new ThemePickerViewModel(settings, Apply);
        picker.Selected = picker.Items[^1];
        Assert.Equal(Read("#FF112233"), applied[^1].Main);
    }

    [Fact]
    public void Chon_nen_sang_toi_thi_xem_thu_ngay_va_chi_giu_khi_luu()
    {
        var settings = new AppSettings();
        var applied = new List<(ThemePalette Palette, Brightness Brightness)>();
        var picker = new ThemePickerViewModel(settings, (p, b) => applied.Add((p, b)));
        Assert.True(picker.FollowsWindows);

        picker.IsDark = true;
        picker.FollowsWindows = false; // WPF bỏ chọn ô cũ
        Assert.Equal((ThemePalette.Default, Brightness.Dark), Assert.Single(applied));
        Assert.True(picker.IsDark);
        Assert.False(picker.FollowsWindows);

        // Đổi màu sau đó không làm mất nền đã chọn.
        picker.Selected = picker.Items[1];
        Assert.Equal((ThemePalette.Presets[1], Brightness.Dark), applied[^1]);

        picker.Cancel();
        Assert.Equal((ThemePalette.Default, Brightness.System), applied[^1]);
        Assert.Equal(Brightness.System, settings.Brightness);

        picker.IsLight = true;
        picker.Save(settings);
        var json = System.Text.Json.JsonSerializer.Serialize(settings);
        settings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json)!;
        Assert.Equal(Brightness.Light, settings.Brightness);
        Assert.True(new ThemePickerViewModel(settings, (_, _) => { }).IsLight);

        // Cài đặt của bản cũ chưa có mục này thì vẫn theo Windows.
        Assert.Equal(Brightness.System, System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{}")!.Brightness);
    }

    private static Color Read(string text) => (Color)ColorConverter.ConvertFromString(text);
}
