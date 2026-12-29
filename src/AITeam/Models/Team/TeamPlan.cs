namespace AITeam.Models;

/// <summary>Bảng phân công của chế độ Chia nhóm, đã được kiểm tra trước khi dùng. Sửa thì tạo bản mới bằng "with".</summary>
public sealed record TeamPlan
{
    public string Summary { get; init; } = "";

    /// <summary>File chính để mở, đường dẫn tương đối.</summary>
    public string? Entry { get; init; }

    public Contract Contract { get; init; } = new();
    public IReadOnlyList<TeamPart> Parts { get; init; } = [];

    /// <summary>File nhiều phần cùng cần. Chỉ trưởng nhóm được sửa, khi ghép.</summary>
    public IReadOnlyList<string> SharedFiles { get; init; } = [];

    /// <summary>Trưởng nhóm thấy không đáng chia nhóm. Người dùng vẫn là người quyết định.</summary>
    public TeamAdvice? Advice { get; init; }

    public TeamPart? Find(string id) => Parts.FirstOrDefault(p => p.Id == id);

    /// <summary>
    /// Số lần gọi AI còn lại sau khi đã phân công. Mỗi ảnh là một lần gọi, thêm một lần ghép và một lần rà soát.
    /// Mỗi vòng sửa nhiều nhất là: từng phần code và từng ảnh sửa một lần, trưởng nhóm sửa chỗ nối một lần, rà soát lại một lần.
    /// </summary>
    public (int Min, int Max) Calls(int fixRounds)
    {
        var painters = Parts.Where(p => p.Role == TaskRole.Image).Select(p => p.Id).ToHashSet();
        var min = Parts.Count - painters.Count + Contract.Assets.Count(a => painters.Contains(a.Provider)) + 2;
        return (min, min + fixRounds * min);
    }
}

/// <param name="Mode">Chế độ hợp hơn: Nhanh hoặc Đầy đủ.</param>
public sealed record TeamAdvice(RunMode Mode, string Reason);
