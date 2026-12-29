using AITeam.Models;

namespace AITeam.Services;

/// <summary>
/// Cho mọi phần đang chờ chạy cùng lúc, không phần nào phải đợi phần khác.
/// Phần lỗi hoặc đã dừng đứng yên cho tới khi được làm lại, kể cả khi các phần khác vẫn đang chạy.
/// </summary>
/// <param name="states">Trạng thái ban đầu của từng phần.</param>
/// <param name="work">Làm một phần và trả về trạng thái cuối của nó.</param>
/// <param name="changed">Gọi mỗi khi một phần đổi trạng thái.</param>
public sealed class TeamScheduler(IReadOnlyList<TeamPart> parts, IReadOnlyDictionary<string, StepState> states,
    Func<TeamPart, CancellationToken, Task<StepState>> work, Action<string, StepState> changed)
{
    private readonly Dictionary<string, StepState> _states = new(states);
    private readonly Dictionary<string, (Task<StepState> Task, CancellationTokenSource Stop)> _running = [];
    private readonly Dictionary<Task<StepState>, string> _side = [];
    private readonly Lock _gate = new();
    private readonly Queue<Action> _orders = [];
    private TaskCompletionSource _signal = NewSignal();
    private bool _closed;

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Lần chạy đã kết thúc, không nhận lệnh nữa.</summary>
    public bool IsClosed { get { lock (_gate) return _closed; } }

    /// <summary>Dừng riêng một phần.</summary>
    public bool Stop(string id) => Post(() =>
    {
        if (_running.TryGetValue(id, out var item)) item.Stop.Cancel();
        else if (IsPending(id)) Set(id, StepState.Stopped);
    });

    /// <summary>Cho một phần chạy lại. Đang chạy thì bỏ qua.</summary>
    /// <param name="reset">Xóa kết quả cũ, gọi ngay trước khi xếp phần này vào chỗ chờ.</param>
    public bool Redo(string id, Action reset) => Post(() =>
    {
        if (_running.ContainsKey(id) || IsPending(id)) return;
        reset();
        Set(id, StepState.Waiting);
    });

    /// <summary>Làm một việc nhanh không gọi AI cho một phần, ví dụ chép file theo lựa chọn của người dùng.</summary>
    public bool Quick(string id, Func<Task<StepState>> job) => Post(() => _side.Add(job(), id));

    /// <summary>Trả về false khi lần chạy đã kết thúc.</summary>
    private bool Post(Action order)
    {
        lock (_gate)
        {
            if (_closed) return false;
            _orders.Enqueue(order);
            _signal.TrySetResult();
            return true;
        }
    }

    /// <summary>Chạy tới khi không còn phần nào chạy được. Bị dừng thì chờ mọi phần dừng hẳn rồi mới trả về.</summary>
    public async Task RunAsync(CancellationToken cancel)
    {
        using var wake = cancel.Register(() => { lock (_gate) _signal.TrySetResult(); });
        while (true)
        {
            Task signal;
            lock (_gate)
            {
                if (_signal.Task.IsCompleted) _signal = NewSignal();
                signal = _signal.Task;
            }
            while (NextOrder() is { } order) order();
            await CollectAsync();
            if (cancel.IsCancellationRequested) foreach (var part in parts.Where(p => IsPending(p.Id))) Set(part.Id, StepState.Stopped);
            else StartReady(cancel);

            lock (_gate)
            {
                if (_running.Count == 0 && _side.Count == 0 && _orders.Count == 0)
                {
                    _closed = true;
                    return;
                }
            }
            await Task.WhenAny([signal, .. _running.Values.Select(r => r.Task), .. _side.Keys]);
        }
    }

    private Action? NextOrder() { lock (_gate) return _orders.TryDequeue(out var order) ? order : null; }

    private async Task CollectAsync()
    {
        foreach (var (id, item) in _running.Where(r => r.Value.Task.IsCompleted).ToList())
        {
            _running.Remove(id);
            item.Stop.Dispose();
            Set(id, await item.Task);
        }
        foreach (var (task, id) in _side.Where(s => s.Key.IsCompleted).ToList())
        {
            _side.Remove(task);
            Set(id, await task);
        }
    }

    private void StartReady(CancellationToken cancel)
    {
        foreach (var part in parts.Where(p => IsPending(p.Id)))
        {
            Set(part.Id, StepState.Running);
            var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            _running.Add(part.Id, (Task.Run(() => work(part, stop.Token), CancellationToken.None), stop));
        }
    }

    private bool IsPending(string id) => _states[id] is StepState.Waiting or StepState.Blocked; // Blocked chỉ có trong dữ liệu của bản cũ

    private void Set(string id, StepState state)
    {
        if (_states[id] == state) return;
        _states[id] = state;
        changed(id, state);
    }
}
