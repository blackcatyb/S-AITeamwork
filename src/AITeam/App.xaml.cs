using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using AITeam.Models;
using AITeam.Services;
using AITeam.Testing;
using AITeam.Themes;
using AITeam.Tools;
using AITeam.ViewModels;
using AITeam.Views;
using Microsoft.Win32;

namespace AITeam;

public partial class App : Application
{
    private const int AnyProcess = -1;
    private const string RunningName = "S-AITeamwork-dang-chay";

    private string[] _arguments = [];
    private Mutex? _single;
    private Mutex? _running;
    private EventWaitHandle? _showRequest;
    private string? _logFile;

    /// <summary>
    /// Tham số: --mock chạy giả lập; --data-dir &lt;thư mục&gt; đổi nơi lưu dữ liệu riêng;
    /// --test-home &lt;thư mục&gt; thử việc chuyển dữ liệu mà không đụng dữ liệu thật; --autostart do Windows gọi khi khởi động;
    /// --install-tools [claude,codex,antigravity] do bộ cài gọi: chỉ cài các công cụ đã chọn mà máy còn thiếu rồi thoát;
    /// --has-tool &lt;mã&gt; cũng do bộ cài gọi: mã thoát 0 nếu máy đã có công cụ đó chạy được, 1 nếu chưa;
    /// --test-app &lt;thư mục dự án&gt; --test-temp &lt;thư mục tạm&gt; do CLI của hãng gọi: nhóm công cụ để AI mở và thử sản phẩm, không hiện cửa sổ;
    /// --lang vi|en dùng ngôn ngữ này cho riêng lần mở này;
    /// --mock --scenario &lt;tên trong MockScenario&gt; đặt sẵn tình huống giả lập, ví dụ NoWinget hoặc Outdated.
    /// </summary>
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += ShowUnexpectedError;
        ShutdownMode = ShutdownMode.OnExplicitShutdown; // hộp thoại lúc mở không phải là cửa sổ chính
        _arguments = e.Args;
        if (Value(TestServer.Argument) is { } tested && Value(TestServer.TempArgument) is { } testTemp)
        {
            await Task.Run(() => TestServer.RunAsync(tested, testTemp));
            Shutdown();
            return;
        }
        WaitForPrevious();

        var mock = Has("--mock");
        var fixedRoot = Value("--data-dir") is { } folder ? Path.GetFullPath(folder) : null;
        var location = fixedRoot is not null ? null
            : Value("--test-home") is { } home ? DataLocation.ForTest(Path.GetFullPath(home))
            : DataLocation.ForUser();
        var hadData = DataLocation.HasData(fixedRoot ?? location!.Current) || (location is not null && DataLocation.HasData(location.OldRoot));
        L.Use(Value("--lang") ?? DataLocation.ChooseLanguage(null, location?.Language, hadData));
        if (Value("--has-tool") is { } id)
        {
            Shutdown(await HasToolAsync(id, fixedRoot, location, mock) ? 0 : 1);
            return;
        }
        if (Has("--install-tools"))
        {
            await InstallToolsAsync(Value("--install-tools"), fixedRoot, location, mock, Value("--scenario"));
            Shutdown();
            return;
        }
        if (!IsFirstInstance(fixedRoot ?? $"{location!.Key}{(mock ? "-gia-lap" : "")}"))
        {
            Shutdown();
            return;
        }

        _running = new Mutex(false, RunningName); // bộ cài nhìn tên này để biết ứng dụng còn mở
        WindowFrame.Register();
        var root = fixedRoot ?? (mock ? Path.Combine(location!.Current, "gia-lap") : await PrepareDataAsync(location!));
        if (root is null)
        {
            Shutdown();
            return;
        }

        var paths = new AppPaths(root);
        Directory.CreateDirectory(paths.Work);
        _logFile = paths.Log;

