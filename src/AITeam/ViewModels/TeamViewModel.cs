using System.Collections.ObjectModel;
using AITeam.Models;
using AITeam.Services;

namespace AITeam.ViewModels;

/// <summary>Một dòng trong bảng phân công: một phần việc, bước ghép hoặc bước rà soát.</summary>
public sealed class TeamRowViewModel(string title, string note, string files, RoleChoiceViewModel picker, TeamBackupViewModel backup) : ObservableObject
{
    private string _warning = "";

    public string Title => title;
    public string Note => note;
    public bool HasNote => note.Length > 0;
    public string Files => files;
    public bool HasFiles => files.Length > 0;
    public RoleChoiceViewModel Picker => picker;
    public TeamBackupViewModel Backup => backup;

    /// <summary>AI của dòng này chưa đăng nhập, sắp hết hạn mức, hoặc rà soát cả phần của chính nó.</summary>
    public string Warning { get => _warning; set { if (Set(ref _warning, value)) Raise(nameof(HasWarning)); } }
    public bool HasWarning => Warning.Length > 0;
}

/// <summary>Khối "Phân công công việc" trong hội thoại. RunController gắn các nút vào khi khối đang chờ duyệt.</summary>
public sealed class TeamViewModel(ChatMessage model) : MessageViewModel(model)
{
    private IReadOnlyList<ToolCardViewModel> _tools = [];
    private ModelCatalog? _catalog;
    private Action _changed = () => { };
    private int _fixRounds;
    private RelayCommand? _start, _edit, _cancel, _switch, _force;
    private TeamRowViewModel? _review;

    public ObservableCollection<TeamRowViewModel> Parts { get; } = [];

    /// <summary>Ghép sản phẩm và Rà soát.</summary>
    public ObservableCollection<TeamRowViewModel> Steps { get; } = [];

    /// <summary>Đổi cả bảng, ví dụ sau khi sửa hoặc chia lại. Đổi riêng AI của một dòng thì không vẽ lại.</summary>
    public TeamRun Run
    {
        get => Model.Team!;
        set
        {
            Model.Team = value;
            BuildRows();
        }
    }

    public TeamPlan Plan => Run.Plan;
    public override string Text { get => T($"Phân công công việc: {Plan.Summary}"); set { } }
    public string Summary => Plan.Summary;
    public bool HasParts => Plan.Parts.Count > 0;

    public bool HasAdvice => Plan.Advice is not null;
    public string AdviceText => Plan.Advice is { } advice ? T($"Trưởng nhóm khuyên dùng chế độ {ModeName(advice.Mode)}. {advice.Reason}") : "";
    public string SwitchText => Plan.Advice is { } advice ? T($"Đổi sang {ModeName(advice.Mode)}") : "";
    public bool CanForce => IsWaiting && !HasParts;

    public string CallsText
    {
        get
        {
            var (min, max) = Plan.Calls(_fixRounds);
            var range = min == max ? T($"{min} lần gọi AI") : T($"từ {min} đến {max} lần gọi AI");
            return T($"Dự kiến {range}, tính theo số phần và tối đa {_fixRounds} vòng sửa lỗi. Chia nhóm thường tốn hạn mức hơn chế độ Đầy đủ.");
        }
    }

    public string ContractText => TeamText.ShortContract(Plan);

    // Các nút, null khi bảng đã được quyết định.
    public RelayCommand? StartCommand { get => _start; set { if (Set(ref _start, value)) { Raise(nameof(IsWaiting)); Raise(nameof(CanForce)); } } }
    public RelayCommand? EditCommand { get => _edit; set => Set(ref _edit, value); }
    public RelayCommand? CancelCommand { get => _cancel; set => Set(ref _cancel, value); }

    /// <summary>Làm theo lời khuyên của trưởng nhóm: đổi chế độ và đưa yêu cầu về ô nhập.</summary>
    public RelayCommand? SwitchCommand { get => _switch; set => Set(ref _switch, value); }

    /// <summary>Không theo lời khuyên: nhờ trưởng nhóm cứ chia.</summary>
    public RelayCommand? ForceCommand { get => _force; set => Set(ref _force, value); }
    public RelayCommand? ShowContractCommand { get; private set; }
    public bool IsWaiting => StartCommand is not null;

