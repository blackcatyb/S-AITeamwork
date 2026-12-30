using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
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

    /// <summary>
    /// Tự chọn dòng thay cho ListBox. Chọn xong thì bảng đổi chiều cao và các dòng trượt đi dưới con trỏ, trong khi ListBox
    /// chọn theo mọi dòng con trỏ lướt qua lúc còn giữ chuột, nên lần bấm sẽ nhảy sang dòng khác.
    /// </summary>
    private void RowPressed(object sender, MouseButtonEventArgs e)
    {
        var list = (ListBox)sender;
        if (e.OriginalSource is not DependencyObject source || ItemsControl.ContainerFromElement(list, source) is not ListBoxItem row) return; // thanh cuộn
        for (var at = source; at is Visual && at != row; at = VisualTreeHelper.GetParent(at))
            if (at is ButtonBase) return; // nút Đăng nhập trong dòng
        e.Handled = true;
        if (e.ClickCount > 1) return; // bấm đúp: lần thứ hai có thể rơi vào dòng vừa trượt tới
        row.Focus();
        list.SelectedItem = list.ItemContainerGenerator.ItemFromContainer(row);
    }

    private void PopupClosed(object sender, EventArgs e)
    {
        var button = ((Popup)sender).PlacementTarget;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => button.IsHitTestVisible = true);
    }
}
