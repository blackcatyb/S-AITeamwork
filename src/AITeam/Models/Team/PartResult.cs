namespace AITeam.Models;

/// <summary>Lời báo của AI khi kết thúc một phần.</summary>
/// <param name="Blocked">AI nói không làm được phần này.</param>
/// <param name="Provided">Những thứ trong quy ước chung mà phần này đã cung cấp.</param>
/// <param name="Requests">Việc cần trưởng nhóm làm khi ghép, ví dụ thêm thư viện.</param>
/// <param name="ContractProblems">Chỗ quy ước chưa đủ hoặc mâu thuẫn.</param>
/// <param name="Next">Việc trưởng nhóm gợi ý làm tiếp, chỉ có ở bước ghép.</param>
public sealed record PartResult(bool Blocked, string Summary, IReadOnlyList<string> Provided, IReadOnlyList<string> Requests, IReadOnlyList<string> ContractProblems,
    IReadOnlyList<string>? Next = null);
