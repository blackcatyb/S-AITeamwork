using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using AITeam.Models;
using AITeam.Services;

namespace AITeam.Tools;

/// <summary>Winget, trình cài đặt của Windows. Máy thiếu nó thì thử bật lại hoặc cài từ Microsoft Store.</summary>
public interface IWinget
{
    Task<bool> IsReadyAsync(CancellationToken cancel);

    /// <summary>Bật lại App Installer đã có sẵn trong Windows, không tải gì. Trả về true nếu sau đó có winget.</summary>
    Task<bool> RepairAsync(CancellationToken cancel);

    bool HasStore { get; }

    /// <summary>Mở trang App Installer trong Microsoft Store. Người dùng tự bấm cài ở đó.</summary>
    /// <exception cref="ToolException">Không mở được Microsoft Store.</exception>
    void OpenStore();

    /// <summary>Khoảng cách giữa các lần xem winget đã có chưa.</summary>
    TimeSpan CheckEvery { get; }
}

public sealed class Winget(string workFolder) : IWinget
{
    private const string StoreFamily = "Microsoft.WindowsStore_8wekyb3d8bbwe";
    private const string StorePage = "ms-windows-store://pdp/?ProductId=9NBLGGH4NNS1";

    /// <summary>Lệnh theo tài liệu winget của Microsoft.</summary>
    public const string RepairCommand = "Add-AppxPackage -RegisterByFamilyName -MainPackage Microsoft.DesktopAppInstaller_8wekyb3d8bbwe";

    public TimeSpan CheckEvery => TimeSpan.FromSeconds(3);

    public async Task<bool> IsReadyAsync(CancellationToken cancel)
    {
        try
        {
            var result = await ProcessRunner.RunAsync(new ProcessOptions("winget.exe", ["--version"], workFolder), TimeSpan.FromSeconds(20), cancel: cancel);
            return result.ExitCode == 0;
        }
        catch (ToolException) { return false; }
    }

    public async Task<bool> RepairAsync(CancellationToken cancel)
    {
        try { await VisibleTerminal.RunAsync(RepairCommand, workFolder, cancel); }
        catch (ToolException) { return false; }
        return await IsReadyAsync(cancel);
    }

    public bool HasStore => HasPackage(StoreFamily);

    public void OpenStore()
    {
        try { Process.Start(new ProcessStartInfo(StorePage) { UseShellExecute = true })?.Dispose(); }
        catch (Win32Exception e) { throw new ToolException(T($"Không mở được Microsoft Store: {e.Message}")); }
    }

    /// <summary>Tài khoản Windows này có gói đó không. Windows LTSC không có Microsoft Store.</summary>
    public static bool HasPackage(string family)
    {
        uint count = 0, length = 0;
        GetPackagesByPackageFamily(family, ref count, 0, ref length, 0);
        return count > 0;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetPackagesByPackageFamily(string family, ref uint count, nint names, ref uint length, nint buffer);
}
