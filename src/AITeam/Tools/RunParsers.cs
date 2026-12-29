using System.IO;
using System.Text.Json;
using AITeam.Models;
using AITeam.Services;

namespace AITeam.Tools;

/// <summary>Đổi các dòng JSON của một CLI thành sự kiện chung.</summary>
public interface IRunParser
{
    IEnumerable<AiEvent> Read(JsonElement json);

    /// <summary>Kết luận sau khi tiến trình đã thoát.</summary>
    RunResult Finish(int exitCode, string errorText);
}

/// <summary>Phần dùng chung: rút gọn đường dẫn và nhận ra loại lỗi.</summary>
internal static class RunText
{
    /// <summary>File trong dự án thì hiện đường dẫn tương đối.</summary>
    public static string? ShortPath(string? path, string folder)
    {
        if (string.IsNullOrEmpty(path)) return null;
        try
        {
            return Path.IsPathFullyQualified(path) && ProjectFolder.IsInside(path, folder)
                ? Path.GetRelativePath(folder, path).Replace('\\', '/')
                : path;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException) { return path; }
    }

    /// <summary>Tên máy chủ công cụ kiểm thử nằm trong tên công cụ, ví dụ "mcp__kiem_thu__click".</summary>
    public const string TestPrefix = "mcp__" + PromptTemplates.TestToolsName + "__";

    public static RunFailure Classify(string? text)
    {
        bool Has(params string[] words) => text is not null && words.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));
        if (Has("No conversation found", "no rollout found", "session not found", "thread not found", "conversation not found")) return RunFailure.SessionMissing;
        if (Has("usage limit", "rate limit", "rate_limit", "quota exceeded", "hit your limit")) return RunFailure.OutOfQuota;
        if (Has("not logged in", "Please run /login", "401 Unauthorized", "authentication required", "authentication_failed")) return RunFailure.NotLoggedIn;
        return RunFailure.Other;
    }

    public static RunResult Fail(string? text, int exitCode) => new()
    {
        Failure = Classify(text),
        Detail = string.IsNullOrWhiteSpace(text) ? T($"Mã thoát {exitCode}.") : Cut(text)
    };

    public static string Cut(string text, int limit = 2000) => text.Length <= limit ? text : text[..limit] + "…";
}

public sealed class ClaudeRunParser(string folder) : IRunParser
{
    private bool _streams, _finished;
    private RunResult _result = new();
    private DateTimeOffset? _resetsAt;
    private RunFailure _reason;

    public IEnumerable<AiEvent> Read(JsonElement json)
    {
        if (json.Get("parent_tool_use_id") is not null) return []; // việc của tác vụ con
        return json.GetText("type") switch
        {
            "system" when json.GetText("subtype") == "init" && json.GetText("session_id") is { } id => [new SessionStarted(id)],
            "stream_event" => json.Get("event") is { } item ? ReadStream(item) : [],
            "assistant" => ReadAssistant(json),
            "user" => ReadToolResults(json),
            "rate_limit_event" => ReadLimit(json),
            "result" => ReadResult(json),
            _ => []
        };
    }

    private IEnumerable<AiEvent> ReadStream(JsonElement item)
    {
        switch (item.GetText("type"))
        {
            case "message_start":
                yield return new Activity("suy-nghi", ActivityKind.Thinking, ActivityState.Started);
                break;
            case "content_block_start" when item.Get("content_block")?.GetText("type") == "text":
                _streams = true;
                yield return new AnswerStarted();
                break;
            case "content_block_delta" when item.Get("delta") is { } delta && delta.GetText("type") == "text_delta":
                yield return new AnswerText(delta.GetText("text") ?? "");
                break;
        }
    }

