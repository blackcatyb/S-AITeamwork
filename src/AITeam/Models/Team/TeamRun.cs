using System.Text.Json.Serialization;

namespace AITeam.Models;

/// <summary>
/// Bảng phân công cùng AI phụ trách hai bước chung. Tin nhắn "Phân công công việc" giữ bản để duyệt,
/// khối tiến độ giữ bản đang chạy kèm trạng thái từng phần. Không sửa tại chỗ mà tạo bản mới bằng "with".
/// </summary>
public sealed record TeamRun
{
    /// <summary>Mã dành cho việc của trưởng nhóm: ghép sản phẩm và sửa chỗ hai phần không khớp.</summary>
    public const string LeadId = "*";

    /// <summary>Mã dành cho bước rà soát, dùng khi giao bước này cho AI khác.</summary>
    public const string ReviewId = "?";

    public TeamPlan Plan { get; init; } = new();

    /// <summary>AI lập bảng phân công và ghép sản phẩm.</summary>
    public ToolChoice Lead { get; init; } = new();
    public ToolChoice Review { get; init; } = new();

    /// <summary>AI dự phòng của trưởng nhóm và người rà soát. Của từng phần thì nằm trong TeamPart.</summary>
    public ToolChoice? LeadBackup { get; init; }
    public ToolChoice? ReviewBackup { get; init; }

    /// <summary>Trạng thái từng phần, đúng thứ tự trong bảng. Rỗng khi chưa bắt đầu làm.</summary>
    public IReadOnlyList<PartProgress> Parts { get; init; } = [];

    /// <summary>Người rà soát cũng viết code hoặc ghép trong lần chạy này.</summary>
    [JsonIgnore] public bool ReviewsOwnWork =>
        Review.ToolId == Lead.ToolId || Plan.Parts.Any(p => p.Role == TaskRole.Code && p.Choice.ToolId == Review.ToolId);

    /// <summary>Bước ghép, theo dõi giống như một phần việc.</summary>
    public PartProgress Merge { get; init; } = new() { Id = LeadId };

    /// <summary>Người dùng chọn ghép khi còn phần chưa xong.</summary>
    public bool IsPartial { get; init; }

    /// <summary>Quy ước mới trưởng nhóm đề nghị, đang chờ người dùng đồng ý.</summary>
    public ContractProposal? Proposal { get; init; }

    /// <summary>Đã xem xét các vấn đề về quy ước, không hỏi lại nữa. Vấn đề còn lại do trưởng nhóm xử lý khi ghép.</summary>
    public bool ContractSettled { get; init; }

    /// <summary>Kết quả rà soát mới nhất. Null khi chưa rà soát, hoặc vừa sửa xong nên phải rà soát lại.</summary>
    public Review? Verdict { get; init; }

    /// <summary>Những gì ứng dụng tự kiểm tra thấy ngay trước lần rà soát mới nhất.</summary>
    public IReadOnlyList<string> Checks { get; init; } = [];

    /// <summary>Số vòng sửa lỗi đã xong.</summary>
    public int FixRounds { get; init; }

    /// <summary>Mã những phần đã sửa xong trong vòng đang làm, để làm tiếp thì không sửa lại.</summary>
    public IReadOnlyList<string> Fixed { get; init; } = [];
    public IReadOnlyList<FixNote> Fixes { get; init; } = [];

    /// <summary>Những việc đang dừng vì AI hết hạn mức, để người dùng chọn chờ hoặc giao cho AI khác.</summary>
    public IReadOnlyList<QuotaStop> Quotas { get; init; } = [];

    /// <summary>Tìm phần theo mã, kể cả việc ghép và rà soát.</summary>
    public TeamPart? Find(string id) => id switch
    {
        LeadId => new TeamPart { Id = LeadId, Title = T("Ghép sản phẩm"), Role = TaskRole.Lead, Choice = Lead },
        ReviewId => new TeamPart { Id = ReviewId, Title = T("Rà soát"), Role = TaskRole.Review, Choice = Review },
        _ => Plan.Find(id)
    };

    /// <summary>Tên hiện ở bước sửa lỗi.</summary>
    public string FixTitle(string id) => id == LeadId ? T("chỗ nối giữa các phần") : Plan.Find(id)?.Title ?? id;

    /// <summary>Vị trí để đặt tên bản sao riêng. Bản sao của trưởng nhóm đứng cuối.</summary>
    public int IndexOf(string id) => id == LeadId ? Plan.Parts.Count : Plan.Parts.ToList().FindIndex(p => p.Id == id);

