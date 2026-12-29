using System.Collections.ObjectModel;
using System.IO;
using AITeam.Models;

namespace AITeam.ViewModels;

/// <summary>Một dự án ở cột trái, cùng danh sách trò chuyện của nó.</summary>
public sealed class ProjectViewModel : ObservableObject
{
    private bool _isMissing;

    public ProjectViewModel(Project model, MainViewModel main)
    {
        Model = model;
        ToggleCommand = new RelayCommand(() => main.ToggleProjectAsync(this));
        NewConversationCommand = new RelayCommand(() => main.NewConversationAsync(this));
        RelocateCommand = new RelayCommand(() => main.RelocateProject(this));
        RemoveCommand = new RelayCommand(() => main.RemoveProject(this));
        OpenFolderCommand = new RelayCommand(() => main.OpenProjectFolder(this), () => !IsMissing);
        CheckFolder();
    }

    public Project Model { get; }
    public string Name => Model.Name;
    public string Folder => Model.Folder;
    public string Arrow => IsExpanded ? "▾" : "▸";
    public ObservableCollection<ConversationViewModel> Conversations { get; } = [];

    /// <summary>Các lần chạy của cả dự án, cũ nhất nằm đầu.</summary>
    public List<RunRecord> Runs { get; set; } = [];

    /// <summary>Các cuộc trò chuyện chỉ được đọc từ ổ đĩa khi cần, để ứng dụng mở nhanh.</summary>
    public Task? Loading { get; set; }

    public RelayCommand ToggleCommand { get; }
    public RelayCommand NewConversationCommand { get; }
    public RelayCommand RelocateCommand { get; }
    public RelayCommand RemoveCommand { get; }
    public RelayCommand OpenFolderCommand { get; }

    public bool IsExpanded
    {
        get => Model.IsExpanded;
        set
        {
            if (Model.IsExpanded == value) return;
            Model.IsExpanded = value;
            Raise();
            Raise(nameof(Arrow));
        }
    }

    public bool IsMissing { get => _isMissing; private set => Set(ref _isMissing, value); }

    /// <summary>Quyền của AI trong thư mục này. Tăng quyền phải qua MainViewModel.ChooseAccess để hỏi trước.</summary>
    public ProjectAccess Access { get => Model.Access; set { Model.Access = value; Raise(); Raise(nameof(AccessText)); Raise(nameof(HasMoreAccess)); } }
    public string AccessText => T($"Quyền: {AccessName(Access)}");
    public bool HasMoreAccess => Access != ProjectAccess.Edit;

    public static string AccessName(ProjectAccess access) => access switch
    {
        ProjectAccess.Full => T("Toàn quyền"),
        ProjectAccess.Test => T("Toàn quyền và thử sản phẩm"),
        _ => T("Chỉ sửa file")
    };

    /// <summary>Xem thư mục còn tồn tại không. Chạy nền vì ổ mạng có thể trả lời chậm.</summary>
    public async void CheckFolder()
    {
        var folder = Model.Folder;
        var exists = await Task.Run(() => Directory.Exists(folder));
        if (folder == Model.Folder) IsMissing = !exists;
    }

    public void ChangeFolder(string folder)
    {
        Model.Folder = folder;
        IsMissing = false;
        RaiseAll();
    }
}

/// <summary>Một việc AI gợi ý làm tiếp. Bấm thì đưa vào ô nhập, không tự gửi.</summary>
public sealed record IdeaViewModel(string Text, RelayCommand UseCommand);

/// <summary>File đính kèm cho yêu cầu đang soạn.</summary>
public sealed record AttachmentViewModel(string Path, RelayCommand RemoveCommand)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>Một cuộc trò chuyện ở cột trái và nội dung của nó.</summary>
public sealed class ConversationViewModel : ObservableObject
{
    private bool _isSelected, _isRunning;
    private bool _isQueuePaused = true; // yêu cầu chờ đọc từ lần mở trước thì không tự chạy
    private string _queueText = "";