    private IEnumerable<AiEvent> ReadAssistant(JsonElement json)
    {
        _reason = json.GetText("error") switch
        {
            "authentication_failed" or "oauth_org_not_allowed" => RunFailure.NotLoggedIn,
            "rate_limit" or "billing_error" => RunFailure.OutOfQuota,
            null => _reason,
            _ => RunFailure.Other
        };
        foreach (var block in Content(json))
        {
            if (block.GetText("type") == "tool_use") yield return ReadToolUse(block);
            else if (!_streams && block.GetText("type") == "text") // bản CLI không gửi từng mẩu chữ
            {
                yield return new AnswerStarted();
                yield return new AnswerText(block.GetText("text") ?? "");
            }
        }
    }

    private Activity ReadToolUse(JsonElement block)
    {
        var input = block.Get("input") ?? default;
        var file = RunText.ShortPath(input.GetText("file_path") ?? input.GetText("path"), folder);
        var (kind, target) = block.GetText("name") switch
        {
            "Read" => (ActivityKind.Read, file),
            "Edit" or "MultiEdit" => (ActivityKind.Edit, file),
            "Write" => (ActivityKind.Write, file),
            "Glob" or "Grep" => (ActivityKind.Search, input.GetText("pattern")),
            "Bash" or "PowerShell" => (ActivityKind.Command, input.GetText("command")),
            { } tool when tool.StartsWith(RunText.TestPrefix, StringComparison.Ordinal) => (ActivityKind.Test, tool[RunText.TestPrefix.Length..]),
            var name => (ActivityKind.Other, name)
        };
        return new Activity(block.GetText("id") ?? "", kind, ActivityState.Started, target);
    }

    private static IEnumerable<AiEvent> ReadToolResults(JsonElement json) =>
        from block in Content(json)
        where block.GetText("type") == "tool_result"
        let failed = block.Get("is_error") is { ValueKind: JsonValueKind.True }
        select new Activity(block.GetText("tool_use_id") ?? "", ActivityKind.Other, failed ? ActivityState.Failed : ActivityState.Done,
            Output: failed && block.GetText("content") is { } text ? RunText.Cut(text) : null);

    private static IEnumerable<JsonElement> Content(JsonElement json) =>
        json.Get("message")?.Get("content") is { ValueKind: JsonValueKind.Array } blocks ? blocks.EnumerateArray() : [];

    /// <summary>Tài liệu không ghi đơn vị của "utilization", nên chỉ dùng trạng thái và giờ đặt lại.</summary>
    private IEnumerable<AiEvent> ReadLimit(JsonElement json)
    {
        if (json.Get("rate_limit_info") is { } info && info.GetText("status") == "rejected")
        {
            _reason = RunFailure.OutOfQuota;
            _resetsAt = QuotaMath.FromUnix(info.GetNumber("resetsAt"));
        }
        return [];
    }

    private IEnumerable<AiEvent> ReadResult(JsonElement json)
    {
        _finished = true;
        var denied = json.Get("permission_denials") is { ValueKind: JsonValueKind.Array } list ? list.GetArrayLength() : 0;
        if (json.Get("is_error") is not { ValueKind: JsonValueKind.True })
        {
            _result = new RunResult { DeniedActions = denied };
            return [];
        }
        var text = json.GetText("result")
            ?? (json.Get("errors") is { ValueKind: JsonValueKind.Array } errors ? string.Join("\n", errors.EnumerateArray().Select(e => e.ToString())) : null);
        var failure = json.GetText("startup_failure_reason") == "resume_target_not_found" ? RunFailure.SessionMissing
            : _reason is not RunFailure.None and not RunFailure.Other ? _reason
            : RunText.Classify(text);
        _result = new RunResult { Failure = failure, Detail = text is null ? null : RunText.Cut(text), ResetsAt = _resetsAt, DeniedActions = denied };
        return [];
    }

    public RunResult Finish(int exitCode, string errorText)
    {
        if (!_finished) return exitCode == 0 ? new RunResult { Failure = RunFailure.BadOutput, Detail = T("Không có kết quả cuối.") } : RunText.Fail(errorText, exitCode);
        return _result.Failure == RunFailure.None && exitCode != 0 ? RunText.Fail(errorText, exitCode) : _result;
    }
}

