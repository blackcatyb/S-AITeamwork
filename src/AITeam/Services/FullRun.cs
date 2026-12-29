using System.IO;
using AITeam.Models;
using AITeam.Tools;

namespace AITeam.Services;

/// <summary>
/// Các bước của chế độ Đầy đủ: viết code và tạo ảnh song song, rà soát, sửa lỗi.
/// Mỗi phần làm xong được ghi vào RunJob, nên chạy lại chỉ làm những phần còn thiếu.
/// </summary>
/// <param name="before">Trạng thái thư mục trước khi ghi, để biết file nào đã đổi.</param>
/// <param name="imageWork">Nơi AI tạo ảnh được ghi. Nằm ngoài dự án, nên AI tạo ảnh không đụng được file của người dùng.</param>
internal sealed class FullRun(RunSetup setup, RunCallbacks callbacks, FolderState before, string imageWork, CancellationToken cancel)
{
    private static string Retry => T("bấm Chạy lại ở khối tiến độ");

    private readonly AiCaller _caller = new(setup, callbacks, Retry, cancel);
    private readonly Lock _lock = new();
    private readonly Dictionary<string, byte[]> _images = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _imageProblems = [];
    private RunJob _job = setup.Job;

    /// <summary>Trả về kế hoạch đã kiểm tra. Sai định dạng thì cho AI làm lại một lần.</summary>
    public static async Task<(Plan?, AiAnswer)> PlanAsync(RunSetup setup, RunCallbacks callbacks, CancellationToken cancel)
    {
        var caller = new AiCaller(setup, callbacks, Retry, cancel);
        var answer = await caller.TalkAsync(StepKind.Plan, AiTask.Plan, summary => PromptTemplates.Plan(setup.Job, summary), setup.Job.Attachments);
        if (answer.Problem is not null) return (null, answer);
        if (AiJson.ReadPlan(answer.Text, setup.Folder, out var problem) is { } plan) return (plan, answer);

        callbacks.Detail(StepKind.Plan, T("Kế hoạch sai định dạng, yêu cầu làm lại một lần."));
        // Phiên có thể vừa mất, khi đó lời nhắc phải kèm cả yêu cầu.
        answer = await caller.TalkAsync(StepKind.Plan, AiTask.Plan,
            summary => (answer.SessionId is null ? PromptTemplates.Plan(setup.Job, summary) + "\n\n" : "") + PromptTemplates.Reformat(problem), []);
        if (answer.Problem is not null) return (null, answer);
        return AiJson.ReadPlan(answer.Text, setup.Folder, out problem) is { } second ? (second, answer)
            : (null, answer.BadFormat(setup.Code, T("kế hoạch"), problem, Retry));
    }

    public async Task<RunOutcome> WorkAsync()
    {
        // Ảnh người dùng đã xóa thì coi như chưa có.
        Update(j => j with { ImagesDone = [.. j.ImagesDone.Where(f => ImageFiles.Exists(setup.Folder, f))] });
        var code = _job.NeedsCode() ? CodeAsync() : Task.FromResult<AiAnswer?>(null);
        var images = setup.Image is not null && _job.MissingImages() is { Count: > 0 } missing ? ImagesAsync(missing) : Task.FromResult<AiAnswer?>(null);
        await Task.WhenAll(code, images); // một bên lỗi thì bên kia vẫn làm nốt, để giữ được kết quả
        KeepImages();
        if (Join(await code, await images) is { } failed) return failed;

        while (setup.Review is not null)
        {
            if (_job.Review is null && await ReviewAsync() is { } reviewProblem) return Join(reviewProblem)!;
            if (!_job.Review!.Blocking().Any() || _job.FixRounds >= setup.FixLimit) break;
            if (await FixAsync() is { } fixProblem) return Join(fixProblem)!;
        }

        var complete = _job.MissingImages().Count == 0 && _job.Review?.Blocking().Any() != true;
        var problem = _imageProblems.Count == 0 ? null : T("Chưa tạo được ảnh:\n") + string.Join("\n", _imageProblems.Select(p => "• " + p));
        return new RunOutcome(complete ? RunStatus.Done : RunStatus.Incomplete, [], problem);
    }

    private static RunOutcome? Join(params AiAnswer?[] answers)
    {
        var failed = answers.OfType<AiAnswer>().ToList();
        if (failed.Count == 0) return null;
        var detail = string.Join("\n", failed.Select(a => a.Result.Detail).OfType<string>());
        return new RunOutcome(RunStatus.Failed, [], string.Join("\n", failed.Select(a => a.Problem).Distinct()), detail.Length == 0 ? null : detail)
        {
            Quotas = [.. failed.Select(a => a.Quota).OfType<QuotaStop>()]
        };
    }

