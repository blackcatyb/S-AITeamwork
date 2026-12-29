using AITeam.Models;

namespace AITeam.Services;

/// <summary>Gọi AI rà soát trong thư mục dự án, chỉ đọc. Dùng chung cho chế độ Đầy đủ và Chia nhóm.</summary>
internal static class Reviewer
{
    /// <summary>Kết quả sai định dạng thì cho làm lại một lần. Trả về null kèm lời báo nếu vẫn không dùng được.</summary>
    public static async Task<(Review? Review, AiAnswer Answer)> AskAsync(AiCaller caller, AiWorker worker, string folder, string prompt, string retry, RunCallbacks callbacks, bool team = false)
    {
        // Mỗi lần rà soát là một phiên mới, để không bị ảnh hưởng bởi lập luận của bên viết code.
        var request = new RunRequest { Task = AiTask.Review, Prompt = prompt, Folder = folder, Choice = worker.Choice, Model = worker.Model };
        var answer = await caller.CallAsync(StepKind.Review, worker, request);
        if (answer.Problem is not null) return (null, answer);
        if (AiJson.ReadReview(answer.Text, out var problem, team) is { } review) return (review, answer);

        callbacks.Detail(StepKind.Review, T("Kết quả rà soát sai định dạng, yêu cầu làm lại một lần."));
        var session = answer.SessionId;
        answer = await caller.CallAsync(StepKind.Review, worker, request with
        {
            SessionId = session,
            Prompt = (session is null ? prompt + "\n\n" : "") + PromptTemplates.Reformat(problem)
        });
        if (answer.Problem is not null) return (null, answer);
        return AiJson.ReadReview(answer.Text, out problem, team) is { } second ? (second, answer)
            : (null, answer.BadFormat(worker, T("kết quả rà soát"), problem, retry));
    }
}
