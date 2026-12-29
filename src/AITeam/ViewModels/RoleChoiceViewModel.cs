using System.Collections.ObjectModel;
using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;

namespace AITeam.ViewModels;

public sealed record ModelOption(string? Id, string Name);

public sealed record EffortOption(string? Id, string Name, string Description, string Tag = "", bool IsCostly = false);

/// <summary>Bảng chọn công cụ, mô hình và mức sử dụng cho một việc.</summary>
public sealed class RoleChoiceViewModel : ObservableObject
{
    private readonly ModelCatalog _catalog;
    private readonly Action<TaskRole, ToolChoice> _changed;
    private ToolChoice _choice = new();
    private bool _isOpen, _loading, _isVisible = true;
    private string _customModel = "", _notice = "";

    public RoleChoiceViewModel(TaskRole role, IEnumerable<ToolCardViewModel> tools, ModelCatalog catalog, Action<TaskRole, ToolChoice> changed)
    {
        Role = role;
        _catalog = catalog;
        _changed = changed;
        // Việc tạo ảnh chỉ cho chọn công cụ thật sự tạo được ảnh.
        Tools = [.. tools.Where(t => role != TaskRole.Image || t.Tool.CanGenerateImages)];
        OpenCommand = new RelayCommand(() =>
        {
            if (IsOpen)
            {
                IsOpen = false;
                return;
            }
            Notice = "";
            Rebuild();
            IsOpen = true;
        });
        UseCustomModelCommand = new RelayCommand(UseCustomModel, () => CustomModel.Trim().Length > 0);
    }

    public TaskRole Role { get; }
    public IReadOnlyList<ToolCardViewModel> Tools { get; }
    public ObservableCollection<ModelOption> Models { get; } = [];
    public ObservableCollection<EffortOption> Efforts { get; } = [];
    public RelayCommand OpenCommand { get; }
    public RelayCommand UseCustomModelCommand { get; }

    /// <summary>Tên riêng thay cho tên việc, ví dụ "Dự phòng".</summary>
    public string? Name { get; init; }

    public string RoleName => Name ?? Role switch
    {
        TaskRole.Code => T("Viết code"),
        TaskRole.Image => T("Tạo ảnh"),
        TaskRole.Lead => T("Trưởng nhóm"),
        _ => T("Rà soát")
    };

    public string RoleNote => Role switch
    {
        TaskRole.Image => T("Mô hình và mức ở đây chỉ dùng để điều khiển, không quyết định chất lượng ảnh. Nên chọn mức Thấp."),
        TaskRole.Lead => T("Lập bảng phân công, đặt quy ước chung và ghép các phần. Nên chọn mức Cao."),
        _ => ""
    };

    public string Label => $"{RoleName} · {Worker}";

    /// <summary>Hai dòng trên nút: việc và công cụ, rồi mô hình và mức.</summary>
    public string Caption => $"{RoleName} · {SelectedTool?.Name ?? T("Chưa chọn")}";

    public string ChoiceText => (_choice.Model is null ? EffortLevels.DefaultName : ModelName(_choice.Model))
        + (_choice.Effort is null ? "" : $" · {EffortLevels.DisplayName(_choice.Effort)}");

    /// <summary>Công cụ, mô hình và mức, ví dụ "Claude / Opus 5.6 · Trung bình".</summary>
    public string Worker
    {
        get
        {
            var tool = Tools.FirstOrDefault(t => t.Tool.Id == _choice.ToolId)?.Name ?? T("Chưa chọn");
            var parts = tool;
            if (_choice.Model is not null) parts += $" / {ModelName(_choice.Model)}";
            return _choice.Effort is null && _choice.Model is null ? parts : $"{parts} · {EffortLevels.DisplayName(_choice.Effort)}";
        }
    }

    /// <summary>Trưởng nhóm chỉ hiện ở ô nhập khi chọn chế độ Chia nhóm.</summary>
    public bool IsVisible { get => _isVisible; set => Set(ref _isVisible, value); }

    public bool IsOpen { get => _isOpen; set => Set(ref _isOpen, value); }

    public string CustomModel { get => _customModel; set => Set(ref _customModel, value); }

    /// <summary>Lời báo khi mức bị đổi hoặc tên mô hình nhập sai.</summary>
    public string Notice { get => _notice; private set => Set(ref _notice, value); }

