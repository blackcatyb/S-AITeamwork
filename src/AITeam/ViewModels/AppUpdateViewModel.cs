using System.IO;
using AITeam.Models;
using AITeam.Services;

namespace AITeam.ViewModels;

public enum UpdateStep { None, Available, Downloading, Ready }

/// <summary>Báo có bản mới của chính ứng dụng. Chỉ tải và cài sau khi người dùng bấm Cập nhật và đồng ý.</summary>
/// <param name="isBusy">AI đang làm hoặc đang cài công cụ, lúc đó không được đóng ứng dụng.</param>
public sealed class AppUpdateViewModel : ObservableObject
{
    /// <summary>Lưu lại để mở ứng dụng nhiều lần trong ngày cũng chỉ hỏi GitHub một lần.</summary>
    private sealed record Saved(DateTimeOffset CheckedAt, AppRelease? Found, string? Told);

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
    private bool _working, _cleaned, _askedByUser;
    private int _percent;
    private string _status = "";

    public AppUpdateViewModel(AppPaths paths, AppSettings settings, IUpdateSource source, IDialogs dialogs, Func<bool> isBusy,
        string? current = null, Func<DateTimeOffset>? now = null)
    {
        (_paths, _settings, _source, _dialogs, _isBusy, _current, _now) = (paths, settings, source, dialogs, isBusy, current ?? AboutInfo.Version, now ?? (() => DateTimeOffset.Now));
        UpdateCommand = new RelayCommand(UpdateAsync, () => !_working);
        CancelCommand = new RelayCommand(() => _download?.Cancel());
        CheckCommand = new RelayCommand(CheckNowAsync, () => !_working);
    }

    public RelayCommand UpdateCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand CheckCommand { get; }
    public IUpdateSource Source => _source;

    public UpdateStep Step { get => _step; private set { if (Set(ref _step, value)) RaiseAll(); } }
    public int Percent { get => _percent; private set { if (Set(ref _percent, value)) Raise(nameof(Text)); } }

    /// <summary>Kết quả của lần bấm "Kiểm tra bản mới".</summary>
    public string Status { get => _status; private set => Set(ref _status, value); }

    public bool IsShown => Step != UpdateStep.None && (_settings.NotifyNewVersion || _askedByUser);
    public bool IsDownloading => Step == UpdateStep.Downloading;
    public bool CanUpdate => Step is UpdateStep.Available or UpdateStep.Ready;
    public string ButtonText => Step == UpdateStep.Ready ? T("Cài ngay") : T("Cập nhật");
    public string Text => Step switch
    {
        UpdateStep.Downloading => T($"Đang tải bản {_release!.Version}: {Percent}%"),
        UpdateStep.Ready => T($"Đã tải xong bản {_release!.Version}"),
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
                _cleaned = await Task.Run(Clean); // bộ cài của lần cập nhật trước có thể còn đang chạy, phút sau thử lại
                if (_saved.CheckedAt == DateTimeOffset.MinValue && Read() is { } saved)
                {
                    _saved = saved;
                    Show(saved.Found);
                }
            }
            var now = _now();
            var age = now - _saved.CheckedAt;
            if (!_settings.NotifyNewVersion || now < _notBefore || (age >= TimeSpan.Zero && age < Every)) return;
            try { await FindAsync(); }
            catch (ToolException) { _notBefore = now + AfterError; } // không có mạng là chuyện thường, không làm phiền
            if (_release is not { } found || Step != UpdateStep.Available || _saved.Told == found.Version) return;
            Write(_saved with { Told = found.Version });
            _dialogs.Notify(T($"S-AITeamwork có bản mới {found.Version}. Mở ứng dụng rồi bấm Cập nhật ở cột trái."));
        }
        finally { Finish(); }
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
        Write(_saved with { CheckedAt = _now(), Found = _release });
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
        try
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
                + T($"Ứng dụng sẽ tải {release.Size / 1_000_000.0:0} MB từ GitHub, kiểm tra file, đóng lại, cài đè rồi mở lên. Dự án, trò chuyện và cài đặt được giữ nguyên.\n\nNếu lúc tải xong AI đang làm việc, ứng dụng sẽ chờ bạn bấm Cài ngay."),
                T("Cập nhật"), T("Để sau"));
            if (answer != 0) return;
            await DownloadAsync(release);
            Step = UpdateStep.Ready;
            if (!_isBusy() && !_dialogs.HasOpenWindow) await InstallAsync();
            else _dialogs.Notify(T($"Đã tải xong bản {release.Version}. Khi AI làm xong, hãy bấm Cài ngay ở cột trái."));
        }
        catch (OperationCanceledException) { Step = UpdateStep.Available; }
        catch (Exception e) when (e is ToolException or IOException or UnauthorizedAccessException)
        {
            if (_release is not null) Step = UpdateStep.Available;
            if (_dialogs.Ask(T("Chưa cập nhật được"), e.Message, T("Mở trang tải về"), T("Đóng")) == 0) OpenPage();
        }
        finally { Finish(); }
    }

    private string FileOf(AppRelease release) => Path.Combine(_paths.Updates, release.FileName);

    private async Task DownloadAsync(AppRelease release)
    {
        Percent = 0;
        Step = UpdateStep.Downloading;
        using var cancel = _download = new CancellationTokenSource();
        try
        {
            Directory.CreateDirectory(_paths.Updates);
            var progress = new Progress<long>(done => { if (IsDownloading) Percent = (int)Math.Min(100, done * 100 / release.Size); });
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
    public void Close() => _download?.Cancel();

    private void Finish()
    {
        _working = false;
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    private bool Clean()
    {
        try { if (Directory.Exists(_paths.Updates)) Directory.Delete(_paths.Updates, recursive: true); }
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
