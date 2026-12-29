using System.IO;
using System.Security.Cryptography;
using AITeam.Models;
using AITeam.Tools;

namespace AITeam.Services;

/// <summary>
/// Danh sách mô hình: ưu tiên đọc từ CLI, nếu CLI không có thì đọc models.json mà người dùng sửa được.
/// </summary>
public sealed class ModelCatalog(AppPaths paths)
{
    /// <summary>Mã SHA-256 của các bản mẫu từng phát hành.</summary>
    private static readonly string[] OldTemplates = ["6A2BE6D333B8EF4B0C437723CB46C64E32115F4CC770B9BE21697980A576949A"];

    private readonly Dictionary<string, List<ModelInfo>> _models = [];

    public IReadOnlyList<ModelInfo> For(string toolId) => _models.TryGetValue(toolId, out var list) ? list : [];

    public ModelInfo? Find(ToolChoice choice) => choice.Model is null
        ? For(choice.ToolId).FirstOrDefault(m => m.IsDefault)
        : For(choice.ToolId).FirstOrDefault(m => m.Id == choice.Model);

    /// <summary>
    /// Các mức chọn được. Khi để mô hình Mặc định mà không biết CLI sẽ dùng mô hình nào,
    /// chỉ đưa ra những mức mà mọi mô hình của công cụ đều có.
    /// </summary>
    public ModelInfo? FindForEfforts(ToolChoice choice)
    {
        if (Find(choice) is { } model) return model;
        var all = For(choice.ToolId);
        if (choice.Model is not null || all.Count == 0 || all.Any(m => m.EffortInName)) return null;
        return new ModelInfo
        {
            Efforts = [.. all[0].Efforts.Where(e => all.All(m => m.Efforts.Contains(e)))],
            DefaultEffort = all.All(m => m.DefaultEffort == all[0].DefaultEffort) ? all[0].DefaultEffort : null
        };
    }

    /// <summary>Tạo models.json từ bản mẫu nếu chưa có, rồi đọc vào. Bản mẫu cũ mà người dùng chưa sửa thì thay bằng bản mới.</summary>
    public void LoadFile()
    {
        if (!File.Exists(paths.Models) || IsOldTemplate(paths.Models))
        {
            Directory.CreateDirectory(paths.Root);
            using var source = typeof(ModelCatalog).Assembly.GetManifestResourceStream("models.default.json")!;
            using var target = File.Create(paths.Models);
            source.CopyTo(target);
        }
        foreach (var (toolId, models) in JsonStore.Load<Dictionary<string, List<ModelInfo>>>(paths.Models) ?? [])
            _models[toolId] = [.. models.Where(m => m.Id.Length > 0)];
    }

    private static bool IsOldTemplate(string file)
    {
        try { return OldTemplates.Contains(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Trả về true nếu danh sách lấy được từ CLI.</summary>
    public async Task<bool> RefreshAsync(IAiTool tool, CancellationToken cancel = default)
    {
        try
        {
            var models = await tool.ListModelsAsync(cancel);
            if (models.Count == 0) return false;
            _models[tool.Id] = [.. models];
            return true;
        }
        catch (ToolException)
        {
            return false; // giữ danh sách đang có
        }
    }
}
