using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AITeam.Models;
using AITeam.ViewModels;

namespace AITeam.Views;

public partial class ChatView : UserControl
{
    /// <summary>Đang ở cuối hội thoại, nên nội dung mới thì tự cuộn theo.</summary>
    private bool _follow = true;
    private ScrollViewer? _scroll;

    /// <summary>Windows báo liên tục khi còn kéo file ở trên khung này. Ngừng báo nghĩa là file đã được kéo ra ngoài.</summary>
    private readonly DispatcherTimer _dragGone = new() { Interval = TimeSpan.FromMilliseconds(300) };

    public ChatView()
    {
        InitializeComponent();
        _dragGone.Tick += (_, _) => HideDropHint();
    }

    public void FocusInput()
    {
        Input.Focus();
        Input.CaretIndex = Input.Text.Length;
    }

    /// <summary>
    /// Enter để gửi, Shift+Enter để xuống dòng. Khi bộ gõ còn đang ghép chữ, WPF báo phím là
    /// ImeProcessed chứ không phải Enter, nên không gửi nhầm.
    /// </summary>
    private void InputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && PasteFiles())
        {
            e.Handled = true;
            return;
        }
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
        e.Handled = true;
        if (DataContext is MainViewModel main && main.SendCommand.CanExecute(null))
        {
            _follow = true;
            main.SendCommand.Execute(null);
        }
    }

    /// <summary>Dán file hoặc ảnh thành đính kèm. Có chữ thì để ô nhập dán như bình thường.</summary>
    private bool PasteFiles()
    {
        if (DataContext is not MainViewModel { Current: { } current } main) return false;
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                _ = main.Runs.AttachAsync(current, Clipboard.GetFileDropList().Cast<string>().ToList());
                return true;
            }
            if (Clipboard.ContainsText() || !Clipboard.ContainsImage() || Clipboard.GetImage() is not { } image) return false;
            var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } };
            using var stream = new MemoryStream();
            encoder.Save(stream);
            main.Runs.AttachImage(current, stream.ToArray());
            return true;
        }
        catch (COMException) { return false; } // ứng dụng khác đang giữ bộ nhớ tạm
    }

    private void FilesDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return; // kéo chữ thì để ô nhập tự xử lý
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
        DropHint.Visibility = Visibility.Visible;
        _dragGone.Stop();
        _dragGone.Start();
    }

    private void HideDropHint()
    {
        _dragGone.Stop();
        DropHint.Visibility = Visibility.Collapsed;
    }

    /// <summary>Ba mức quyền của AI trong dự án đang mở.</summary>
    private void ShowAccessMenu(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel { Current.Project: { } project } main) return;
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Top };
        foreach (var (access, note) in new[]
        {
            (ProjectAccess.Edit, T("Tạo và sửa file, không chạy lệnh")),
            (ProjectAccess.Full, T("Thêm quyền xóa file, chạy lệnh, cài thư viện, build và kiểm thử trong thư mục")),
            (ProjectAccess.Test, T("Như trên, và tự mở sản phẩm rồi bấm, gõ để kiểm thử"))
        })
        {
            var text = new StackPanel { Children = { new TextBlock { Text = ProjectViewModel.AccessName(access) }, new TextBlock { Text = note, FontSize = 12, Opacity = 0.7 } } };
            var item = new MenuItem { Header = text, IsChecked = project.Access == access };
            AutomationProperties.SetName(item, ProjectViewModel.AccessName(access));
            item.Click += (_, _) => main.ChooseAccess(project, access);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private async void FilesDropped(object sender, DragEventArgs e)
    {
        HideDropHint();
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || DataContext is not MainViewModel { Current: { } current } main) return;
        e.Handled = true;
        await main.Runs.AttachAsync(current, files);
    }

    /// <summary>Các ô chữ trong tin nhắn giữ mất con lăn chuột, nên cuộn thẳng cả hội thoại.</summary>
    private void MessagesWheel(object sender, MouseWheelEventArgs e)
    {
        // Bảng chọn AI mở từ bảng phân công nằm trong cửa sổ nổi riêng, nên để nó tự cuộn.
        if (_scroll is null || e.OriginalSource is Visual source && !MessageList.IsAncestorOf(source)) return;
        e.Handled = true;
        _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset - e.Delta);
    }

    /// <summary>Nội dung dài thêm thì cuộn theo, trừ khi người dùng đang kéo lên đọc.</summary>
    private void MessagesScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource is not ScrollViewer scroll || scroll.TemplatedParent != MessageList) return;
        _scroll = scroll;
        if (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0)
        {
            if (_follow) scroll.ScrollToEnd();
        }
        else if (e.VerticalChange != 0) _follow = scroll.VerticalOffset >= scroll.ScrollableHeight - 8;
        ToEnd.Visibility = _follow || scroll.ScrollableHeight <= 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ScrollToEnd(object sender, RoutedEventArgs e)
    {
        _follow = true;
        _scroll?.ScrollToEnd();
    }
}
