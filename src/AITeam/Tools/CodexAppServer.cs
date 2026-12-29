using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using AITeam.Models;
using AITeam.Services;

namespace AITeam.Tools;

/// <summary>Kết nối JSON-RPC tới "codex app-server". Mỗi dòng là một thông điệp JSON.</summary>
internal sealed class CodexAppServer : IAsyncDisposable
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _requests = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> _notifications = new();
    private readonly CancellationTokenSource _closed = new();
    private readonly SemaphoreSlim _writing = new(1, 1);
    private ChildProcess _child = null!;
    private Task _exit = Task.CompletedTask;
    private int _lastId;

    public static async Task<CodexAppServer> StartAsync(string path, string workFolder, CancellationToken cancel)
    {
        var server = new CodexAppServer();
        server._child = ChildProcess.Start(new ProcessOptions(path, ["app-server", "--stdio"], workFolder), server.Receive);
        server._exit = server.WatchExitAsync();
        try
        {
            await server.RequestAsync("initialize", new { clientInfo = new { name = "ai_team", title = "S-AITeamwork", version = "0.1.0" } }, cancel);
            await server.SendAsync(new { method = "initialized", @params = new { } });
            return server;
        }
        catch
        {
            await server.DisposeAsync();
            throw;
        }
    }

    public async Task<JsonElement> RequestAsync(string method, object? parameters, CancellationToken cancel)
    {
        var id = Interlocked.Increment(ref _lastId);
        var answer = _requests.GetOrAdd(id, _ => new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously));
        try
        {
            await SendAsync(parameters is null ? new { id, method } : new { id, method, @params = parameters });
            using var both = CancellationTokenSource.CreateLinkedTokenSource(cancel, _closed.Token);
            return await answer.Task.WaitAsync(RequestTimeout, both.Token);
        }
        catch (TimeoutException)
        {
            throw new ToolException(T("Codex không trả lời. Hãy thử lại."));
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new ToolException(T("Codex đã dừng đột ngột. Hãy thử lại."));
        }
        finally
        {
            _requests.TryRemove(id, out _);
        }
    }

    /// <summary>Phải gọi trước khi gửi yêu cầu gây ra thông báo, để không bỏ lỡ.</summary>
    public async Task<JsonElement> WaitForNotificationAsync(string method, CancellationToken cancel)
    {
        var waiter = _notifications.GetOrAdd(method, _ => new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously));
        using var both = CancellationTokenSource.CreateLinkedTokenSource(cancel, _closed.Token);
        try
        {
            return await waiter.Task.WaitAsync(both.Token);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new ToolException(T("Codex đã dừng đột ngột. Hãy thử lại."));
        }
    }

    private async Task SendAsync(object message)
    {
        await _writing.WaitAsync();
        try { await _child.WriteLineAsync(JsonSerializer.Serialize(message)); }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
        {
            throw new ToolException(T("Codex đã dừng đột ngột. Hãy thử lại."));
        }
        finally { _writing.Release(); }
    }

    private void Receive(string line)
    {
        if (!JsonLines.TryParse(line, out var message)) return;
        if (message.GetText("method") is { } method)
        {
            if (message.Get("id") is null && _notifications.TryGetValue(method, out var waiter))
                waiter.TrySetResult(message.Get("params") ?? default);
            return;
        }
        if (message.GetNumber("id") is not { } id || !_requests.TryGetValue((int)id, out var request)) return;
        if (message.Get("error") is not null) request.TrySetException(new ToolException(T("Codex từ chối yêu cầu. Hãy cập nhật Codex hoặc thử lại.")));
        else request.TrySetResult(message.Get("result") ?? default);
    }

    private async Task WatchExitAsync()
    {
        try { await _child.WaitAsync(CancellationToken.None).ConfigureAwait(false); }
        catch (InvalidOperationException) { } // đã được giải phóng
        await _closed.CancelAsync().ConfigureAwait(false);
    }

    /// <summary>Đóng stdin để Codex tự thoát êm, quá 2 giây thì tắt hẳn.</summary>
    public async ValueTask DisposeAsync()
    {
        await _child.WriteAndCloseAsync(null);
        await Task.WhenAny(_exit, Task.Delay(2000));
        _child.Dispose();
        await Task.WhenAny(_exit, Task.Delay(1000));
    }
}
