using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using AITeam.Models;
using AITeam.Themes;
using Microsoft.Win32;

namespace AITeam.Views;

/// <summary>
/// Ba việc áp dụng cho mọi cửa sổ: bộ màu theo chủ đề và giao diện sáng hoặc tối, thanh tiêu đề sáng hoặc tối theo đó (WPF không tự làm trên Windows 10),
/// và không để cửa sổ to hơn màn hình khi phóng to 150-200%.
/// </summary>
internal static class WindowFrame
{
    private const int UseDarkTitleBar = 20; // DWMWA_USE_IMMERSIVE_DARK_MODE
    private const int NonClientActivate = 0x0086; // WM_NCACTIVATE

    private static ResourceDictionary? _colors;
    private static ThemePalette _palette = ThemePalette.Default;
    private static (ThemePalette, ThemeMode, bool Dark, bool HighContrast)? _shown;

    public static void Register()
    {
        UseColors();
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            var window = (Window)sender;
            window.MaxHeight = window.ResizeMode == ResizeMode.NoResize ? SystemParameters.WorkArea.Height : double.PositiveInfinity;
            Update(window);
        }));
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General)
                Application.Current?.Dispatcher.BeginInvoke(UpdateAll);
        };
    }

    /// <summary>Đổi chủ đề và nền sáng tối cho mọi cửa sổ đang mở, có hiệu lực ngay.</summary>
    public static void UseTheme(ThemePalette palette, Brightness brightness)
    {
        _palette = palette;
        var mode = brightness switch
        {
            Brightness.Light => ThemeMode.Light,
            Brightness.Dark => ThemeMode.Dark,
            _ => ThemeMode.System,
        };
        if (Application.Current.ThemeMode != mode) Application.Current.ThemeMode = mode;
        UpdateAll();
    }

    private static void UpdateAll()
    {
        UseColors();
        foreach (Window window in Application.Current.Windows) Update(window);
    }

    private static bool IsDark => Application.Current.ThemeMode == ThemeMode.Dark || Application.Current.ThemeMode == ThemeMode.System
        && Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;

    private static void UseColors()
    {
        var (mode, dark, highContrast) = (Application.Current.ThemeMode, IsDark, SystemParameters.HighContrast);
        if (_shown == (_palette, mode, dark, highContrast)) return; // đổi mode thì WPF nạp lại bộ màu của nó, nên phải đặt lại màu của mình lên trên
        _shown = (_palette, mode, dark, highContrast);

        var next = new ResourceDictionary();
        next.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"/S-AITeamwork;component/Themes/Colors.{(dark ? "Dark" : "Light")}.xaml", UriKind.Relative) });
        if (_palette != ThemePalette.Default && !highContrast) // người dùng bật tương phản cao của Windows thì để Windows quyết định màu
            foreach (var (name, color) in _palette.Colors(dark))
            {
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                next[name] = brush;
            }
        var all = Application.Current.Resources.MergedDictionaries;
        all.Add(next);
        if (_colors is not null) all.Remove(_colors);
        _colors = next;
    }

    private static void Update(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0) return;
        var dark = IsDark ? 1 : 0;
        if (DwmSetWindowAttribute(handle, UseDarkTitleBar, ref dark, sizeof(int)) != 0) return; // bản Windows cũ không hỗ trợ
        // Windows 10 không tự vẽ lại thanh tiêu đề, nên báo đổi trạng thái chọn rồi trả về như cũ.
        SendMessage(handle, NonClientActivate, window.IsActive ? 0 : 1, 0);
        SendMessage(handle, NonClientActivate, window.IsActive ? 1 : 0, 0);
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);
}
