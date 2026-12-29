using AITeam.Models;

namespace AITeam.ViewModels;

/// <summary>Những việc làm được khi một bước của chế độ Chia nhóm dừng dở. Do RunController gắn vào.</summary>
/// <param name="Assign">Giao bước này cho AI khác rồi làm tiếp.</param>
/// <param name="Picker">Tạo bảng chọn AI, chọn sẵn một AI khác đang dùng được. Hàm cuối nhận mỗi lựa chọn, kể cả lựa chọn có sẵn.</param>
/// <param name="ResumeAt">Lúc làm tiếp được một việc dừng vì hết hạn mức, và giờ đó có phải do hãng báo không.</param>
/// <param name="IsWaiting">Đến giờ đó có tự làm tiếp không.</param>
/// <param name="Wait">Chờ hoặc thôi chờ một công cụ. Null là mọi công cụ.</param>
public sealed record StepActions(Func<StepKind, string, ToolChoice, Task> Assign, Func<TaskRole, ToolChoice, Action<ToolChoice>, RoleChoiceViewModel> Picker,
    Func<QuotaStop, (DateTimeOffset At, bool IsKnown)> ResumeAt, Func<QuotaStop, bool> IsWaiting, Action<string?, bool> Wait, Func<bool> CanAct);

/// <summary>Hai lựa chọn khi một bước dừng dở: giao cho AI khác, hoặc chờ hạn mức rồi làm tiếp.</summary>
public sealed class AssignViewModel : QuotaWaitViewModel
{
    private readonly RunStep _step;
    private readonly Func<TeamRun> _run;
    private readonly string _id;
    private RoleChoiceViewModel? _picker;
    private ToolChoice _choice = new();
    private bool _isOpen;

    public AssignViewModel(RunStep step, Func<TeamRun> run)
    {
        (_step, _run, _id) = (step, run, step.Kind == StepKind.Review ? TeamRun.ReviewId : step.PartId!);
        ToggleCommand = new RelayCommand(Toggle);
        ApplyCommand = new RelayCommand(async () =>
        {
            IsOpen = false;
            await Actions!.Assign(_step.Kind, _id, _choice);
        }, () => Actions?.CanAct() == true);
    }

    public RelayCommand ToggleCommand { get; }
    public RelayCommand ApplyCommand { get; }
    public RoleChoiceViewModel? Picker { get => _picker; private set => Set(ref _picker, value); }
    public bool IsOpen { get => _isOpen; private set => Set(ref _isOpen, value); }

    /// <summary>AI đang được giao bước này.</summary>
    private ToolChoice Worker => _run().Find(_id)!.Choice;

    /// <summary>Bước lỗi hoặc bị dừng. Bước ghép và rà soát chưa chạy cũng đổi được, khi đã đủ điều kiện để ghép.</summary>
    public bool IsVisible => Actions is not null && (_step.State is StepState.Failed or StepState.Stopped
        || _step is { State: StepState.NotRun, Kind: StepKind.Merge or StepKind.Review } && _run() is { IsReady: true, IsDeciding: false });

    public string Label => T($"Giao cho AI khác: {_step.Name}");
    public string ApplyText => _step.Kind switch
    {
        StepKind.Part => T("Giao và làm tiếp phần này"),
        StepKind.Merge => T("Giao và ghép"),
        StepKind.Review => T("Giao và rà soát"),
        _ => T("Giao và sửa tiếp")
    };

    /// <summary>Điều nên biết về AI vừa chọn.</summary>
    public string Note
    {
        get
        {
            if (Picker is not { } picker) return "";
            if (picker.Tools.All(t => t.Tool.Id == Worker.ToolId || !t.IsLoggedIn)) return T("Chưa có AI nào khác sẵn sàng cho việc này. Hãy đăng nhập thêm ở cột trái.");
            return !_run().ReviewsOwnWork && _run().Assign(_id, _choice).ReviewsOwnWork ? T("Người rà soát sẽ kiểm tra cả phần do chính nó làm.") : "";
        }
    }
    public bool HasNote => Note.Length > 0;

    protected override QuotaStop? Quota => IsVisible ? _run().Quotas.LastOrDefault(q => q.Id == _id && q.ToolId == Worker.ToolId) : null;
    protected override string? Target => Worker.ToolId;

    private void Toggle()
    {
        if (!IsOpen)
        {
            var part = _run().Find(_id)!;
            Picker = Actions!.Picker(part.Role, part.Choice, choice =>
            {
                _choice = choice;
                Raise(nameof(Note));
                Raise(nameof(HasNote));
            });
        }
        IsOpen = !IsOpen;
        Refresh();
    }

    public override void Refresh()
    {
        if (!IsVisible) _isOpen = false;
        base.Refresh();
    }
}
