using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using AITeam.Models;
using AITeam.Services;

namespace AITeam.ViewModels;

/// <summary>Một tin nhắn thường: của người dùng, thông báo hoặc lỗi.</summary>
public class MessageViewModel(ChatMessage model) : ObservableObject
{
    public ChatMessage Model => model;
    public MessageKind Kind => model.Kind;

    public virtual string Text
    {
        get => model.Text;
        set { model.Text = value; Raise(); }
    }

    public string AttachmentText => string.Join(", ", model.Attachments.Select(Path.GetFileName));
    public bool HasAttachments => model.Attachments.Count > 0;

    public static MessageViewModel Create(ChatMessage message) => message switch
    {
        { Kind: MessageKind.Run, Run: not null } => new RunViewModel(message),
        { Kind: MessageKind.Assistant } => new AnswerViewModel(message),
        { Kind: MessageKind.Plan, Plan: not null } => new PlanViewModel(message),
        { Kind: MessageKind.Review, Review: not null } => new ReviewViewModel(message),
        { Kind: MessageKind.Team, Team: not null } => new TeamViewModel(message),
        _ => new MessageViewModel(message)
    };
}

/// <summary>Câu trả lời của AI, hiển thị theo Markdown.</summary>
public sealed class AnswerViewModel(ChatMessage model) : MessageViewModel(model);

/// <summary>Kế hoạch viết thành lời, kèm hai nút khi đang chờ duyệt.</summary>
public sealed class PlanViewModel(ChatMessage model) : MessageViewModel(model)
{
    private RelayCommand? _approve, _edit;

    public override string Text { get => PlanText.Describe(Model.Plan!); set { } }

    /// <summary>Do RunController gắn vào. Null khi kế hoạch đã được quyết định.</summary>
    public RelayCommand? ApproveCommand { get => _approve; set { if (Set(ref _approve, value)) Raise(nameof(IsWaiting)); } }
    public RelayCommand? EditCommand { get => _edit; set => Set(ref _edit, value); }
    public bool IsWaiting => ApproveCommand is not null;
}

/// <summary>Một góp ý nhỏ, chọn được để nhờ AI sửa.</summary>
public sealed class MinorIssueViewModel(ReviewIssue issue) : ObservableObject
{
    private bool _isSelected;

    public ReviewIssue Issue => issue;
    public string Text { get; } = MinorFix.Describe(issue);
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
}

/// <summary>Kết quả rà soát viết thành lời. Góp ý nhỏ nằm riêng, vì người dùng chọn cái nào cần sửa.</summary>
public sealed class ReviewViewModel(ChatMessage model) : MessageViewModel(model)
{
    private RelayCommand? _fix;

    public override string Text { get => PlanText.Describe(Model.Review!, minor: false); set { } }

    public IReadOnlyList<MinorIssueViewModel> Minor { get; } =
        [.. model.Review!.Issues.Where(i => i.Severity == Severity.Low).Select(i => new MinorIssueViewModel(i))];
    public bool HasMinor => Minor.Count > 0;
    public IEnumerable<ReviewIssue> Selected => Minor.Where(m => m.IsSelected).Select(m => m.Issue);

    /// <summary>Do RunController gắn vào. Null khi kết quả này không còn là mới nhất.</summary>
    public RelayCommand? FixCommand { get => _fix; set { if (Set(ref _fix, value)) { Raise(nameof(CanFix)); Raise(nameof(IsPast)); } } }
    public bool CanFix => FixCommand is not null;
    public bool IsPast => !CanFix;
}

/// <summary>Ô ảnh nhỏ. Image là null khi ảnh chưa tạo xong hoặc không còn trong thư mục.</summary>
public sealed class ThumbViewModel(string file) : ObservableObject
{
    private ImageSource? _image;

    public string File => file;
    public ImageSource? Image { get => _image; set { if (Set(ref _image, value)) { Raise(nameof(IsEmpty)); Raise(nameof(HasImage)); } } }
    public bool IsEmpty => Image is null;
    public bool HasImage => Image is not null;
}

/// <summary>Một bước trong khối tiến độ.</summary>
public sealed class StepViewModel(RunStep model) : ObservableObject
{
    private string _current = "";

    public RunStep Model => model;
    public StepKind Kind => model.Kind;

