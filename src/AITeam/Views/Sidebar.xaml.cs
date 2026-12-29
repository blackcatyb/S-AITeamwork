using System.Windows;
using System.Windows.Controls;

namespace AITeam.Views;

public partial class Sidebar : UserControl
{
    public Sidebar() => InitializeComponent();

    /// <summary>Bấm chuột trái vào "Đã đăng nhập" cũng mở menu, không bắt phải bấm chuột phải.</summary>
    private void OpenAccountMenu(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;
        menu.PlacementTarget = button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }
}