using System.IO;
using AITeam.Models;

namespace AITeam.Services;

/// <summary>Kết quả vẽ một ảnh: có ảnh, thiếu ảnh kèm lý do, hoặc lượt gọi AI bị lỗi.</summary>
internal sealed record MadeImage(ReadyImage? Image, string? Missing = null, AiAnswer? Failed = null);

/// <summary>Nhờ AI vẽ một ảnh trong thư mục tạm riêng, rồi kiểm tra đó là ảnh thật. Chưa ghi gì vào dự án.</summary>
internal static class ImageMaker
{
    public static async Task<MadeImage> MakeAsync(AiCaller caller, StepKind step, AiWorker worker, PlannedImage image, Plan plan, string imageWork)
    {
        var work = Directory.CreateDirectory(Path.Combine(imageWork, Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var answer = await caller.CallAsync(step, worker, new RunRequest
            {
                Task = AiTask.Image,
                Prompt = PromptTemplates.Image(image, plan),
                Folder = work,
                Choice = worker.Choice,
                Model = worker.Model
            });
            if (answer.Problem is not null) return new MadeImage(null, Failed: answer);

            var sources = ImageFiles.Candidates(work, answer.Result.Images).ToList();
            return sources.Select(s => ImageFiles.Prepare(s, image)).FirstOrDefault(r => r is not null) is { } ready
                ? new MadeImage(ready)
                : new MadeImage(null, $"{image.File}: {(sources.Count == 0 ? T($"{worker.Tool.DisplayName} không trả về ảnh nào") : T("file nhận được không phải ảnh"))}.");
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // được dọn khi mở ứng dụng lần sau
        }
    }

    /// <summary>Ví dụ "Đã lưu logo.png (128×128)".</summary>
    public static string Saved(string file, ReadyImage image) =>
        T($"Đã lưu {file} ({image.Width}×{image.Height}{(image.Note is null ? "" : ", " + image.Note)})");
}