    public ToolCardViewModel? SelectedTool
    {
        get => Tools.FirstOrDefault(t => t.Tool.Id == _choice.ToolId);
        set
        {
            if (_loading || value is null || value.Tool.Id == _choice.ToolId) return;
            Apply(new ToolChoice { ToolId = value.Tool.Id });
        }
    }

    public ModelOption? SelectedModel
    {
        get => Models.FirstOrDefault(m => m.Id == _choice.Model);
        set
        {
            if (_loading || value is null || value.Id == _choice.Model) return;
            Apply(_choice with { Model = value.Id });
        }
    }

    public EffortOption? SelectedEffort
    {
        get => Efforts.FirstOrDefault(e => e.Id == _choice.Effort);
        set
        {
            if (_loading || value is null || value.Id == _choice.Effort) return;
            Notice = "";
            Save(_choice with { Effort = value.Id });
        }
    }

    /// <summary>Nạp lựa chọn của cuộc trò chuyện đang mở.</summary>
    public void Load(ToolChoice choice)
    {
        _choice = choice;
        Notice = "";
        Rebuild();
    }

    /// <summary>Danh sách mô hình vừa được cập nhật. Chỉ vẽ lại, không tự đổi lựa chọn của người dùng.</summary>
    public void Rebuild()
    {
        _loading = true;
        Models.Clear();
        Models.Add(new ModelOption(null, EffortLevels.DefaultName));
        foreach (var model in _catalog.For(_choice.ToolId)) Models.Add(new ModelOption(model.Id, model.Name));
        if (_choice.Model is { } id && Models.All(m => m.Id != id)) Models.Add(new ModelOption(id, id));

        Efforts.Clear();
        foreach (var effort in EffortsFor(_choice)) Efforts.Add(effort);
        _loading = false;
        RaiseAll();
    }

    /// <summary>Đổi công cụ hoặc mô hình: chỉnh lại mức nếu mô hình mới không hỗ trợ.</summary>
    private void Apply(ToolChoice next)
    {
        var wanted = next.Effort;
        var model = _catalog.FindForEfforts(next);
        var fitted = EffortLevels.Fit(wanted, model?.Efforts ?? []);
        if (fitted is null && model is { EffortInName: true }) fitted = model.DefaultEffort ?? model.Efforts.FirstOrDefault();
        Notice = wanted is not null && fitted != wanted
            ? T($"Mô hình này không có mức {EffortLevels.DisplayName(wanted)}, đã chuyển sang {EffortLevels.DisplayName(fitted)}.")
            : "";
        Save(next with { Effort = fitted });
        Rebuild();
    }

    private void Save(ToolChoice choice)
    {
        _choice = choice;
        _changed(Role, choice);
        RaiseAll();
    }

    private void UseCustomModel()
    {
        var name = CustomModel.Trim();
        if (!CliTool.IsValidModelName(name))
        {
            Notice = T("Tên mô hình chỉ gồm chữ không dấu, số và các ký tự . _ : / [ ] -");
            return;
        }
        CustomModel = "";
        Apply(_choice with { Model = name });
    }

    /// <summary>Chỉ hiện những mức mà mô hình thật sự hỗ trợ.</summary>
    private IEnumerable<EffortOption> EffortsFor(ToolChoice choice)
    {
        var model = _catalog.FindForEfforts(choice);
        if (model is not { EffortInName: true })
            yield return new EffortOption(null, EffortLevels.DefaultName, EffortLevels.DefaultDescription);
        if (model is null) yield break;

        foreach (var level in EffortLevels.Standard.Where(l => model.Efforts.Contains(l.Id)))
        {
            var note = model.EffortNotes.GetValueOrDefault(level.Id) ?? (level.Id == "max" ? EffortLevels.CostlyNote : null);
            var tag = note ?? (level.Id == model.DefaultEffort ? EffortLevels.Recommended : "");
            yield return new EffortOption(level.Id, level.Name, level.Description, tag, note is not null);
        }
        foreach (var id in model.Efforts.Where(e => !EffortLevels.IsStandard(e) && !EffortLevels.IsHidden(e)))
            yield return new EffortOption(id, T($"Mức khác: {EffortLevels.DisplayName(id)}"), T("Cảnh báo: mức riêng của hãng, có thể rất chậm và tốn nhiều hạn mức"));
    }

    private string ModelName(string id) => _catalog.For(_choice.ToolId).FirstOrDefault(m => m.Id == id)?.Name ?? id;
}