    public PartProgress Part(string id) => id == LeadId ? Merge : Parts.First(p => p.Id == id);
    [JsonIgnore] public int DoneCount => Parts.Count(p => p.State == StepState.Done);
    [JsonIgnore] public bool IsAllDone => Parts.Count > 0 && DoneCount == Parts.Count;

    /// <summary>Được phép ghép.</summary>
    [JsonIgnore] public bool IsReady => IsAllDone || IsPartial && DoneCount > 0;
    [JsonIgnore] public bool IsDeciding => Merge.State == StepState.Deciding || Parts.Any(p => p.State == StepState.Deciding);

    /// <summary>Còn việc ghép, rà soát hoặc sửa lỗi để làm ngay.</summary>
    [JsonIgnore] public bool CanFinish => IsReady && !IsDeciding && (Merge.State != StepState.Done || Verdict?.Blocking().Any() != false);
    [JsonIgnore] public bool CanContinue => Upcoming().Count > 0 || CanFinish;

    /// <summary>Có phần đã xong để ghép, nhưng chưa đủ. Phần đang chờ người dùng chọn file thì phải chọn trước.</summary>
    [JsonIgnore] public bool CanMergePartial => !IsAllDone && DoneCount > 0 && !IsDeciding && (!IsPartial || CanFinish);

    /// <summary>Đã ghép và rà soát xong, dù có thể còn lỗi chưa sửa được.</summary>
    [JsonIgnore] public bool IsFinished => IsReady && Merge.State == StepState.Done && Verdict is not null && !IsDeciding;

    /// <summary>Các phần sẽ chạy, tất cả cùng lúc, nếu bắt đầu từ trạng thái này.</summary>
    public List<TeamPart> Upcoming() => [.. Plan.Parts.Where(p => Part(p.Id).State is StepState.Waiting or StepState.Blocked)];

    public TeamRun With(string id, Func<PartProgress, PartProgress> change) => id == LeadId ? this with { Merge = change(Merge) }
        : this with { Parts = [.. Parts.Select(p => p.Id == id ? change(p) : p)] };

    /// <summary>Có phần thay đổi thì phải ghép và rà soát lại từ đầu.</summary>
    private TeamRun ResetFinish() => ClearQuota(LeadId).ClearQuota(ReviewId) with
    {
        Merge = new PartProgress { Id = LeadId }, Proposal = null, Verdict = null, Checks = [], FixRounds = 0, Fixed = [], Fixes = [],
        Parts = [.. Parts.Select(p => p is { State: StepState.Done, Continues: true } ? p with { Continues = false } : p)] // lần sửa lỗi dở không còn đúng
    };

    /// <summary>Mọi phần về trạng thái chờ, để bắt đầu làm.</summary>
    public TeamRun Begin() => ResetFinish() with { IsPartial = false, ContractSettled = false, Parts = [.. Plan.Parts.Select(p => new PartProgress { Id = p.Id })] };

    // ----- Hết hạn mức và đổi AI -----

    public TeamRun WithQuota(string id, string toolId, DateTimeOffset? resetsAt) => ClearQuota(id) with { Quotas = [.. ClearQuota(id).Quotas, new QuotaStop(id, toolId, resetsAt, DateTimeOffset.Now)] };

    /// <summary>Người dùng chọn chờ hoặc thôi chờ một AI. Null là mọi AI.</summary>
    public TeamRun Wait(string? toolId, bool on) => this with { Quotas = [.. Quotas.Select(q => toolId is null || q.ToolId == toolId ? q with { Wait = on } : q)] };

    /// <summary>Việc này sắp được làm lại nên không còn dừng vì hạn mức nữa.</summary>
    public TeamRun ClearQuota(string id) => Quotas.Any(q => q.Id == id) ? this with { Quotas = [.. Quotas.Where(q => q.Id != id)] } : this;

