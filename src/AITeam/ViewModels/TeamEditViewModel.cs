using System.Collections.ObjectModel;
using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;

namespace AITeam.ViewModels;

/// <summary>Một phần việc đang được sửa. Việc và file viết mỗi thứ một dòng.</summary>
public sealed class TeamEditPart(TeamPart part, Action changed, Action<TeamEditPart> remove) : ObservableObject
{
    private string _title = part.Title, _tasks = string.Join("\n", part.Tasks), _files = string.Join("\n", part.Files);
    private bool _isPicked;

    public string Id => part.Id;
    public TaskRole Role => part.Role;
    public string RoleName => Role == TaskRole.Image ? T("Tạo ảnh") : T("Viết code");
    public string Title { get => _title; set { if (Set(ref _title, value)) changed(); } }
    public string Tasks { get => _tasks; set { if (Set(ref _tasks, value)) changed(); } }
    public string Files { get => _files; set { if (Set(ref _files, value)) changed(); } }

    /// <summary>Được chọn để gộp.</summary>
    public bool IsPicked { get => _isPicked; set { if (Set(ref _isPicked, value)) changed(); } }
    public RelayCommand RemoveCommand => field ??= new RelayCommand(() => remove(this));

    /// <summary>Đường dẫn sai thì giữ nguyên chữ đã gõ, để phần kiểm tra báo đúng chỗ.</summary>
    public TeamPart Build(string folder) => part with
    {
        Title = Title.Trim(),
        Tasks = Lines(Tasks),
        Files = [.. Lines(Files).Select(f => FilePattern.Normalize(folder, f) ?? f).Distinct(StringComparer.OrdinalIgnoreCase)]
    };

    private static List<string> Lines(string text) => [.. text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
}

/// <summary>Cửa sổ Sửa phân công. Kiểm tra lại các quy tắc sau mỗi lần sửa, còn lỗi thì chưa cho lưu.</summary>
public sealed class TeamEditViewModel : ObservableObject
{
    private readonly string _folder;
    private readonly Func<string, IAiTool?> _findTool;
    private TeamPlan _plan;
    private string _problems = "", _note = "", _wish = "";

    public TeamEditViewModel(TeamPlan plan, string folder, Func<string, IAiTool?> findTool)
    {
        (_plan, _folder, _findTool) = (plan, folder, findTool);
        MergeCommand = new RelayCommand(Merge, () => MergeHint.Length == 0);
        Show(plan);
    }

    public ObservableCollection<TeamEditPart> Parts { get; } = [];
    public RelayCommand MergeCommand { get; }

    /// <summary>Bảng theo đúng những gì đang gõ.</summary>
    public TeamPlan Plan => _plan with { Parts = [.. Parts.Select(p => p.Build(_folder))] };

    public string Problems { get => _problems; private set { if (Set(ref _problems, value)) { Raise(nameof(HasProblems)); Raise(nameof(CanSave)); } } }
    public bool HasProblems => Problems.Length > 0;
    public bool CanSave => !HasProblems;

    /// <summary>Nhắc điều cần biết sau khi gộp hoặc bỏ phần.</summary>
    public string Note { get => _note; private set { if (Set(ref _note, value)) Raise(nameof(HasNote)); } }
    public bool HasNote => Note.Length > 0;

    /// <summary>Lời nhờ trưởng nhóm chia lại. Chỉ dùng khi người dùng bấm Chia lại.</summary>
    public string Wish { get => _wish; set { if (Set(ref _wish, value)) Raise(nameof(CanReplan)); } }
    public bool CanReplan => Wish.Trim().Length > 0;
    public bool WantsReplan { get; set; }

    /// <summary>Lý do chưa gộp được, rỗng khi gộp được.</summary>
    public string MergeHint
    {
        get
        {
            var picked = Parts.Where(p => p.IsPicked).ToList();
            return picked.Count != 2 ? T("Đánh dấu hai phần cần gộp")
                : picked[0].Role != picked[1].Role ? T("Không gộp phần viết code với phần tạo ảnh")
                : "";
        }
    }

    private void Show(TeamPlan plan)
    {
        _plan = plan;
        Parts.Clear();
        foreach (var part in plan.Parts) Parts.Add(new TeamEditPart(part, Check, Remove));
        Check();
    }

    private void Check()
    {
        Problems = string.Join("\n", TeamPlanValidator.Check(Plan with { Advice = null }, _folder, _findTool).Select(p => "• " + p.Text));
        Raise(nameof(MergeHint));
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    private void Merge()
    {
        var picked = Parts.Where(p => p.IsPicked).ToList();
        Show(TeamPlanEditor.Merge(Plan, picked[0].Id, picked[1].Id));
        Note = T("Đã gộp. Phần mới dùng AI của phần nằm trên.");
    }

    private void Remove(TeamEditPart part)
    {
        var title = part.Title;
        var (plan, lost) = TeamPlanEditor.Remove(Plan, part.Id);
        Show(plan);
        Note = lost.Count == 0 ? T($"Đã bỏ phần \"{title}\".")
            : T($"Đã bỏ phần \"{title}\". Các phần khác còn cần: {string.Join(", ", lost.Take(4))}{(lost.Count > 4 ? T($" và {lost.Count - 4} thứ khác") : "")}. Nên nhờ trưởng nhóm chia lại.");
    }
}
