using System.ComponentModel;
using System.Windows;
using AITeam.ViewModels;

namespace AITeam.Views;

/// <summary>Cửa sổ bộ cài mở để tải và cài các công cụ AI còn thiếu.</summary>
public partial class ToolSetupWindow : Window
{
    private readonly ToolSetupViewModel _setup;

    public ToolSetupWindow(ToolSetupViewModel setup)
    {
        InitializeComponent();
        DataContext = _setup = setup;
        Loaded += async (_, _) =>
        {
            await setup.RunAsync();
            if (setup.AllReady) Close(); // xong hết thì trả lại cho bộ cài, không bắt bấm thêm
        };
    }

    private void CloseWindow(object sender, RoutedEventArgs e) => Close();

    /// <summary>Đang cài thì nút X chỉ là Hủy. Dừng hẳn rồi cửa sổ mới đóng được.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (_setup.IsRunning)
        {
            e.Cancel = true;
            _setup.Cancel();
        }
        base.OnClosing(e);
    }
}
