using System.IO;
using System.Text.RegularExpressions;
using AITeam.Models;

namespace AITeam.Services;

/// <summary>Các vị trí lưu dữ liệu riêng của ứng dụng.</summary>
public sealed class AppPaths(string root)
{
    public string Root { get; } = root;
    public string Settings => Path.Combine(Root, "settings.json");
    public string Projects => Path.Combine(Root, "projects.json");
    public string Quota => Path.Combine(Root, "quota.json");
    public string Models => Path.Combine(Root, "models.json");
    public string Log => Path.Combine(Root, "logs", "app.log");

    /// <summary>Thư mục trống để chạy các lệnh kiểm tra, không dính cấu hình của dự án nào.</summary>
    public string Work => Path.Combine(Root, "work");

    public string Conversations(Guid projectId) => Path.Combine(Root, "projects", projectId.ToString("N"), "conversations");
    public string Conversation(Guid projectId, Guid id) => Path.Combine(Conversations(projectId), $"{id:N}.json");

    public string Run(Guid projectId, Guid runId) => Path.Combine(Runs(projectId), $"{runId:N}.json");
    public string Runs(Guid projectId) => Path.Combine(Root, "projects", projectId.ToString("N"), "runs");
    public string Snapshots(Guid projectId) => Path.Combine(Root, "snapshots", projectId.ToString("N"));
    public string Snapshot(Guid projectId, Guid runId) => Path.Combine(Snapshots(projectId), $"{runId:N}.json");
    public string Blobs(Guid projectId) => Path.Combine(Snapshots(projectId), "files");
    public string Blob(Guid projectId, string hash) => Path.Combine(Blobs(projectId), hash[..2], hash);
    /// <summary>Nơi gom một bản sao lưu lại trước khi đưa cả thư mục vào Thùng rác.</summary>
    public string Discarded => Path.Combine(Root, "bo-sao-luu");

    public string Attachments(Guid conversationId) => Path.Combine(Root, "attachments", conversationId.ToString("N"));

    /// <summary>Thư mục tạm riêng cho CLI, để sandbox không phải mở cả %TEMP% của Windows.</summary>
    public string Temp => Path.Combine(Root, "temp");

    /// <summary>Nơi tải bộ cài của bản mới, dọn sạch ở lần mở sau.</summary>
    public string Updates => Path.Combine(Root, "cap-nhat");
    public string UpdateState => Path.Combine(Root, "cap-nhat.json");

    /// <summary>Nơi AI tạo ảnh được ghi, trước khi ứng dụng kiểm tra và chép vào dự án.</summary>
    public string ImageWork => Path.Combine(Root, "image-work");

    /// <summary>Bản sao riêng của từng phần trong một lần chạy Chia nhóm.</summary>
    public string Team(Guid runId) => Path.Combine(Root, "team", runId.ToString("N"));

    /// <summary>Mã phần do AI đặt, nên chỉ giữ chữ và số. Số thứ tự đứng đầu để hai phần không bao giờ trùng thư mục.</summary>
    public string TeamPart(Guid runId, int index, string id) =>
        Path.Combine(Team(runId), $"{index + 1}-{string.Concat(id.Where(char.IsAsciiLetterOrDigit).Take(24))}".TrimEnd('-'));
}

/// <summary>Lưu danh sách dự án và từng cuộc trò chuyện.</summary>
public sealed partial class ProjectStore(AppPaths paths)
{
    public List<Project> LoadProjects() => JsonStore.Load<List<Project>>(paths.Projects) ?? [];

    public void SaveProjects(IEnumerable<Project> projects) => JsonStore.Save(paths.Projects, projects.ToList());

    /// <summary>Cuộc mới nhất nằm đầu. Một file hỏng không làm mất các cuộc còn lại.</summary>
    public List<Conversation> LoadConversations(Guid projectId)
    {
        var folder = paths.Conversations(projectId);
        if (!Directory.Exists(folder)) return [];
        var result = new List<Conversation>();
        foreach (var file in Directory.EnumerateFiles(folder, "*.json").ToList())
        {
            if (!Guid.TryParse(Path.GetFileNameWithoutExtension(file), out var id)) continue;
            if (JsonStore.Load<Conversation>(file) is not { } conversation) continue;
            conversation.Id = id;
            conversation.ProjectId = projectId;
            result.Add(conversation);
        }
        return [.. result.OrderByDescending(c => c.UpdatedAt)];
    }

    public void SaveConversation(Conversation conversation) =>
        JsonStore.Save(paths.Conversation(conversation.ProjectId, conversation.Id), conversation);

    public void DeleteConversation(Conversation conversation)
    {
        File.Delete(paths.Conversation(conversation.ProjectId, conversation.Id));
        var attachments = paths.Attachments(conversation.Id); // chỉ là bản chép của ứng dụng, không phải file gốc
        if (Directory.Exists(attachments)) Directory.Delete(attachments, recursive: true);
    }

    /// <summary>Các lần chạy của cả dự án, cũ nhất nằm đầu.</summary>
    public List<RunRecord> LoadRuns(Guid projectId)
    {
        var folder = paths.Runs(projectId);
        return !Directory.Exists(folder) ? []
            : [.. Directory.GetFiles(folder, "*.json").Select(JsonStore.Load<RunRecord>).OfType<RunRecord>().OrderBy(r => r.StartedAt)];
    }

    public void SaveRun(Guid projectId, RunRecord run) => JsonStore.Save(paths.Run(projectId, run.Id), run);

    /// <summary>Đặt tên từ chính câu yêu cầu đầu tiên, không gọi AI.</summary>
    public static string MakeTitle(string request)
    {
        const int limit = 40;
        var text = Spaces().Replace(request, " ").Trim();
        if (text.Length == 0) return Conversation.DefaultTitle;
        if (text.Length > limit)
        {
            var cut = text.LastIndexOf(' ', limit);
            text = text[..(cut > limit / 2 ? cut : limit)].TrimEnd(' ', ',', '.', ';', ':') + "…";
        }
        return char.ToUpper(text[0]) + text[1..];
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
