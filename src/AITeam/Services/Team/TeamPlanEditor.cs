using AITeam.Models;

namespace AITeam.Services;

/// <summary>Gộp hoặc bỏ phần việc, và sửa luôn những chỗ trong quy ước đang nhắc tới phần đó.</summary>
public static class TeamPlanEditor
{
    /// <summary>Gộp phần second vào phần first. AI của phần first làm cả hai.</summary>
    public static TeamPlan Merge(TeamPlan plan, string first, string second)
    {
        if (plan.Find(first) is not { } a || plan.Find(second) is not { } b || a == b) return plan;
        string Id(string id) => id == second ? first : id;
        List<string> Ids(IEnumerable<string> ids) => [.. ids.Select(Id).Distinct()];

        var merged = a with
        {
            Title = T($"{a.Title} và {b.Title}"),
            Files = [.. a.Files.Union(b.Files, StringComparer.OrdinalIgnoreCase)],
            Tasks = [.. a.Tasks.Union(b.Tasks)],
            Acceptance = [.. a.Acceptance.Union(b.Acceptance)]
        };
        return plan with
        {
            Parts = [.. plan.Parts.Where(p => p.Id != second).Select(p => p.Id == first ? merged : p)],
            Contract = plan.Contract with
            {
                // Thứ chỉ dùng qua lại giữa hai phần vừa gộp thì không còn là quy ước chung nữa.
                Interfaces = [.. plan.Contract.Interfaces
                    .Select(i => (Old: i, New: i with { Provider = Id(i.Provider), UsedBy = Ids(i.UsedBy) }))
                    .Where(i => i.Old.UsedBy.Count == 0 || i.New.UsedBy.Any(u => u != i.New.Provider)).Select(i => i.New)],
                Assets = [.. plan.Contract.Assets.Select(x => x with { Provider = Id(x.Provider) })]
            }
        };
    }

    /// <summary>Bỏ một phần. Lost là những thứ phần đó làm mà các phần khác còn cần.</summary>
    public static (TeamPlan Plan, IReadOnlyList<string> Lost) Remove(TeamPlan plan, string id)
    {
        var contract = plan.Contract;
        var lost = contract.Interfaces.Where(i => i.Provider == id && i.UsedBy.Any(u => u != id)).Select(i => i.Name)
            .Concat(contract.Assets.Where(a => a.Provider == id).Select(a => a.Path)).ToList();
        return (plan with
        {
            Parts = [.. plan.Parts.Where(p => p.Id != id)],
            Contract = contract with
            {
                Interfaces = [.. contract.Interfaces.Where(i => i.Provider != id).Select(i => i with { UsedBy = [.. i.UsedBy.Where(u => u != id)] })],
                Assets = [.. contract.Assets.Where(a => a.Provider != id)]
            }
        }, lost);
    }
}
