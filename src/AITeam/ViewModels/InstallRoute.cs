using AITeam.Models;
using AITeam.Tools;

namespace AITeam.ViewModels;

public enum InstallWay { Winget, VendorCommand }

/// <summary>Hỏi người dùng, trả về vị trí nút được bấm. Cùng kiểu với IDialogs.Ask.</summary>
public delegate int AskUser(string title, string message, params string[] buttons);

/// <summary>
/// Chọn cách cài khi máy có thể chưa có winget: bật lại winget, rồi Microsoft Store, cuối cùng mới tới lệnh cài của hãng.
/// </summary>
/// <param name="show">Hiện việc đang làm.</param>
/// <param name="allowCancel">Bật hoặc khóa nút Hủy.</param>
public sealed class InstallRoute(IWinget winget, AskUser ask, Action<string> show, Action<bool> allowCancel)
{
    public static string StoreTitle => T("Máy chưa có winget");
    public static string VendorTitle => T("Dùng lệnh cài của hãng");
    public static string VendorRunning => T("Đang cài trong cửa sổ PowerShell. Muốn dừng thì đóng cửa sổ đó.");

    /// <exception cref="OperationCanceledException">Người dùng không đồng ý hoặc bấm Hủy.</exception>
    /// <exception cref="ToolException">Không mở được Microsoft Store.</exception>
    public async Task<InstallWay> ChooseAsync(IReadOnlyList<IAiTool> tools, CancellationToken cancel)
    {
        if (await winget.IsReadyAsync(cancel)) return InstallWay.Winget;

        show(T("Máy chưa có winget, đang thử bật lại. Một cửa sổ PowerShell sẽ hiện rồi tự đóng."));
        allowCancel(false);
        var repaired = await winget.RepairAsync(cancel);
        allowCancel(true);
        if (repaired) return InstallWay.Winget;

        if (winget.HasStore)
        {
            var answer = ask(StoreTitle,
                T("Winget là trình cài đặt của Windows, nằm trong App Installer của Microsoft.\n\n")
                + T("Bấm Mở Microsoft Store, rồi bấm nút cài hoặc cập nhật App Installer ở đó. Có winget là ứng dụng tự cài tiếp.\n\n")
                + T("Không dùng được Microsoft Store thì chọn lệnh cài của hãng."),
                T("Mở Microsoft Store"), T("Lệnh của hãng"), T("Hủy"));
            if (answer == 0)
            {
                winget.OpenStore();
                show(T("Hãy cài App Installer trong Microsoft Store. Có winget là tự cài tiếp."));
                while (!await winget.IsReadyAsync(cancel)) await Task.Delay(winget.CheckEvery, cancel);
                return InstallWay.Winget;
            }
            if (answer != 1) throw new OperationCanceledException();
        }

        var commands = string.Join("\n", tools.Select(t => $"{t.FullName}:\n{t.VendorCommand}\n"));
        var agreed = ask(VendorTitle,
            T($"{(winget.HasStore ? "" : T("Máy này không có winget và Microsoft Store. "))}Ứng dụng sẽ mở cửa sổ PowerShell và chạy lệnh cài chính thức:\n\n{commands}\n")
            + T("Lệnh tải script từ trang của hãng rồi chạy ngay, nên phần mềm diệt virus có thể hỏi lại. ")
            + T("Trong cửa sổ đó có câu hỏi thì bạn trả lời giúp.\n\nChạy lệnh nghĩa là bạn đồng ý với điều khoản sử dụng của hãng."),
            T("Chạy lệnh"), T("Hủy"));
        if (agreed != 0) throw new OperationCanceledException();
        return InstallWay.VendorCommand;
    }
}
