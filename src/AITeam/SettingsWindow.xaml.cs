using System.IO;
using System.Windows;
using System.Windows.Interop;
using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;
using AITeam.ViewModels;
using AITeam.Views;
using Microsoft.Win32;

namespace AITeam;

public partial class SettingsWindow : Window
{
    private readonly AppPaths _paths;
    private readonly AppSettings _settings;
    private readonly List<ToolPathItem> _items;
    private readonly DataLocation? _location;
    private readonly StartupEntry? _startup;
    private readonly ThemePickerViewModel _themes;
    private string? _newFolder;

    /// <param name="location">Null khi nơi lưu bị cố định (giả lập, thử nghiệm), lúc đó không cho đổi.</param>
    public SettingsWindow(AppPaths paths, AppSettings settings, IEnumerable<IAiTool> tools, DataLocation? location, StartupEntry? startup, BackupListViewModel backups, AppUpdateViewModel update)
    {
        _location = location;
        _startup = startup;
        _paths = paths;
        _settings = settings;
        InitializeComponent();
        BackupTab.DataContext = backups;
        AboutTab.DataContext = update;
        NewVersion.IsChecked = settings.NotifyNewVersion;
        ThemeTab.DataContext = _themes = new ThemePickerViewModel(settings, WindowFrame.UseTheme);
        Minutes.Text = settings.StepTimeoutMinutes.ToString();
        Rounds.Text = settings.FixRounds.ToString();
        AutoResume.IsChecked = settings.AutoResume;
        NotifyQuota.IsChecked = settings.NotifyQuota;
        InTray.IsChecked = settings.StartInTray;
        InEnglish.IsChecked = settings.Language == L.English;
        InVietnamese.IsChecked = settings.Language != L.English;
        AutoRun.IsChecked = settings.AutoRunPlan;
        Steers.IsChecked = settings.FollowUp == FollowUp.Steer;
        Queues.IsChecked = settings.FollowUp == FollowUp.Queue;
        Suggests.IsChecked = settings.SuggestNext;
        ToTray.IsChecked = settings.MinimizeToTray;
        KeepRunning.IsChecked = settings.KeepRunning;
        WithWindows.IsEnabled = startup is not null;
        WithWindows.IsChecked = startup?.IsOn == true;
        DataFolder.Text = paths.Root;
        ChangeFolder.IsEnabled = location is not null;
        AboutList.ItemsSource = AboutInfo.Lines;
        PathList.ItemsSource = _items =
            [.. tools.Select(t => new ToolPathItem(t.Id, t.DisplayName) { Path = settings.ToolPaths.GetValueOrDefault(t.Id, "") })];
    }

    /// <summary>Người dùng muốn mở lại ngay để chuyển dữ liệu.</summary>
    public bool WantsRestart { get; private set; }

