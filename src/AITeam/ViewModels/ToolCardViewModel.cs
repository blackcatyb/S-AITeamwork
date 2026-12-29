using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;

namespace AITeam.ViewModels;

public enum CardState { Checking, NotInstalled, Installing, LoggedOut, WaitingLogin, LoggedIn, Problem }

/// <summary>Một dòng hạn mức trên thẻ tài khoản.</summary>
/// <param name="Percent">Phần còn lại để vẽ thanh. Null khi không rõ, khi đó không vẽ thanh.</param>
public sealed record QuotaLine(string Text, string Reset, string Detail, double? Percent, bool IsLow)
{
    public bool HasBar => Percent is not null;
}

/// <summary>Thẻ tài khoản của một công cụ: cài đặt, đăng nhập và hạn mức.</summary>
public sealed class ToolCardViewModel : ObservableObject
{
    private const double LowPercent = 20;
    private static string LoggedOutText => T("Chưa đăng nhập");

    private readonly LoginService _login;
    private readonly QuotaService _quota;
    private readonly ModelCatalog _catalog;
    private readonly IDialogs _dialogs;
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;

    private CancellationTokenSource? _loginCancel, _installCancel;
    private Uri? _loginUrl;
    private Func<string, Task>? _submitCode;
    private CardState _state = CardState.Checking;
    private string _statusText = T("Đang kiểm tra...");
    private string? _account, _version;
    private string _code = "";
    private IReadOnlyList<QuotaLine> _quotaLines = [];
    private Quota? _lastQuota;
    private bool _busy, _broken;

    public ToolCardViewModel(IAiTool tool, LoginService login, QuotaService quota, ModelCatalog catalog, IDialogs dialogs)
    {
        Tool = tool;
        _login = login;
        _quota = quota;
        _catalog = catalog;
        _dialogs = dialogs;
        LoginCommand = new RelayCommand(LoginAsync, () => !_busy && State is CardState.LoggedOut or CardState.Problem);
        CancelLoginCommand = new RelayCommand(() => _loginCancel?.Cancel());
        ReopenPageCommand = new RelayCommand(() => { if (_loginUrl is not null) _dialogs.OpenWebPage(_loginUrl); }, () => _loginUrl is not null);
        SubmitCodeCommand = new RelayCommand(SubmitCodeAsync, () => Code.Trim().Length > 0);
        LogoutCommand = new RelayCommand(LogoutAsync, () => !_busy);
        RefreshCommand = new RelayCommand(() => RefreshAsync(checkUpdate: true), () => !_busy);
        InstallCommand = new RelayCommand(InstallAsync, () => !_busy && Tool.CanInstall);
        UpdateCommand = new RelayCommand(UpdateAsync, () => !_busy && HasUpdate);
        CancelInstallCommand = new RelayCommand(CancelInstall, () => _canStopInstall);
        InstallGuideCommand = new RelayCommand(() => _dialogs.OpenWebPage(Tool.InstallPage));
    }

    /// <summary>Báo cho màn hình chính khi trạng thái, hạn mức hoặc danh sách mô hình đổi.</summary>
    public event Action? Changed;

    public IAiTool Tool { get; }
    public string Name => Tool.DisplayName;
    public string FullName => Tool.FullName;

    /// <summary>AI đang làm việc hay không. Đang làm thì không được thay file của công cụ.</summary>
    public Func<bool> IsRunBusy { get; init; } = () => false;

    /// <summary>Việc mà công cụ này được chọn sẵn, ví dụ "Tạo hình ảnh".</summary>
    public string Duty { get; init; } = "";

    /// <summary>Dòng dưới tên ở trang kết nối: việc phụ trách, kèm hạn mức hoặc lý do chưa dùng được.</summary>
    public string ConnectNote => State switch
    {
        CardState.LoggedIn when QuotaLines.Count > 0 => $"{Duty}. {QuotaLines[0].Text}",
        CardState.LoggedIn or CardState.WaitingLogin => Duty,
        CardState.LoggedOut when StatusText == LoggedOutText => Duty,
        _ => $"{Duty}. {StatusText}"
    };

    /// <summary>Trạng thái rất ngắn nằm cạnh tên ở cột trái.</summary>
    public string ShortState => State switch
    {
        CardState.LoggedIn => "",
        CardState.Checking => T("Đang kiểm tra"),
        CardState.NotInstalled => T("Chưa cài"),
        CardState.Installing => T("Đang cài"),
        CardState.WaitingLogin => T("Đang chờ"),
        CardState.LoggedOut => LoggedOutText,
        _ => T("Có lỗi")
    };