    /// <summary>Chi tiết phần việc, null với các bước khác.</summary>
    public PartViewModel? Part { get; init; }
    public bool HasPart => Part is not null;
    public string Name => Kind == StepKind.Review && model.Progress is not null ? $"{model.Name}: {model.Progress}" : model.Name;

    /// <summary>Đổi AI khi bước dừng dở, chỉ có ở chế độ Chia nhóm.</summary>
    public AssignViewModel? Assign { get; init; }
    public string Worker { get => model.Worker; set { model.Worker = value; Raise(); } }
    public string? Progress { set { model.Progress = value; Raise(nameof(Name)); Raise(nameof(Note)); Raise(nameof(HasNote)); } }

    /// <summary>Một dòng nói việc đang làm ở bước này.</summary>
    public string Current { get => _current; set { if (Set(ref _current, value)) { Raise(nameof(HasCurrent)); Raise(nameof(Note)); Raise(nameof(HasNote)); } } }
    public bool HasCurrent => State == StepState.Running && Current.Length > 0;

    /// <summary>Dòng dưới tên bước. Bước tạo ảnh luôn kèm số ảnh đã xong.</summary>
    public string Note
    {
        get
        {
            var current = HasCurrent ? Current : Part is not null && !IsRunning ? Part.Note : "";
            if (Kind is not (StepKind.Images or StepKind.Part) || model.Progress is null) return current;
            return T($"Đã xong {model.Progress} ảnh") + (current.Length == 0 ? "" : $". {current}");
        }
    }
    public bool HasNote => Note.Length > 0;

    /// <summary>Ảnh nhỏ của bước tạo ảnh, theo thứ tự trong kế hoạch.</summary>
    public ObservableCollection<ThumbViewModel> Thumbs { get; } = [];
    public string MoreThumbs { get; private set; } = "";
    public bool HasThumbs => Thumbs.Count > 0;

    /// <summary>Tạo ô cho từng ảnh trong kế hoạch và nạp những ảnh đã xong.</summary>
    public Task LoadThumbsAsync(string folder, RunJob job, bool undone) =>
        LoadThumbsAsync(folder, [.. job.Plan?.Images.Select(i => i.File) ?? []], job.ImagesDone, undone);

    public async Task LoadThumbsAsync(string folder, IReadOnlyList<string> files, IReadOnlyList<string> finished, bool undone)
    {
        if (Thumbs.Count == 0 && files.Count > 0)
        {
            foreach (var file in files.Take(MaxThumbs)) Thumbs.Add(new ThumbViewModel(file));
            if (files.Count > MaxThumbs) MoreThumbs = $"+{files.Count - MaxThumbs}";
            Raise(nameof(MoreThumbs));
            Raise(nameof(HasThumbs));
        }
        _undone = undone;
        foreach (var thumb in Thumbs.ToList())
        {
            if (undone || !finished.Contains(thumb.File, StringComparer.OrdinalIgnoreCase)) thumb.Image = null;
            else if (thumb.Image is null
                && await Task.Run(() => ImageFiles.Thumbnail(folder, thumb.File, ThumbPixels)) is { } image && !_undone) // có thể vừa hoàn tác trong lúc đọc
                thumb.Image = image;
        }
    }

    private bool _undone;
    private const int MaxThumbs = 6;
    private const int ThumbPixels = 96; // gấp đôi cỡ hiển thị, để vẫn nét trên màn hình phóng to 200%

    public bool IsRunning => State == StepState.Running;

    /// <summary>Cột phải: thời gian của bước, hoặc trạng thái nếu bước không chạy xong.</summary>
    public string TimeText
    {
        get
        {
            if (State is not (StepState.Running or StepState.Done) || model.StartedAt is not { } start) return StateText;
            var time = (IsRunning ? DateTimeOffset.Now : model.FinishedAt ?? start) - start;
            if (!IsRunning && time.TotalSeconds < 1) return StateText;
            return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"mm\:ss");
        }
    }

    public void Tick() { if (IsRunning) Raise(nameof(TimeText)); }
    public void Refresh()
    {
        RaiseAll();
        Assign?.Refresh();
    }

    public string StateText => model.State switch
    {
        StepState.Done => T("Xong"),
        StepState.Running => T("Đang làm"),
        StepState.Failed => T("Lỗi"),
        StepState.Stopped => T("Đã dừng"),
        StepState.NotRun => T("Chưa chạy"),
        StepState.Deciding => T("Chờ bạn"),
        _ => T("Chờ")
    };

    public StepState State
    {
        get => model.State;
        set
        {
            model.State = value;
            if (value == StepState.Running) model.StartedAt = DateTimeOffset.Now;
            else if (value is not (StepState.Waiting or StepState.NotRun or StepState.Blocked)) model.FinishedAt = DateTimeOffset.Now;
            Refresh();
        }
    }
}

