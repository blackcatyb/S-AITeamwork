using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace AITeam.Views;

/// <summary>Hộp thoại nhỏ dùng chung: thông báo, xác nhận, và nhập một dòng chữ.</summary>
public sealed class MessageDialog : Window
{
    private int _answer = -1;
    private readonly TextBox? _input;

    private MessageDialog(Window? owner, string title, string message, string? value, string[] buttons)
    {
        Title = title;
        Owner = owner is { IsLoaded: true, IsVisible: true } ? owner : null;
        WindowStartupLocation = Owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = Owner is null; // không có cửa sổ mẹ thì phải tìm lại được khi bị che
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;
        SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

        var panel = new StackPanel { Margin = new Thickness(20), MinWidth = 340, MaxWidth = 460 };
        panel.Children.Add(new ScrollViewer
        {
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            MaxHeight = 380,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Focusable = false
        });
        if (value is not null)
        {
            _input = new TextBox { Text = value, Margin = new Thickness(0, 8, 0, 0), MaxLength = 100 };
            AutomationProperties.SetName(_input, message);
            panel.Children.Add(_input);
        }

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        for (var i = 0; i < buttons.Length; i++)
        {
            var index = i;
            var button = new Button
            {
                Content = buttons[i],
                MinWidth = 84,
                Margin = new Thickness(i == 0 ? 0 : 8, 0, 0, 0),
                IsDefault = i == 0,
                IsCancel = buttons.Length > 1 && i == buttons.Length - 1
            };
            button.SetResourceReference(StyleProperty, i == 0 ? "BlueButton" : "OutlineButton");
            button.Click += (_, _) => { _answer = index; DialogResult = true; };
            row.Children.Add(button);
        }
        panel.Children.Add(row);
        Content = panel;
        Loaded += (_, _) => { _input?.Focus(); _input?.SelectAll(); };
    }

    /// <summary>Trả về vị trí nút được bấm, hoặc -1 nếu đóng hộp thoại.</summary>
    public static int Show(Window? owner, string title, string message, params string[] buttons)
    {
        var dialog = new MessageDialog(owner, title, message, null, buttons);
        dialog.ShowDialog();
        return dialog._answer;
    }

    /// <summary>Cửa sổ "đang làm" không có nút. Nơi gọi tự đóng khi xong.</summary>
    public static Window Wait(string title, string message)
    {
        var dialog = new MessageDialog(null, title, message, null, []) { ShowInTaskbar = true };
        dialog.Show();
        return dialog;
    }

    public static string? AskText(Window? owner, string title, string label, string value)
    {
        var dialog = new MessageDialog(owner, title, label, value, [T("Lưu"), T("Hủy")]);
        dialog.ShowDialog();
        return dialog._answer == 0 ? dialog._input!.Text : null;
    }
}
