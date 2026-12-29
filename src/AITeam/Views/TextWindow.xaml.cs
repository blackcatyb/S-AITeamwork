using System.Windows;

namespace AITeam.Views;

/// <summary>Cửa sổ chỉ để đọc một đoạn dài.</summary>
public partial class TextWindow : Window
{
    public TextWindow(string title, string markdown)
    {
        InitializeComponent();
        Title = title;
        Body.Text = markdown;
        ContentRendered += (_, _) => // chỉ vừa khít nội dung lúc mở, sau đó kéo to nhỏ tùy ý
        {
            SizeToContent = SizeToContent.Manual;
            Body.MaxHeight = double.PositiveInfinity;
        };
    }
}