    public ConversationViewModel(Conversation model, ProjectViewModel project, MainViewModel main)
    {
        Model = model;
        Project = project;
        Messages = [.. model.Messages.Select(MessageViewModel.Create)];
        foreach (var file in model.Attachments.Where(File.Exists).ToList()) AddAttachment(file);
        Attachments.CollectionChanged += (_, _) =>
        {
            Model.Attachments = [.. Attachments.Select(a => a.Path)];
            IsDirty = true;
        };
        SelectCommand = new RelayCommand(() => main.Select(this));
        RenameCommand = new RelayCommand(() => main.RenameConversation(this));
        DeleteCommand = new RelayCommand(() => main.DeleteConversation(this));
        RunQueuedCommand = new RelayCommand(() => main.Runs.RunQueuedAsync(this), () => !Project.IsMissing);
        CancelQueuedCommand = new RelayCommand(() => main.Runs.CancelQueued(this));
        SteerQueuedCommand = new RelayCommand(() => main.Runs.SteerQueued(this), () => main.Runs.CanSteer(this));
        _useIdea = text =>
        {
            Draft = Draft.Trim().Length == 0 ? text : $"{Draft.TrimEnd()}\n{text}";
            main.RequestFocus();
        };
        ShowIdeas(model.Ideas);
    }

    private readonly Action<string> _useIdea;

    public ObservableCollection<IdeaViewModel> Ideas { get; } = [];
    public bool ShowsIdeas => Ideas.Count > 0 && !IsRunning;

    public void ShowIdeas(IReadOnlyList<string> ideas)
    {
        Model.Ideas = [.. ideas];
        Ideas.Clear();
        foreach (var idea in ideas) Ideas.Add(new IdeaViewModel(idea, new RelayCommand(() => _useIdea(idea))));
        Raise(nameof(ShowsIdeas));
    }

    public Conversation Model { get; }
    public ProjectViewModel Project { get; }
    public ObservableCollection<MessageViewModel> Messages { get; }
    public ObservableCollection<AttachmentViewModel> Attachments { get; } = [];

    /// <summary>Các dòng ở cột "File thay đổi".</summary>
    public ObservableCollection<FileRow> Files { get; } = [];
    public bool HasFiles => Files.Count > 0;
    public RelayCommand SelectCommand { get; }
    public RelayCommand RenameCommand { get; }
    public RelayCommand DeleteCommand { get; }
    public RelayCommand RunQueuedCommand { get; }
    public RelayCommand CancelQueuedCommand { get; }

    /// <summary>Dừng việc đang chạy và làm theo yêu cầu chờ ngay.</summary>
    public RelayCommand SteerQueuedCommand { get; }

    /// <summary>Yêu cầu của cuộc này đang chờ tới lượt, hoặc null.</summary>
    public QueuedRequest? Queued
    {
        get => Model.Queued;
        set
        {
            Model.Queued = value;
            IsDirty = true;
            Raise();
            Raise(nameof(HasQueued));
            Raise(nameof(StatusText));
        }
    }

    public bool HasQueued => Queued is not null;

    /// <summary>Không tự chạy, chờ người dùng bấm.</summary>
    public bool IsQueuePaused { get => _isQueuePaused; set { if (Set(ref _isQueuePaused, value)) Raise(nameof(StatusText)); } }
    public string QueueText { get => _queueText; set => Set(ref _queueText, value); }

    /// <summary>Có thay đổi chưa lưu, ví dụ nội dung đang gõ dở.</summary>
    public bool IsDirty { get; set; }

    public string Title
    {
        get => Model.Title;
        set { Model.Title = value; Raise(); }
    }

    public string Draft
    {
        get => Model.Draft;
        set
        {
            if (Model.Draft == value) return;
            Model.Draft = value;
            IsDirty = true;
            Raise();
        }
    }

    public RunMode Mode
    {
        get => Model.Mode;
        set
        {
            if (Model.Mode == value) return;
            Model.Mode = value;
            IsDirty = true;
            Raise();
            Raise(nameof(IsFull));
            Raise(nameof(IsFast));
            Raise(nameof(IsTeam));
        }
    }

