using System.Windows.Media;
using AITeam.Models;
using AITeam.Themes;

namespace AITeam.ViewModels;

/// <summary>Phần chọn nền sáng tối và chủ đề trong Cài đặt. Chọn là thấy ngay; bấm Lưu mới ghi lại, bấm Hủy thì về chủ đề cũ.</summary>
public sealed class ThemePickerViewModel : ObservableObject
{
    private readonly ThemePalette _before;
    private readonly Brightness _brightnessBefore;
    private readonly Action<ThemePalette, Brightness> _apply;
    private readonly ThemeItem _custom;
    private ThemeItem _selected;
    private Brightness _brightness;
    private bool _hasCustom;

    /// <param name="apply">Đổi giao diện các cửa sổ đang mở.</param>
    public ThemePickerViewModel(AppSettings settings, Action<ThemePalette, Brightness> apply)
    {
        _apply = apply;
        _before = ThemePalette.From(settings);
        _brightness = _brightnessBefore = settings.Brightness;
        var saved = ThemePalette.CustomFrom(settings);
        _hasCustom = saved is not null;
        _custom = new ThemeItem(saved ?? ThemePalette.Custom(_before.Main, _before.Action, _before.Background));
        Items = [.. ThemePalette.Presets.Select(p => new ThemeItem(p)), _custom];
        _selected = Items.First(i => i.Palette.Id == _before.Id);
        Colors =
        [
            new(T("Màu chính"), T("Nút tạo dự án, thanh hạn mức, liên kết"), () => _custom.Palette.Main, c => Change(_custom.Palette with { Main = c })),
            new(T("Màu nút"), T("Nút gửi, mở, đăng nhập"), () => _custom.Palette.Action, c => Change(_custom.Palette with { Action = c })),
            new(T("Màu nền"), T("Nền cửa sổ. Màu đậm sẽ được làm nhạt đi để chữ dễ đọc"), () => _custom.Palette.Background, c => Change(_custom.Palette with { Background = c })),
        ];
    }

    public IReadOnlyList<ThemeItem> Items { get; }
    public IReadOnlyList<ThemeColor> Colors { get; }
    public bool IsCustom => _selected == _custom;

    public bool FollowsWindows { get => _brightness is not (Brightness.Light or Brightness.Dark); set => Choose(value, Brightness.System); }
    public bool IsLight { get => _brightness == Brightness.Light; set => Choose(value, Brightness.Light); }
    public bool IsDark { get => _brightness == Brightness.Dark; set => Choose(value, Brightness.Dark); }

    public ThemeItem Selected
    {
        get => _selected;
        set
        {
            if (value is null || value == _selected) return;
            // Lần đầu tự chọn thì bắt đầu từ chủ đề đang xem, để chỉ phải sửa màu chưa ưng.
            if (value == _custom && !_hasCustom) Use(ThemePalette.Custom(_selected.Palette.Main, _selected.Palette.Action, _selected.Palette.Background));
            _selected = value;
            Raise(nameof(Selected));
            Raise(nameof(IsCustom));
            _apply(value.Palette, _brightness);
        }
    }

    public void Save(AppSettings settings)
    {
        _selected.Palette.SaveTo(settings);
        settings.Brightness = _brightness;
    }

    public void Cancel()
    {
        if (_selected.Palette != _before || _brightness != _brightnessBefore) _apply(_before, _brightnessBefore);
    }

    /// <summary>Ô tròn vừa bị bỏ chọn cũng báo về (false), chỉ quan tâm ô được chọn.</summary>
    private void Choose(bool chosen, Brightness brightness)
    {
        if (!chosen || brightness == _brightness) return;
        _brightness = brightness;
        Raise(nameof(FollowsWindows));
        Raise(nameof(IsLight));
        Raise(nameof(IsDark));
        _apply(_selected.Palette, brightness);
    }

    private void Change(ThemePalette palette)
    {
        Use(palette);
        _apply(palette, _brightness);
    }

    private void Use(ThemePalette palette)
    {
        _hasCustom = true;
        _custom.Palette = palette;
        foreach (var color in Colors) color.Refresh();
    }
}

/// <summary>Một ô chủ đề với ba màu mẫu.</summary>
public sealed class ThemeItem(ThemePalette palette) : ObservableObject
{
    private ThemePalette _palette = palette;

    public ThemePalette Palette
    {
        get => _palette;
        set
        {
            _palette = value;
            Raise(nameof(Main));
            Raise(nameof(Action));
            Raise(nameof(Background));
        }
    }

    public string Name => _palette.Name;
    public Brush Main => new SolidColorBrush(_palette.Main);
    public Brush Action => new SolidColorBrush(_palette.Action);
    public Brush Background => new SolidColorBrush(_palette.Background);
}

/// <summary>Một màu người dùng tự chỉnh được.</summary>
public sealed class ThemeColor(string name, string hint, Func<Color> read, Action<Color> write) : ObservableObject
{
    public string Name => name;
    public string Hint => hint;
    public Brush Brush => new SolidColorBrush(read());
    public Color Value { get => read(); set => write(value); }
    public void Refresh() => Raise(nameof(Brush));
}
