using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace AITeam.Views;

/// <summary>Nút chọn AI kèm bảng chọn. Dùng ở ô nhập và trong bảng phân công.</summary>
public partial class RolePicker : UserControl
{
    public RolePicker() => InitializeComponent();

    /// <summary>Kiểu nút, quyết định màu theo loại việc.</summary>
    public Style ButtonStyle { get => Opener.Style; set => Opener.Style = value; }

    /// <summary>
    /// Bảng tự đóng ngay khi nhấn chuột ra ngoài, rồi chính lần nhấn đó mới tới nút.
    /// Nếu nút nhận luôn thì bảng vừa đóng lại mở ra, nên chỉ cho nút nhận chuột sau khi lần nhấn đã xử lý xong.
    /// </summary>
    private void PopupOpened(object sender, EventArgs e) => ((Popup)sender).PlacementTarget.IsHitTestVisible = false;

    private void PopupClosed(object sender, EventArgs e)
    {
        var button = ((Popup)sender).PlacementTarget;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => button.IsHitTestVisible = true);
    }
}
