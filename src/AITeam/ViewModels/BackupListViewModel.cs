using System.Collections.ObjectModel;
using System.IO;
using AITeam.Models;
using AITeam.Services;

namespace AITeam.ViewModels;

/// <summary>Một bản sao lưu, chọn được để đưa vào Thùng rác.</summary>
public sealed class BackupRow(Guid runId, string title, string note, long size, Action changed) : ObservableObject
{
    private bool _isSelected;

    public Guid RunId => runId;
    public string Title => title;
    public string Note => note;
    public bool HasNote => note.Length > 0;
    public string SizeText => BackupListViewModel.SizeText(size);
    public bool IsSelected { get => _isSelected; set { if (Set(ref _isSelected, value)) changed(); } }
}

public sealed record BackupGroup(Project Project, IReadOnlyList<BackupRow> Rows, ProjectBackups Backups, IReadOnlyList<RunRecord> Runs)
{
    public string Name => Project.Name + (Project.Removed ? T(" (đã bỏ khỏi danh sách)") : "");
    public string SizeText => BackupListViewModel.SizeText(Backups.Total);
    public IReadOnlySet<Guid> Chosen => Rows.Where(r => r.IsSelected).Select(r => r.RunId).ToHashSet();
}

/// <summary>Thẻ "Sao lưu" trong Cài đặt: dung lượng từng dự án và từng bản.</summary>
public sealed class BackupListViewModel : ObservableObject
{
    private readonly IReadOnlyList<Project> _projects;
    private readonly Func<Project, Task<List<RunRecord>>> _readRuns;
    private readonly RunController _runs;
    private readonly IDialogs _dialogs;
    private string _summary = T("Đang tính...");
    private bool _isWorking;

    /// <param name="readRuns">Đọc sổ các lần chạy của một dự án.</param>
    public BackupListViewModel(IReadOnlyList<Project> projects, Func<Project, Task<List<RunRecord>>> readRuns, RunController runs, IDialogs dialogs)
    {
        (_projects, _readRuns, _runs, _dialogs) = (projects, readRuns, runs, dialogs);
        DiscardCommand = new RelayCommand(DiscardAsync, () => !_isWorking && Groups.Any(g => g.Chosen.Count > 0));
    }

    public ObservableCollection<BackupGroup> Groups { get; } = [];
    public RelayCommand DiscardCommand { get; }
    public string Summary { get => _summary; private set => Set(ref _summary, value); }

    public string Selection
    {
        get
        {
            var chosen = Groups.Where(g => g.Chosen.Count > 0).ToList();
            return chosen.Count == 0 ? ""
                : T($"Đã chọn {chosen.Sum(g => g.Chosen.Count)} bản, giảm được {SizeText(chosen.Sum(g => g.Backups.FreedBy(g.Chosen)))}");
        }
    }

    public async Task LoadAsync()
    {
        if (_isWorking) return;
        _isWorking = true;
        try { await ReadAsync(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Summary = T($"Không đọc được bản sao lưu: {e.Message}"); }
        finally { _isWorking = false; }
    }

    private async Task ReadAsync()
    {
        var groups = new List<BackupGroup>();
        foreach (var project in _projects.ToList())
        {
            var backups = await _runs.MeasureBackupsAsync(project);
            if (!backups.Items.Any(i => i.HasContent)) continue;
            var runs = await _readRuns(project);
            var needed = RunController.UndoTarget(runs)?.Id;
            var rows = backups.Items.Where(i => i.HasContent).Select(i => new BackupRow(i.RunId,
                $"{i.CreatedAt.ToLocalTime():HH:mm dd/MM} · {runs.FirstOrDefault(r => r.Id == i.RunId)?.Title ?? T("Không rõ yêu cầu")}",
                i.RunId == needed ? T("Nút Hoàn tác đang cần bản này") : "",
                backups.FreedBy(new HashSet<Guid> { i.RunId }), () => Raise(nameof(Selection)))).ToList();
            groups.Add(new BackupGroup(project, rows, backups, runs));
        }
        Groups.Clear();
        foreach (var group in groups.OrderByDescending(g => g.Backups.Total)) Groups.Add(group);
        Summary = Groups.Count == 0 ? T("Chưa có bản sao lưu nào.") : T($"Tất cả: {SizeText(Groups.Sum(g => g.Backups.Total))}");
        Raise(nameof(Selection));
    }

    private async Task DiscardAsync()
    {
        var chosen = Groups.Select(g => (Group: g, Ids: g.Chosen)).Where(g => g.Ids.Count > 0).ToList();
        if (_isWorking || chosen.Count == 0) return;
        var names = chosen.SelectMany(g => g.Group.Rows.Where(r => r.IsSelected).Select(r => $"• {g.Group.Name}: {r.Title}"));
        var answer = _dialogs.Ask(T("Bỏ bản sao lưu"),
            T($"Đưa vào Thùng rác:\n\n{string.Join("\n", names)}\n\n")
            + T("Sau đó không hoàn tác được các lần chạy này và những lần trước chúng trong cùng dự án. File trong thư mục dự án không bị đụng tới.\n\n")
            + T("Ổ đĩa chỉ trống thêm khi bạn dọn Thùng rác."), T("Đưa vào Thùng rác"), T("Hủy"));
        if (answer != 0) return;

        _isWorking = true;
        try
        {
            foreach (var (group, ids) in chosen) await _runs.DiscardBackupsAsync(group.Project, group.Runs, ids);
        }
        catch (ToolException e)
        {
            _dialogs.Ask(T("Chưa bỏ được bản sao lưu"), e.Message, T("Đã hiểu"));
        }
        finally { _isWorking = false; }
        await LoadAsync();
    }

    public static string SizeText(long bytes) => bytes switch
    {
        0 => "0 KB",
        < 1024 * 1024 => $"{Math.Max(1, bytes / 1024)} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024:0.#} MB",
        _ => $"{bytes / 1024.0 / 1024 / 1024:0.##} GB"
    };
}