    public static string ModeName(RunMode mode) => mode switch { RunMode.Fast => T("Nhanh"), RunMode.Team => T("Chia nhóm"), _ => T("Đầy đủ") };

    /// <summary>Nối với danh sách công cụ. Gọi lại nhiều lần vẫn giữ các dòng đang hiện.</summary>
    public void Attach(IReadOnlyList<ToolCardViewModel> tools, ModelCatalog catalog, int fixRounds, Action<string, string> showText, Action changed)
    {
        (_tools, _catalog, _changed) = (tools, catalog, changed);
        ShowContractCommand ??= new RelayCommand(() => showText(T("Quy ước chung"), TeamText.FullContract(Plan)));
        if (Steps.Count == 0) BuildRows();
        if (_fixRounds == fixRounds) return;
        _fixRounds = fixRounds;
        Raise(nameof(CallsText));
    }

    private void BuildRows()
    {
        if (_catalog is null) return;
        Parts.Clear();
        foreach (var part in Plan.Parts)
        {
            var note = string.Join(". ", part.Tasks.Select(t => t.TrimEnd('.')));
            Parts.Add(new TeamRowViewModel(part.Title, note, string.Join(", ", part.Files), Picker(part.Role, part.Choice, choice => SetPart(part.Id, choice)), Backup(part.Role, part.Id)));
        }
        Steps.Clear();
        Steps.Add(new TeamRowViewModel(T("Ghép sản phẩm"), T("Nối các phần, sửa file dùng chung và chỗ chưa khớp"), string.Join(", ", Plan.SharedFiles),
            Picker(TaskRole.Lead, Run.Lead, choice => Model.Team = Run with { Lead = choice }), Backup(TaskRole.Lead, TeamRun.LeadId)));
        Steps.Add(_review = new TeamRowViewModel(T("Rà soát"), T("Kiểm tra cả sản phẩm sau khi ghép, chỉ đọc"), "",
            Picker(TaskRole.Review, Run.Review, choice => Model.Team = Run with { Review = choice }), Backup(TaskRole.Review, TeamRun.ReviewId)));
        RefreshWarnings();
        RaiseAll();
    }

    private RoleChoiceViewModel Picker(TaskRole role, ToolChoice choice, Action<ToolChoice> save)
    {
        var picker = new RoleChoiceViewModel(role, _tools, _catalog!, (_, next) =>
        {
            save(next);
            foreach (var row in Parts.Concat(Steps)) row.Backup.Refresh();
            RefreshWarnings();
            _changed();
        });
        picker.Load(choice);
        return picker;
    }

    private TeamBackupViewModel Backup(TaskRole role, string id) => new(role, _tools, _catalog!, () => Run.Find(id)?.Choice.ToolId ?? "", () => Run.Backup(id), choice =>
    {
        Model.Team = Run.WithBackup(id, choice);
        RefreshWarnings();
        _changed();
    });

    private void SetPart(string id, ToolChoice choice) =>
        Model.Team = Run with { Plan = Plan with { Parts = [.. Plan.Parts.Select(p => p.Id == id ? p with { Choice = choice } : p)] } };

    /// <summary>Trạng thái đăng nhập, hạn mức hoặc danh sách mô hình vừa đổi.</summary>
    public void Refresh()
    {
        foreach (var row in Parts.Concat(Steps))
        {
            row.Picker.Rebuild();
            row.Backup.Refresh();
        }
        RefreshWarnings();
    }

    private void RefreshWarnings()
    {
        foreach (var row in Parts.Concat(Steps))
        {
            var warning = Warn(row.Picker.SelectedTool);
            if (row == _review && Run.ReviewsOwnWork) warning = T($"{warning} AI này rà soát cả phần do chính nó làm.").Trim();
            row.Warning = $"{warning} {row.Backup.Warning}".Trim();
        }
    }

    private static string Warn(ToolCardViewModel? card) => card switch
    {
        null => T("Chưa chọn AI."),
        { State: CardState.Checking } => "",
        { State: not CardState.LoggedIn } => $"{card.Name}: {char.ToLower(card.ShortState[0])}{card.ShortState[1..]}.",
        { IsQuotaLow: true } => $"{card.Name}, {card.QuotaLines.First(l => l.IsLow).Text}.",
        _ => ""
    };
}