    /// <summary>
    /// Giao một việc cho AI khác, chưa làm lại gì. Phiên cũ thuộc về AI cũ nên bỏ đi.
    /// Phần đã xong thì ghi nhớ ai đã làm, để tóm tắt cuối không ghi nhầm công.
    /// </summary>
    public TeamRun Assign(string id, ToolChoice choice)
    {
        var old = Find(id)!.Choice.ToolId;
        var run = ClearQuota(id);
        if (id == ReviewId) return run with { Review = choice };
        run = id == LeadId ? run with { Lead = choice } : run with { Plan = run.Plan with { Parts = [.. run.Plan.Parts.Select(p => p.Id == id ? p with { Choice = choice } : p)] } };
        return run.With(id, p => p.State == StepState.Done ? p with { SessionId = null, DoneBy = p.DoneBy ?? old }
            : p with { SessionId = null, DoneBy = null, StartedBy = p.State is StepState.Failed or StepState.Stopped ? p.StartedBy ?? old : null });
    }

    public ToolChoice? Backup(string id) => id switch { LeadId => LeadBackup, ReviewId => ReviewBackup, _ => Plan.Find(id)?.Backup };

    public TeamRun WithBackup(string id, ToolChoice? choice) => id switch
    {
        LeadId => this with { LeadBackup = choice },
        ReviewId => this with { ReviewBackup = choice },
        _ => this with { Plan = Plan with { Parts = [.. Plan.Parts.Select(p => p.Id == id ? p with { Backup = choice } : p)] } }
    };

    /// <summary>Chuyển việc đang dở cho AI dự phòng. Mỗi AI dự phòng chỉ dùng một lần, để hai AI không đẩy việc qua lại.</summary>
    public TeamRun UseBackup(string id)
    {
        var run = WithBackup(id, null).Assign(id, Backup(id)!);
        if (id == ReviewId) return run;
        var (old, tool) = (Part(id), Find(id)!.Choice.ToolId);
        return run.With(id, p => p with { Continues = true, Problem = null, StartedBy = old.State == StepState.Done ? p.StartedBy : old.StartedBy ?? tool });
    }

    /// <summary>Công cụ đã thật sự làm phần này, có thể khác AI đang được giao sửa lỗi.</summary>
    public string DoneBy(string id) => Part(id).DoneBy ?? Find(id)!.Choice.ToolId;

    /// <summary>Hạn mức của một công cụ đã được đặt lại: chỉ làm lại những việc đã dừng vì nó.</summary>
    public TeamRun RetryQuota(string toolId)
    {
        var ids = Quotas.Where(q => q.ToolId == toolId).Select(q => q.Id).ToList();
        var run = Parts.Where(p => p.State == StepState.Failed && ids.Contains(p.Id)).Aggregate(this, (run, p) => run.Resume(p.Id));
        if (ids.Contains(LeadId)) run = run.Resume(LeadId);
        return ids.Aggregate(run, (r, id) => r.ClearQuota(id));
    }

    /// <summary>Làm tiếp một việc đang dừng dở: giữ file trong bản sao riêng và phiên của AI. Việc khác thì như làm lại.</summary>
    public TeamRun Resume(string id)
    {
        var old = Part(id);
        var isStuck = old.State is StepState.Failed or StepState.Stopped;
        if (id == LeadId && !isStuck) return this;
        var run = id == LeadId ? ClearQuota(id) with { Merge = new PartProgress { Id = id } } : Redo(id);
        return isStuck ? run.With(id, p => p with { Continues = true, SessionId = old.SessionId, StartedBy = old.StartedBy }) : run;
    }

    /// <summary>Làm lại một phần từ đầu, bỏ phần viết dở. Phần đang dở thì giữ các ảnh đã xong để không tạo lại.</summary>
    public TeamRun Redo(string id) => id == LeadId ? ResetFinish()
        : (ResetFinish().ClearQuota(id) with { IsPartial = false }).With(id, p => new PartProgress { Id = p.Id, Files = p.Files, ImagesDone = p.State == StepState.Done ? [] : p.ImagesDone });

    /// <summary>Làm tiếp mọi phần bị lỗi hoặc bị dừng. Các phần đã đủ thì làm tiếp từ bước ghép, rà soát hoặc sửa lỗi.</summary>
    public TeamRun Continue()
    {
        var run = Parts.Where(p => p.State is StepState.Failed or StepState.Stopped).Aggregate(this, (run, p) => run.Resume(p.Id));
        return run.Resume(LeadId);
    }

    /// <summary>Ghép các phần đã xong. Đã ghép dở thì làm tiếp từ chỗ dừng.</summary>
    public TeamRun MergePartial() => IsPartial ? Resume(LeadId) : ResetFinish() with { IsPartial = true };

