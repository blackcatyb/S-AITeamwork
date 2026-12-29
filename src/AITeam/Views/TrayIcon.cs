using System.Drawing;
using System.Windows.Forms;

namespace AITeam.Views;

/// <summary>Biểu tượng ở khay hệ thống. Dùng NotifyIcon có sẵn của Windows Forms, vì WPF không có thành phần này.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;

    /// <param name="told">Thông báo vừa đóng, để ẩn lại biểu tượng nếu nó chỉ hiện ra để báo.</param>
    public TrayIcon(string title, Action open, Action exit, Action told)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(T("Mở S-AITeamwork"), null, (_, _) => open());
        menu.Items.Add(T("Thoát hẳn"), null, (_, _) => exit());
        _icon = new NotifyIcon { Text = title, Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!), ContextMenuStrip = menu };
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) open(); };
        _icon.BalloonTipClicked += (_, _) => { open(); told(); };
        _icon.BalloonTipClosed += (_, _) => told();
    }

    public bool IsVisible { get => _icon.Visible; set => _icon.Visible = value; }

    /// <summary>Hiện thông báo của Windows. Windows chỉ nhận thông báo từ biểu tượng đang hiện.</summary>
    public void Tell(string text)
    {
        _icon.Visible = true;
        _icon.ShowBalloonTip(4000, "S-AITeamwork", text, ToolTipIcon.Info);
    }

    public void Dispose()
    {
        _icon.Visible = false; // nếu không, biểu tượng còn nằm lại đến khi rê chuột qua
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
    }
}
