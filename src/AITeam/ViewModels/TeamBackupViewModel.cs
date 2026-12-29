using AITeam.Models;
using AITeam.Services;

namespace AITeam.ViewModels;

/// <summary>AI dự phòng của một dòng trong bảng phân công. Không bắt buộc, và luôn khác AI chính vì hạn mức tính theo tài khoản.</summary>
public sealed class TeamBackupViewModel : ObservableObject
{
    private readonly TaskRole _role;
    private readonly IReadOnlyList<ToolCardViewModel> _tools;
    private readonly ModelCatalog _catalog;
    private readonly Func<string> _main;
    private readonly Func<ToolChoice?> _read;
    private readonly Action<ToolChoice?> _save;
    private RoleChoiceViewModel? _picker;
    private string? _shownFor;

    /// <param name="main">Công cụ đang làm chính ở dòng này.</param>
    /// <param name="read">Lựa chọn đang lưu, null khi chưa chọn.</param>
    public TeamBackupViewModel(TaskRole role, IReadOnlyList<ToolCardViewModel> tools, ModelCatalog catalog, Func<string> main, Func<ToolChoice?> read, Action<ToolChoice?> save)
    {
        (_role, _tools, _catalog, _main, _read, _save) = (role, tools, catalog, main, read, save);
        AddCommand = new RelayCommand(() => Change(Others.OrderByDescending(t => t.IsLoggedIn).ThenBy(t => t.IsQuotaLow).Select(t => new ToolChoice { ToolId = t.Tool.Id }).FirstOrDefault()));
        RemoveCommand = new RelayCommand(() => Change(null));
        Show();
    }

    public RelayCommand AddCommand { get; }
    public RelayCommand RemoveCommand { get; }

    /// <summary>Null khi chưa chọn AI dự phòng.</summary>
    public RoleChoiceViewModel? Picker { get => _picker; private set => Set(ref _picker, value); }
    public bool HasBackup => Picker is not null;
    public bool CanAdd => !HasBackup && Others.Any();

    /// <summary>AI dự phòng chưa đăng nhập thì sẽ không được dùng.</summary>
    public string Warning => Picker?.SelectedTool is { State: not (CardState.LoggedIn or CardState.Checking) } card ? T($"Dự phòng {card.Name}: {char.ToLower(card.ShortState[0])}{card.ShortState[1..]}.") : "";

    private IEnumerable<ToolCardViewModel> Others => _tools.Where(t => t.Tool.Id != _main() && (_role != TaskRole.Image || t.Tool.CanGenerateImages));

    private void Change(ToolChoice? choice)
    {
        _save(choice);
        Show();
    }

    private void Show()
    {
        _shownFor = _main();
        if (_read() is { } choice)
        {
            Picker = new RoleChoiceViewModel(_role, Others, _catalog, (_, next) => _save(next)) { Name = T("Dự phòng") };
            Picker.Load(choice);
        }
        else Picker = null;
        RaiseAll();
    }

    /// <summary>AI chính, trạng thái đăng nhập hoặc danh sách mô hình vừa đổi. AI chính trùng AI dự phòng thì bỏ AI dự phòng.</summary>
    public void Refresh()
    {
        if (_read()?.ToolId == _main()) Change(null);
        else if (_shownFor != _main()) Show();
        else Picker?.Rebuild();
        RaiseAll();
    }
}