    /// <summary>Người dùng trả lời đề nghị đổi quy ước. Đồng ý thì các phần bị ảnh hưởng làm lại theo quy ước mới.</summary>
    public TeamRun Settle(bool accept)
    {
        var run = this with { ContractSettled = true, Proposal = null, Merge = new PartProgress { Id = LeadId } };
        if (!accept || Proposal is not { } proposal) return run;
        run = run with
        {
            Plan = Plan with { Contract = proposal.Contract },
            Parts = [.. Parts.Select(p => p.Result is { } result ? p with { Result = result with { ContractProblems = [] } } : p)]
        };
        return proposal.Redo.Aggregate(run, (r, id) => r.Redo(id));
    }

    /// <summary>Ứng dụng bị tắt khi đang chạy: các phần chưa xong thành đã dừng.</summary>
    public TeamRun Interrupted() => this with
    {
        Parts = [.. Parts.Select(p => p.State == StepState.Running || p.State == StepState.Waiting && !IsPartial ? p with { State = StepState.Stopped } : p)],
        Merge = Merge.State == StepState.Running ? Merge with { State = StepState.Stopped } : Merge
    };
}

/// <summary>Quy ước mới do trưởng nhóm đề nghị khi quy ước cũ chưa đủ hoặc mâu thuẫn.</summary>
/// <param name="Redo">Mã các phần phải làm lại nếu đồng ý.</param>
public sealed record ContractProposal(Contract Contract, IReadOnlyList<string> Redo, string Reason);

/// <summary>Một file trưởng nhóm đã sửa và lý do.</summary>
public sealed record FileNote(string File, string Reason);

/// <summary>Một phần đã sửa lỗi rà soát trong một vòng.</summary>
/// <param name="ToolId">Công cụ đã sửa.</param>
public sealed record FixNote(string PartId, int Round, string Summary, IReadOnlyList<string> Files, string? ToolId = null);

/// <summary>Một việc dừng vì hết hạn mức. Id là mã phần, LeadId hoặc ReviewId, và rỗng ở chế độ Nhanh, Đầy đủ.</summary>
/// <param name="ResetsAt">Null khi hãng không báo giờ đặt lại.</param>
/// <param name="StoppedAt">Lúc phải dừng. Dữ liệu của bản cũ không có, nên không tự làm tiếp từ đó.</param>
/// <param name="Wait">Người dùng đã bấm chờ hoặc thôi chờ. Null thì theo Cài đặt.</param>
public sealed record QuotaStop(string Id, string ToolId, DateTimeOffset? ResetsAt, DateTimeOffset StoppedAt = default, bool? Wait = null);

/// <summary>Một phần đã làm tới đâu.</summary>
public sealed record PartProgress
{
    public string Id { get; init; } = "";
    public StepState State { get; init; }

    /// <summary>Tóm tắt AI trả về khi làm xong. Null nếu chưa có hoặc sai định dạng.</summary>
    public PartResult? Result { get; init; }

    /// <summary>Lý do phần này chưa xong, viết cho người dùng.</summary>
    public string? Problem { get; init; }

    /// <summary>Chỉ có ở bước ghép: trưởng nhóm đã sửa file nào và vì sao.</summary>
    public IReadOnlyList<FileNote> Edits { get; init; } = [];

    /// <summary>File đã chép vào dự án.</summary>
    public IReadOnlyList<string> Files { get; init; } = [];

    /// <summary>File người dùng đã sửa trong lúc chạy, đang chờ người dùng chọn giữ bản nào.</summary>
    public IReadOnlyList<FileChange> Conflicts { get; init; } = [];

    /// <summary>Thay đổi ngoài phạm vi, không được chép. Dành cho trưởng nhóm xem khi ghép.</summary>
    public IReadOnlyList<FileChange> OutOfScope { get; init; } = [];

    /// <summary>Ảnh đã tạo xong.</summary>
    public IReadOnlyList<string> ImagesDone { get; init; } = [];

    /// <summary>Lần chạy tới làm tiếp phần viết dở trong bản sao riêng, thay vì chép lại dự án rồi làm từ đầu.</summary>
    public bool Continues { get; init; }

    /// <summary>Công cụ đã làm dở phần này trước khi giao cho AI khác.</summary>
    public string? StartedBy { get; init; }

    /// <summary>Công cụ đã làm xong phần này, chỉ ghi khi phần sửa lỗi được giao cho AI khác.</summary>
    public string? DoneBy { get; init; }

    /// <summary>Phiên của AI làm phần này, để trả lỗi về đúng phiên cũ.</summary>
    public string? SessionId { get; init; }
}
