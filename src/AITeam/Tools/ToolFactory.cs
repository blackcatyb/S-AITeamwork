using AITeam.Models;
using AITeam.Services;

namespace AITeam.Tools;

/// <summary>Nơi duy nhất biết có những công cụ nào.</summary>
public static class ToolFactory
{
    public static IReadOnlyList<IAiTool> Create(AppPaths paths, AppSettings settings, bool mock, TimeSpan? mockDelay = null)
    {
        var claude = new ClaudeTool(paths, () => settings.ToolPaths.GetValueOrDefault("claude"));
        var codex = new CodexTool(paths, () => settings.ToolPaths.GetValueOrDefault("codex"));
        var antigravity = new AntigravityTool(paths, () => settings.ToolPaths.GetValueOrDefault("antigravity"));
        if (!mock) return [claude, codex, antigravity];

        var now = DateTimeOffset.Now;
        var delay = mockDelay ?? TimeSpan.FromMilliseconds(400);
        var shared = new MockShared();
        List<string> efforts = ["low", "medium", "high", "xhigh", "max"];
        return
        [
            new MockTool(claude, loggedIn: true,
                [new(T("5 giờ"), 72, now.AddHours(3)), new(T("7 ngày"), 55, now.AddDays(4))], []) { Delay = delay, Shared = shared },
            new MockTool(codex, loggedIn: true, [new(T("7 ngày"), 40, now.AddDays(2))],
            [
                new() { Id = "gpt-6.3-astra", Name = "GPT-6.3 Astra", Efforts = [.. efforts, "ultra"], DefaultEffort = "medium", IsDefault = true },
                new() { Id = "gpt-6-luna", Name = "GPT-6 Luna", Efforts = efforts, DefaultEffort = "medium" }
            ]) { Delay = delay, Shared = shared },
            new MockTool(antigravity, loggedIn: false, [new(T("7 ngày"), 12, now.AddDays(1))], []) { Delay = delay, Shared = shared }
        ];
    }
}
