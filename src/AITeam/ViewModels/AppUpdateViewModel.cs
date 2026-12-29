using System.IO;
using AITeam.Models;
using AITeam.Services;

namespace AITeam.ViewModels;

public enum UpdateStep { None, Available, Downloading, Ready }

/// <summary>Báo có bản mới của chính ứng dụng. Chỉ tải và cài sau khi người dùng bấm Cập nhật và đồng ý.</summary>
/// <param name="isBusy">AI đang làm hoặc đang cài công cụ, lúc đó không được đóng ứng dụng.</param>
public sealed class AppUpdateViewModel : ObservableObject
{
    /// <summary>Lưu lại để mở ứng dụng nhiều lần trong ngày cũng chỉ hỏi GitHub một lần, và không phải tải lại bộ cài đã tải xong.</summary>
    /// <param name="Ready">Bộ cài của bản Found đã tải xong và đã kiểm tra.</param>
    /// <param name="OnExit">Người dùng chọn cài lúc thoát ứng dụng.</param>
    /// <param name="Agreed">Mã SHA-256 của bản người dùng đã đồng ý tải mà chưa tải xong. Chỉ đúng bản này mới được tự tải tiếp.</param>
    private sealed record Saved(DateTimeOffset CheckedAt, AppRelease? Found, string? Told, bool Ready = false, bool OnExit = false, string? Agreed = null);

    /// <summary>Tải lâu hơn mức này thì người dùng đã sang việc khác, không tự đóng ứng dụng để cài nữa.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(15);

    private static readonly TimeSpan Every = TimeSpan.FromDays(1), AfterError = TimeSpan.FromHours(1);

    private readonly AppPaths _paths;
    private readonly AppSettings _settings;
    private readonly IUpdateSource _source;
    private readonly IDialogs _dialogs;
    private readonly Func<bool> _isBusy;
    private readonly string _current;
    private readonly Func<DateTimeOffset> _now;
    private Saved _saved = new(DateTimeOffset.MinValue, null, null);
    private DateTimeOffset _notBefore;
    private CancellationTokenSource? _download;
    private AppRelease? _release;
    private UpdateStep _step;
    private bool _working, _cleaned, _askedByUser, _waiting, _closing;
    private int _percent;
    private string _status = "";

    public AppUpdateViewModel(AppPaths paths, AppSettings settings, IUpdateSource source, IDialogs dialogs, Func<bool> isBusy,
        string? current = null, Func<DateTimeOffset>? now = null)
    {
        (_paths, _settings, _source, _dialogs, _isBusy, _current, _now) = (paths, settings, source, dialogs, isBusy, current ?? AboutInfo.Version, now ?? (() => DateTimeOffset.Now));
        UpdateCommand = new RelayCommand(UpdateAsync, () => !_working);
        CancelCommand = new RelayCommand(() => _download?.Cancel()); // hủy thì cũng thôi tự tải tiếp
        CheckCommand = new RelayCommand(CheckNowAsync, () => !_working);
        ExitCommand = new RelayCommand(() =>
        {
            Write(_saved with { OnExit = !_saved.OnExit });
            Refresh();
        }, () => !_working && Step == UpdateStep.Ready);
    }

    public RelayCommand UpdateCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand CheckCommand { get; }

    /// <summary>Chọn hoặc thôi cài lúc thoát ứng dụng.</summary>
    public RelayCommand ExitCommand { get; }
    public IUpdateSource Source => _source;

    public UpdateStep Step { get => _step; private set { if (!Set(ref _step, value)) return; Status = ""; RaiseAll(); } } // câu trả lời của lần kiểm tra trước không còn đúng
    public int Percent { get => _percent; private set { if (Set(ref _percent, value)) Raise(nameof(Text)); } }

    /// <summary>Kết quả của lần bấm "Kiểm tra bản mới".</summary>
    public string Status { get => _status; private set => Set(ref _status, value); }

