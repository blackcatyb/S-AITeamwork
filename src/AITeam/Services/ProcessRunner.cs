using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using AITeam.Models;

namespace AITeam.Services;

public sealed record ProcessOptions(string FileName, IReadOnlyList<string> Arguments, string WorkingFolder)
{
    /// <summary>Nhận từng mẩu chữ thay vì từng dòng, vì lời hỏi mã đăng nhập thường không xuống dòng.</summary>
    public bool RawOutput { get; init; }

    /// <summary>Không giữ tiến trình cháu trong job. Chỉ dùng cho đăng nhập.</summary>
    public bool ReleaseChildren { get; init; }

    /// <summary>Đặt TEMP và TMP của tiến trình con. Null thì giữ thư mục tạm của Windows.</summary>
    public string? TempFolder { get; init; }
}

public sealed record ProcessResult(int ExitCode, string Output, string Error);

/// <summary>Một tiến trình con chạy ẩn, đọc stdout và stderr song song.</summary>
public sealed partial class ChildProcess : IDisposable
{
    /// <summary>Bỏ các biến này để không vô tình bị tính tiền API hoặc bị coi là chạy lồng phiên.</summary>
    internal static readonly string[] RemovedVariables =
    [
        "ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN", "OPENAI_API_KEY", "CODEX_API_KEY",
        "GEMINI_API_KEY", "GOOGLE_API_KEY", "CLAUDECODE"
    ];

    private readonly Process _process;
    private readonly JobObject _job;
    private readonly Task _pumps;

    private ChildProcess(ProcessOptions options, Action<string> onOutput, Action<string>? onError)
    {
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var info = new ProcessStartInfo(options.FileName)
        {
            WorkingDirectory = options.WorkingFolder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = utf8,
            StandardOutputEncoding = utf8,
            StandardErrorEncoding = utf8
        };
        foreach (var argument in options.Arguments) info.ArgumentList.Add(argument);
        foreach (var name in RemovedVariables) info.Environment.Remove(name);
        if (options.TempFolder is not null)
        {
            Directory.CreateDirectory(options.TempFolder);
            info.Environment["TEMP"] = info.Environment["TMP"] = options.TempFolder;
        }

        _job = new JobObject(options.ReleaseChildren);
        _process = new Process { StartInfo = info };
        try
        {
            _process.Start();
            try { _job.Add(_process); }
            catch (Win32Exception) when (_process.HasExited) { } // chạy xong quá nhanh
        }
        catch
        {
            try { _process.Kill(); } catch (InvalidOperationException) { }
            _job.Dispose();
            _process.Dispose();
            throw;
        }

        _pumps = Task.WhenAll(
            PumpAsync(_process.StandardOutput, onOutput, options.RawOutput),
            PumpAsync(_process.StandardError, onError ?? (_ => { }), options.RawOutput));
    }

    public int Id => _process.Id;

    /// <exception cref="ToolException">Không mở được chương trình.</exception>
    public static ChildProcess Start(ProcessOptions options, Action<string> onOutput, Action<string>? onError = null)
    {
        // File .cmd chạy qua cmd.exe, nên tham số có ký tự đặc biệt có thể bị hiểu thành lệnh.
        if (!options.FileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && options.Arguments.Any(a => !SafeArgument().IsMatch(a)))
            throw new ToolException(T("Tham số có ký tự không an toàn khi chạy qua file .cmd."));
        try
        {
            Directory.CreateDirectory(options.WorkingFolder);
            return new ChildProcess(options, onOutput, onError);
        }
        catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException)
        {
            throw new ToolException(T($"Không chạy được {Path.GetFileName(options.FileName)}: {e.Message}"));
        }
    }

    public async Task WriteLineAsync(string text)
    {
        await _process.StandardInput.WriteAsync(text + "\n");
        await _process.StandardInput.FlushAsync();
    }

    public async Task WriteAndCloseAsync(string? text)
    {
        try
        {
            if (text is not null) await _process.StandardInput.WriteAsync(text);
            _process.StandardInput.Close();
        }
        catch (IOException) { } // tiến trình đã tự thoát, mã thoát sẽ cho biết lý do
    }

    /// <summary>Chờ kết thúc. Bị hủy thì tắt toàn bộ tiến trình con rồi ném OperationCanceledException.</summary>
    public async Task<int> WaitAsync(CancellationToken cancel)
    {
        try
        {
            await _process.WaitForExitAsync(cancel);
        }
        catch (OperationCanceledException)
        {
            // Windows tắt tiến trình không tức thì. Chờ thoát hẳn để file và thư mục được nhả ra.
            await _job.TerminateAndWaitAsync();
            throw;
        }

        // Tiến trình cháu có thể vẫn giữ ống dẫn. Chờ có hạn để không bị treo.
        if (await Task.WhenAny(_pumps, Task.Delay(2000, CancellationToken.None)) != _pumps) _job.Terminate();
        await Task.WhenAny(_pumps, Task.Delay(1000, CancellationToken.None));
        return _process.ExitCode;
    }

    public void Dispose()
    {
        _job.Terminate();
        _job.Dispose();
        _process.Dispose();
    }

    private static async Task PumpAsync(StreamReader reader, Action<string> receive, bool raw)
    {
        try
        {
            if (raw)
            {
                var buffer = new char[2048];
                int count;
                while ((count = await reader.ReadAsync(buffer).ConfigureAwait(false)) > 0) receive(new string(buffer, 0, count));
            }
            else
            {
                while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line) receive(line);
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException or InvalidOperationException) { }
    }

    [GeneratedRegex(@"^[A-Za-z0-9._:/\\ =\[\]-]*$")]
    private static partial Regex SafeArgument();
}

/// <summary>Chạy một lệnh ngắn đến khi xong và lấy toàn bộ kết quả.</summary>
public static class ProcessRunner
{
    public static async Task<ProcessResult> RunAsync(
        ProcessOptions options, TimeSpan timeout, string? input = null, CancellationToken cancel = default)
    {
        var output = new StringBuilder();
        var error = new StringBuilder();
        using var child = ChildProcess.Start(options, line => Append(output, line), line => Append(error, line));
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(timeout);
        try
        {
            var writing = child.WriteAndCloseAsync(input);
            var code = await child.WaitAsync(limit.Token).ConfigureAwait(false);
            await Task.WhenAny(writing, Task.Delay(500, CancellationToken.None)).ConfigureAwait(false);
            return new ProcessResult(code, Read(output), Read(error));
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new ToolException(T($"{Path.GetFileName(options.FileName)} không trả lời sau {timeout.TotalSeconds:0} giây."));
        }
    }

    private static void Append(StringBuilder builder, string line)
    {
        lock (builder) builder.Append(line).Append('\n');
    }

    private static string Read(StringBuilder builder)
    {
        lock (builder) return builder.ToString();
    }
}
