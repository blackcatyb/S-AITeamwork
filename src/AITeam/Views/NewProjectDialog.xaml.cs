using System.IO;
using System.Windows;
using AITeam.Models;
using AITeam.Services;
using Microsoft.Win32;

namespace AITeam.Views;

public partial class NewProjectDialog : Window
{
    private readonly AppSettings _settings;

    public NewProjectDialog(AppSettings settings)
    {
        _settings = settings;
        InitializeComponent();
        ParentBox.Text = settings.LastParentFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        Loaded += (_, _) => NameBox.Focus();
    }

    public NewProjectResult? Result { get; private set; }

    /// <summary>Kiểm tra ngay khi gõ. Chưa tạo gì trên ổ đĩa ở bước này.</summary>
    private void Update(object sender, RoutedEventArgs e)
    {
        if (CreateButton is null) return; // giao diện chưa dựng xong
        var nameProblem = ProjectFolder.CheckName(NameBox.Text);
        var target = nameProblem is null ? Target() : null;
        Preview.Text = target is null ? "" : T($"Sẽ tạo thư mục: {target}");
        Problem.Text = NameBox.Text.Length == 0 ? ""
            : nameProblem ?? (target is null ? T("Nơi lưu không hợp lệ.") : null) ?? "";
        CreateButton.IsEnabled = target is not null;
    }

    private string? Target()
    {
        var parent = ParentBox.Text.Trim();
        return Path.IsPathFullyQualified(parent) && parent.IndexOfAny(Path.GetInvalidPathChars()) < 0
            ? Path.Combine(parent, NameBox.Text.Trim())
            : null;
    }

    private void PickParent(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = T("Chọn nơi lưu dự án") };
        if (Directory.Exists(ParentBox.Text)) dialog.InitialDirectory = ParentBox.Text;
        if (dialog.ShowDialog(this) == true) ParentBox.Text = dialog.FolderName;
    }

    private void Create(object sender, RoutedEventArgs e)
    {
        if (Target() is not { } target) return;
        var name = NameBox.Text.Trim();
        Problem.Text = ProjectFolder.CheckFolder(target) ?? "";
        if (Problem.Text.Length > 0) return;

        try
        {
            if (File.Exists(target))
            {
                Problem.Text = T("Đã có một file trùng tên ở nơi này. Hãy đổi tên dự án.");
                return;
            }
            if (ProjectFolder.HasContent(target)
                && MessageDialog.Show(this, T("Thư mục đã có file"),
                    T($"{target} đã tồn tại và có file bên trong. Bạn muốn mở thư mục đó hay đổi tên dự án?"), T("Mở thư mục đó"), T("Đổi tên")) != 0)
            {
                NameBox.Focus();
                NameBox.SelectAll();
                return;
            }
            Directory.CreateDirectory(target);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Problem.Text = T("Không tạo được thư mục ở đây, có thể do thiếu quyền ghi. Hãy chọn nơi lưu khác.");
            return;
        }
        if (!ProjectFolder.CanWrite(target))
        {
            Problem.Text = T("Không có quyền ghi vào thư mục này. Hãy chọn nơi lưu khác.");
            return;
        }

        _settings.LastParentFolder = ParentBox.Text.Trim();
        Result = new NewProjectResult(name, target);
        DialogResult = true;
    }
}
