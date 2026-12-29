using System.Collections.ObjectModel;
using AITeam.Models;
using AITeam.Services;

namespace AITeam.ViewModels;

/// <summary>Những việc người dùng làm được với một phần. Do RunController gắn vào, vì cần hộp thoại và thư mục dự án.</summary>
public sealed record PartActions(Action<string> Stop, Func<string, Task> Redo, Func<string, string, bool, Task> Decide, Action<string, FileChange> ShowDiff, Func<bool> CanAct);

/// <summary>Một file người dùng đã sửa trong lúc chạy, kèm ba lựa chọn.</summary>
public sealed record ConflictViewModel(string Path, RelayCommand KeepMine, RelayCommand UseAi, RelayCommand ShowDiff);

/// <summary>Chi tiết của một phần việc hoặc bước ghép trong khối tiến độ: bấm vào tên để mở ra.</summary>
public sealed class PartViewModel : ObservableObject
{
    private TeamRun _run;
    private PartActions? _actions;
    private bool _isOpen;

    public PartViewModel(TeamRun run, string id)
    {
        (_run, Id) = (run, id);
        ToggleCommand = new RelayCommand(() => IsOpen = !IsOpen);
        StopCommand = new RelayCommand(() => _actions!.Stop(id), CanAct);
        RedoCommand = new RelayCommand(() => _actions!.Redo(id), CanAct);
        IsOpen = NeedsLook;
    }

    public string Id { get; }
    public PartProgress Progress => _run.Part(Id);
    public RelayCommand ToggleCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand RedoCommand { get; }

    /// <summary>Các thao tác AI đã làm, theo thứ tự.</summary>
    public ObservableCollection<RunDetail> Details { get; } = [];
    public ObservableCollection<ConflictViewModel> Conflicts { get; } = [];

    /// <summary>Thêm một dòng của nhật ký chung. Ở đây không cần nhắc lại tên phần, và lỗi đã hiện ở dòng dưới tên phần.</summary>
    public void AddDetail(RunDetail detail)
    {
        var prefix = _run.Find(Id)!.Title + ": ";
        var text = detail.Text.StartsWith(prefix) ? detail.Text[prefix.Length..] : detail.Text;
        if (text != Progress.Problem) Details.Add(detail with { Text = text });
    }

    public bool IsOpen { get => _isOpen; set { if (Set(ref _isOpen, value)) { Raise(nameof(Arrow)); Raise(nameof(ShowConflicts)); } } }
    public string Arrow => IsOpen ? "▾" : "▸";
    public bool ShowConflicts => IsOpen && Conflicts.Count > 0;

    private bool IsLead => Id == TeamRun.LeadId;
    private bool CanAct() => _actions?.CanAct() == true;

    /// <summary>Phần lỗi, hoặc có file chờ chọn. Đề nghị đổi quy ước thì hiện riêng ở dưới các bước.</summary>
    private bool NeedsLook => Progress.State == StepState.Failed || Progress.State == StepState.Deciding && Progress.Conflicts.Count > 0;

    /// <summary>Bước ghép dừng bằng nút Dừng chung.</summary>
    public bool CanStop => _actions is not null && !IsLead && Progress.State is StepState.Running or StepState.Waiting;
    public bool CanRedo => _actions is not null && Progress.State is StepState.Done or StepState.Failed or StepState.Stopped or StepState.Deciding
        && !(IsLead && (_run.Proposal is not null || !_run.IsReady));
    public string RedoText => IsLead ? T("Ghép lại") : T("Làm lại phần này");

    /// <summary>Null khi khối tiến độ này không còn làm tiếp được.</summary>
    public PartActions? Actions { set { _actions = value; Rebuild(); } }

    /// <summary>Cập nhật theo trạng thái mới nhất. Phần cần người dùng xem thì tự mở ra.</summary>
    public void Show(TeamRun run)
    {
        var before = Progress.State;
        _run = run;
        if (Progress.State != before && NeedsLook) IsOpen = true;
        Rebuild();
    }

    private void Rebuild()
    {
        Conflicts.Clear();
        if (_actions is { } act && Progress.State != StepState.Running)
            foreach (var change in Progress.Conflicts)
                Conflicts.Add(new ConflictViewModel(change.Path + (change.Kind == ChangeKind.Deleted ? T(" (AI muốn xóa)") : ""),
                    new RelayCommand(() => act.Decide(Id, change.Path, false), CanAct),
                    new RelayCommand(() => act.Decide(Id, change.Path, true), CanAct),
                    new RelayCommand(() => act.ShowDiff(Id, change))));
        RaiseAll();
    }

    /// <summary>Dòng dưới tên phần khi phần này không chạy.</summary>
    public string Note => Progress.State switch
    {
        StepState.Deciding when Progress.Conflicts.Count == 0 => T("Trưởng nhóm đề nghị đổi quy ước chung. Hãy xem ở dưới."),
        StepState.Deciding => T($"Bạn đã sửa {Progress.Conflicts.Count} file trong lúc chạy. Hãy chọn giữ bản nào."),
        StepState.Failed => Progress.Problem ?? "",
        StepState.Done when IsLead => Progress.Files.Count > 0 ? T($"Trưởng nhóm đã chỉnh {Progress.Files.Count} file, bấm vào tên bước để xem lý do") : T("Trưởng nhóm không phải sửa file nào"),
        StepState.Done when Progress.Files.Count > 0 => T($"{Progress.Files.Count} file đã chép vào dự án"),
        StepState.Done => T("Không có file nào thay đổi"),
        _ => ""
    };

    /// <summary>Kết quả của phần này viết thành lời, theo Markdown.</summary>
    public string Text => IsLead ? TeamText.DescribeMerge(_run) : TeamText.Describe(_run.Plan.Find(Id)!, Progress);
}
