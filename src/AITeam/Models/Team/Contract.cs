namespace AITeam.Models;

/// <summary>Quy ước chung: những thứ các phần dùng chung, để làm riêng mà vẫn ghép khớp.</summary>
public sealed record Contract
{
    public IReadOnlyList<ContractItem> Interfaces { get; init; } = [];
    public IReadOnlyList<ContractAsset> Assets { get; init; } = [];
    public IReadOnlyList<string> Rules { get; init; } = [];
}

/// <summary>Hàm, dữ liệu, mã phần tử, API hoặc bảng cơ sở dữ liệu dùng chung.</summary>
/// <param name="Provider">Mã phần làm ra nó.</param>
/// <param name="UsedBy">Mã các phần dùng nó.</param>
public sealed record ContractItem(string Name, string Provider, IReadOnlyList<string> UsedBy, string Detail);

/// <param name="Width">0 khi trưởng nhóm không ghi kích thước.</param>
/// <param name="Detail">Mô tả nội dung ảnh, nếu có.</param>
public sealed record ContractAsset(string Path, string Provider, int Width, int Height, bool Transparent, string? Detail);
