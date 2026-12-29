using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using AITeam.Models;

namespace AITeam.Services;

/// <summary>
/// Chạy một lệnh PowerShell trong cửa sổ hiện ra trên màn hình, để người dùng thấy rõ việc đang làm và tự đóng được.
/// Lệnh luôn do ứng dụng viết sẵn, không bao giờ lấy từ AI hay từ nội dung người dùng nhập.
/// </summary>
public static class VisibleTerminal
{
    /// <summary>Bị hủy thì chỉ thôi chờ, không tắt cửa sổ, vì tắt ngang có thể để lại bản cài dở.</summary>
    /// <returns>Mã thoát.</returns>
    /// <exception cref="ToolException">Không mở được PowerShell.</exception>
    public static async Task<int> RunAsync(string command, string workFolder, CancellationToken cancel)
    {
        var program = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var info = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = false, WorkingDirectory = workFolder };
        foreach (var argument in new[] { "-NoProfile", "-Command", command }) info.ArgumentList.Add(argument);
        foreach (var name in ChildProcess.RemovedVariables) info.Environment.Remove(name);
        try
        {
            Directory.CreateDirectory(workFolder);
            using var process = Process.Start(info)!;
            await process.WaitForExitAsync(cancel);
            return process.ExitCode;
        }
        catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException)
        {
            throw new ToolException(T($"Không mở được PowerShell: {e.Message}"));
        }
    }
}
