using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using AITeam.Models;
using AITeam.Services;
using AITeam.Tools;
using AITeam.ViewModels;
using Microsoft.Win32;

namespace AITeam.Views;

/// <summary>Bản thật của IDialogs, mở cửa sổ WPF và hộp thoại của Windows.</summary>
public sealed class Dialogs(AppPaths paths, AppSettings settings, IReadOnlyList<IAiTool> tools, DataLocation? location, StartupEntry? startup) : IDialogs
{
    private static Window? Main => Application.Current.MainWindow;

    /// <summary>Cửa sổ đang dùng, có thể là Cài đặt.</summary>
    private static Window? Front => Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Main;

    public NewProjectResult? NewProject(AppSettings current)
    {
        var dialog = new NewProjectDialog(current) { Owner = Main };
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }

    public string? PickFolder(string title)
    {
        var dialog = new OpenFolderDialog { Title = title };
        return dialog.ShowDialog(Main) == true ? dialog.FolderName : null;
    }

    public int Ask(string title, string message, params string[] buttons)
    {
        if (Main is { IsVisible: false }) Notify(T($"Cần bạn trả lời: {title}")); // hộp thoại hiện ra khi cửa sổ còn ở dưới khay
        return MessageDialog.Show(Front, title, message, buttons);
    }

    public string? AskText(string title, string label, string value) => MessageDialog.AskText(Main, title, label, value);

    public bool HasOpenWindow => Application.Current.Windows.OfType<Window>().Any(w => w != Main && w.IsVisible);

    public bool IsOutOfSight => Main is { IsVisible: false } or { WindowState: WindowState.Minimized };

    public bool StartInstaller(string file) => ((App)Application.Current).StartInstaller(file);

    public void StartInstallerOnExit(string file) => ((App)Application.Current).LaunchInstaller(file, reopen: false);

    public void ShowSettings(BackupListViewModel backups, AppUpdateViewModel update)
    {
        var window = new SettingsWindow(paths, settings, tools, location, startup, backups, update) { Owner = Main };
        window.ShowDialog();
        (Main as MainWindow)?.UpdateTray();
        if (window.WantsRestart) Application.Current.Dispatcher.BeginInvoke(((App)Application.Current).Restart);
    }

    public void OpenFolder(string folder) => ShellOpen.Folder(folder);

    public void OpenWebPage(Uri page) => ShellOpen.WebPage(page);

    public void OpenFile(string file)
    {
        try { Process.Start(new ProcessStartInfo(file) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception e) { Ask(T("Không mở được file"), e.Message, T("Đã hiểu")); } // ví dụ chưa có ứng dụng cho loại file này
    }

    public void ViewText(string file) => Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { file } })?.Dispose();

    public IReadOnlyList<string> PickFiles(string title)
    {
        var dialog = new OpenFileDialog { Title = title, Multiselect = true };
        return dialog.ShowDialog(Main) == true ? dialog.FileNames : [];
    }

    public void ShowDiff(string title, string note, IReadOnlyList<DiffLine> lines) => new DiffWindow(title, note, lines) { Owner = Main }.ShowDialog();

    public void ShowText(string title, string markdown) => new TextWindow(title, markdown) { Owner = Main }.ShowDialog();

    public bool EditTeam(TeamEditViewModel edit) => new TeamEditWindow(edit) { Owner = Main }.ShowDialog() == true;

    public void NotifyFinished()
    {
        if (Main is not { IsActive: false } window) return;
        if (window.IsVisible) WindowActivator.Flash(new WindowInteropHelper(window).Handle);
        else (window as MainWindow)?.TellFromTray(T("Đã chạy xong. Bấm để xem kết quả."));
    }

    public void Notify(string text)
    {
        if (Main is not MainWindow { IsActive: false } window) return;
        if (window.IsVisible) WindowActivator.Flash(new WindowInteropHelper(window).Handle);
        window.TellFromTray(text);
    }

    public void BringToFront()
    {
        (Main as MainWindow)?.ShowFromTray();
    }
}

public static class ShellOpen
{
    /// <summary>Mở thư mục bằng File Explorer.</summary>
    public static void Folder(string folder) => Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { folder } })?.Dispose();

    /// <summary>Mở trang https bằng trình duyệt mặc định.</summary>
    public static void WebPage(Uri page)
    {
        if (page.Scheme != Uri.UriSchemeHttps) return;
        Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true })?.Dispose();
    }
}

/// <summary>Đưa cửa sổ lên trước. Windows không cho thì nháy biểu tượng trên thanh tác vụ.</summary>
public static class WindowActivator
{
    public static void Activate(nint window)
    {
        if (window == 0) return;
        if (IsIconic(window)) ShowWindow(window, 9);
        if (SetForegroundWindow(window) && GetForegroundWindow() == window) return;
        Flash(window);
    }

    public static void Flash(nint window)
    {
        var info = new FlashInfo { Size = (uint)Marshal.SizeOf<FlashInfo>(), Window = window, Flags = 2 | 12 }; // nháy đến khi cửa sổ được mở
        FlashWindowEx(ref info);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint Size;
        public nint Window;
        public uint Flags, Count, Timeout;
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] private static extern bool FlashWindowEx(ref FlashInfo info);
}