        var settings = JsonStore.Load<AppSettings>(paths.Settings) ?? new AppSettings();
        if (!L.IsKnown(settings.Language))
        {
            settings.Language = DataLocation.ChooseLanguage(null, location?.Language, hadData);
            JsonStore.Save(paths.Settings, settings);
        }
        L.Use(Value("--lang") ?? settings.Language!);
        if (location is not null && !mock && location.Language != settings.Language) location.Language = settings.Language;
        WindowFrame.UseTheme(ThemePalette.From(settings), settings.Brightness);
        var catalog = new ModelCatalog(paths);
        catalog.LoadFile();
        var tools = ToolFactory.Create(paths, settings, mock);
        if (Enum.TryParse<MockScenario>(Value("--scenario"), out var scenario))
            foreach (var tool in tools.OfType<MockTool>()) tool.Scenario = scenario;
        var startup = location is null || mock ? null : new StartupEntry(StartupKey(location), Environment.ProcessPath!);
        startup?.Repair();
        var dialogs = new Dialogs(paths, settings, tools, mock ? null : location, startup);
        var login = new LoginService(dialogs.OpenWebPage) { Timeout = mock ? TimeSpan.FromSeconds(10) : TimeSpan.FromMinutes(5) };
        var main = new MainViewModel(paths, settings, new ProjectStore(paths), catalog, tools, login, new QuotaService(paths), dialogs, mock,
            updates: mock ? null : new GitHubUpdates());

