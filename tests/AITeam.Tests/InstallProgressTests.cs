using System.Collections.Concurrent;
using System.Diagnostics;
using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;

namespace AITeam.Tests;

/// <summary>Đọc số MB đã tải từ winget, và cửa sổ dòng lệnh ảo dùng để chạy nó.</summary>
public sealed class InstallProgressTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    /// <summary>Theo thứ tự winget in ra. Gói Codex có thêm gói phụ nên tải hai lần.</summary>
    [Fact]
    public void Doc_tien_do_cua_winget()
    {
        var progress = new WingetProgress();
        (string Line, InstallProgress? Expected)[] steps =
        [
            ("Found Codex [OpenAI.Codex] Version 0.180.0", null), // chưa tải gì thì chưa thể là tải xong
            ("   - ", null),
            ("Downloading https://github.com/a/phu.zip", new(true)),
            ("0.00 B / 2.10 MB", null),
            ("██▒▒▒▒  1024 KB / 2.10 MB", new(true, "1024 KB / 2,10 MB")),
            ("Successfully verified installer hash", new(false)),
            ("██▒▒▒▒  1.00 MB / 2.10 MB", null), // không phải đang tải
            ("Đang tải xuống https://github.com/a/chinh.zip", new(true)),
            ("██▒▒▒▒  99.0 MB / 217 MB", new(true, "99,0 MB / 217 MB")),
            ("13.0 MB / 217 MB", null), // vẽ lại thiếu chữ số đầu
            ("██████  113 MB / 217 MB", new(true, "113 MB / 217 MB")),
            ("██████  900 MB / 217 MB", null),
            ("", null),
            ("Đang giải nén...", new(false))
        ];
        foreach (var (line, expected) in steps) Assert.Equal(expected, progress.Read(line));
    }

    [Fact]
    public void Bo_ma_dieu_khien_cua_cua_so_dong_lenh()
    {
        var raw = "<E>]0;C:/winget.exe<B><E>[?25l<E>[2J<E>[mĐang tải<E>[5;3H3.00 MB<E>[1C/ 10.1 MB<E>[?25h"
            .Replace("<E>", ((char)27).ToString()).Replace("<B>", ((char)7).ToString());
        Assert.Equal("\nĐang tải\n3.00 MB / 10.1 MB", HiddenTerminal.PlainText(raw));
    }

    [Fact]
    public async Task Cua_so_dong_lenh_ao_doc_chu_ma_thoat_va_dung_duoc()
    {
        var lines = new ConcurrentQueue<string>();
        var limit = TimeSpan.FromSeconds(20);
        Assert.Equal(0, await HiddenTerminal.RunAsync("ping.exe", ["-n", "1", "127.0.0.1"], _temp.Path, lines.Enqueue, limit, default));
        Assert.Contains(lines, l => l.Contains("127.0.0.1"));

        using var cancel = new CancellationTokenSource(500);
        var watch = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            HiddenTerminal.RunAsync("ping.exe", ["-t", "127.0.0.1"], _temp.Path, _ => { }, limit, cancel.Token));
        Assert.InRange(watch.ElapsedMilliseconds, 400, 4500); // thoát nhờ Ctrl+C, chưa cần tắt cưỡng bức

        await Assert.ThrowsAsync<ToolException>(() => HiddenTerminal.RunAsync("khong-co-that.exe", [], _temp.Path, _ => { }, limit, default));
        await Assert.ThrowsAsync<ToolException>(() => HiddenTerminal.RunAsync("ping.exe", ["a & b"], _temp.Path, _ => { }, limit, default));
    }
}
