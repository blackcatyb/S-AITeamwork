using System.IO;
using AITeam.Models;

namespace AITeam.Services;

/// <summary>Sau khi các phần đã xong: kiểm tra, ghép, rà soát và trả lỗi về đúng phần. Mỗi bước xong đều được ghi lại để làm tiếp được.</summary>
public sealed partial class TeamPipeline
{
    private static string RetryFinish => T("bấm nút làm tiếp ở khối tiến độ");

    private string Folder => _work.Base.Folder;

    /// <summary>Các file còn trong dự án mà lần chạy này đã tạo hoặc sửa.</summary>
    private List<string> ChangedFiles() => [.. _work.Record.Changes.Where(c => c.Kind != ChangeKind.Deleted).Select(c => c.Path)];

    /// <summary>Trả về lời báo nếu phải dừng vì lỗi ở bước rà soát hoặc sửa lỗi. Lỗi của bước ghép được ghi ngay ở bước đó.</summary>
    private async Task<string?> FinishAsync(CancellationToken cancel)
    {
        if (_run.Merge.State != StepState.Done && await MergeAsync(cancel) != StepState.Done) return null;
        while (true)
        {
            if (_run.Verdict is null && await ReviewAsync(cancel) is { } problem) return problem;
            if (!_run.Verdict!.Blocking().Any() || _run.FixRounds >= _work.Base.FixLimit) return null;
            var (finished, reason) = await FixRoundAsync(cancel);
            if (!finished) return reason;
        }
    }

    // ----- Ghép -----

    private async Task<StepState> MergeAsync(CancellationToken cancel)
    {
        var lead = _run.Find(TeamRun.LeadId)!;
        Update(lead.Id, p => new PartProgress { Id = lead.Id, State = StepState.Running, Continues = p.Continues, SessionId = p.SessionId, StartedBy = p.StartedBy });
        if (!_run.Merge.Continues) PartWorkspace.Delete(CopyFolder(lead)); // không để bản ghép dở của lần trước bị mở lại
        var state = await SettleContractAsync(lead, cancel) ?? await WorkAsync(lead, cancel, copy =>
        {
            var checks = TeamIntegrator.Check(copy.Folder, _run, ChangedFiles());
            foreach (var line in checks) _callbacks.PartDetail(lead.Id, T($"Ứng dụng kiểm tra: {line}"));
            return WriteAsync(lead, copy, AiTask.Merge, job => TeamPrompts.Merge(job, _run, checks, By), cancel);
        });
        Update(lead.Id, p => p with { State = state });
        return state;
    }