    public bool IsShown => Step is UpdateStep.Downloading or UpdateStep.Ready || Step == UpdateStep.Available && (_settings.NotifyNewVersion || _askedByUser);
    public bool IsReady => Step == UpdateStep.Ready;
    public bool WillInstallOnExit => IsReady && _saved.OnExit;
    public string ExitText => _saved.OnExit ? T("Thôi, để sau") : T("Cài khi thoát");
    public bool IsDownloading => Step == UpdateStep.Downloading;
    public bool CanUpdate => Step is UpdateStep.Available or UpdateStep.Ready;
    public string ButtonText => Step == UpdateStep.Ready ? T("Cài ngay") : Partial > 0 ? T("Tải tiếp") : T("Cập nhật");
    public string Text => Step switch
    {
        UpdateStep.Downloading when _waiting => T($"Mất kết nối ở {Percent}%, đang chờ để tải tiếp"),
        UpdateStep.Downloading => T($"Đang tải bản {_release!.Version}: {Percent}%"),
        UpdateStep.Ready when _saved.OnExit => T($"Bản {_release!.Version} sẽ được cài khi bạn thoát"),
        UpdateStep.Ready => T($"Đã tải xong bản {_release!.Version}"),
        UpdateStep.Available when Partial > 0 => T($"Có bản mới {_release!.Version}, đã tải {Partial}%"),
        UpdateStep.Available => T($"Có bản mới {_release!.Version}"),
        _ => ""
    };

    /// <summary>Gọi khi mở ứng dụng và mỗi phút sau đó. Chỉ thật sự hỏi GitHub mỗi ngày một lần.</summary>
    public async Task TickAsync()
    {
        if (_working || Step is UpdateStep.Downloading or UpdateStep.Ready) return;
        _working = true;
        try
        {
            if (!_cleaned)
            {
                if (_saved.CheckedAt == DateTimeOffset.MinValue && Read() is { } saved)
                {
                    _saved = saved;
                    Show(saved.Found);
                    if (saved.Ready && _release is { } ready && new FileInfo(FileOf(ready)) is { Exists: true } file && file.Length == ready.Size)
                    {
                        _cleaned = true;
                        Step = UpdateStep.Ready; // đã tải ở lần mở trước, trước khi chạy vẫn kiểm tra lại mã
                        return;
                    }
                }
                _cleaned = await Task.Run(Clean); // bộ cài của lần cập nhật trước có thể còn đang chạy, phút sau thử lại
            }
            await CheckDailyAsync();
            if (_release is { } release && Step == UpdateStep.Available && _saved.Agreed == release.Sha256 && PartialBytes > 0)
                await GuardAsync(() => FetchAsync(release, _saved.OnExit, resumed: true));
        }
        finally { Finish(); }
    }

    private async Task CheckDailyAsync()
    {
        var now = _now();
        var age = now - _saved.CheckedAt;
        if (!_settings.NotifyNewVersion || now < _notBefore || (age >= TimeSpan.Zero && age < Every)) return;
        try { await FindAsync(); }
        catch (ToolException) { _notBefore = now + AfterError; } // không có mạng là chuyện thường, không làm phiền
        if (_release is not { } found || Step != UpdateStep.Available || _saved.Told == found.Version) return;
        Write(_saved with { Told = found.Version });
        _dialogs.Notify(T($"S-AITeamwork có bản mới {found.Version}. Mở ứng dụng rồi bấm Cập nhật ở cột trái."));
    }

    private async Task CheckNowAsync()
    {
        _working = true;
        Status = T("Đang kiểm tra...");
        try
        {
            if (Step is UpdateStep.None or UpdateStep.Available)
            {
                await FindAsync();
                _askedByUser = true;
            }
            RaiseAll();
            Status = Step == UpdateStep.Ready ? Text : _release is null ? T("Bạn đang dùng bản mới nhất.") : T($"Có bản mới {_release.Version}. Đóng cửa sổ này rồi bấm Cập nhật ở cột trái.");
        }
        catch (ToolException e) { Status = e.Message; }
        finally { Finish(); }
    }

    private async Task FindAsync()
    {
        var release = await _source.LatestAsync();
        Show(release);
        var same = _release is not null && _saved.Agreed == _release.Sha256; // có bản mới hơn nữa thì phải hỏi lại
        Write(_saved with { CheckedAt = _now(), Found = _release, Ready = false, OnExit = same && _saved.OnExit, Agreed = same ? _saved.Agreed : null });
    }