public sealed class CodexRunParser(string folder) : IRunParser
{
    private bool _completed;
    private string? _error;
    private bool _failed;

    public IEnumerable<AiEvent> Read(JsonElement json)
    {
        switch (json.GetText("type"))
        {
            case "thread.started" when json.GetText("thread_id") is { } id:
                return [new SessionStarted(id)];
            case "turn.started":
                return [new Activity("suy-nghi", ActivityKind.Thinking, ActivityState.Started)];
            case "turn.completed":
                _completed = true;
                return [];
            case "turn.failed":
                _failed = true;
                _error = json.Get("error")?.GetText("message") ?? _error;
                return [];
            case "error": // có thể chỉ là lỗi mạng tạm thời, nên chưa kết luận là hỏng
                _error = json.GetText("message") ?? _error;
                return [];
            case "item.started" or "item.updated" or "item.completed" when json.Get("item") is { } item:
                return ReadItem(item, json.GetText("type") == "item.completed");
            default:
                return [];
        }
    }

    private IEnumerable<AiEvent> ReadItem(JsonElement item, bool completed)
    {
        var id = item.GetText("id") ?? "";
        var state = !completed ? ActivityState.Started
            : item.GetText("status") is "failed" or "declined" ? ActivityState.Failed : ActivityState.Done;
        switch (item.GetText("type"))
        {
            case "agent_message" when completed:
                yield return new AnswerStarted();
                yield return new AnswerText(item.GetText("text") ?? "");
                break;
            case "command_execution":
                yield return new Activity(id, ActivityKind.Command, state, item.GetText("command"),
                    completed && item.GetText("aggregated_output") is { Length: > 0 } output ? RunText.Cut(output) : null);
                break;
            case "file_change" when item.Get("changes") is { ValueKind: JsonValueKind.Array } changes:
                var index = 0;
                foreach (var change in changes.EnumerateArray())
                {
                    var kind = change.GetText("kind") switch
                    {
                        "add" => ActivityKind.Create,
                        "delete" => ActivityKind.Delete,
                        _ => ActivityKind.Edit
                    };
                    yield return new Activity($"{id}:{index++}", kind, state, RunText.ShortPath(change.GetText("path"), folder));
                }
                break;
            case "web_search":
                yield return new Activity(id, ActivityKind.Web, state, item.GetText("query"));
                break;
            case "mcp_tool_call" when item.GetText("server") == PromptTemplates.TestToolsName:
                yield return new Activity(id, ActivityKind.Test, state, item.GetText("tool"));
                break;
            case "mcp_tool_call":
                yield return new Activity(id, ActivityKind.Other, state, item.GetText("tool"));
                break;
            case "reasoning":
                yield return new Activity("suy-nghi", ActivityKind.Thinking, ActivityState.Started);
                break;
        }
    }

    public RunResult Finish(int exitCode, string errorText)
    {
        if (_completed && !_failed && exitCode == 0) return new RunResult();
        if (exitCode == 0 && !_failed && _error is null) return new RunResult { Failure = RunFailure.BadOutput, Detail = T("Không có kết quả cuối.") };
        return RunText.Fail(_error ?? errorText, exitCode);
    }
}

/// <summary>Viết theo tài liệu chính thức, chưa thử với CLI thật.</summary>
public sealed class AntigravityRunParser(string folder) : IRunParser
{
    private string? _session, _status, _error;
    private bool _answering, _answered, _troubled;
    private int _denied;
    private readonly HashSet<string> _open = [];