/// <summary>Một file đã thay đổi, bấm vào để xem khác biệt.</summary>
public sealed record FileLink(string Name, string Kind, RelayCommand Command);

/// <summary>Khối tiến độ của một lần chạy trong hội thoại.</summary>
public sealed class RunViewModel : MessageViewModel
{
    private const int MaxLinks = 8;
    private const int MaxDetails = 1000;

    private readonly RunInfo _info;
    private readonly Dictionary<(StepKind, string?, string), Activity> _open = [];
    private PartActions? _partActions;
    private StepActions? _stepActions;
    private Func<ToolChoice, string>? _describe;
    private bool _showDetails, _isUndone;
    private RelayCommand? _openProduct, _reuse, _continue, _mergePartial, _accept, _keep;

    public RunViewModel(ChatMessage model) : base(model)
    {
        _info = model.Run!;
        QuotaWait = new RunWaitViewModel(_info);
        Steps = [.. _info.Steps.Select(CreateStep)];
        Details = new ObservableCollection<RunDetail>(_info.Details);
        foreach (var detail in _info.Details.Where(d => d.PartId is not null)) PartStep(detail.PartId!)?.Part!.AddDetail(detail);
        ToggleDetailsCommand = new RelayCommand(() => ShowDetails = !ShowDetails);
    }

    public RunInfo Info => _info;

    /// <summary>Chờ hạn mức ở chế độ Nhanh và Đầy đủ. Chế độ Chia nhóm có dòng chờ riêng ở từng bước.</summary>
    public RunWaitViewModel QuotaWait { get; }

    /// <summary>Những việc đang dừng vì hết hạn mức, ở mọi chế độ.</summary>
    public IReadOnlyList<QuotaStop> Quotas => _info.Team?.Quotas ?? _info.Quotas;

    /// <param name="toolId">Null là mọi AI.</param>
    public void Wait(string? toolId, bool on)
    {
        if (_info.Team is { } team) _info.Team = team.Wait(toolId, on);
        else _info.Quotas = [.. _info.Quotas.Select(q => toolId is null || q.ToolId == toolId ? q with { Wait = on } : q)];
    }
    public ObservableCollection<StepViewModel> Steps { get; }
    public ObservableCollection<RunDetail> Details { get; }
    public ObservableCollection<FileLink> Files { get; } = [];
    public RelayCommand ToggleDetailsCommand { get; }

    /// <summary>Do RunController gắn vào, vì cần hộp thoại và thư mục dự án.</summary>
    public RelayCommand? OpenProductCommand { get => _openProduct; set => Set(ref _openProduct, value); }
    public RelayCommand? ReuseCommand { get => _reuse; set => Set(ref _reuse, value); }

    /// <summary>Chạy tiếp từ bước bị hỏng. Null khi không chạy lại được.</summary>
    public RelayCommand? ContinueCommand { get => _continue; set { if (Set(ref _continue, value)) { Raise(nameof(CanContinue)); Raise(nameof(ContinueText)); } } }
    public bool CanContinue => ContinueCommand is not null;

    // Chế độ Chia nhóm. Null khi lúc này không dùng được.
    public RelayCommand? MergePartialCommand { get => _mergePartial; set { if (Set(ref _mergePartial, value)) Raise(nameof(CanMergePartial)); } }
    public bool CanMergePartial => MergePartialCommand is not null;
    public RelayCommand? AcceptContractCommand { get => _accept; set { if (Set(ref _accept, value)) { Raise(nameof(HasProposal)); Raise(nameof(ProposalText)); } } }
    public RelayCommand? KeepContractCommand { get => _keep; set => Set(ref _keep, value); }
    public bool HasProposal => AcceptContractCommand is not null;
    public string ProposalText => _info.Team is { Proposal: not null } run ? TeamText.DescribeProposal(run) : "";

