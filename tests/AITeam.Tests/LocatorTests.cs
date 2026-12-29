using System.IO;
using AITeam.Tools;

namespace AITeam.Tests;

/// <summary>Tìm công cụ do winget cài.</summary>
public class LocatorTests
{
    [Fact]
    public void Tim_dung_goi_cua_winget()
    {
        using var temp = new TempFolder();
        var file = Path.Combine(temp.Sub("Google.AntigravityCLI_Microsoft.Winget.Source_8wekyb3d8bbwe"), "agy.exe");
        File.WriteAllText(file, "x");
        File.WriteAllText(Path.Combine(temp.Sub("Nguoi.Khac_1"), "agy.exe"), "x"); // gói khác trùng tên file thì không nhận
        Assert.Equal([file], CliLocator.InWinget("Google.AntigravityCLI", "agy.exe", temp.Path));
        Assert.Empty(CliLocator.InWinget("Google.AntigravityCLI", "agy.exe", Path.Combine(temp.Path, "không có")));
    }

    [Fact]
    public void Nhan_loi_tat_nhung_bo_qua_file_rong()
    {
        using var temp = new TempFolder();
        string At(string name) => Path.Combine(temp.Path, name);
        File.WriteAllText(At("that.exe"), "x");
        File.WriteAllText(At("rong.exe"), "");
        Assert.True(CliLocator.IsRealFile(At("that.exe")));
        Assert.False(CliLocator.IsRealFile(At("rong.exe")));
        Assert.False(CliLocator.IsRealFile(At("mất.exe")));
        try
        {
            File.CreateSymbolicLink(At("tat.exe"), At("that.exe"));
            File.CreateSymbolicLink(At("hong.exe"), At("mất.exe"));
        }
        catch (IOException) { return; } // Windows chưa cho tài khoản này tạo lối tắt
        Assert.True(CliLocator.IsRealFile(At("tat.exe")));
        Assert.False(CliLocator.IsRealFile(At("hong.exe")));
    }
}