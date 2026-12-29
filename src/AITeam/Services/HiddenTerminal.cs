using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using AITeam.Models;
using Microsoft.Win32.SafeHandles;

namespace AITeam.Services;

/// <summary>
/// Chạy một lệnh trong cửa sổ dòng lệnh ảo của Windows (ConPTY), không hiện ra màn hình.
/// Cần cho winget, vì nó chỉ in số MB đã tải khi thấy mình đang ở trong cửa sổ dòng lệnh thật.
/// </summary>
public static partial class HiddenTerminal
{
    /// <param name="onLine">Nhận từng dòng chữ, đã bỏ mã điều khiển. Gọi từ luồng khác.</param>
    /// <returns>Mã thoát.</returns>
    /// <exception cref="ToolException">Không mở được chương trình, hoặc quá thời gian.</exception>
    public static async Task<int> RunAsync(string program, IReadOnlyList<string> arguments, string workFolder,
        Action<string> onLine, TimeSpan timeout, CancellationToken cancel)
    {
        // Tham số ở đây luôn do ứng dụng viết sẵn. Chặn ký tự đặc biệt để khỏi phải lo chuyện dấu nháy.
        if (arguments.Any(a => !PlainArgument().IsMatch(a))) throw new ToolException(T("Tham số có ký tự không an toàn."));
        Directory.CreateDirectory(workFolder);

        nint console = 0, process = 0;
        SafeFileHandle? keyboard = null, screen = null;
        using var job = new JobObject(releaseChildren: true); // trình cài thư viện đi kèm chạy riêng, không bị tắt ngang
        Task reading = Task.CompletedTask;
        try
        {
            try
            {
                Check(CreatePipe(out var input, out keyboard, 0, 0));
                using (input)
                {
                    Check(CreatePipe(out screen, out var output, 0, 0));
                    using (output) Marshal.ThrowExceptionForHR(CreatePseudoConsole(new Size { Width = 300, Height = 200 }, input, output, 0, out console));
                }
                process = StartIn(console, $"{program} {string.Join(' ', arguments)}", workFolder);
                using var started = Process.GetProcessById(GetProcessId(process));
                try { job.Add(started); }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException && started.HasExited) { } // chạy xong quá nhanh
            }
            catch (Exception e) when (e is Win32Exception or COMException or ArgumentException)
            {
                throw new ToolException(T($"Không chạy được {program}: {e.Message}"));
            }

            var from = screen;
            reading = Task.Run(() => Read(from, onLine), CancellationToken.None);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(timeout);
            if (!await WaitAsync(process, limit.Token))
            {
                // Gửi Ctrl+C trước để chương trình tự dọn dẹp, quá 5 giây mới tắt hẳn.
                try
                {
                    using var typing = new FileStream(keyboard, FileAccess.Write, 0);
                    typing.WriteByte(3);
                }
                catch (IOException) { } // vừa thoát xong
                using var grace = new CancellationTokenSource(5000);
                if (!await WaitAsync(process, grace.Token)) await job.TerminateAndWaitAsync();
                cancel.ThrowIfCancellationRequested();
                throw new ToolException(T($"{program} chạy quá lâu."));
            }
            GetExitCodeProcess(process, out var code);
            return code;
        }
        finally
        {
            job.Terminate();
            // Đóng cửa sổ ảo thì đường ống hết dữ liệu và việc đọc tự kết thúc.
            if (console != 0) await Task.Run(() => ClosePseudoConsole(console), CancellationToken.None);
            await Task.WhenAny(reading, Task.Delay(2000, CancellationToken.None));
            keyboard?.Dispose();
            screen?.Dispose();
            if (process != 0) CloseHandle(process);
        }
    }

    /// <summary>Bỏ mã màu và mã di chuyển con trỏ. Mỗi lần con trỏ nhảy chỗ được coi là sang dòng mới.</summary>
    public static string PlainText(string text) =>
        CursorMove().Replace(Style().Replace(CursorForward().Replace(Title().Replace(text, ""), " "), ""), "\n");

    private static void Read(SafeFileHandle screen, Action<string> onLine)
    {
        var decoder = Encoding.UTF8.GetDecoder();
        var bytes = new byte[8192];
        var chars = new char[8192];
        var pending = "";
        try
        {
            using var stream = new FileStream(screen, FileAccess.Read, 0);
            int count;
            while ((count = stream.Read(bytes, 0, bytes.Length)) > 0)
            {
                pending += new string(chars, 0, decoder.GetChars(bytes, 0, count, chars, 0));

                // Mã điều khiển có thể bị cắt đôi giữa hai lần đọc, nên giữ phần đuôi lại.
                var cut = pending.LastIndexOfAny(['\r', '\n', '\x1b']);
                if (cut < 0) continue;
                foreach (var line in PlainText(pending[..cut]).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) onLine(line);
                pending = pending[cut..];
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException) { }
    }

    private static async Task<bool> WaitAsync(nint process, CancellationToken cancel)
    {
        while (WaitForSingleObject(process, 0) != 0)
        {
            try { await Task.Delay(100, cancel); }
            catch (OperationCanceledException) { return false; }
        }
        return true;
    }

    private static nint StartIn(nint console, string command, string workFolder)
    {
        const uint extendedStartup = 0x00080000, unicodeEnvironment = 0x00000400;
        const nint pseudoConsole = 0x00020016;
        nint size = 0;
        InitializeProcThreadAttributeList(0, 1, 0, ref size); // lần đầu chỉ để hỏi kích thước
        var list = Marshal.AllocHGlobal(size);
        var environment = Marshal.StringToHGlobalUni(EnvironmentBlock());
        try
        {
            Check(InitializeProcThreadAttributeList(list, 1, 0, ref size));
            try
            {
                Check(UpdateProcThreadAttribute(list, 0, pseudoConsole, console, nint.Size, 0, 0));
                var startup = new StartupInfoEx { Attributes = list };
                startup.Info.Size = Marshal.SizeOf<StartupInfoEx>();
                startup.Info.Flags = 0x100; // không dùng lại đầu ra của ứng dụng này
                Check(CreateProcess(null, new StringBuilder(command), 0, 0, false, extendedStartup | unicodeEnvironment, environment, workFolder, ref startup, out var info));
                CloseHandle(info.Thread);
                return info.Process;
            }
            finally { DeleteProcThreadAttributeList(list); }
        }
        finally
        {
            Marshal.FreeHGlobal(environment);
            Marshal.FreeHGlobal(list);
        }
    }

    /// <summary>Biến môi trường như của ứng dụng, trừ các khóa API.</summary>
    private static string EnvironmentBlock() => string.Concat(
        Environment.GetEnvironmentVariables().Cast<DictionaryEntry>()
            .Where(e => !ChildProcess.RemovedVariables.Contains((string)e.Key, StringComparer.OrdinalIgnoreCase))
            .OrderBy(e => (string)e.Key, StringComparer.OrdinalIgnoreCase)
            .Select(e => $"{e.Key}={e.Value}\0")) + "\0";

    private static void Check(bool ok)
    {
        if (!ok) throw new Win32Exception();
    }

    [GeneratedRegex(@"^[A-Za-z0-9._-]+$")] private static partial Regex PlainArgument();
    [GeneratedRegex(@"\x1b\][^\x07\x1b]*(\x07|\x1b\\)?")] private static partial Regex Title();
    [GeneratedRegex(@"\x1b\[\d*C")] private static partial Regex CursorForward();
    [GeneratedRegex(@"\x1b\[[0-9;]*[mX]|\x1b\[\?[0-9;]*[a-zA-Z]|\x1b[()][0-9A-Za-z]")] private static partial Regex Style();
    [GeneratedRegex(@"\x1b\[[0-9;]*[A-Za-z]|\x1b.")] private static partial Regex CursorMove();

    [StructLayout(LayoutKind.Sequential)] private struct Size { public short Width, Height; }

    [StructLayout(LayoutKind.Sequential)] private struct ProcessInfo { public nint Process, Thread; public int ProcessId, ThreadId; }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public int X, Y, Width, Height, CharsWide, CharsHigh, Fill, Flags;
        public short ShowWindow, Reserved2;
        public nint ReservedPointer, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)] private struct StartupInfoEx { public StartupInfo Info; public nint Attributes; }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, nint security, int size);
    [DllImport("kernel32.dll")] private static extern int CreatePseudoConsole(Size size, SafeFileHandle input, SafeFileHandle output, uint flags, out nint console);
    [DllImport("kernel32.dll")] private static extern void ClosePseudoConsole(nint console);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool InitializeProcThreadAttributeList(nint list, int count, int flags, ref nint size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool UpdateProcThreadAttribute(nint list, uint flags, nint attribute, nint value, nint size, nint previous, nint returned);
    [DllImport("kernel32.dll")] private static extern void DeleteProcThreadAttributeList(nint list);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateProcessW")]
    private static extern bool CreateProcess(string? application, StringBuilder command, nint processSecurity, nint threadSecurity, bool inherit,
        uint flags, nint environment, string folder, ref StartupInfoEx startup, out ProcessInfo info);
    [DllImport("kernel32.dll")] private static extern int GetProcessId(nint process);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(nint handle, uint milliseconds);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(nint process, out int code);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
}