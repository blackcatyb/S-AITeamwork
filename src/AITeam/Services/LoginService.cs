using System.Diagnostics;
using AITeam.Models;
using AITeam.Tools;

namespace AITeam.Services;

public enum LoginOutcome { Success, Cancelled, TimedOut, Failed }

public sealed record LoginResult(LoginOutcome Outcome, AuthStatus Status, string? Problem = null);

/// <summary>Điều phối đăng nhập qua trình duyệt. Chỉ xác nhận thành công bằng lệnh trạng thái chính thức.</summary>
public sealed class LoginService(Action<Uri> openBrowser)
{
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(5);
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(2.5);

    public async Task<LoginResult> RunAsync(IAiTool tool, Action<LoginUpdate> onUpdate, CancellationToken cancel)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        stop.CancelAfter(Timeout);
        string? problem = null;
        var opened = false;

        void Receive(LoginUpdate update)
        {
            if (update.Url is { } url && !IsAllowed(url, tool.LoginHosts))
            {
                problem = T($"Đã chặn liên kết đăng nhập lạ: {url.Host}");
                update = update with { Url = null };
            }
            if (update.Url is not null && !tool.OpensBrowserItself && !opened)
            {
                opened = true;
                openBrowser(update.Url);
            }
            onUpdate(update);
        }

        var login = tool.LoginAsync(Receive, stop.Token);
        var confirmed = tool.CanPollAuthStatus ? await PollAsync(tool, login, stop.Token) : null;
        if (confirmed is not null)
        {
            // Đã đăng nhập xong. Cho CLI vài giây để tự thoát, sau đó mới dừng.
            await Task.WhenAny(login, Task.Delay(3000, CancellationToken.None));
            await stop.CancelAsync();
            await Ignore(login);
            return new LoginResult(LoginOutcome.Success, confirmed);
        }

        try
        {
            await login;
        }
        catch (OperationCanceledException)
        {
            return new LoginResult(cancel.IsCancellationRequested ? LoginOutcome.Cancelled : LoginOutcome.TimedOut,
                new AuthStatus(AuthState.LoggedOut));
        }
        catch (ToolException e)
        {
            problem ??= e.Message;
        }

        var status = await tool.GetAuthStatusAsync(CancellationToken.None);
        return status.State == AuthState.LoggedIn
            ? new LoginResult(LoginOutcome.Success, status)
            : new LoginResult(LoginOutcome.Failed, status, problem ?? status.Problem ?? T("Chưa đăng nhập được. Hãy thử lại."));
    }

    private async Task<AuthStatus?> PollAsync(IAiTool tool, Task login, CancellationToken cancel)
    {
        while (!login.IsCompleted)
        {
            await Task.WhenAny(login, Task.Delay(PollInterval, CancellationToken.None));
            if (login.IsCompleted || cancel.IsCancellationRequested) return null;

            var watch = Stopwatch.StartNew();
            try
            {
                var status = await tool.GetAuthStatusAsync(cancel);
                if (status.State == AuthState.LoggedIn) return status;
            }
            catch (OperationCanceledException) { return null; }
            if (watch.Elapsed > TimeSpan.FromSeconds(2)) return null; // lệnh chậm: chỉ kiểm tra khi tiến trình kết thúc
        }
        return null;
    }

    /// <summary>Chỉ mở liên kết https thuộc tên miền chính thức của hãng.</summary>
    public static bool IsAllowed(Uri url, IEnumerable<string> hosts) =>
        url.IsAbsoluteUri
        && url.Scheme == Uri.UriSchemeHttps
        && url.IsDefaultPort
        && url.UserInfo.Length == 0
        && hosts.Any(h => url.IdnHost.Equals(h, StringComparison.OrdinalIgnoreCase)
                       || url.IdnHost.EndsWith("." + h, StringComparison.OrdinalIgnoreCase));

    private static async Task Ignore(Task task)
    {
        try { await task; }
        catch (Exception e) when (e is OperationCanceledException or ToolException) { }
    }
}
