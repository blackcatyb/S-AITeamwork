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
    }
}