    private void Show(AppRelease? release)
    {
        _release = release?.IsNewerThan(_current) == true ? release : null;
        _step = _release is null ? UpdateStep.None : UpdateStep.Available;
        RaiseAll();
    }

    private async Task UpdateAsync()
    {
        _working = true;
        try { await GuardAsync(AskAndUpdateAsync); }
        finally { Finish(); }
    }

    private async Task AskAndUpdateAsync()
    {
        if (Step == UpdateStep.Ready)
        {
            await InstallAsync();
            return;
        }
        await FindAsync(); // lấy lại mã SHA-256 mới nhất, và có thể đã có bản mới hơn nữa
        if (_release is not { } release) return;
        var changes = release.Changes(L.IsEnglish);
        var answer = _dialogs.Ask(T($"Cập nhật lên bản {release.Version}"),
            (changes.Length > 0 ? T($"Có gì mới:\n{changes}\n\n") : "")
            + (Partial > 0 ? T($"Lần trước đã tải {Partial}%, giờ chỉ tải phần còn lại.\n\n") : "")
            + T($"Ứng dụng sẽ tải {Math.Max(0, release.Size - PartialBytes) / 1_000_000.0:0} MB từ GitHub, kiểm tra file, đóng lại, cài đè rồi mở lên. Dự án, trò chuyện và cài đặt được giữ nguyên.\n\nNếu lúc tải xong AI đang làm việc hoặc cửa sổ đang ẩn, ứng dụng sẽ chờ bạn bấm Cài ngay. Chọn Cài khi thoát thì ứng dụng tải ngay, nhưng chỉ cài lúc bạn thoát.\n\nMất mạng hay tắt ứng dụng khi đang tải thì ứng dụng sẽ tự tải nốt."),
            T("Cập nhật"), T("Cài khi thoát"), T("Để sau"));
        if (answer is not (0 or 1)) return;
        Write(_saved with { Agreed = release.Sha256, OnExit = answer == 1 });
        await FetchAsync(release, onExit: answer == 1, resumed: false);
    }

    /// <param name="resumed">Tự tải nốt sau khi mở lại ứng dụng. Lúc này không tự đóng ứng dụng để cài, vì người dùng có thể đang làm việc khác.</param>
    private async Task FetchAsync(AppRelease release, bool onExit, bool resumed)
    {
        var started = _now();
        await DownloadAsync(release);
        Write(_saved with { Ready = true, OnExit = onExit, Agreed = null });
        Step = UpdateStep.Ready;
        if (onExit)
        {
            if (_dialogs.IsOutOfSight) _dialogs.Notify(T($"Đã tải xong bản {release.Version}. Ứng dụng sẽ cài khi bạn thoát."));
        }
        else if (_isBusy()) _dialogs.Notify(T($"Đã tải xong bản {release.Version}. Khi AI làm xong, hãy bấm Cài ngay ở cột trái."));
        else if (resumed || _now() - started > Patience || _dialogs.IsOutOfSight || _dialogs.HasOpenWindow) // không tự đóng rồi bật cửa sổ lên khi người dùng đã chuyển sang việc khác
            _dialogs.Notify(T($"Đã tải xong bản {release.Version}. Hãy mở ứng dụng rồi bấm Cài ngay ở cột trái."));
        else await InstallAsync();
    }

    private async Task GuardAsync(Func<Task> work)
    {
        try { await work(); }
        catch (OperationCanceledException)
        {
            if (!_closing) Write(_saved with { Agreed = null, OnExit = false }); // tắt ứng dụng thì vẫn nhớ để lần sau tải nốt
            Step = UpdateStep.Available;
        }
        catch (Exception e) when (e is ToolException or IOException or UnauthorizedAccessException)
        {
            Write(_saved with { Ready = false, OnExit = false, Agreed = null });
            if (_release is not null) Step = UpdateStep.Available;
            if (_dialogs.Ask(T("Chưa cập nhật được"), e.Message, T("Mở trang tải về"), T("Đóng")) == 0) OpenPage();
        }
    }