    /// <summary>
    /// Có phần báo quy ước chưa đủ thì nhờ trưởng nhóm xem lại trước khi ghép. Phải làm lại phần nào thì dừng để hỏi người dùng,
    /// vì làm lại tốn thêm hạn mức. Trả về null khi ghép được ngay.
    /// </summary>
    private async Task<StepState?> SettleContractAsync(TeamPart lead, CancellationToken cancel)
    {
        if (_run.ContractSettled || !_run.Parts.Any(p => p.State == StepState.Done && p.Result?.ContractProblems.Count > 0)) return null;
        _callbacks.PartCurrent(StepKind.Merge, lead.Id, T("Đang xem lại quy ước chung"));
        AiAnswer answer;
        while (true)
        {
            try
            {
                answer = await Caller(lead, Folder, StepKind.Merge, cancel).TalkAsync(StepKind.Merge, AiTask.TeamPlan,
                    _ => TeamPrompts.Contract(_work.Base.Job with { Attachments = [] }, _run), []);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { return StepState.Stopped; }
            if (answer.Problem is null) break;
            var failed = Fail(lead, Explain(lead, answer));
            if (!UseBackup(lead.Id, cancel)) return failed;
        }

        var proposal = TeamPlanner.ReadProposal(answer.Text, Folder, _run.Plan, id => _workers.Values.FirstOrDefault(w => w.Tool.Id == id)?.Tool, out var problem);
        if (problem is not null) _callbacks.PartDetail(lead.Id, T($"Quy ước mới không dùng được nên giữ quy ước cũ. {problem}"));
        if (proposal is { Redo.Count: > 0 })
        {
            Change(run => run with { Proposal = proposal });
            return StepState.Deciding;
        }
        Change(run => run with { ContractSettled = true, Plan = proposal is null ? run.Plan : run.Plan with { Contract = proposal.Contract } });
        return null;
    }

    // ----- Rà soát -----

    private async Task<string?> ReviewAsync(CancellationToken cancel)
    {
        var round = _run.FixRounds;
        ClearQuota(TeamRun.ReviewId);
        _callbacks.Step(StepKind.Review, round, StepState.Running, null);
        List<string> files = ChangedFiles(), checks = TeamIntegrator.Check(Folder, _run, ChangedFiles());
        Change(run => run with { Checks = checks });

        // Viết lại bảng phân công theo dạng kế hoạch, để dùng chung câu lệnh rà soát với chế độ Đầy đủ.
        var plan = new Plan
        {
            Summary = _run.Plan.Summary,
            Entry = _run.Plan.Entry,
            CodeTasks = [.. _run.Plan.Parts.Where(p => p.Role != TaskRole.Image).SelectMany(p => p.Tasks)],
            Images = [.. _run.Plan.Contract.Assets.Where(a => _run.Plan.Find(a.Provider)?.Role == TaskRole.Image)
                .Select(a => new PlannedImage(a.Path, a.Width, a.Height, a.Transparent, a.Detail ?? ""))],
            Acceptance = [.. _run.Plan.Parts.SelectMany(p => p.Acceptance)]
        };
        var job = _work.Base.Job with { Plan = plan, SkipImages = false, ImagesDone = [.. _run.Parts.SelectMany(p => p.ImagesDone)] };
        var prompt = PromptTemplates.Review(job, files, checks.Concat(FileCheck.Describe(Folder, files, plan)), FileCheck.Contents(Folder, files), TeamPrompts.ReviewPart(_run));

        Review? review;
        while (true)
        {
            var worker = _workers[TeamRun.ReviewId];
            (review, var answer) = await Reviewer.AskAsync(new AiCaller(_work.Base, _callbacks, RetryFinish, cancel), worker, Folder, prompt, RetryFinish, _callbacks, team: true);
            if (review is not null) break;
            if (answer.Result.Detail is { } detail) _callbacks.Detail(StepKind.Review, T($"Lời báo của công cụ: {detail}"));
            var problem = Explain(TeamRun.ReviewId, worker, answer);
            if (UseBackup(TeamRun.ReviewId, cancel)) continue;
            _callbacks.Step(StepKind.Review, round, StepState.Failed, null);
            return problem;
        }
        _callbacks.Step(StepKind.Review, round, StepState.Done, null);
        var routed = new Review([.. review.Issues.Select(i => i with { Part = Owner(i) })]);
        Change(run => run with { Verdict = routed });
        _callbacks.Reviewed(new Review([.. routed.Issues.Select(i => i with { Part = i.Part == TeamRun.LeadId ? T("trưởng nhóm") : _run.Plan.Find(i.Part!)!.Title })]));
        return null;
    }

    /// <summary>Phần chưa làm xong thì không sửa được, nên giao lỗi cho trưởng nhóm.</summary>
    private string Owner(ReviewIssue issue)
    {
        var id = TeamReviewRouter.Owner(_run.Plan, Folder, issue);
        return id != TeamRun.LeadId && _run.Part(id).State != StepState.Done ? TeamRun.LeadId : id;
    }

    // ----- Sửa lỗi -----

    /// <summary>
    /// Một vòng sửa: các phần sửa cùng lúc, rồi trưởng nhóm sửa chỗ nối sau cùng để thấy bản mới nhất.
    /// Chưa xong vòng thì trả về lý do, hoặc null khi đang chờ người dùng chọn file.
    /// </summary>
    private async Task<(bool Finished, string? Problem)> FixRoundAsync(CancellationToken cancel)
    {
        var round = _run.FixRounds + 1;
        var groups = _run.Verdict!.Blocking().GroupBy(i => i.Part!).Where(g => !_run.Fixed.Contains(g.Key)).ToList();
        var problems = await Task.WhenAll(groups.Where(g => g.Key != TeamRun.LeadId).Select(g => Task.Run(() => FixAsync(g.Key, [.. g], round, cancel), CancellationToken.None)));
        var problem = string.Join("\n", problems.OfType<string>().Distinct());
        if (problem.Length > 0) return (false, problem);
        if (_run.IsDeciding) return (false, null);

        if (groups.Find(g => g.Key == TeamRun.LeadId) is { } joint)
        {
            if (await FixAsync(joint.Key, [.. joint], round, cancel) is { } failed) return (false, failed);
            if (_run.IsDeciding) return (false, null);
        }
        Change(run => run with { FixRounds = round, Verdict = null, Fixed = [] });
        return (true, null);
    }

    /// <summary>Một phần sửa các lỗi của nó. Trả về null khi xong, kể cả khi còn chờ người dùng chọn file.</summary>
    private async Task<string?> FixAsync(string id, List<ReviewIssue> issues, int round, CancellationToken cancel)
    {
        var part = _run.Find(id)!;
        _callbacks.TeamFix(id, round, StepState.Running);
        string? problem;
        try
        {
            PartWorkspace copy;
            string summary;
            while (true)
            {
                copy = Copy(part, StepKind.Fix, cancel);
                (problem, summary) = part.Role == TaskRole.Image ? await RepaintAsync(part, copy, issues, cancel) : await RepairAsync(part, copy, issues, cancel);
                if (problem is null || !UseBackup(id, cancel)) break;
                part = _run.Find(id)!;
                _callbacks.TeamFix(id, round, StepState.Running); // hiện tên AI mới
            }
            if (problem is null)
            {
                var (state, files) = Deliver(part, copy);
                Update(id, p => p with { State = state });
                if (state == StepState.Done) PartWorkspace.Delete(copy.Folder);
                Change(run => run with { Fixed = [.. run.Fixed, id], Fixes = [.. run.Fixes, new FixNote(id, round, summary, files, part.Choice.ToolId)] });
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            Update(id, p => p with { Continues = true });
            _callbacks.TeamFix(id, round, StepState.Stopped);
            throw;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ToolException) { problem = T($"Không chép được file: {e.Message}"); }

        if (problem is not null)
        {
            Update(id, p => p with { Continues = true }); // sửa dở thì lần sau sửa tiếp trong chính bản sao này
            _callbacks.PartDetail(id, problem);
        }
        _callbacks.TeamFix(id, round, problem is null ? StepState.Done : StepState.Failed);
        return problem is null ? null : $"{part.Title}: {problem}";
    }

    private async Task<(string? Problem, string Summary)> RepairAsync(TeamPart part, PartWorkspace copy, List<ReviewIssue> issues, CancellationToken cancel)
    {
        // Tiếp tục phiên cũ của phần này để AI còn nhớ việc đã làm. Phiên không còn thì gửi lại cả phần việc.
        var session = _run.Part(part.Id).SessionId;
        var caller = Caller(part, copy.Folder, StepKind.Fix, cancel, session, remember: true);
        var job = JobFor(_workers[part.Id]);
        var answer = await caller.TalkAsync(StepKind.Fix, part.Role == TaskRole.Lead ? AiTask.Merge : AiTask.Part,
            fresh => TeamPrompts.Fix(job, _run, part, issues, isNewSession: fresh is not null) + TeamPrompts.Started(StartedFiles(part, copy)), []);
        Update(part.Id, p => p with { SessionId = answer.SessionId ?? p.SessionId });
        if (answer.Problem is not null) return (Explain(part, answer), "");

        if (part.Role == TaskRole.Lead)
            Update(part.Id, p => p with { Edits = [.. AiJson.ReadEdits(answer.Text, copy.Folder).UnionBy(p.Edits, e => e.File, StringComparer.OrdinalIgnoreCase)] });
        // AI thấy lỗi nêu không đúng thì nói rõ lý do ở đây. Lần rà soát sau sẽ quyết định.
        return (null, AiJson.ReadPart(answer.Text, out _)?.Summary ?? "");
    }

    private async Task<(string? Problem, string Summary)> RepaintAsync(TeamPart part, PartWorkspace copy, List<ReviewIssue> issues, CancellationToken cancel)
    {
        var caller = Caller(part, copy.Folder, StepKind.Fix, cancel);
        var done = new List<string>();
        foreach (var group in issues.SelectMany(i => TeamReviewRouter.Images(_run.Plan, Folder, part.Id, i).Select(a => (Asset: a, Issue: i))).GroupBy(x => x.Asset))
        {
            var note = T("Ảnh lần trước cần sửa: ") + string.Join(". ", group.Select(x => $"{x.Issue.Problem} {x.Issue.Suggestion}".Trim()));
            var (missing, failed) = await PaintOneAsync(caller, StepKind.Fix, part, group.Key, copy, note);
            if (failed is not null) return (Explain(part, failed), "");
            if (missing is null) done.Add(group.Key.Path); // không vẽ được thì giữ ảnh cũ, lần rà soát sau sẽ nêu lại
        }
        return (null, done.Count == 0 ? T("Chưa vẽ lại được ảnh, giữ ảnh cũ") : T($"Vẽ lại {string.Join(", ", done)}"));
    }
}