    public string ContinueText
    {
        get
        {
            if (_info.Team is { } team)
            {
                var next = team.Continue();
                return next.Upcoming().Count > 0 ? T("Làm tiếp các phần còn lại")
                    : next.Merge.State != StepState.Done ? T("Ghép và rà soát")
                    : next.Verdict is null ? T("Chạy lại bước Rà soát") : T("Sửa tiếp các lỗi còn lại");
            }
            if (_info.Job is not { } job) return T("Làm tiếp"); // chế độ Nhanh, chỉ khi hết hạn mức
            var images = job.MissingImages().Count > 0;
            if (_info.Status == RunStatus.Incomplete)
                return !images ? T("Sửa tiếp các lỗi còn lại") : job.Review?.Blocking().Any() == true ? T("Làm tiếp phần còn thiếu") : T("Tạo lại ảnh thiếu");
            var steps = job.Plan is null ? StepName(StepKind.Plan, 0)
                : job.NeedsCode() && images ? T("Viết code, Tạo ảnh")
                : job.NeedsCode() ? T("Viết code")
                : images ? T("Tạo ảnh")
                : job.Review?.Blocking().Any() == true ? T("Sửa lỗi") : T("Rà soát");
            return T($"Chạy lại bước {steps}");
        }
    }

    public string ContinueHint => _info.Team is not null ? T("Làm tiếp từ chỗ chưa xong, bằng AI đã chọn trong bảng phân công")
        : T("Dùng công cụ, mô hình và mức đang chọn ở dưới ô nhập");

    public bool IsRunning => _info.Status == RunStatus.Running;
    public bool HasProduct => _info.Product is not null && !IsUndone;
    public bool CanReuse => _info.Status is RunStatus.Failed or RunStatus.Stopped;
    public string DetailsButtonText => ShowDetails ? T("Ẩn chi tiết") : T("Xem chi tiết");
    public bool ShowDetails { get => _showDetails; set { if (Set(ref _showDetails, value)) Raise(nameof(DetailsButtonText)); } }
    public bool IsUndone { get => _isUndone; set { if (Set(ref _isUndone, value)) RaiseAll(); } }

    public string Title => _info.Status switch
    {
        RunStatus.Running => T("Đang thực hiện"),
        RunStatus.Done => T("Đã hoàn thành"),
        RunStatus.Stopped => _info.Redirected ? T("Đã chuyển hướng") : T("Đã dừng"),
        RunStatus.Waiting => _info.Job is { IsTeam: true } ? T("Chờ bạn duyệt phân công") : T("Chờ bạn duyệt kế hoạch"),
        RunStatus.Incomplete => _info.Team is { } team ? team.IsDeciding ? T("Chờ bạn quyết định") : team is { IsAllDone: true, Merge.State: not StepState.Done } ? T("Đã làm xong các phần, chưa ghép") : T("Chưa trọn vẹn")
            : T("Chưa trọn vẹn"),
        _ => T("Không hoàn thành")
    } + (IsUndone ? T(" · đã hoàn tác") : "");