    private string FileOf(AppRelease release) => Path.Combine(_paths.Updates, release.FileName);

    /// <summary>Số byte đã tải dở từ lần trước.</summary>
    private long PartialBytes => _release is { } release && new FileInfo(UpdateFile.Partial(FileOf(release), release)) is { Exists: true } part ? part.Length : 0;

    private int Partial => _release is null ? 0 : (int)Math.Min(100, PartialBytes * 100 / _release.Size);

    private async Task DownloadAsync(AppRelease release)
    {
        await Task.Run(Clean); // bỏ phần tải dở của bản khác
        Percent = Partial;
        _waiting = false;
        Step = UpdateStep.Downloading;
        using var cancel = _download = new CancellationTokenSource();
        try
        {
            Directory.CreateDirectory(_paths.Updates);
            var progress = new Progress<DownloadProgress>(now =>
            {
                if (!IsDownloading) return;
                Percent = (int)Math.Min(100, now.Done * 100 / release.Size);
                Set(ref _waiting, now.Waiting, nameof(Text));
            });
            await Task.Run(() => _source.DownloadAsync(release, FileOf(release), progress, cancel.Token));
            using var verified = await Task.Run(() => UpdateFile.OpenVerified(FileOf(release), release));
        }
        finally { _download = null; }
    }

    /// <summary>Kiểm tra lại file ngay trước khi chạy, vì có thể đã tải xong từ lâu.</summary>
    private async Task InstallAsync()
    {
        var release = _release!;
        using var verified = await Task.Run(() => UpdateFile.OpenVerified(FileOf(release), release));
        _dialogs.StartInstaller(FileOf(release)); // người dùng chọn không tắt thì vẫn còn nút Cài ngay
    }

    /// <summary>
    /// Gọi khi ứng dụng đang thoát. Chỉ thử một lần: người dùng hủy bộ cài, hoặc không chạy được, thì lần mở sau vẫn còn nút Cài ngay.
    /// </summary>
    public void InstallOnExit()
    {
        if (!WillInstallOnExit) return;
        Write(_saved with { OnExit = false });
        try
        {
            using var verified = UpdateFile.OpenVerified(FileOf(_release!), _release!);
            _dialogs.StartInstallerOnExit(FileOf(_release!));
        }
        catch (Exception e) when (e is ToolException or IOException or UnauthorizedAccessException) { } // đang thoát nên không hỏi gì nữa
    }

    private void OpenPage()
    {
        try { _dialogs.OpenWebPage(AboutInfo.Releases); }
        catch (System.ComponentModel.Win32Exception) { _dialogs.Ask(T("Chưa cập nhật được"), T($"Không mở được trình duyệt. Bạn tự mở trang này: {AboutInfo.Releases}"), T("Đã hiểu")); }
    }

    /// <summary>Người dùng vừa đổi cài đặt.</summary>
    public void Refresh()
    {
        Status = "";
        RaiseAll();
    }

    /// <summary>Tắt ứng dụng thì bỏ việc đang tải.</summary>
    public void Close()
    {
        _closing = true;
        _download?.Cancel();
    }

    private void Finish()
    {
        _working = false;
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Dọn thư mục tải về, chỉ giữ phần đang tải dở của bản mới nhất, và không giữ quá một tuần vì khá nặng.</summary>
    private bool Clean()
    {
        try
        {
            if (!Directory.Exists(_paths.Updates)) return true;
            var keep = _release is { } release ? UpdateFile.Partial(FileOf(release), release) : "";
            if (!File.Exists(keep) || DateTime.UtcNow - File.GetLastWriteTimeUtc(keep) > TimeSpan.FromDays(7)) Directory.Delete(_paths.Updates, recursive: true);
            else foreach (var file in Directory.GetFiles(_paths.Updates).Where(f => f != keep)) File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        return true;
    }

    private Saved? Read()
    {
        try { return JsonStore.Load<Saved>(_paths.UpdateState); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private void Write(Saved saved)
    {
        _saved = saved;
        try { JsonStore.Save(_paths.UpdateState, saved); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // lần sau hỏi lại GitHub, không mất gì
    }
}