    public RelayCommand LoginCommand { get; }
    public RelayCommand CancelLoginCommand { get; }
    public RelayCommand ReopenPageCommand { get; }
    public RelayCommand SubmitCodeCommand { get; }
    public RelayCommand LogoutCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand InstallCommand { get; }
    public RelayCommand UpdateCommand { get; }
    public RelayCommand CancelInstallCommand { get; }
    public RelayCommand InstallGuideCommand { get; }

    public CardState State
    {
        get => _state;
        private set
        {
            if (Set(ref _state, value)) RaiseAll();
        }
    }

    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }

    /// <summary>Chú thích khi rê chuột: tài khoản và phiên bản.</summary>
    public string Tip => string.Join("\n", new[] { _account, _version is null ? null : T($"Phiên bản {_version}") }.OfType<string>());

    public string Code { get => _code; set => Set(ref _code, value); }
    public bool NeedsCode => State == CardState.WaitingLogin && _submitCode is not null;
    public bool IsWaiting => State == CardState.WaitingLogin;
    public bool IsNotInstalled => State == CardState.NotInstalled;
    public bool IsInstalling => State == CardState.Installing;
    public bool IsLoggedIn => State == CardState.LoggedIn;
    public bool CanLogin => State == CardState.LoggedOut || State == CardState.Problem && !IsBroken;

    /// <summary>Công cụ có trên máy nhưng hỏng hoặc cài dở, nên hiện nút Cài lại.</summary>
    public bool IsBroken => State == CardState.Problem && _broken;
    public bool HasUpdate => _update is not null && State is (CardState.LoggedIn or CardState.LoggedOut);
    public string UpdateText => T($"Có bản mới {_update}");
    public string LoginButtonText => State == CardState.Problem ? T("Thử lại") : T("Đăng nhập");
    public IReadOnlyList<QuotaLine> QuotaLines { get => _quotaLines; private set => Set(ref _quotaLines, value); }

    /// <summary>Nhắc rằng số đang hiện là số cũ, không phải vừa đọc từ hãng.</summary>
    public string QuotaNote => IsLoggedIn && _lastQuota is { Source: QuotaSource.Cached } quota ? T($"Số đã lưu, cập nhật lúc {FormatTime(quota.UpdatedAt)}") : "";
    public bool HasQuotaNote => QuotaNote.Length > 0;

    /// <summary>Có điều cần nói dài hơn trạng thái ngắn cạnh tên.</summary>
    public bool ShowStatusLine => State is CardState.Problem or CardState.WaitingLogin or CardState.Installing || _installProblem || State == CardState.LoggedOut && StatusText != LoggedOutText;

    /// <summary>Dòng ngắn để hiện trong bảng chọn công cụ.</summary>
    public string ShortStatus => State == CardState.LoggedIn && QuotaLines.Count > 0 ? QuotaLines[0].Text : StatusText;

    /// <summary>Kiểm tra lại từ đầu: đã cài chưa, đã đăng nhập chưa, còn bao nhiêu hạn mức.</summary>
    /// <param name="checkUpdate">Xem lại ngay công cụ có bản mới không. Bình thường chỉ xem khi mới mở ứng dụng hoặc phiên bản vừa đổi.</param>
    public async Task RefreshAsync(bool checkUpdate = false)
    {
        if (_busy || State == CardState.WaitingLogin) return;
        _busy = true;
        try
        {
            if (State != CardState.LoggedIn) Show(CardState.Checking, T("Đang kiểm tra..."));
            var found = await Tool.DetectAsync();
            if (found.Version != _version || !found.Installed) (_update, checkUpdate) = (null, true); // vừa cài hoặc vừa cập nhật ở nơi khác
            _version = found.Version;
            _broken = found.Broken && Tool.CanInstall;
            if (!found.Installed)
            {
                if (found.Problem is null) Show(CardState.NotInstalled, T("Chưa cài trên máy này"));
                else Show(CardState.Problem, found.Problem);
                return;
            }

            if (checkUpdate) _ = FindUpdateAsync(); // hỏi winget mất vài giây nên không bắt thẻ phải chờ

            // Danh sách mô hình đọc song song với trạng thái để hiện nhanh hơn.
            var models = _catalog.RefreshAsync(Tool);
            await ShowStatusAsync(await Tool.GetAuthStatusAsync());
            await models;
        }
        finally
        {
            _busy = false;
            Notify();
        }
    }

    private string? _update;
    private int _updateCheck;

    private async Task FindUpdateAsync()
    {
        var check = ++_updateCheck;
        var update = await Tool.FindUpdateAsync();
        if (check != _updateCheck) return; // đã có lần xem mới hơn, hoặc vừa cập nhật xong
        _update = update;
        RaiseAll();
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Chỉ cập nhật khi người dùng bấm và đồng ý, và không có việc nào đang chạy.</summary>
    private async Task UpdateAsync()
    {
        string busyTitle = T("Đang có việc chạy"), busyText = T("Hãy chờ AI làm xong hoặc bấm Dừng, rồi cập nhật.");
        if (IsRunBusy())
        {
            _dialogs.Ask(busyTitle, busyText, T("Đã hiểu"));
            return;
        }
        var answer = _dialogs.Ask(T($"Cập nhật {FullName}"),
            T($"Đang dùng bản {_version}, bản mới là {_update}.\n\nTải bản chính hãng bằng winget, dung lượng có thể tới vài trăm MB. ")
            + T($"Trong lúc cập nhật không gửi được yêu cầu cho {Name}. Đăng nhập, dự án và trò chuyện được giữ nguyên."), T("Cập nhật"), T("Hủy"));
        if (answer != 0) return;

        _updateCheck++;
        var problem = await InstallAsync(cancel => Tool.UpdateAsync(step => OnUi(() => ReceiveInstall(step)), cancel));
        await RefreshAsync(checkUpdate: true);
        if (problem is null || problem == Cancelled) return;
        if (IsBroken) Show(CardState.Problem, problem);
        else _dialogs.Ask(T("Chưa cập nhật được"), problem, T("Đã hiểu"));
    }

    private static string Cancelled => T("Đã hủy cài đặt.");

    /// <summary>Chạy một việc cài đặt, hiện tiến độ và cho hủy. Trả về lỗi để báo, hoặc null nếu xong.</summary>
    private async Task<string?> InstallAsync(Func<CancellationToken, Task> install)
    {
        _busy = true;
        _installProblem = false;
        using var cancel = _installCancel = new CancellationTokenSource();
        try
        {
            _canStopInstall = true;
            Show(CardState.Installing, T("Đang chuẩn bị tải..."));
            await install(cancel.Token);
            return null;
        }
        catch (ToolException e) { return e.Message; }
        catch (OperationCanceledException) { return Cancelled; }
        finally
        {
            _installCancel = null;
            _canStopInstall = false;
            _busy = false;
        }
    }

    private bool _installProblem, _canStopInstall;

    /// <summary>Winget gọi mỗi khi đổi bước. Dừng lúc đang chép file có thể để lại bản cài dở, nên khi đó khóa nút Hủy.</summary>
    private void ReceiveInstall(InstallProgress step)
    {
        if (State != CardState.Installing || _installCancel is not { IsCancellationRequested: false }) return;
        _canStopInstall = step.Downloading;
        Show(CardState.Installing, step switch
        {
            { Downloading: false } => T("Đã tải xong, đang cài vào máy..."),
            { Amount: { } amount } => T($"Đã tải {amount}"),
            _ => T("Đang tải, có thể mất vài phút...")
        });
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    private void AllowCancelInstall(bool allow)
    {
        _canStopInstall = allow;
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    private void CancelInstall()
    {
        if (!_canStopInstall) return; // vừa chuyển sang bước chép file
        _canStopInstall = false;
        Show(CardState.Installing, T("Đang dừng..."));
        _installCancel?.Cancel();
    }

    /// <summary>Hỏi trước rồi mới tải. Cài xong thì kiểm tra lại, nút Đăng nhập tự hiện.</summary>
    private async Task InstallAsync()
    {
        var reinstall = IsBroken;
        var verb = reinstall ? T("Cài lại") : T("Cài");
        var answer = _dialogs.Ask($"{(reinstall ? T("Cài lại") : T("Cài"))} {FullName}",
            (reinstall ? T("Bản trên máy không chạy được nên sẽ được cài đè. Dự án và trò chuyện không bị ảnh hưởng.\n\n") : "") + T($"Tải bản chính hãng của {FullName} bằng winget, trình cài đặt có sẵn của Windows. Dung lượng vài trăm MB, có thể mất vài phút.\n\n")
            + T($"Bấm {verb} nghĩa là bạn đồng ý với điều khoản sử dụng của hãng."), verb, T("Hủy"));
        if (answer != 0) return;

        var problem = await InstallAsync(async cancel =>
        {
            var route = new InstallRoute(Tool.Winget, _dialogs.Ask, text => Show(CardState.Installing, text), AllowCancelInstall);
            if (await route.ChooseAsync([Tool], cancel) == InstallWay.Winget)
            {
                Show(CardState.Installing, T("Đang chuẩn bị tải..."));
                await Tool.InstallAsync(reinstall, step => OnUi(() => ReceiveInstall(step)), cancel);
            }
            else
            {
                AllowCancelInstall(false);
                Show(CardState.Installing, InstallRoute.VendorRunning);
                await Tool.InstallByVendorAsync(cancel);
            }
        });
        await RefreshAsync();
        if (IsBroken)
        {
            Show(CardState.Problem, problem ?? T("Đã cài nhưng công cụ vẫn không chạy được. Hãy khởi động lại máy, hoặc bấm Hướng dẫn để cài từ trang của hãng."));
            return;
        }
        if (State != CardState.NotInstalled) return;
        _installProblem = true;
        Show(CardState.NotInstalled, problem ?? T("Đã cài nhưng chưa tìm thấy công cụ. Hãy bấm Làm mới, hoặc mở lại ứng dụng."));
    }

    private async Task LoginAsync()
    {
        // "Thử lại" khi chưa tìm thấy hoặc chưa kiểm tra được CLI thì chỉ cần kiểm tra lại.
        if (IsBroken || State == CardState.Problem && !_loginFailed)
        {
            await RefreshAsync();
            return;
        }

        _loginFailed = false;
        _loginUrl = null;
        _submitCode = null;
        using var cancel = _loginCancel = new CancellationTokenSource();
        Show(CardState.WaitingLogin, T("Đang chờ đăng nhập trên trình duyệt..."));
        LoginResult result;
        try
        {
            result = await _login.RunAsync(Tool, update => OnUi(() => ReceiveLogin(update)), cancel.Token);
        }
        finally
        {
            _loginCancel = null;
            _loginUrl = null;
            _submitCode = null;
            Code = "";
        }

        switch (result.Outcome)
        {
            case LoginOutcome.Success:
                _quota.Forget(Tool.Id);
                await ShowStatusAsync(result.Status);
                _dialogs.BringToFront();
                await _catalog.RefreshAsync(Tool);
                break;
            case LoginOutcome.Cancelled:
                Show(CardState.LoggedOut, T("Đã hủy đăng nhập"));
                break;
            case LoginOutcome.TimedOut:
                _loginFailed = true;
                Show(CardState.Problem, T("Hết thời gian chờ đăng nhập. Bấm Thử lại để mở lại trang."));
                break;
            default:
                _loginFailed = true;
                Show(CardState.Problem, result.Problem ?? T("Chưa đăng nhập được. Hãy thử lại."));
                break;
        }
        Notify();
    }

    private bool _loginFailed;

    private void ReceiveLogin(LoginUpdate update)
    {
        if (State != CardState.WaitingLogin) return;
        _loginUrl = update.Url ?? _loginUrl;
        _submitCode = update.SubmitCode ?? _submitCode;
        RaiseAll();
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    private async Task SubmitCodeAsync()
    {
        var code = Code;
        Code = ""; // không giữ mã lại sau khi gửi
        if (_submitCode is null) return;
        try { await _submitCode(code); }
        catch (Exception e) when (e is System.IO.IOException or ObjectDisposedException or InvalidOperationException) { } // CLI đã thoát, kết quả sẽ báo ngay sau đó
    }

    private async Task LogoutAsync()
    {
        var answer = _dialogs.Ask(T($"Đăng xuất {Name}"),
            T($"Công cụ dòng lệnh của {Name} trên máy này cũng sẽ bị đăng xuất, kể cả khi bạn dùng nó ngoài S-AITeamwork."),
            T("Đăng xuất"), T("Hủy"));
        if (answer != 0) return;
        _busy = true;
        try
        {
            await Tool.LogoutAsync();
            _quota.Forget(Tool.Id);
            await ShowStatusAsync(await Tool.GetAuthStatusAsync());
        }
        catch (ToolException e)
        {
            Show(CardState.Problem, e.Message);
        }
        finally
        {
            _busy = false;
            Notify();
        }
    }

    private async Task ShowStatusAsync(AuthStatus status)
    {
        _account = status.Account;
        switch (status.State)
        {
            case AuthState.LoggedIn:
                Show(CardState.LoggedIn, T("Đã đăng nhập"));
                await RefreshQuotaAsync();
                break;
            case AuthState.LoggedOut:
                Show(CardState.LoggedOut, status.Problem ?? LoggedOutText);
                break;
            default:
                Show(CardState.Problem, status.Problem ?? T("Không rõ trạng thái đăng nhập."));
                break;
        }
    }

    /// <summary>Có chu kỳ hạn mức nào sắp hết không.</summary>
    /// <summary>Giờ dùng lại được, khi có khung hạn mức đã hết. Null khi còn dùng được hoặc không rõ.</summary>
    public DateTimeOffset? BlockedUntil => _lastQuota?.Windows.Where(w => w.RemainingPercent <= 1).Max(w => w.ResetsAt);

    public bool IsQuotaLow => QuotaLines.Any(l => l.IsLow);

    public async Task<Quota> RefreshQuotaAsync()
    {
        var quota = _lastQuota = await _quota.RefreshAsync(Tool);
        QuotaLines = Describe(_lastQuota);
        Raise(nameof(QuotaNote));
        Raise(nameof(HasQuotaNote));
        Raise(nameof(ShortStatus));
        Raise(nameof(ConnectNote));
        return quota;
    }

    /// <summary>Đổi hạn mức thành chữ. Không đọc được thì ghi "Không rõ", không bao giờ ghi 0%.</summary>
    public static IReadOnlyList<QuotaLine> Describe(Quota quota)
    {
        if (quota.Windows.Count == 0) return [new QuotaLine(T("Hạn mức: Không rõ"), "", quota.Problem ?? "", null, false)];
        var source = quota.Source == QuotaSource.Cached ? T("Số đã lưu") : T("Đọc trực tiếp");
        return
        [
            .. quota.Windows.Select(w =>
            {
                var low = w.RemainingPercent < LowPercent;
                var left = Math.Clamp(Math.Floor(w.RemainingPercent), 0, 100);
                return new QuotaLine(
                    T($"{w.Name}: {(low ? T("sắp hết, ") : "")}còn {left:0}%"),
                    w.ResetsAt is { } at ? T($"đặt lại {FormatReset(at)}") : "",
                    T($"{(w.ResetsAt is { } full ? T($"Đặt lại lúc {FormatTime(full)}\n") : "")}{source}, cập nhật {FormatTime(quota.UpdatedAt)}"),
                    left, low);
            })
        ];
    }

    /// <summary>Hôm nay chỉ ghi giờ, trong 6 ngày tới ghi thứ, xa hơn thì ghi ngày.</summary>
    private static string FormatReset(DateTimeOffset time)
    {
        var local = time.ToLocalTime();
        var days = (local.Date - DateTime.Today).Days;
        if (days is < 1 or > 6) return FormatTime(time);
        var weekday = L.IsEnglish ? local.ToString("ddd", L.Culture) : local.DayOfWeek == DayOfWeek.Sunday ? "CN" : $"T{(int)local.DayOfWeek + 1}";
        return $"{weekday} {local:HH:mm}";
    }

    private static string FormatTime(DateTimeOffset time)
    {
        var local = time.ToLocalTime();
        return local.Date == DateTime.Today ? local.ToString("HH:mm") : local.ToString(T("HH:mm dd/MM"), L.Culture);
    }

    private void Show(CardState state, string text)
    {
        if (state != CardState.LoggedIn) QuotaLines = [];
        State = state;
        StatusText = text;
        Raise(nameof(Tip));
        Raise(nameof(ShowStatusLine));
        Raise(nameof(ShortStatus));
        Raise(nameof(ConnectNote));
    }

    private void Notify()
    {
        Changed?.Invoke();
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Dừng việc đăng nhập hoặc cài đặt đang chờ khi tắt ứng dụng.</summary>
    public void CancelPending()
    {
        _loginCancel?.Cancel();
        _installCancel?.Cancel();
    }

    private void OnUi(Action action)
    {
        if (_ui is null) action();
        else _ui.Post(_ => action(), null);
    }
}