        var window = new MainWindow(main);
        MainWindow = window;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        SessionEnding += (_, _) => window.PrepareForSessionEnd();
        ThreadPool.RegisterWaitForSingleObject(_showRequest!, (_, _) => Dispatcher.BeginInvoke(window.ShowFromTray), null, Timeout.Infinite, executeOnlyOnce: false);
        window.Start(quietly: Has(StartupEntry.Argument));
    }

    private bool Has(string name) => _arguments.Contains(name, StringComparer.OrdinalIgnoreCase);

    private string? Value(string name)
    {
        var index = Array.FindIndex(_arguments, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < _arguments.Length ? _arguments[index + 1] : null;
    }

    /// <summary>Công cụ dùng lúc cài đặt. Chưa tạo hay chuyển dữ liệu nào ở bước này, chỉ dùng một thư mục tạm.</summary>
    private static IReadOnlyList<IAiTool> SetupTools(string? fixedRoot, DataLocation? location, bool mock)
    {
        var paths = new AppPaths(fixedRoot ?? Path.Combine(Path.GetTempPath(), "S-AITeamwork-cai-dat"));
        Directory.CreateDirectory(paths.Work);
        var saved = location is null ? null : new AppPaths(location.Current).Settings;
        var settings = saved is not null && File.Exists(saved) ? JsonStore.Load<AppSettings>(saved) : null; // có thể đã tự chọn đường dẫn công cụ
        return ToolFactory.Create(paths, settings ?? new AppSettings(), mock);
    }

    private static async Task<bool> HasToolAsync(string id, string? fixedRoot, DataLocation? location, bool mock) =>
        SetupTools(fixedRoot, location, mock).FirstOrDefault(t => t.Id == id) is { } tool && (await tool.DetectAsync()).Installed;

    private static async Task InstallToolsAsync(string? chosen, string? fixedRoot, DataLocation? location, bool mock, string? scenario)
    {
        WindowFrame.Register();
        var tools = SetupTools(fixedRoot, location, mock);
        foreach (var tool in tools.OfType<MockTool>()) tool.Scenario = Enum.TryParse<MockScenario>(scenario, out var chosenScenario) ? chosenScenario : MockScenario.NotInstalled;

        ToolSetupWindow? window = null;
        var setup = new ToolSetupViewModel(ToolSetupViewModel.Choose(tools, chosen),
            (title, message, buttons) => MessageDialog.Show(window, title, message, buttons));
        if (!await setup.CheckAsync()) return;
        var closed = new TaskCompletionSource();
        window = new ToolSetupWindow(setup);
        window.Closed += (_, _) => closed.SetResult();
        window.Show();
        await closed.Task;
    }

    private static string StartupKey(DataLocation location) =>
        location.Key.EndsWith("ThuNghiem", StringComparison.Ordinal) ? location.Key + @"\Run" : @"Software\Microsoft\Windows\CurrentVersion\Run";

    // ----- Nơi lưu dữ liệu -----

    /// <summary>Chuyển dữ liệu nếu cần rồi trả về thư mục để dùng, hoặc null nếu người dùng chọn thoát.</summary>
    private async Task<string?> PrepareDataAsync(DataLocation location)
    {
        var plan = location.Plan();
        while (!Directory.Exists(Path.GetPathRoot(plan.Root)))
        {
            var answer = MessageDialog.Show(null, T("Không thấy nơi lưu dữ liệu"),
                T($"Dữ liệu của S-AITeamwork nằm ở {plan.Root}, nhưng ổ đĩa này không có trên máy lúc này.\n\n")
                + T("Hãy cắm lại ổ đĩa rồi bấm Thử lại. Chọn nơi khác thì lịch sử cũ sẽ không hiện cho đến khi bạn chọn lại nơi cũ."),
                T("Thử lại"), T("Chọn nơi khác"), T("Thoát"));
            if (answer is not (0 or 1)) return null;
            if (answer == 0) continue;
            var dialog = new OpenFolderDialog { Title = T("Chọn nơi lưu dữ liệu") };
            if (dialog.ShowDialog() != true) continue;
            var target = DataLocation.FitChoice(dialog.FolderName);
            if (DataLocation.CheckTarget(target, plan.Root) is { } problem) MessageDialog.Show(null, T("Không dùng được thư mục"), problem, T("Đã hiểu"));
            else plan = new DataPlan(target, null);
        }

        if (plan.CopyFrom is not { } source)
        {
            Directory.CreateDirectory(plan.Root);
            location.Use(plan.Root);
            return plan.Root;
        }

        if (source == location.OldRoot && Mutex.TryOpenExisting(InstanceName(source), out var old))
        {
            old.Dispose();
            MessageDialog.Show(null, T("Bản cũ đang mở"), T("Hãy tắt cửa sổ S-AITeamwork đang mở rồi mở lại bản này, để dữ liệu được chuyển đủ."), T("Đã hiểu"));
            return null;
        }

        var waiting = MessageDialog.Wait(T("Đang chuyển dữ liệu"), T($"Đang chép dữ liệu sang {plan.Root}. Xong là ứng dụng tự mở."));
        try
        {
            await Task.Run(() => DataLocation.Copy(source, plan.Root));
        }
        catch (ToolException error)
        {
            waiting.Close();
            location.CancelMove();
            MessageDialog.Show(null, T("Chưa chuyển được dữ liệu"), T($"{error.Message}\n\nDữ liệu cũ vẫn còn nguyên. Lần này ứng dụng tiếp tục dùng {source}."), T("Đã hiểu"));
            return source;
        }
        waiting.Close();
        location.Use(plan.Root);

        var choice = MessageDialog.Show(null, T("Đã chuyển dữ liệu"),
            T($"Dữ liệu đã nằm ở:\n{plan.Root}\n\nBản cũ vẫn còn ở:\n{source}\n\nĐưa bản cũ vào Thùng rác? Khi cần vẫn lấy lại được."), T("Đưa vào Thùng rác"), T("Giữ lại"));
        if (choice == 0)
        {
            try { RecycleBin.Send([source]); }
            catch (ToolException error) { MessageDialog.Show(null, T("Chưa bỏ được bản cũ"), error.Message, T("Đã hiểu")); }
        }
        return plan.Root;
    }

    // ----- Chỉ mở một cửa sổ -----

    /// <summary>Hai cửa sổ cùng ghi một nơi lưu sẽ đè dữ liệu của nhau, nên lần mở sau chỉ gọi cửa sổ đang có hiện lên.</summary>
    private bool IsFirstInstance(string place)
    {
        var name = InstanceName(place);
        _showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-hien");
        _single = new Mutex(true, name, out var first);
        if (first) return true;
        AllowSetForegroundWindow(AnyProcess); // nhường quyền đưa cửa sổ lên trước cho bản đang chạy
        _showRequest.Set();
        return false;
    }

    private static string InstanceName(string place) =>
        $"Local\\AITeam-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(place.ToUpperInvariant())))[..16]}";

    /// <summary>Mở lại chính mình sau khi bản này đã đóng hẳn, dùng khi đổi nơi lưu dữ liệu.</summary>
    public void Restart()
    {
        if (MainWindow is not MainWindow window || !window.TryExit(installUpdate: false)) return; // mở lại ngay nên chưa cài bản mới, để lần thoát sau
        var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        foreach (var argument in _arguments.Where(a => !a.Equals(StartupEntry.Argument, StringComparison.OrdinalIgnoreCase))) info.ArgumentList.Add(argument);
        info.ArgumentList.Add("--wait");
        info.ArgumentList.Add(Environment.ProcessId.ToString());
        Process.Start(info)?.Dispose();
    }

    /// <summary>Chạy bộ cài của bản mới rồi tắt. Phải chạy được bộ cài đã rồi mới tắt, để lỗi còn báo được cho người dùng.</summary>
    public bool StartInstaller(string file)
    {
        if (Has("--mock"))
        {
            MessageDialog.Show(MainWindow, T("Giả lập"), T("Bản thật sẽ đóng ứng dụng, cài bản mới rồi tự mở lại ở bước này."), T("Đã hiểu"));
            return true;
        }
        if (MainWindow is not MainWindow window || !window.ConfirmExit()) return false;
        LaunchInstaller(file, reopen: true);
        window.ExitNow(installUpdate: false);
        return true;
    }

    /// <summary>Chỉ chạy bộ cài. Nơi gọi phải thoát ứng dụng ngay sau đó.</summary>
    public void LaunchInstaller(string file, bool reopen)
    {
        if (Has("--mock")) return;
        _running?.Dispose(); // bộ cài thấy tên này còn thì sẽ nhắc người dùng tự tắt ứng dụng
        try
        {
            var info = new ProcessStartInfo(file) { UseShellExecute = false };
            foreach (var argument in UpdateFile.Arguments(UpdateFile.IsInstalled(Environment.ProcessPath!), reopen, L.IsEnglish ? L.English : L.Vietnamese)) info.ArgumentList.Add(argument);
            Process.Start(info)?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception e) // ví dụ phần mềm diệt virus chặn
        {
            _running = new Mutex(false, RunningName);
            throw new ToolException(T($"Windows không mở được bộ cài: {e.Message}"));
        }
    }

    private void WaitForPrevious()
    {
        if (!int.TryParse(Value("--wait"), out var id)) return;
        try
        {
            using var previous = Process.GetProcessById(id);
            previous.WaitForExit(15_000);
        }
        catch (ArgumentException) { } // đã thoát rồi
        var index = Array.FindIndex(_arguments, a => a.Equals("--wait", StringComparison.OrdinalIgnoreCase));
        _arguments = [.. _arguments[..index], .. _arguments[(index + 2)..]];
    }

    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int process);

    // ----- Lỗi ngoài dự kiến -----

    private void ShowUnexpectedError(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        WriteLog(e.Exception);
        var text = e.Exception is IOException or UnauthorizedAccessException
            ? T($"Không đọc hoặc ghi được file: {e.Exception.Message}")
            : T($"Có lỗi ngoài dự kiến: {e.Exception.Message}");
        if (MainWindow is not MainWindow { IsLoaded: true })
        {
            MessageBox.Show(text, "S-AITeamwork", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        MessageDialog.Show(MainWindow, T("Có lỗi xảy ra"), T($"{text}\n\nChi tiết được ghi tại {_logFile}"), T("Đóng"));
    }

    /// <summary>Chỉ ghi loại lỗi và vị trí, không ghi nội dung trò chuyện hay biến môi trường.</summary>
    private void WriteLog(Exception error)
    {
        if (_logFile is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_logFile)!);
            File.AppendAllText(_logFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {error}\n\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