    /// <summary>Thời gian AI làm việc, không tính lúc chờ người dùng duyệt kế hoạch.</summary>
    public string Elapsed
    {
        get
        {
            if (!IsRunning && _info.FinishedAt is null) return ""; // ứng dụng bị tắt giữa chừng, không biết đã chạy bao lâu
            var time = _info.Worked + ((_info.FinishedAt ?? DateTimeOffset.Now) - _info.StartedAt);
            return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"mm\:ss");
        }
    }

    /// <summary>Tóm tắt cuối, ví dụ "2 file mới, 1 file đã sửa".</summary>
    public override string Text { get => _info.Summary; set { _info.Summary = value; Raise(); Raise(nameof(HasSummary)); } }
    public bool HasSummary => Text.Length > 0;

    /// <summary>Mức đã tốn của từng công cụ, hiện sau khi đọc xong hạn mức.</summary>
    public string UsageText => string.Join("\n", _info.Usage.Where(u => u.Measured).Select(Services.UsageText.Describe));
    public bool HasUsage => !IsRunning && _info.Usage.Any(u => u.Measured);
    public void RefreshUsage() { Raise(nameof(UsageText)); Raise(nameof(HasUsage)); }

    public string SlowHint { get => _info.SlowHint; set { _info.SlowHint = value; Raise(); Raise(nameof(HasSlowHint)); } }
    public bool HasSlowHint => !IsRunning && SlowHint.Length > 0;

    /// <summary>Gợi ý làm tiếp trong câu trả lời gần nhất. Chỉ giữ trong lúc chạy.</summary>
    public IReadOnlyList<string> Ideas { get; set; } = [];

    public void MarkRedirected()
    {
        _info.Redirected = true;
        Raise(nameof(Title));
    }

    public void Tick()
    {
        Raise(nameof(Elapsed));
        foreach (var step in Steps) step.Tick();
    }

    /// <summary>Nạp ảnh nhỏ cho các bước tạo ảnh. Ảnh đã nạp rồi thì không đọc lại.</summary>
    public async Task LoadThumbsAsync(string folder)
    {
        if (_info.Job is not { } job) return;
        if (_info.Team is { } team)
            foreach (var step in Steps.Where(s => s.HasPart).ToList())
                await step.LoadThumbsAsync(folder, ImagesOf(team, step.Part!.Id), step.Part.Progress.ImagesDone, IsUndone);
        foreach (var step in Steps.Where(s => s.Kind == StepKind.Images).ToList()) await step.LoadThumbsAsync(folder, job, IsUndone);
    }

    /// <summary>Bước đang nói tới. Chưa có thì thêm vào cuối.</summary>
    /// <param name="part">Phần đang sửa lỗi, vì một vòng sửa có thể gồm nhiều phần.</param>
    public StepViewModel Step(StepKind kind, int round, string worker, string? part = null)
    {
        if (Steps.LastOrDefault(s => s.Kind == kind && s.Model.Round == round && (part is null || s.Model.PartId == part)) is { } found) return found;
        var step = new RunStep { Kind = kind, Round = round, Name = StepName(kind, round), Worker = worker, PartId = part };
        if (kind == StepKind.Part) step.PartId = _info.Team!.Plan.Parts[round].Id;
        if (part is not null) step.Name += $": {_info.Team!.FixTitle(part)}";
        _info.Steps.Add(step);
        Steps.Add(CreateStep(step));
        return Steps[^1];
    }

    private StepViewModel CreateStep(RunStep step)
    {
        if (step.Kind == StepKind.Merge) step.PartId = TeamRun.LeadId;
        return new StepViewModel(step)
        {
            Part = step is { Kind: StepKind.Part or StepKind.Merge, PartId: { } id } && _info.Team is { } team ? new PartViewModel(team, id) { Actions = _partActions } : null,
            Assign = _info.Team is not null && step.Kind is StepKind.Part or StepKind.Merge or StepKind.Review or StepKind.Fix
                ? new AssignViewModel(step, () => _info.Team!) { Actions = _stepActions } : null
        };
    }

    private StepViewModel? PartStep(string id) => Steps.FirstOrDefault(s => s.Part?.Id == id);

    private static List<string> ImagesOf(TeamRun team, string id) =>
        team.Find(id)!.Role != TaskRole.Image ? [] : [.. team.Plan.Contract.Assets.Where(a => a.Provider == id).Select(a => a.Path)];

    // ----- Chế độ Chia nhóm -----

    /// <summary>
    /// Thêm một dòng cho mỗi phần, rồi hai bước chung. Gọi lại khi làm tiếp thì dùng lại các dòng cũ,
    /// nhưng bỏ các vòng sửa lỗi của lần ghép trước nếu phải ghép lại.
    /// </summary>
    public void BeginTeam(TeamRun run, Func<ToolChoice, string> describe)
    {
        (_info.Team, _describe) = (run, describe);
        var lastFix = run.Verdict is null ? run.FixRounds : run.FixRounds + 1;
        foreach (var old in Steps.Where(s => s.Kind == StepKind.Fix && s.Model.Round > lastFix || s.Kind == StepKind.Review && s.Model.Round > run.FixRounds).ToList())
        {
            _info.Steps.Remove(old.Model);
            Steps.Remove(old);
        }
        for (var i = 0; i < run.Plan.Parts.Count; i++) Step(StepKind.Part, i, describe(run.Plan.Parts[i].Choice));
        Step(StepKind.Merge, 0, describe(run.Lead));
        var review = Step(StepKind.Review, run.FixRounds, describe(run.Review));
        if (run.Verdict is null)
        {
            review.Progress = null;
            review.Worker = describe(run.Review);
            if (review.State != StepState.Waiting) review.State = StepState.Waiting;
        }
        ShowTeam(run);
    }

    public void ShowTeam(TeamRun run)
    {
        _info.Team = run;
        foreach (var progress in run.Parts.Append(run.Merge))
        {
            var step = PartStep(progress.Id)!;
            step.Part!.Show(run);
            if (_describe is not null && progress.State != StepState.Done) step.Worker = _describe(run.Find(progress.Id)!.Choice); // có thể vừa giao cho AI khác
            if (ImagesOf(run, progress.Id) is { Count: > 0 } images) step.Progress = $"{progress.ImagesDone.Count}/{images.Count}";
            if (step.State != progress.State) step.State = progress.State;
            else step.Refresh();
        }
        if (_describe is not null && Steps.LastOrDefault(s => s.Kind == StepKind.Review) is { State: not StepState.Done } review) review.Worker = _describe(run.Review);
        RefreshSteps();
    }

    /// <summary>Vẽ lại các lựa chọn của bước dừng dở, ví dụ khi giờ hẹn hoặc hạn mức vừa đổi.</summary>
    public void RefreshSteps()
    {
        QuotaWait.Refresh();
        foreach (var step in Steps) step.Assign?.Refresh();
    }

    /// <summary>Null thì ẩn nút đổi AI và nút chờ hạn mức.</summary>
    public StepActions? StepActions
    {
        set
        {
            _stepActions = QuotaWait.Actions = value;
            foreach (var step in Steps) if (step.Assign is { } assign) assign.Actions = value;
        }
    }

    /// <summary>Null thì ẩn các nút của từng phần.</summary>
    public PartActions? PartActions
    {
        set
        {
            _partActions = value;
            foreach (var step in Steps) if (step.Part is { } part) part.Actions = value;
        }
    }

    private string StepName(StepKind kind, int round) => kind switch
    {
        StepKind.Plan when _info.Job is { IsTeam: true } => round == 0 ? T("Phân công") : T($"Phân công lại lần {round}"),
        StepKind.Backup => T("Sao lưu"),
        StepKind.Plan => T("Lập kế hoạch"),
        StepKind.Code => T("Viết code"),
        StepKind.Images => T("Tạo ảnh"),
        StepKind.Part => _info.Team!.Plan.Parts[round].Title,
        StepKind.Merge => T("Ghép sản phẩm"),
        StepKind.Review => round == 0 ? T("Rà soát") : T($"Rà soát lại lần {round}"),
        _ => round == 0 ? T("Sửa lỗi") : T($"Sửa lỗi lần {round}")
    };

    /// <param name="part">Mã phần, vì nhiều phần có thể chạy cùng lúc.</param>
    public void SetCurrent(StepKind kind, string text, string? part = null)
    {
        if (Steps.LastOrDefault(s => s.Kind == kind && s.Model.PartId == part && s.State == StepState.Running) is { } step) step.Current = text;
    }

    /// <summary>Cập nhật dòng đang làm và ghi thao tác đã kết thúc vào chi tiết.</summary>
    public void Receive(StepKind step, Activity item, string? part = null)
    {
        // Dòng của bước tạo ảnh đếm số ảnh, có ích hơn từng thao tác nhỏ.
        var drawing = step == StepKind.Images || part is not null && _info.Team!.Find(part)!.Role == TaskRole.Image;
        if (!drawing && (item.Kind == ActivityKind.Thinking || item.State == ActivityState.Started)) SetCurrent(step, ActivityMapper.Current(item), part);
        if (item.Kind == ActivityKind.Thinking) return;
        if (item.State == ActivityState.Started)
        {
            _open[(step, part, item.Id)] = item;
            return;
        }
        // Có CLI chỉ báo mã thao tác khi xong, nên loại và tên file lấy từ lúc bắt đầu.
        if (_open.Remove((step, part, item.Id), out var started) && item.Kind == ActivityKind.Other) item = started with { State = item.State, Output = item.Output };
        AddDetail(ActivityMapper.Finished(item), item.Output, step, part);
    }

    /// <param name="step">Ghi thêm tên bước, vì hai bước có thể chạy cùng lúc.</param>
    public void AddDetail(string text, string? output = null, StepKind? step = null, string? part = null)
    {
        if (Details.Count >= MaxDetails) return;
        var owner = part is null ? null : PartStep(part);
        if (owner is not null) text = $"{owner.Name}: {text}";
        else if (_info.Job is not null && step is { } kind) text = $"{StepName(kind, 0)}: {text}";
        var detail = new RunDetail(text, output, part);
        _info.Details.Add(detail);
        owner?.Part!.AddDetail(detail);
        Details.Add(detail);
    }

    /// <summary>Chạy tiếp sau khi kế hoạch được duyệt.</summary>
    public void Resume()
    {
        if (IsRunning) return;
        if (_info.FinishedAt is { } paused) _info.Worked += paused - _info.StartedAt;
        _info.StartedAt = DateTimeOffset.Now;
        _info.FinishedAt = null;
        _info.Status = RunStatus.Running;
        _info.Summary = _info.SlowHint = ""; // lời tóm tắt của lần trước không còn đúng
        RaiseAll();
    }

    public void Finish(RunStatus status, string summary, string? product, bool interrupted = false)
    {
        foreach (var ((step, part, _), item) in _open) AddDetail(ActivityMapper.Finished(item) + T(" (chưa xong)"), null, step, part);
        _open.Clear();
        if (_info.Team is { } team && team.Parts.Append(team.Merge).Any(p => p.State == StepState.Running)) ShowTeam(team.Interrupted());
        foreach (var step in Steps)
        {
            if (step.State == StepState.Running)
                step.State = status switch { RunStatus.Done => StepState.Done, RunStatus.Stopped => StepState.Stopped, _ => StepState.Failed };
            else if (step.State == StepState.Waiting && status != RunStatus.Waiting) step.State = StepState.NotRun;
        }
        _info.Status = status;
        _info.FinishedAt = interrupted ? null : DateTimeOffset.Now;
        _info.Product = product;
        _info.Summary = summary;
        RaiseAll();
    }

    /// <summary>Đổi trạng thái của kế hoạch đang chờ duyệt mà không tính thêm thời gian chờ.</summary>
    public void Abandon(string summary)
    {
        var finished = _info.FinishedAt;
        Finish(RunStatus.Stopped, summary, null);
        _info.FinishedAt = finished;
        Raise(nameof(Elapsed));
    }

    public void ShowFiles(IReadOnlyList<FileChange> changes, Action<FileChange> open, Action showAll)
    {
        Files.Clear();
        foreach (var change in changes.Take(MaxLinks))
            Files.Add(new FileLink(change.Path, FileRow.KindName(change.Kind), new RelayCommand(() => open(change))));
        if (changes.Count > MaxLinks) Files.Add(new FileLink(T($"và {changes.Count - MaxLinks} file khác"), "", new RelayCommand(showAll)));
    }
}

/// <summary>Một dòng ở cột "File thay đổi": tên nhóm, hoặc một file.</summary>
public sealed record FileRow(string Text, FileChange? Change = null)
{
    public bool IsHeader => Change is null;

    /// <summary>AI đã tạo hoặc sửa file này, chỉ có ở chế độ Chia nhóm.</summary>
    public string By => Change?.By ?? "";
    public string Hint => By.Length == 0 ? Text : T($"{Text}\nAI đã làm: {By}");

    public static string KindName(ChangeKind kind) => kind switch
    {
        ChangeKind.New => T("Mới"),
        ChangeKind.Modified => T("Đã sửa"),
        _ => T("Đã xóa")
    };

    public static IEnumerable<FileRow> Build(IReadOnlyList<FileChange> changes) =>
        changes.GroupBy(c => c.Kind).OrderBy(g => g.Key)
            .SelectMany(g => g.Select(c => new FileRow(c.Path, c)).Prepend(new FileRow($"{KindName(g.Key)} ({g.Count()})")));
}
