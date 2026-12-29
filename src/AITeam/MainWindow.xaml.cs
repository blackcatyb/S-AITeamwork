using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;
using AITeam.ViewModels;
using AITeam.Views;

namespace AITeam;

public partial class MainWindow : Window
{
    private readonly MainViewModel _main;
    private readonly TrayIcon _tray;
    private bool _hidden, _toldHidden, _exiting, _sessionEnding, _started, _keepUpdate;
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _ageTimer = new() { Interval = TimeSpan.FromMinutes(1) };

    public MainWindow(MainViewModel main)
    {
        InitializeComponent();
        // Màn hình phóng to 150-200% có thể nhỏ hơn kích thước mặc định.
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        DataContext = _main = main;
        main.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.ShowFilePanel)) FitColumns(); };
        main.FocusInput += () => Dispatcher.BeginInvoke(DispatcherPriority.Input, Chat.FocusInput);

        _saveTimer.Tick += (_, _) => main.SaveDrafts();
        _ageTimer.Tick += async (_, _) =>
        {
            main.RefreshAges();
            await main.Update.TickAsync();
        };
        ContentRendered += async (_, _) => await BeginAsync();
        _tray = new TrayIcon(main.WindowTitle, ShowFromTray, Exit, UpdateTray);
        UpdateTray();
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized && main.Settings.MinimizeToTray) HideToTray(); };
        Closing += OnClosing;
        Closed += (_, _) => _tray.Dispose();
    }

    // ----- Khay hệ thống và chạy nền -----

    /// <summary>Hiện cửa sổ. Khi Windows tự mở lúc khởi động thì nằm sẵn dưới khay, trừ khi người dùng bỏ chọn trong Cài đặt.</summary>
    public async void Start(bool quietly)
    {
        if (!quietly || !_main.Settings.StartInTray)
        {
            Show();
            return;
        }
        _hidden = true;
        UpdateTray();
        await BeginAsync(); // cửa sổ chưa hiện nhưng vẫn phải kiểm tra tài khoản và làm tiếp các việc đang chờ hạn mức
    }

    /// <summary>Đọc dự án và kiểm tra công cụ, đúng một lần, kể cả khi cửa sổ còn ẩn dưới khay.</summary>
    private async Task BeginAsync()
    {
        if (_started) return;
        _started = true;
        _saveTimer.Start();
        _ageTimer.Start();
        var starting = _main.StartAsync();
        if (!_hidden) _main.ShowWhatsNew(); // đang nằm dưới khay thì chờ đến khi mở cửa sổ
        await starting;
    }

    private bool UsesTray => _main.Settings.MinimizeToTray || _main.Settings.KeepRunning;

    /// <summary>Cửa sổ đang ẩn thì luôn phải có biểu tượng, nếu không sẽ không mở lại được.</summary>
    public void UpdateTray() => _tray.IsVisible = UsesTray || _hidden;

    private void HideToTray()
    {
        _hidden = true;
        UpdateTray();
        Hide();
        if (_toldHidden) return;
        _toldHidden = true;
        _tray.Tell(T("Ứng dụng vẫn chạy ở đây. Bấm biểu tượng để mở lại."));
    }

    public void ShowFromTray()
    {
        _hidden = false;
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        UpdateTray();
        WindowActivator.Activate(new WindowInteropHelper(this).Handle);
        if (_started) _main.ShowWhatsNew();
    }

    public void TellFromTray(string text) => _tray.Tell(text);

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_exiting && _main.Settings.KeepRunning)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }
        if (_sessionEnding || _main.CanClose())
        {
            _exiting = true;
            _main.Close();
            if (!_keepUpdate) _main.Update.InstallOnExit();
        }
        else e.Cancel = true;
    }

    private void Exit() => TryExit();

    /// <summary>Tắt hẳn. Trả về false nếu người dùng chọn không tắt vì đang có việc chạy.</summary>
    /// <param name="installUpdate">False thì chưa cài bản mới đang chờ lúc thoát, vì ứng dụng sắp mở lại hoặc bộ cài đã chạy rồi.</param>
    public bool TryExit(bool installUpdate = true)
    {
        if (!ConfirmExit()) return false;
        ExitNow(installUpdate);
        return true;
    }

    /// <summary>Hỏi lại nếu đang có việc chạy.</summary>
    public bool ConfirmExit()
    {
        if (_main.Runs.IsBusy || _main.Tools.Any(t => t.IsInstalling)) ShowFromTray(); // để thấy câu hỏi xác nhận
        return _main.CanClose();
    }

    /// <summary>Lưu lại rồi tắt hẳn, sau khi ConfirmExit đã đồng ý.</summary>
    public void ExitNow(bool installUpdate = true)
    {
        _keepUpdate = !installUpdate;
        _exiting = _sessionEnding = true; // đã hỏi rồi, không hỏi lại
        Close();
        Application.Current.Shutdown();
    }

    /// <summary>Windows đang tắt hoặc đăng xuất: lưu lại rồi thoát, không hỏi và không giữ máy.</summary>
    public void PrepareForSessionEnd() => _exiting = _sessionEnding = _keepUpdate = true;

    // ----- Kéo đổi độ rộng hai cột bên -----

    private void ColumnsResized(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged) FitColumns();
    }

    /// <summary>Đặt độ rộng theo lựa chọn đã lưu, thu bớt nếu cửa sổ đang hẹp.</summary>
    private void FitColumns()
    {
        var visible = _main.ShowFilePanel;
        var (left, right) = ColumnWidths.Fit(Root.ActualWidth, _main.Settings.SidebarWidth, _main.Settings.FilePanelWidth, visible);
        (LeftColumn.MinWidth, LeftColumn.MaxWidth) = (ColumnWidths.MinLeft, ColumnWidths.MaxLeft);
        (RightColumn.MinWidth, RightColumn.MaxWidth) = visible ? (ColumnWidths.MinRight, ColumnWidths.MaxRight) : (0, 0);
        MiddleColumn.MinWidth = ColumnWidths.MinMiddle;
        LeftColumn.Width = new GridLength(left);
        RightColumn.Width = new GridLength(right);
    }

    private void ColumnDragged(object sender, DragCompletedEventArgs e) => SaveColumn(sender);

    private void ColumnKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right) SaveColumn(sender);
    }

    /// <summary>Chỉ lưu cột vừa kéo, vì cột kia có thể đang bị thu tạm do cửa sổ hẹp.</summary>
    private void SaveColumn(object splitter)
    {
        if (Grid.GetColumn((UIElement)splitter) == 0) _main.Settings.SidebarWidth = LeftColumn.Width.Value;
        else _main.Settings.FilePanelWidth = RightColumn.Width.Value; // không dùng ActualWidth vì nó chỉ đổi sau khi vẽ lại
        _main.SaveSettings();
    }

    private void ResetLeftColumn(object sender, MouseButtonEventArgs e) => ResetColumns(ColumnWidths.DefaultLeft, _main.Settings.FilePanelWidth);

    private void ResetRightColumn(object sender, MouseButtonEventArgs e) => ResetColumns(_main.Settings.SidebarWidth, ColumnWidths.DefaultRight);

    private void ResetColumns(double left, double right)
    {
        (_main.Settings.SidebarWidth, _main.Settings.FilePanelWidth) = (left, right);
        _main.SaveSettings();
        FitColumns();
    }

    private void FileKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        OpenSelectedFile(sender, e);
    }

    private void OpenSelectedFile(object sender, RoutedEventArgs e)
    {
        if (FileList.SelectedItem is FileRow { Change: { Kind: not ChangeKind.Deleted } change } && _main.Current is { } current)
            _main.Runs.OpenFile(current.Project.Folder, change.Path);
    }

    private void ShowSelectedDiff(object sender, RoutedEventArgs e)
    {
        if (FileList.SelectedItem is FileRow { Change: { } change } && _main.Current is { } current) _main.Runs.ShowDiff(current, change);
    }

    private static string? DroppedFolder(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } paths && Directory.Exists(paths[0]) ? paths[0] : null;

    private void SidebarDragOver(object sender, DragEventArgs e)
    {
        e.Effects = DroppedFolder(e) is null ? DragDropEffects.None : DragDropEffects.Link;
        e.Handled = true;
    }

    private async void SidebarDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (DroppedFolder(e) is { } folder) await _main.OpenFolderAsync(folder);
    }

    /// <summary>Menu chọn tình huống giả lập cho từng công cụ, chỉ có khi chạy --mock.</summary>
    private void ShowScenarios(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender };
        foreach (var card in _main.Tools)
        {
            if (card.Tool is not MockTool tool) continue;
            var parent = new MenuItem { Header = card.Name };
            foreach (var scenario in Enum.GetValues<MockScenario>())
            {
                var item = new MenuItem { Header = ScenarioName(scenario), IsChecked = tool.Scenario == scenario };
                item.Click += async (_, _) =>
                {
                    card.CancelPending();
                    tool.Scenario = scenario;
                    await card.RefreshAsync(checkUpdate: true);
                };
                parent.Items.Add(item);
            }
            menu.Items.Add(parent);
        }
        if (_main.Update.Source is MockUpdates updates)
        {
            var parent = new MenuItem { Header = "S-AITeamwork" };
            foreach (var scenario in Enum.GetValues<MockUpdate>())
            {
                var item = new MenuItem { Header = ScenarioName(scenario), IsChecked = updates.Scenario == scenario };
                item.Click += (_, _) =>
                {
                    updates.Scenario = scenario;
                    if (_main.Update.CheckCommand.CanExecute(null)) _main.Update.CheckCommand.Execute(null);
                };
                parent.Items.Add(item);
            }
            menu.Items.Add(parent);
        }
        menu.IsOpen = true;
    }

    private static string ScenarioName(MockUpdate scenario) => scenario switch
    {
        MockUpdate.None => T("Không có bản mới"),
        MockUpdate.Available => T("Có bản mới"),
        MockUpdate.BadFile => T("Có bản mới, file tải về bị hỏng"),
        MockUpdate.Drops => T("Có bản mới, mất mạng khi đang tải"),
        _ => T("Không có mạng")
    };

    private static string ScenarioName(MockScenario scenario) => scenario switch
    {
        MockScenario.Normal => T("Bình thường"),
        MockScenario.NotInstalled => T("Chưa cài"),
        MockScenario.NoWinget => T("Chưa cài, máy không có winget"),
        MockScenario.NoStore => T("Chưa cài, không có cả winget và Store"),
        MockScenario.Broken => T("Bị hỏng, cần cài lại"),
        MockScenario.Outdated => T("Có bản mới"),
        MockScenario.LoggedOut => T("Chưa đăng nhập (đăng nhập thành công)"),
        MockScenario.LoginTimeout => T("Chưa đăng nhập (chờ quá 10 giây)"),
        MockScenario.LoginFailed => T("Chưa đăng nhập (bị từ chối)"),
        MockScenario.OutOfQuota => T("Hết hạn mức"),
        MockScenario.QuotaSoon => T("Hết hạn mức khi đang làm dở, đặt lại sau 20 giây"),
        MockScenario.MidRunError => T("Lỗi giữa chừng khi chạy"),
        MockScenario.BadOutput => T("Kết quả sai định dạng"),
        MockScenario.TooLong => T("Chạy quá lâu (dừng sau 15 giây)"),
        MockScenario.MissingImage => T("Không tạo được một ảnh (khi tạo ảnh)"),
        MockScenario.NeverPasses => T("Rà soát luôn thấy lỗi"),
        MockScenario.TeamWrongOnce => T("Chia nhóm: bảng phân công sai ở lần đầu"),
        MockScenario.TeamTooSmall => T("Chia nhóm: khuyên dùng chế độ khác"),
        MockScenario.TeamOutOfScope => T("Chia nhóm: sửa file ngoài phạm vi"),
        MockScenario.TeamMismatch => T("Chia nhóm: quy ước chung không khớp"),
        MockScenario.TeamJointIssue => T("Chia nhóm: rà soát thấy hai phần lệch nhau"),
        MockScenario.TeamBadPicture => T("Chia nhóm: rà soát chê một ảnh"),
        MockScenario.TeamUserEdits => T("Chia nhóm: bạn sửa file trong lúc AI làm"),
        _ => T("Không đọc được hạn mức")
    };
}