    private void PickDataFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = T("Chọn nơi lưu dữ liệu") };
        if (dialog.ShowDialog(this) != true) return;
        var target = DataLocation.FitChoice(dialog.FolderName);
        if (ProjectFolder.Same(target, _paths.Root))
        {
            (_newFolder, DataFolder.Text, FolderNote.Text) = (null, _paths.Root, "");
            return;
        }
        if (DataLocation.CheckTarget(target, _paths.Root) is { } problem)
        {
            Problem.Text = problem;
            return;
        }
        Problem.Text = "";
        _newFolder = target;
        DataFolder.Text = target;
        FolderNote.Text = DataLocation.HasData(target)
            ? T("Nơi này đã có dữ liệu S-AITeamwork nên sẽ được dùng luôn. Dữ liệu hiện tại ở lại chỗ cũ.")
            : T("Dữ liệu được chép sang đây khi ứng dụng mở lại.");
    }

    /// <summary>Dùng bảng chọn màu có sẵn của Windows.</summary>
    private void PickColor(object sender, RoutedEventArgs e)
    {
        var item = (ThemeColor)((FrameworkElement)sender).DataContext;
        var now = item.Value;
        using var dialog = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(now.R, now.G, now.B) };
        if (dialog.ShowDialog(new DialogOwner(new WindowInteropHelper(this).Handle)) == System.Windows.Forms.DialogResult.OK)
            item.Value = System.Windows.Media.Color.FromRgb(dialog.Color.R, dialog.Color.G, dialog.Color.B);
    }

    private void RestoreTheme(object? sender, EventArgs e)
    {
        if (DialogResult != true) _themes.Cancel();
    }

    private sealed record DialogOwner(nint Handle) : System.Windows.Forms.IWin32Window;

    private void PickFile(object sender, RoutedEventArgs e)
    {
        var item = (ToolPathItem)((FrameworkElement)sender).DataContext;
        var dialog = new OpenFileDialog { Title = T($"Chọn file của {item.Name}"), Filter = T("Chương trình (*.exe;*.cmd)|*.exe;*.cmd") };
        if (dialog.ShowDialog(this) == true) item.Path = dialog.FileName;
    }

    /// <summary>Chỉ tính dung lượng khi mở thẻ này, để cửa sổ Cài đặt hiện ngay.</summary>
    private async void ShowBackups(object sender, RoutedEventArgs e) => await ((BackupListViewModel)BackupTab.DataContext).LoadAsync();

    private void OpenDataFolder(object sender, RoutedEventArgs e) => ShellOpen.Folder(_paths.Root);

    private void ShowHistory(object sender, RoutedEventArgs e)
    {
        var history = VersionHistory.Load(L.IsEnglish);
        new TextWindow(T("Có gì mới"), VersionHistory.All(history), query => VersionHistory.Search(history, query)) { Owner = this }.ShowDialog();
    }

    private void OpenGuide(object sender, RoutedEventArgs e)
    {
        var page = AboutInfo.Guide(L.IsEnglish);
        try { ShellOpen.WebPage(page); }
        catch (System.ComponentModel.Win32Exception) { Problem.Text = T($"Không mở được trình duyệt. Bạn tự mở trang này: {page}"); } // máy chưa có trình duyệt mặc định
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(Minutes.Text.Trim(), out var minutes) || minutes is < 1 or > 240)
        {
            Problem.Text = T("Giới hạn thời gian phải là số phút từ 1 đến 240.");
            return;
        }
        if (!int.TryParse(Rounds.Text.Trim(), out var rounds) || rounds is < 0 or > 3)
        {
            Problem.Text = T("Số vòng sửa lỗi phải từ 0 đến 3.");
            return;
        }
        foreach (var item in _items)
        {
            var path = item.Path.Trim().Trim('"');
            var valid = path.Length == 0
                || (Path.IsPathFullyQualified(path) && File.Exists(path) && Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".cmd");
            if (!valid)
            {
                Problem.Text = T($"{item.Name}: không tìm thấy file .exe hoặc .cmd này.");
                return;
            }
        }
        foreach (var item in _items)
        {
            var path = item.Path.Trim().Trim('"');
            if (path.Length == 0) _settings.ToolPaths.Remove(item.Id);
            else _settings.ToolPaths[item.Id] = path;
        }
        _settings.StepTimeoutMinutes = minutes;
        _settings.FixRounds = rounds;
        _settings.AutoResume = AutoResume.IsChecked == true;
        _settings.NotifyQuota = NotifyQuota.IsChecked == true;
        _settings.NotifyNewVersion = NewVersion.IsChecked == true;
        _settings.StartInTray = InTray.IsChecked == true;
        _settings.AutoRunPlan = AutoRun.IsChecked == true;
        _settings.FollowUp = Steers.IsChecked == true ? FollowUp.Steer : FollowUp.Queue;
        _settings.SuggestNext = Suggests.IsChecked == true;
        _settings.MinimizeToTray = ToTray.IsChecked == true;
        _settings.KeepRunning = KeepRunning.IsChecked == true;
        var language = InEnglish.IsChecked == true ? L.English : L.Vietnamese;
        var languageChanged = language != (_settings.Language ?? L.Vietnamese);
        _settings.Language = language;
        _themes.Save(_settings);
        JsonStore.Save(_paths.Settings, _settings);
        if (_startup is not null && _startup.IsOn != (WithWindows.IsChecked == true)) _startup.Set(WithWindows.IsChecked == true);
        if (languageChanged && _location is not null) _location.Language = language;
        if (_newFolder is not null)
        {
            _location!.MoveNextTime(_newFolder);
            WantsRestart = MessageDialog.Show(this, T("Đổi nơi lưu dữ liệu"),
                T($"Ứng dụng cần mở lại để dùng:\n{_newFolder}"), T("Mở lại ngay"), T("Để lần mở sau")) == 0;
        }
        else if (languageChanged)
            WantsRestart = MessageDialog.Show(this, T("Đổi ngôn ngữ"), T("Ứng dụng cần mở lại để dùng ngôn ngữ mới."), T("Mở lại ngay"), T("Để lần mở sau")) == 0;
        DialogResult = true;
    }

    private sealed class ToolPathItem(string id, string name) : ObservableObject
    {
        private string _path = "";
        public string Id => id;
        public string Name => name;
        public string Path { get => _path; set => Set(ref _path, value); }
    }
}
