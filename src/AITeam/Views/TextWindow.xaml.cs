using System.Windows;
using System.Windows.Controls;

namespace AITeam.Views;

/// <summary>Cửa sổ chỉ để đọc một đoạn dài.</summary>
public partial class TextWindow : Window
{
    private readonly Func<string, string>? _search;

    /// <param name="search">Có thì hiện ô tìm kiếm. Nhận chữ đang gõ, trả về nội dung cần hiện.</param>
    public TextWindow(string title, string markdown, Func<string, string>? search = null)
    {
        _search = search;
        InitializeComponent();
        Title = title;
        Body.Text = markdown;
        ContentRendered += (_, _) => // chỉ vừa khít nội dung lúc mở, sau đó kéo to nhỏ tùy ý
        {
            SizeToContent = SizeToContent.Manual;
            Body.MaxHeight = double.PositiveInfinity;
        };
        if (search is null) return;
        SearchRow.Visibility = Visibility.Visible;
        CloseButton.IsDefault = false; // Enter trong ô tìm không được đóng cửa sổ
        Loaded += (_, _) => SearchBox.Focus();
    }

    private void Search(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Body.Text = _search!(SearchBox.Text);
        Body.ScrollToHome();
    }
}
