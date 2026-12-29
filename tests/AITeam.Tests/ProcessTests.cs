using System.Diagnostics;
using System.Text;
using AITeam.Models;
using AITeam.Services;

namespace AITeam.Tests;

/// <summary>Chạy PowerShell thật để thử tiến trình con. Không gọi CLI của hãng nào.</summary>
public class ProcessTests
{
    private static readonly string PowerShell =
        Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    private static ProcessOptions Script(string script, string folder) => new(PowerShell,
        ["-NoProfile", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes("$ProgressPreference='SilentlyContinue';" + script))], folder);

    [Fact]
    public async Task Tieng_Viet_qua_stdin_va_thu_muc_co_dau()
    {
        using var temp = new TempFolder();
        var result = await ProcessRunner.RunAsync(Script("""
            $in = New-Object IO.StreamReader([Console]::OpenStandardInput(), (New-Object Text.UTF8Encoding $false))
            $text = $in.ReadToEnd() + '|' + (Get-Location).Path
            $bytes = [Text.Encoding]::UTF8.GetBytes($text)
            [Console]::OpenStandardOutput().Write($bytes, 0, $bytes.Length)
            """, temp.Path), TimeSpan.FromSeconds(30), "Đổi nền sang màu xanh");
        Assert.Equal($"Đổi nền sang màu xanh|{temp.Path}\n", result.Output); // không có BOM ở đầu
        Assert.Equal(0, result.ExitCode);
    }

    [Fact]
    public async Task Bo_bien_moi_truong_chua_khoa()
    {
        using var temp = new TempFolder();
        Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", "gia-tri-thu");
        Environment.SetEnvironmentVariable("CLAUDECODE", "1");
        try
        {
            var result = await ProcessRunner.RunAsync(
                Script("Write-Output \"[$env:ANTHROPIC_API_KEY$env:CLAUDECODE]\"", temp.Path), TimeSpan.FromSeconds(30));
            Assert.Equal("[]", result.Output.Trim());
        }
        finally
        {
            Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", null);
            Environment.SetEnvironmentVariable("CLAUDECODE", null);
        }
    }

    [Fact]
    public async Task Dung_thi_tat_ca_tien_trinh_chau()
    {
        using var temp = new TempFolder();
        var childId = new TaskCompletionSource<int>();
        using var cancel = new CancellationTokenSource();
        using var child = ChildProcess.Start(Script(
            "$p = Start-Process ping -ArgumentList '-n','60','127.0.0.1' -PassThru -WindowStyle Hidden; Write-Output $p.Id; Start-Sleep 60", temp.Path),
            line => { if (int.TryParse(line, out var id)) childId.TrySetResult(id); });
        using var grandchild = Process.GetProcessById(await childId.Task.WaitAsync(TimeSpan.FromSeconds(30)));

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => child.WaitAsync(cancel.Token));
        Assert.True(grandchild.WaitForExit(5000));
    }

    [Fact]
    public async Task Chay_qua_lau_thi_bao_loi_ro()
    {
        using var temp = new TempFolder();
        var error = await Assert.ThrowsAsync<ToolException>(() =>
            ProcessRunner.RunAsync(Script("Start-Sleep 60", temp.Path), TimeSpan.FromSeconds(1)));
        Assert.Contains("không trả lời", error.Message);
    }

    [Fact]
    public void File_cmd_khong_nhan_ky_tu_nguy_hiem()
    {
        using var temp = new TempFolder();
        var file = Path.Combine(temp.Path, "thu.cmd");
        File.WriteAllText(file, "@echo off");
        Assert.Throws<ToolException>(() => ChildProcess.Start(new ProcessOptions(file, ["a&calc"], temp.Path), _ => { }));
    }

    [Fact]
    public void Khong_tim_thay_chuong_trinh_thi_bao_loi()
    {
        using var temp = new TempFolder();
        Assert.Throws<ToolException>(() => ChildProcess.Start(new ProcessOptions(Path.Combine(temp.Path, "x.exe"), [], temp.Path), _ => { }));
    }
}
