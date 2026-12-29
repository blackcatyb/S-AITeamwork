using AITeam.Models;
using AITeam.Tools;

namespace AITeam.ViewModels;

/// <summary>Một dòng trong cửa sổ cài công cụ AI.</summary>
public sealed class ToolSetupItem(IAiTool tool) : ObservableObject
{
    private string _status = T("Đang kiểm tra...");

    public IAiTool Tool => tool;
    public string Name => tool.FullName;
    public string Status { get => _status; set => Set(ref _status, value); }
    public bool IsReady { get; private set; }

    /// <summary>Đã có bản hỏng trên máy, nên phải cài đè.</summary>
    public bool IsBroken { get; private set; }

    /// <summary>False khi cài không giải quyết được, ví dụ đường dẫn tự chọn trong Cài đặt không còn.</summary>
    public bool ShouldInstall { get; private set; }

    public async Task CheckAsync()
    {
        var found = await tool.DetectAsync();
        IsReady = found.Installed;
        IsBroken = found.Broken;
        ShouldInstall = !found.Installed && tool.CanInstall && (found.Broken || found.Problem is null);
        Status = found.Installed ? T("Đã có sẵn") : ShouldInstall ? T("Đang chờ") : found.Problem ?? T("Cần cài từ trang của hãng");
    }
}

/// <summary>
/// Bộ cài gọi phần này để cài luôn các công cụ AI còn thiếu. Người dùng đã đồng ý ở bước chọn trong bộ cài.
/// Cài lần lượt, để hai trình cài đặt không chờ nhau.
/// </summary>
public sealed class ToolSetupViewModel : ObservableObject
{
    private static string WingetNote => T("Đang tải bản chính hãng bằng winget của Windows. Mỗi công cụ vài trăm MB, có thể mất vài phút.");

    private readonly CancellationTokenSource _stop = new();
    private readonly AskUser _ask;
    private bool _isRunning, _canCancel;
    private string _note = WingetNote;

    public ToolSetupViewModel(IEnumerable<IAiTool> tools, AskUser ask)
    {
        _ask = ask;
        Items = [.. tools.Select(t => new ToolSetupItem(t))];
        CancelCommand = new RelayCommand(Cancel);
    }

    /// <summary>Lọc theo danh sách mã cách nhau bởi dấu phẩy. Không ghi danh sách thì lấy cả ba; mã lạ thì bỏ qua.</summary>
    public static IReadOnlyList<IAiTool> Choose(IEnumerable<IAiTool> tools, string? ids)
    {
        if (ids is null || ids.StartsWith("--", StringComparison.Ordinal)) return [.. tools]; // sau nó là một tham số khác
        var chosen = ids.Split(',', StringSplitOptions.TrimEntries);
        return [.. tools.Where(t => chosen.Contains(t.Id, StringComparer.OrdinalIgnoreCase))];
    }

    public IReadOnlyList<ToolSetupItem> Items { get; }
    public RelayCommand CancelCommand { get; }
    public bool IsRunning { get => _isRunning; private set { if (Set(ref _isRunning, value)) Raise(nameof(IsFinished)); } }
    public bool IsFinished => !IsRunning;

    /// <summary>Khóa khi winget đang chép file vào máy, vì dừng lúc đó để lại bản cài dở.</summary>
    public bool CanCancel { get => _canCancel; private set => Set(ref _canCancel, value); }

    public string Note { get => _note; private set => Set(ref _note, value); }
    public bool AllReady => Items.All(i => i.IsReady);

    /// <summary>Xem máy đã có những gì. Trả về true nếu còn công cụ phải cài.</summary>
    public async Task<bool> CheckAsync()
    {
        await Task.WhenAll(Items.Select(i => i.CheckAsync()));
        return Items.Any(i => i.ShouldInstall);
    }

    public async Task RunAsync()
    {
        IsRunning = true;
        var needed = Items.Where(i => i.ShouldInstall).ToList();
        string? problem = null;
        if (needed.Count > 0)
        {
            var (way, reason) = await ChooseWayAsync(needed);
            problem = reason;
            foreach (var item in needed)
            {
                if (way is null || _stop.IsCancellationRequested) item.Status = T("Chưa cài");
                else await InstallAsync(item, way.Value);
            }
        }
        CanCancel = false;
        IsRunning = false;
        Note = (problem is null ? "" : problem + "\n\n") + (AllReady ? T("Đã cài đủ công cụ bạn chọn. Mở S-AITeamwork rồi đăng nhập là dùng được.")
            : T("S-AITeamwork vẫn dùng được. Công cụ nào chưa cài thì mở ứng dụng, rồi bấm Cài tự động hoặc Hướng dẫn trên thẻ của nó."));
    }

    /// <summary>Máy thiếu winget thì chỉ hỏi một lần cho mọi công cụ. Null là không cài nữa.</summary>
    private async Task<(InstallWay? Way, string? Problem)> ChooseWayAsync(IReadOnlyList<ToolSetupItem> needed)
    {
        CanCancel = true;
        try
        {
            var route = new InstallRoute(needed[0].Tool.Winget, _ask, text => Note = text, allow => CanCancel = allow);
            var way = await route.ChooseAsync([.. needed.Select(i => i.Tool)], _stop.Token);
            Note = way == InstallWay.Winget ? WingetNote : InstallRoute.VendorRunning;
            return (way, null);
        }
        catch (OperationCanceledException) { return (null, null); }
        catch (ToolException e) { return (null, e.Message); }
    }

    private async Task InstallAsync(ToolSetupItem item, InstallWay way)
    {
        var working = true;
        item.Status = way == InstallWay.Winget ? T("Đang chuẩn bị tải...") : T("Đang cài trong cửa sổ PowerShell...");
        CanCancel = way == InstallWay.Winget;
        IProgress<InstallProgress> progress = new Progress<InstallProgress>(step => // Progress tự đưa về luồng giao diện
        {
            if (!working || _stop.IsCancellationRequested) return; // tin báo tới trễ
            CanCancel = step.Downloading;
            item.Status = step switch
            {
                { Downloading: false } => T("Đã tải xong, đang cài vào máy..."),
                { Amount: { } amount } => T($"Đã tải {amount}"),
                _ => T("Đang tải...")
            };
        });
        string? problem = null;
        try
        {
            if (way == InstallWay.Winget) await item.Tool.InstallAsync(item.IsBroken, progress.Report, _stop.Token);
            else await item.Tool.InstallByVendorAsync(_stop.Token);
        }
        catch (ToolException e) { problem = e.Message; }
        catch (OperationCanceledException) { problem = T("Đã hủy"); }
        working = false;

        await item.CheckAsync();
        item.Status = item.IsReady ? T("Đã cài xong") : problem ?? T("Đã cài nhưng chưa chạy được. Hãy khởi động lại máy rồi mở S-AITeamwork.");
    }

    /// <summary>Dừng việc đang tải và bỏ qua các công cụ còn lại.</summary>
    public void Cancel()
    {
        if (!CanCancel) return;
        CanCancel = false;
        Note = T("Đang dừng...");
        _stop.Cancel();
    }
}
