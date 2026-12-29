using System.Windows;
using System.Windows.Automation;
using System.Windows.Media.Imaging;

namespace AITeam.Views;

/// <summary>Xem một ảnh minh họa cỡ lớn. Kéo to cửa sổ thì ảnh to theo.</summary>
public partial class ImageWindow : Window
{
    private const double Around = 32, Below = 110; // lề hai bên, nút Đóng và thanh tiêu đề

    public ImageWindow(string title, BitmapSource picture)
    {
        InitializeComponent();
        Title = title;
        Picture.Source = picture;
        AutomationProperties.SetName(Picture, title);
        var screen = SystemParameters.WorkArea;
        var scale = Math.Min(1.6, Math.Min((screen.Width * 0.9 - Around) / picture.PixelWidth, (screen.Height * 0.9 - Below) / picture.PixelHeight));
        Width = picture.PixelWidth * scale + Around;
        Height = picture.PixelHeight * scale + Below;
    }
}
