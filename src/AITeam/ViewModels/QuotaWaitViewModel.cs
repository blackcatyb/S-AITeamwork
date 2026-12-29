using AITeam.Models;

namespace AITeam.ViewModels;

/// <summary>Dòng "Sẽ tự làm tiếp lúc ..." và hai nút chờ, thôi chờ của một việc dừng vì hết hạn mức.</summary>
public abstract class QuotaWaitViewModel : ObservableObject
{
    private StepActions? _actions;

    protected QuotaWaitViewModel()
    {
        WaitCommand = new RelayCommand(() => _actions!.Wait(Target, true));
        CancelWaitCommand = new RelayCommand(() => _actions!.Wait(Target, false));
    }

    /// <summary>Do RunController gắn vào. Null khi việc này không làm tiếp được nữa.</summary>
    public StepActions? Actions { get => _actions; set { _actions = value; Refresh(); } }
    public RelayCommand WaitCommand { get; }
    public RelayCommand CancelWaitCommand { get; }

    /// <summary>Lần dừng đang nói tới, hoặc null.</summary>
    protected abstract QuotaStop? Quota { get; }

    /// <summary>Công cụ được chờ hoặc thôi chờ. Null là mọi công cụ của lần chạy.</summary>
    protected abstract string? Target { get; }

    public bool IsWaiting => Quota is { } stop && _actions!.IsWaiting(stop);
    public bool CanWait => Quota is { } stop && !IsWaiting && _actions!.ResumeAt(stop).At > DateTimeOffset.Now;
    public string WaitText => CanWait ? T($"Chờ tới {Time(_actions!.ResumeAt(Quota!).At)} rồi làm tiếp") : "";
    public string WaitNote
    {
        get
        {
            if (!IsWaiting) return "";
            var (at, isKnown) = _actions!.ResumeAt(Quota!);
            return at <= DateTimeOffset.Now ? T("Sẽ tự làm tiếp ngay khi AI này sẵn sàng.")
                : isKnown ? T($"Sẽ tự làm tiếp lúc {Time(at)}. Hãy để S-AI Teamwork mở.")
                : T($"Hãng không báo giờ đặt lại, sẽ tự thử lại lúc {Time(at)}. Hãy để S-AI Teamwork mở.");
        }
    }

    public static string Time(DateTimeOffset at) => at.ToLocalTime() is var local && local.Date == DateTime.Today ? $"{local:HH:mm}" : local.ToString(T("HH:mm dd/MM"), L.Culture);

    /// <summary>Trạng thái, hạn mức hoặc giờ hẹn vừa đổi.</summary>
    public virtual void Refresh() => RaiseAll();
}

/// <summary>Chế độ Nhanh và Đầy đủ: một dòng chờ cho cả lần chạy. Nhiều AI cùng hết hạn mức thì theo giờ muộn nhất.</summary>
public sealed class RunWaitViewModel(RunInfo info) : QuotaWaitViewModel
{
    protected override QuotaStop? Quota => Actions is { } actions && info.Team is null ? info.Quotas.MaxBy(q => actions.ResumeAt(q).At) : null;
    protected override string? Target => null;
}
