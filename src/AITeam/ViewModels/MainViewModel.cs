using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Input;
using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;

namespace AITeam.ViewModels;

/// <summary>Màn hình chính: dự án, cuộc trò chuyện đang mở, các thẻ tài khoản và lựa chọn AI.</summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly AppPaths _paths;
    private readonly ProjectStore _store;
    private readonly IDialogs _dialogs;
    private readonly List<Project> _allProjects;
    private ConversationViewModel? _current;

    public MainViewModel(AppPaths paths, AppSettings settings, ProjectStore store, ModelCatalog catalog,
        IReadOnlyList<IAiTool> tools, LoginService login, QuotaService quota, IDialogs dialogs, bool isMock,
        Action<IReadOnlyList<string>>? recycle = null, IUpdateSource? updates = null)
    {
        _paths = paths;
        _store = store;
        _dialogs = dialogs;
        Settings = settings;
        IsMock = isMock;
        Runs = new RunController(this, paths, store, catalog, dialogs, recycle ?? RecycleBin.Send);

        Tools = [.. tools.Select(t => new ToolCardViewModel(t, login, quota, catalog, dialogs) { Duty = Duty(t.Id), IsRunBusy = () => Runs.IsBusy })];
        Roles = [.. Enum.GetValues<TaskRole>().Select(r => new RoleChoiceViewModel(r, Tools, catalog, ChangeChoice))];
        foreach (var card in Tools) card.Changed += () =>
        {
            foreach (var role in Roles) role.Rebuild();
            Current?.Team?.Refresh();
        };

        _allProjects = store.LoadProjects();
        Projects = [.. _allProjects.Where(p => !p.Removed).Select(p => new ProjectViewModel(p, this))];

        Update = new AppUpdateViewModel(paths, settings, updates ?? new MockUpdates(), dialogs, () => Runs.IsBusy || Tools.Any(t => t.IsInstalling));

        Projects.CollectionChanged += (_, _) => RaisePage();

        NewProjectCommand = new RelayCommand(NewProjectAsync);
        GuideCommand = new RelayCommand(OpenGuide);
        OpenFolderCommand = new RelayCommand(async () =>
        {
            if (_dialogs.PickFolder(T("Mở thư mục có sẵn")) is { } folder) await OpenFolderAsync(folder);
        });
        SendCommand = new RelayCommand(SendAsync, () => Current is { Project.IsMissing: false } && Current.Draft.Trim().Length > 0);
        StopCommand = new RelayCommand(Runs.Stop, () => Current is { IsRunning: true });
        UndoCommand = new RelayCommand(() => Runs.UndoAsync(Current!), () => Current is not null && Runs.CanUndo(Current));
        OpenProductCommand = new RelayCommand(() => Runs.OpenFile(Current!.Project.Folder, Product!), () => Product is not null && Current is { IsRunning: false });
        AttachCommand = new RelayCommand(() => Runs.AttachAsync(Current!, _dialogs.PickFiles(T("Chọn file đính kèm"))), () => Current is not null);
        SettingsCommand = new RelayCommand(OpenSettingsAsync);
        RefreshToolsCommand = new RelayCommand(() => RefreshToolsAsync(checkUpdate: true));
        OpenCurrentFolderCommand = new RelayCommand(() => OpenProjectFolder(Current!.Project), () => Current is { Project.IsMissing: false });
        ToggleFilePanelCommand = new RelayCommand(() => IsFilePanelVisible = !IsFilePanelVisible);
    }

    /// <summary>Yêu cầu giao diện đặt con trỏ vào ô nhập.</summary>
    public event Action? FocusInput;

    public AppSettings Settings { get; }
    public RunController Runs { get; }
    public AppUpdateViewModel Update { get; }
    public string SendHint => Current is not { IsRunning: true } ? T("Gửi yêu cầu (Enter)")
        : Settings.FollowUp == FollowUp.Steer && Runs.CanSteer(Current) ? T("Dừng việc đang làm và đổi hướng theo tin nhắn này (Enter)")
        : T("AI đang làm. Tin nhắn này sẽ chờ tới lượt (Enter)");
    public string UndoHint => Current is null ? "" : Runs.UndoHint(Current);
    private string? Product => Current is null ? null : Runs.Product(Current);
    public bool IsMock { get; }
    public string WindowTitle => IsMock ? T("S-AITeamwork (Giả lập)") : "S-AITeamwork";
    public ObservableCollection<ProjectViewModel> Projects { get; }
    public IReadOnlyList<ToolCardViewModel> Tools { get; }
    public IReadOnlyList<RoleChoiceViewModel> Roles { get; }

    public RelayCommand NewProjectCommand { get; }
    public RelayCommand GuideCommand { get; }
    public RelayCommand OpenFolderCommand { get; }
    public RelayCommand SendCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand UndoCommand { get; }
    public RelayCommand OpenProductCommand { get; }
    public RelayCommand AttachCommand { get; }
    public RelayCommand SettingsCommand { get; }
    public RelayCommand RefreshToolsCommand { get; }
    public RelayCommand OpenCurrentFolderCommand { get; }
    public RelayCommand ToggleFilePanelCommand { get; }

    public ConversationViewModel? Current { get => _current; private set { if (Set(ref _current, value)) { RaisePage(); RaiseRunState(); } } }
    public bool HasConversation => Current is not null;

    // Khung giữa là một trong ba: cuộc trò chuyện, trang kết nối khi chưa có dự án nào, hoặc lời mời chọn nơi làm việc.
    public bool ShowConnect => !HasConversation && Projects.Count == 0;
    public bool ShowPickPlace => !HasConversation && Projects.Count > 0;
    public bool ShowFilePanel => HasConversation && IsFilePanelVisible;

    private void RaisePage()
    {
        Raise(nameof(HasConversation));
        Raise(nameof(ShowConnect));
        Raise(nameof(ShowPickPlace));
        Raise(nameof(ShowFilePanel));
    }

    /// <summary>Việc mà ứng dụng chọn sẵn cho công cụ này.</summary>
    private static string Duty(string toolId)
    {
        var choices = new RoleChoices();
        return choices.Code.ToolId == toolId ? T("Viết code và sửa lỗi")
            : choices.Image.ToolId == toolId ? T("Tạo hình ảnh")
            : T("Rà soát sản phẩm");
    }

    public bool IsFilePanelVisible
    {
        get => Settings.FilePanelVisible;
        set { Settings.FilePanelVisible = value; Raise(); Raise(nameof(ShowFilePanel)); SaveSettings(); }
    }

    /// <summary>Đọc lịch sử và kiểm tra CLI sau khi cửa sổ đã hiện.</summary>
    public async Task StartAsync()
    {
        var checking = RefreshToolsAsync();
        _ = Task.Run(CleanTemp);
        foreach (var project in Projects.Where(p => p.IsExpanded).ToList()) await LoadAsync(project);
        if (Current is null
            && Projects.SelectMany(p => p.Conversations).MaxBy(c => c.Model.UpdatedAt) is { } latest) Select(latest);
        await checking;
        await Update.TickAsync();
    }

    /// <summary>Dọn file tạm mà các CLI để lại từ lần mở trước. Không xóa được thì để lần sau.</summary>
    private void CleanTemp()
    {
        foreach (var folder in new[] { _paths.Temp, _paths.ImageWork })
        {
            try { if (Directory.Exists(folder) && !Runs.IsBusy) Directory.Delete(folder, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    public Task RefreshToolsAsync(bool checkUpdate = false) => Task.WhenAll(Tools.Select(t => t.RefreshAsync(checkUpdate)));

    // ----- Dự án -----

    private async Task NewProjectAsync()
    {
        if (_dialogs.NewProject(Settings) is not { } created) return;
        SaveSettings();
        await AddProjectAsync(created.Folder, created.Name);
    }

    /// <summary>Lần mở đầu sau khi cập nhật thì hiện tóm tắt thay đổi. Gọi khi cửa sổ đã hiện; những lần sau không làm gì.</summary>
    public void ShowWhatsNew()
    {
        var (previous, current) = (Settings.LastVersion, AboutInfo.Version);
        if (previous == current) return;
        Settings.LastVersion = current;
        SaveSettings();
        if (previous is null && !Settings.PrivacyNoticeShown && _allProjects.Count == 0) return; // người mới, không phải vừa nâng cấp
        if (VersionHistory.Summary(VersionHistory.Load(L.IsEnglish), previous, current) is { } text)
            _dialogs.ShowText(T($"Có gì mới trong S-AITeamwork {current}"), text);
    }

    /// <summary>Mở trang hướng dẫn trên GitHub, theo ngôn ngữ đang dùng.</summary>
    private void OpenGuide()
    {
        var page = AboutInfo.Guide(L.IsEnglish);
        try { _dialogs.OpenWebPage(page); }
        catch (System.ComponentModel.Win32Exception) { _dialogs.Ask(T("Hướng dẫn sử dụng"), T($"Không mở được trình duyệt. Bạn tự mở trang này: {page}"), T("Đã hiểu")); }
    }

    /// <summary>Mở chính thư mục được chọn, không tạo thêm thư mục con.</summary>
    public async Task OpenFolderAsync(string folder)
    {
        if (!Directory.Exists(folder)) return;
        var problem = await Task.Run(() => ProjectFolder.CheckFolder(folder)
            ?? (ProjectFolder.IsInside(folder, _paths.Root) ? T("Đây là nơi ứng dụng lưu dữ liệu riêng. Hãy chọn thư mục khác.") : null)
            ?? (ProjectFolder.CanWrite(folder) ? null : T("Không có quyền ghi vào thư mục này. Hãy chọn thư mục khác.")));
        if (problem is not null)
        {
            _dialogs.Ask(T("Không mở được thư mục"), problem, T("Đã hiểu"));
            return;
        }
        await AddProjectAsync(folder, Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)));
    }

    private async Task AddProjectAsync(string folder, string name)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var view = Projects.FirstOrDefault(p => ProjectFolder.Same(p.Folder, folder));
        if (view is null)
        {
            // Dự án từng bỏ khỏi danh sách thì mở lại cùng lịch sử cũ.
            var project = _allProjects.FirstOrDefault(p => ProjectFolder.Same(p.Folder, folder));
            if (project is null) _allProjects.Add(project = new Project { Folder = folder, Name = name });
            project.Removed = false;
            view = new ProjectViewModel(project, this);
            Projects.Insert(0, view);
        }
        else view.CheckFolder();

        view.IsExpanded = true;
        SaveProjects();
        await LoadAsync(view);
        if (view.Conversations.FirstOrDefault() is { } latest) Select(latest);
        else await NewConversationAsync(view);

        if (!Settings.PrivacyNoticeShown)
        {
            _dialogs.Ask(T("Trước khi bắt đầu"),
                T("Các AI bạn chọn sẽ đọc nội dung file trong thư mục dự án và gửi về máy chủ của hãng để xử lý. ")
                + T("Đừng để mật khẩu hay khóa riêng trong thư mục này.\n\nS-AITeamwork không gửi dữ liệu nào khác đi đâu."), T("Đã hiểu"));
            Settings.PrivacyNoticeShown = true;
            SaveSettings();
        }
        FocusInput?.Invoke();
    }

    public async Task ToggleProjectAsync(ProjectViewModel project)
    {
        project.IsExpanded = !project.IsExpanded;
        SaveProjects();
        if (project.IsExpanded)
        {
            project.CheckFolder();
            await LoadAsync(project);
        }
    }

    public void RelocateProject(ProjectViewModel project)
    {
        if (IsRunningIn(project)) return;
        if (_dialogs.PickFolder(T($"Chọn lại thư mục của \"{project.Name}\"")) is not { } folder) return;
        var problem = ProjectFolder.CheckFolder(folder);
        if (problem is null && _allProjects.Any(p => p != project.Model && ProjectFolder.Same(p.Folder, folder)))
            problem = T("Thư mục này đã thuộc về một dự án khác.");
        if (problem is not null)
        {
            _dialogs.Ask(T("Không dùng được thư mục"), problem, T("Đã hiểu"));
            return;
        }
        project.ChangeFolder(Path.TrimEndingDirectorySeparator(folder));
        SaveProjects();
        Raise(nameof(Current));
    }

    private bool IsRunningIn(ProjectViewModel project)
    {
        if (!Runs.IsBusy || Runs.Running is { } running && running.Project != project) return false;
        _dialogs.Ask(T("Đang có việc chạy"), T("Hãy chờ xong hoặc bấm Dừng trước."), T("Đã hiểu"));
        return true;
    }

    public void RemoveProject(ProjectViewModel project)
    {
        if (IsRunningIn(project)) return;
        var answer = _dialogs.Ask(T("Bỏ dự án khỏi danh sách"),
            T($"Bỏ \"{project.Name}\" khỏi danh sách? File trong {project.Folder} không bị xóa. Mở lại thư mục này là thấy lại các cuộc trò chuyện."),
            T("Bỏ khỏi danh sách"), T("Hủy"));
        if (answer != 0) return;
        SaveDrafts();
        project.Model.Removed = true;
        Projects.Remove(project);
        Runs.DropWaits(project);
        Runs.UpdateQueue();
        SaveProjects();
        if (Current?.Project == project) Select(null);
    }

    /// <summary>Đổi quyền của AI trong một dự án. Tăng quyền thì phải nói rõ hậu quả và hỏi trước.</summary>
    public void ChooseAccess(ProjectViewModel project, ProjectAccess access)
    {
        if (project.Access == access) return;
        if (access > project.Access)
        {
            var test = access == ProjectAccess.Test;
            var message = T($"AI sẽ được tạo, sửa, xóa file và chạy lệnh trong thư mục:\n{project.Folder}\n\n")
                + string.Join("\n", Tools.Select(t => "• " + t.Tool.AccessNote))
                + (test ? T("\n\nAI còn được mở sản phẩm, rồi bấm chuột và gõ phím trong cửa sổ của nó. Lúc đó con trỏ chuột của bạn sẽ tự di chuyển. Bấm Dừng để ngắt bất cứ lúc nào.") : "")
                + T("\n\nBước lập kế hoạch và rà soát vẫn chỉ đọc. Ứng dụng vẫn sao lưu trước mỗi lần chạy, nhưng không hoàn tác được những gì lệnh làm bên ngoài thư mục này.");
            if (_dialogs.Ask(test ? T("Cho AI mở và thử sản phẩm") : T("Toàn quyền trong thư mục dự án"), message, T("Cho phép"), T("Hủy")) != 0) return;
        }
        project.Access = access;
        SaveProjects();
    }

    public void OpenProjectFolder(ProjectViewModel project)
    {
        if (Directory.Exists(project.Folder)) _dialogs.OpenFolder(project.Folder);
        else project.CheckFolder();
    }

    private Task LoadAsync(ProjectViewModel project) => project.Loading ??= LoadConversationsAsync(project);

    private async Task LoadConversationsAsync(ProjectViewModel project)
    {
        var id = project.Model.Id;
        var conversations = Task.Run(() => _store.LoadConversations(id));
        project.Runs = await Runs.LoadRunsAsync(project.Model);
        foreach (var conversation in await conversations)
        {
            var view = new ConversationViewModel(conversation, project, this);
            project.Conversations.Add(view);
            Runs.Restore(view);
        }
        Runs.UpdateQueue();
    }

    // ----- Cuộc trò chuyện -----

    public async Task NewConversationAsync(ProjectViewModel project)
    {
        await LoadAsync(project);
        project.IsExpanded = true;

        // Đã có sẵn một cuộc trống thì dùng lại, tránh tạo nhiều cuộc rỗng.
        var empty = project.Conversations.FirstOrDefault(c =>
            c.Messages.Count == 0 && c.Draft.Length == 0 && !c.HasQueued && Conversation.IsDefaultTitle(c.Title));
        if (empty is null)
        {
            var model = new Conversation { ProjectId = project.Model.Id, Choices = Settings.LastChoices.Copy(), Mode = Settings.LastMode };
            empty = new ConversationViewModel(model, project, this);
            project.Conversations.Insert(0, empty);
            _store.SaveConversation(model);
        }
        Select(empty);
        FocusInput?.Invoke();
    }

    public void Select(ConversationViewModel? conversation)
    {
        if (Current == conversation) return;
        SaveDrafts();
        if (Current is not null)
        {
            Current.IsSelected = false;
            Current.PropertyChanged -= CurrentChanged;
        }
        Current = conversation;
        if (conversation is null) return;
        conversation.IsSelected = true;
        conversation.PropertyChanged += CurrentChanged;
        conversation.Project.CheckFolder();
        foreach (var role in Roles)
        {
            role.IsOpen = false;
            role.Load(conversation.Model.Choices.Get(role.Role));
        }
        ShowLeadRole();
        conversation.Team?.Refresh();
    }

    private void ShowLeadRole() => Roles.Single(r => r.Role == TaskRole.Lead).IsVisible = Current is { IsTeam: true };

    private void CurrentChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Nút Gửi phải sáng ngay, kể cả khi dán bằng chuột chứ không gõ phím.
        if (e.PropertyName == nameof(ConversationViewModel.Draft)) CommandManager.InvalidateRequerySuggested();
        if (e.PropertyName != nameof(ConversationViewModel.Mode)) return;
        ShowLeadRole();
        Settings.LastMode = Current!.Mode;
        SaveSettings();
        SaveDrafts();
    }

    public void RenameConversation(ConversationViewModel conversation)
    {
        var name = _dialogs.AskText(T("Đổi tên cuộc trò chuyện"), T("Tên mới"), conversation.Title)?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        conversation.Title = name;
        _store.SaveConversation(conversation.Model);
    }

    public void DeleteConversation(ConversationViewModel conversation)
    {
        if (conversation.IsRunning && IsRunningIn(conversation.Project)) return;
        var answer = _dialogs.Ask(T("Xóa cuộc trò chuyện"),
            T($"Xóa \"{conversation.Title}\"? Tin nhắn trong cuộc này sẽ mất. File trong thư mục dự án không bị xóa."), T("Xóa"), T("Hủy"));
        if (answer != 0) return;
        conversation.IsDirty = false; // không lưu lại file vừa xóa
        if (Current == conversation) Select(null);
        conversation.Project.Conversations.Remove(conversation);
        Runs.UpdateQueue();
        Runs.ForgetCopies(conversation);
        _store.DeleteConversation(conversation.Model);
    }

    /// <summary>Đổi công cụ, mô hình hoặc mức: chỉ ảnh hưởng cuộc đang mở và các cuộc tạo sau này.</summary>
    private void ChangeChoice(TaskRole role, ToolChoice choice)
    {
        Settings.LastChoices.Set(role, choice);
        SaveSettings();
        if (Current is null) return;
        Current.Model.Choices.Set(role, choice);
        _store.SaveConversation(Current.Model);
    }

    public Task SendAsync() => Current is null ? Task.CompletedTask : Runs.SendAsync(Current);

    public void MoveToTop(ConversationViewModel conversation)
    {
        var list = conversation.Project.Conversations;
        var index = list.IndexOf(conversation);
        if (index > 0) list.Move(index, 0);
    }

    public void RequestFocus() => FocusInput?.Invoke();

    /// <summary>Báo các nút và lời nhắc phụ thuộc vào lần chạy có thể đã đổi.</summary>
    public void RaiseRunState()
    {
        Raise(nameof(UndoHint));
        Raise(nameof(SendHint));
        CommandManager.InvalidateRequerySuggested(); // nút Dừng, Hoàn tác phụ thuộc cuộc đang mở
    }

    // ----- Cài đặt và lưu trữ -----

    public BackupListViewModel CreateBackupList() => new(_allProjects, ReadRunsAsync, Runs, _dialogs);

    /// <summary>Dự án đang mở thì phải dùng đúng sổ trong bộ nhớ, để nút Hoàn tác đổi theo ngay.</summary>
    private async Task<List<RunRecord>> ReadRunsAsync(Project project)
    {
        if (Projects.FirstOrDefault(p => p.Model == project) is not { Loading: { } loading } view) return await Runs.LoadRunsAsync(project);
        await loading;
        return view.Runs;
    }

    private async Task OpenSettingsAsync()
    {
        _dialogs.ShowSettings(CreateBackupList(), Update);
        Update.Refresh();
        Runs.RefreshWaits();
        RaiseRunState();
        await RefreshToolsAsync();
    }

    public void SaveSettings() => JsonStore.Save(_paths.Settings, Settings);

    public void SaveProjects() => _store.SaveProjects(_allProjects);

    /// <summary>Lưu những cuộc có thay đổi. Được gọi định kỳ, khi chuyển cuộc và khi tắt ứng dụng.</summary>
    public void SaveDrafts()
    {
        foreach (var conversation in Projects.SelectMany(p => p.Conversations).Where(c => c.IsDirty))
        {
            _store.SaveConversation(conversation.Model);
            conversation.IsDirty = false;
        }
    }

    public void RefreshAges()
    {
        foreach (var conversation in Projects.SelectMany(p => p.Conversations)) conversation.RefreshAge();
    }

    /// <summary>Hỏi lại nếu đang có việc chạy.</summary>
    public bool CanClose() => CanStopInstalls() && CanStopRun();

    private bool CanStopInstalls() => Tools.FirstOrDefault(t => t.IsInstalling) is not { } card || _dialogs.Ask(T($"Đang cài {card.Name}"),
        T("Tắt ứng dụng bây giờ sẽ dừng việc cài. Lần sau bạn có thể phải cài lại công cụ này."), T("Tắt ứng dụng"), T("Hủy")) == 0;

    private bool CanStopRun() => !Runs.IsBusy || _dialogs.Ask(T("Đang có việc chạy"),
        T("Tắt ứng dụng sẽ dừng việc này. Các file đã ghi vẫn còn, và lần sau mở lại bạn vẫn hoàn tác được.")
        + (Runs.HasQueue ? T("\n\nYêu cầu trong hàng chờ được giữ lại, nhưng lần sau bạn phải bấm chạy.") : ""), T("Tắt ứng dụng"), T("Hủy")) == 0;

    public void Close()
    {
        Runs.Close();
        Update.Close();
        foreach (var card in Tools) card.CancelPending();
        SaveDrafts();
    }
}