    private void Update(Func<RunJob, RunJob> change)
    {
        lock (_lock)
        {
            _job = change(_job);
            callbacks.JobChanged(_job);
        }
    }

    // Các bước dưới đây trả về null khi thành công.

    private async Task<AiAnswer?> CodeAsync()
    {
        callbacks.Step(StepKind.Code, 0, StepState.Running, null);
        var answer = await _caller.TalkAsync(StepKind.Code, AiTask.Write, summary => PromptTemplates.Code(_job, summary), _job.Attachments);
        callbacks.Step(StepKind.Code, 0, answer.Problem is null ? StepState.Done : StepState.Failed, null);
        if (answer.Problem is not null) return answer;
        Update(j => j with { CodeDone = true, Resumes = false });
        return null;
    }

    /// <summary>Mỗi ảnh một lượt gọi, để biết chắc ảnh nào ứng với file nào và tạo lại riêng được.</summary>
    private async Task<AiAnswer?> ImagesAsync(List<PlannedImage> missing)
    {
        var total = _job.Plan!.Images.Count;
        var done = total - missing.Count;
        foreach (var image in missing)
        {
            callbacks.Step(StepKind.Images, 0, StepState.Running, $"{done}/{total}");
            callbacks.Current(StepKind.Images, T($"Đang tạo {image.File}"));
            var answer = await ImageAsync(image);
            if (answer is not null)
            {
                callbacks.Step(StepKind.Images, 0, StepState.Failed, $"{done}/{total}");
                return answer;
            }
            if (_images.ContainsKey(image.File)) done++;
        }
        callbacks.Step(StepKind.Images, 0, done == total ? StepState.Done : StepState.Failed, $"{done}/{total}");
        return null;
    }

    private async Task<AiAnswer?> ImageAsync(PlannedImage image)
    {
        try
        {
            var (ready, missing, failed) = await ImageMaker.MakeAsync(_caller, StepKind.Images, setup.Image!, image, _job.Plan!, imageWork);
            if (failed is not null) return failed;
            if (ready is null)
            {
                Missing(missing!);
                return null;
            }
            ImageFiles.Write(setup.Folder, image.File, ready.Bytes);
            _images[image.File] = ready.Bytes;
            callbacks.Detail(StepKind.Images, ImageMaker.Saved(image.File, ready));
            Update(j => j with { ImagesDone = [.. j.ImagesDone, image.File] });
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Missing(T($"{image.File}: không ghi được vào dự án ({e.Message})"));
            return null;
        }
    }

    /// <summary>Ghi cả vào chi tiết, để lý do không mất khi một bước khác cũng lỗi.</summary>
    private void Missing(string problem)
    {
        _imageProblems.Add(problem);
        callbacks.Detail(StepKind.Images, problem);
    }

    /// <summary>Bên viết code chạy cùng lúc có thể đã đè ảnh tạm lên. Ghi lại đúng ảnh vừa tạo.</summary>
    private void KeepImages()
    {
        foreach (var (file, bytes) in _images)
        {
            var path = ProjectFolder.ResolveInside(setup.Folder, file);
            if (path is not null && File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) continue;
            ImageFiles.Write(setup.Folder, file, bytes);
        }
    }

    private async Task<AiAnswer?> ReviewAsync()
    {
        var round = _job.FixRounds;
        callbacks.Step(StepKind.Review, round, StepState.Running, null);
        var worker = setup.Review!;
        var changed = FolderScanner.Compare(before, setup.Folder, deep: false).Where(c => c.Kind != ChangeKind.Deleted).Select(c => c.Path);
        var files = _job.Files.Union(changed, StringComparer.OrdinalIgnoreCase).ToList();
        var prompt = PromptTemplates.Review(_job, files, FileCheck.Describe(setup.Folder, files, _job.Plan!), FileCheck.Contents(setup.Folder, files));
        var (review, answer) = await Reviewer.AskAsync(_caller, worker, setup.Folder, prompt, Retry, callbacks);
        callbacks.Step(StepKind.Review, round, review is null ? StepState.Failed : StepState.Done, null);
        if (review is null) return answer;
        Update(j => j with { Review = review });
        callbacks.Reviewed(review);
        return null;
    }

    private async Task<AiAnswer?> FixAsync()
    {
        var round = _job.FixRounds + 1;
        callbacks.Step(StepKind.Fix, round, StepState.Running, null);
        var answer = await _caller.TalkAsync(StepKind.Fix, AiTask.Fix, summary => PromptTemplates.Fix(_job, summary), []);
        callbacks.Step(StepKind.Fix, round, answer.Problem is null ? StepState.Done : StepState.Failed, null);
        if (answer.Problem is not null) return answer;
        Update(j => j with { FixRounds = round, Review = null, Resumes = false });
        return null;
    }
}