    // Ba nút tròn ở ô nhập. Nút bị bỏ chọn cũng gửi về false, khi đó nút vừa được chọn mới là nút quyết định.
    public bool IsFull { get => Mode == RunMode.Full; set { if (value) Mode = RunMode.Full; } }
    public bool IsFast { get => Mode == RunMode.Fast; set { if (value) Mode = RunMode.Fast; } }
    public bool IsTeam { get => Mode == RunMode.Team; set { if (value) Mode = RunMode.Team; } }

    private TeamViewModel? _team;

    /// <summary>Bảng phân công đang chờ duyệt. Khi có thì cột phải hiện quy ước chung của nó.</summary>
    public TeamViewModel? Team { get => _team; set { if (Set(ref _team, value)) Raise(nameof(HasTeam)); } }
    public bool HasTeam => Team is not null;

    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

    public bool IsRunning { get => _isRunning; set { if (Set(ref _isRunning, value)) { Raise(nameof(StatusText)); Raise(nameof(ShowsIdeas)); } } }

    private bool _isWaitingQuota;

    /// <summary>Người dùng đã chọn chờ hạn mức được đặt lại rồi làm tiếp.</summary>
    public bool IsWaitingQuota { get => _isWaitingQuota; set { if (Set(ref _isWaitingQuota, value)) Raise(nameof(StatusText)); } }

    public string StatusText => IsRunning ? T("đang chạy")
        : IsWaitingQuota ? T("chờ hạn mức")
        : HasQueued ? IsQueuePaused ? T("tạm giữ") : T("đang chờ")
        : Messages.OfType<RunViewModel>().LastOrDefault()?.Info is { Status: RunStatus.Incomplete, Team: { } team }
            ? team.IsDeciding ? T("chờ bạn") : team is { IsAllDone: true, IsFinished: true } ? T("còn lỗi") : T("chưa xong")
        : Messages.OfType<RunViewModel>().LastOrDefault()?.Info.Status switch
        {
            RunStatus.Failed => T("có lỗi"),
            RunStatus.Stopped => T("đã dừng"),
            RunStatus.Waiting => T("chờ duyệt"),
            RunStatus.Incomplete => T("còn lỗi"),
            _ => FormatAge(Model.UpdatedAt, DateTimeOffset.Now)
        };

    /// <param name="before">Chèn trước tin nhắn này, thay vì thêm vào cuối.</param>
    public MessageViewModel Add(ChatMessage message, MessageViewModel? before = null)
    {
        var view = MessageViewModel.Create(message);
        var index = before is null ? Messages.Count : Messages.IndexOf(before);
        Model.Messages.Insert(index, message);
        Messages.Insert(index, view);
        Model.UpdatedAt = message.At;
        IsDirty = true;
        Raise(nameof(StatusText));
        return view;
    }

    /// <summary>Bỏ các dòng báo lỗi nằm sau một lần chạy, khi lần chạy đó được làm tiếp.</summary>
    public void DropErrorsAfter(MessageViewModel run)
    {
        for (var i = Messages.Count - 1; i > Messages.IndexOf(run); i--)
        {
            if (Messages[i].Kind != MessageKind.Error) continue;
            Model.Messages.RemoveAt(i);
            Messages.RemoveAt(i);
            IsDirty = true;
        }
    }

    public void AddAttachment(string file)
    {
        AttachmentViewModel? item = null;
        item = new AttachmentViewModel(file, new RelayCommand(() => Attachments.Remove(item!)));
        Attachments.Add(item);
    }

    public void ShowFiles(IReadOnlyList<FileChange> changes)
    {
        var rows = FileRow.Build(changes).ToList();
        if (rows.SequenceEqual(Files)) return; // giữ dòng đang chọn
        Files.Clear();
        foreach (var row in rows) Files.Add(row);
        Raise(nameof(HasFiles));
    }

    public void RefreshAge() => Raise(nameof(StatusText));

    public static string FormatAge(DateTimeOffset time, DateTimeOffset now)
    {
        var age = now - time;
        if (age < TimeSpan.FromMinutes(1)) return T("vừa xong");
        if (age < TimeSpan.FromHours(1)) return T($"{(int)age.TotalMinutes} phút");
        var local = time.ToLocalTime();
        return local.Date == now.ToLocalTime().Date ? local.ToString("HH:mm") : local.ToString(T("dd/MM"), L.Culture);
    }
}
