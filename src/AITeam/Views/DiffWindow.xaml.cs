using System.Windows;
using AITeam.Services;

namespace AITeam.Views;

/// <summary>Xem dòng thêm và dòng xóa của một file.</summary>
public partial class DiffWindow : Window
{
    public DiffWindow(string title, string note, IReadOnlyList<DiffLine> lines)
    {
        InitializeComponent();
        Title = title;
        Note.Text = lines.Any(l => l.Kind is DiffKind.Added or DiffKind.Removed) ? note : T($"{note} Nội dung hiện giống nhau.");
        Lines.ItemsSource = lines;
    }
}