    public IEnumerable<AiEvent> Read(JsonElement json)
    {
        var name = json.GetText("event");
        if (name is null || json.Get(name) is not { } body) yield break;
        if ((body.GetText("conversation_id") ?? json.GetText("conversation_id")) is { } id && id != _session)
        {
            _session = id;
            yield return new SessionStarted(id);
        }
        if (name == "result")
        {
            _status = body.GetText("status");
            _error = body.GetText("error") ?? body.Get("error")?.ToString();
            yield break;
        }
        if (name != "step_update") yield break;

        var state = body.GetText("state");
        var done = state == "DONE";
        var type = body.GetText("step_type");
        if (type == "agent_response")
        {
            if (body.GetText("text_delta") is { Length: > 0 } text)
            {
                if (!_answering) yield return new AnswerStarted();
                _answering = _answered = true;
                _troubled = false;
                _open.Clear();
                yield return new AnswerText(text);
            }
            if (done) _answering = false;
        }
        else if (type == "tool") yield return ReadTool(body, state);
    }

    private Activity ReadTool(JsonElement body, string? step)
    {
        var info = body.Get("tool_info") ?? default;
        var tool = body.GetText("tool_name") ?? info.GetText("name") ?? "";
        var input = info.Get("parameters") ?? default;
        var file = RunText.ShortPath(Input(input, "path", "filepath", "absolutepath", "targetfile"), folder);
        bool Named(params string[] words) => words.Any(w => tool.Contains(w, StringComparison.OrdinalIgnoreCase));
        var (kind, target) =
            Named("command", "terminal") ? (ActivityKind.Command, Input(input, "command", "commandline"))
            : file is not null && Named("write", "create") ? (ActivityKind.Write, file)
            : file is not null && Named("edit", "replace") ? (ActivityKind.Edit, file)
            : file is not null && Named("read", "view") ? (ActivityKind.Read, file)
            : Named("search", "grep", "find", "list") ? (ActivityKind.Search, null)
            : (ActivityKind.Other, (string?)tool);
        var error = info.Get("error") ?? body.Get("error");
        var state = step is "ERROR" or "CANCELED" || error is not null ? ActivityState.Failed
            : step == "DONE" ? ActivityState.Done : ActivityState.Started;
        var id = body.GetNumber("step_index")?.ToString() ?? tool;
        if (state == ActivityState.Started) _open.Add(id);
        else _open.Remove(id);
        if (state == ActivityState.Failed)
        {
            _troubled = true;
            if (error?.ToString().Contains("denied", StringComparison.OrdinalIgnoreCase) == true) _denied++;
        }
        return new Activity(id, kind, state, target);
    }

    /// <summary>Tên tham số không thống nhất giữa các công cụ: file_path, Path, CommandLine...</summary>
    private static string? Input(JsonElement input, params string[] names) =>
        input.ValueKind != JsonValueKind.Object ? null : input.EnumerateObject()
            .Where(p => p.Value.ValueKind == JsonValueKind.String && names.Contains(p.Name.Replace("_", "").ToLowerInvariant()))
            .Select(p => p.Value.GetString()).FirstOrDefault();

    public RunResult Finish(int exitCode, string errorText)
    {
        if (_status == "SUCCESS" && exitCode == 0)
        {
            // CLI báo thành công cả khi bỏ dở vì một thao tác bị từ chối. Làm xong thật thì phải có câu trả lời ở cuối.
            var complete = _answered && !_troubled && _open.Count == 0;
            return new RunResult
            {
                DeniedActions = _denied,
                Failure = complete ? RunFailure.None : RunFailure.Incomplete,
                Detail = complete ? null : T("Công cụ kết thúc mà không có câu trả lời sau thao tác cuối.")
            };
        }
        if (_status is null && exitCode == 0) return new RunResult { Failure = RunFailure.BadOutput, Detail = T("Không có kết quả cuối.") };
        return RunText.Fail(string.IsNullOrWhiteSpace(_error) ? errorText : _error, exitCode);
    }
}

/// <summary>Phân loại file đính kèm.</summary>
public static class AttachmentTypes
{
    public static bool IsImage(string file) => Path.GetExtension(file).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp";

    public static bool IsPdf(string file) => Path.GetExtension(file).Equals(".pdf", StringComparison.OrdinalIgnoreCase);

    public static bool IsText(string file) => !IsImage(file) && !IsPdf(file) && LineDiff.IsText(file);
}
