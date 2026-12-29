using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using AITeam.Models;
using AITeam.Services;
using Microsoft.Win32;
using Drawing = System.Drawing;

namespace AITeam.Testing;

/// <summary>
/// Mở sản phẩm và thao tác trên đúng cửa sổ của nó. Giới hạn:
/// chỉ mở file .html, .exe trong thư mục dự án hoặc trang localhost; chỉ chụp, bấm và gõ vào cửa sổ của chương trình do chính lớp này mở;
/// chỉ nhận một số phím, không có tổ hợp phím của Windows hay phím dán. Chương trình đã mở luôn bị tắt khi xong.
/// </summary>
public sealed class TestedApp(string folder, string temp) : ITestedApp
{
    private const int MaxSide = 1280, MaxText = 2000, MaxElements = 150;
    private static readonly TimeSpan OpenLimit = TimeSpan.FromSeconds(20);

    private JobObject? _job;
    private Process? _process;
    private string? _profile;
    private double _scale = 1; // số điểm ảnh thật cho mỗi điểm trong ảnh chụp

    // ----- Mở và đóng -----

    public TestReply Open(string target)
    {
        var info = Prepare(target);
        Close();
        SetProcessDpiAwarenessContext(-4); // để tọa độ khớp với điểm ảnh thật. Không đặt được nghĩa là đã đặt từ trước
        if (info.FileName == EdgeMark)
        {
            _profile = Directory.CreateDirectory(Path.Combine(temp, "thu-" + Guid.NewGuid().ToString("N")[..8])).FullName;
            info.FileName = EdgePath() ?? throw new ToolException("Không tìm thấy Microsoft Edge để mở trang.");
            // Hồ sơ tạm riêng và ẩn danh, nên không đụng tới tài khoản hay lịch sử duyệt web của người dùng. Chế độ app không có ô địa chỉ.
            foreach (var argument in new[] { $"--user-data-dir={_profile}", "--inprivate", "--no-first-run", "--no-default-browser-check", "--force-renderer-accessibility", "--window-size=1200,860" })
                info.ArgumentList.Add(argument);
        }
        _job = new JobObject(releaseChildren: false);
        try
        {
            _process = Process.Start(info) ?? throw new ToolException("Không mở được sản phẩm.");
            _job.Add(_process);
        }
        catch (Win32Exception e)
        {
            if (_process is null || !_process.HasExited)
            {
                Close();
                throw new ToolException($"Không mở được {target}: {e.Message}");
            }
        }

        var clock = Stopwatch.StartNew();
        while (FindWindow() == 0)
        {
            if (_process!.HasExited && clock.Elapsed > TimeSpan.FromSeconds(3))
            {
                var code = _process.ExitCode;
                Close();
                throw new ToolException($"Chương trình đã tự tắt mà không hiện cửa sổ nào (mã thoát {code}).");
            }
            if (clock.Elapsed > OpenLimit)
            {
                Close();
                throw new ToolException($"Chờ {OpenLimit.TotalSeconds:0} giây mà không thấy cửa sổ nào hiện ra.");
            }
            Thread.Sleep(200);
        }
        Thread.Sleep(1200); // chờ vẽ xong nội dung đầu tiên
        return Screenshot();
    }

    private const string EdgeMark = "edge";

    /// <summary>Kiểm tra thứ được yêu cầu mở. Mọi thứ khác ngoài danh sách cho phép đều bị từ chối.</summary>
    internal ProcessStartInfo Prepare(string target)
    {
        target = target.Trim();
        var info = new ProcessStartInfo { UseShellExecute = false, WorkingDirectory = folder };
        foreach (var name in ChildProcess.RemovedVariables) info.Environment.Remove(name);
        if (Uri.TryCreate(target, UriKind.Absolute, out var page) && page.Scheme is "http" or "https")
        {
            if (!page.IsLoopback || page.UserInfo.Length > 0) throw new ToolException("Chỉ mở được trang trên máy này, ví dụ http://localhost:8000/.");
            info.FileName = EdgeMark;
            info.ArgumentList.Add($"--app={page.AbsoluteUri}");
            return info;
        }
        if (ProjectFolder.ResolveInside(folder, target) is not { } file || !File.Exists(file)) throw new ToolException($"Không có file {target} trong thư mục dự án.");
        switch (Path.GetExtension(file).ToLowerInvariant())
        {
            case ".html" or ".htm":
                info.FileName = EdgeMark;
                info.ArgumentList.Add($"--app={new Uri(file).AbsoluteUri}");
                return info;
            case ".exe":
                info.FileName = file;
                info.WorkingDirectory = Path.GetDirectoryName(file)!;
                return info;
            default:
                throw new ToolException("Chỉ mở được file .html, .htm, .exe hoặc trang http://localhost.");
        }
    }

    internal static string? EdgePath()
    {
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe");
            if (key?.GetValue(null) is string path && File.Exists(path.Trim('"'))) return path.Trim('"');
        }
        return null;
    }

    public TestReply Close()
    {
        var was = _job is not null;
        if (_job is { } job)
        {
            Task.Run(job.TerminateAndWaitAsync).Wait(TimeSpan.FromSeconds(6));
            job.Dispose();
        }
        _process?.Dispose();
        (_job, _process) = (null, null);
        if (_profile is { } profile)
        {
            // Windows nhả file của trình duyệt chậm một chút. Vẫn không xóa được thì ứng dụng dọn ở lần mở sau.
            for (var attempt = 0; attempt < 15 && Directory.Exists(profile); attempt++)
            {
                try { Directory.Delete(profile, recursive: true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(200); }
            }
            _profile = null;
        }
        return new TestReply(was ? "Đã đóng sản phẩm." : "Chưa mở sản phẩm nào.");
    }

    public void Dispose() => Close();

    // ----- Nhìn -----

    public TestReply Screenshot()
    {
        var window = Window();
        GetWindowRect(window, out var area);
        using var full = new Drawing.Bitmap(area.Width, area.Height);
        using (var canvas = Drawing.Graphics.FromImage(full))
        {
            var target = canvas.GetHdc();
            try
            {
                if (!PrintWindow(window, target, RenderFullContent)) throw new ToolException("Không chụp được cửa sổ sản phẩm.");
            }
            finally { canvas.ReleaseHdc(target); }
        }
        _scale = Math.Max(1, Math.Max(area.Width, area.Height) / (double)MaxSide);
        using var small = new Drawing.Bitmap(full, (int)(area.Width / _scale), (int)(area.Height / _scale));
        using var stream = new MemoryStream();
        small.Save(stream, Drawing.Imaging.ImageFormat.Png);
        return new TestReply($"Cửa sổ \"{Title(window)}\", ảnh {small.Width}×{small.Height}.", stream.ToArray());
    }

    public TestReply ListElements()
    {
        var window = Window();
        GetWindowRect(window, out var area);
        var text = new StringBuilder($"Cửa sổ \"{Title(window)}\". Mỗi dòng gồm loại, tên và tọa độ:\n");
        var count = 0;
        var visible = new PropertyCondition(AutomationElement.IsOffscreenProperty, false);
        foreach (AutomationElement item in AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, visible))
        {
            try
            {
                var (now, box) = (item.Current, item.Current.BoundingRectangle);
                if (now.Name.Length == 0 && now.ControlType != ControlType.Edit || box.IsEmpty) continue;
                var name = now.Name.Length > 80 ? now.Name[..80] + "…" : now.Name;
                text.Append($"- {now.ControlType.ProgrammaticName["ControlType.".Length..]} \"{name}\" ({(box.X + box.Width / 2 - area.Left) / _scale:0}, {(box.Y + box.Height / 2 - area.Top) / _scale:0}){(now.IsEnabled ? "" : " đang tắt")}\n");
            }
            catch (ElementNotAvailableException) { continue; } // vừa biến mất
            if (++count == MaxElements) break;
        }
        return new TestReply(count == 0 ? "Không đọc được thành phần nào. Hãy dùng screenshot." : text.ToString());
    }

    // ----- Thao tác -----

    public TestReply Click(int x, int y, bool twice)
    {
        Point(x, y);
        for (var i = 0; i < (twice ? 2 : 1); i++) Send(Mouse(MouseDown), Mouse(MouseUp));
        Thread.Sleep(400);
        return new TestReply($"Đã bấm {(twice ? "đúp " : "")}tại ({x}, {y}). {After()}");
    }

    public TestReply Scroll(int x, int y, int steps)
    {
        Point(x, y);
        Send(Mouse(MouseWheel, -120 * Math.Clamp(steps, -20, 20)));
        Thread.Sleep(400);
        return new TestReply("Đã cuộn.");
    }

    public TestReply Type(string text)
    {
        if (text.Length > MaxText) throw new ToolException($"Mỗi lần gõ tối đa {MaxText} ký tự.");
        Activate(Window());
        foreach (var letter in text.Replace("\r", ""))
        {
            CheckFront(); // người dùng chuyển sang cửa sổ khác thì dừng ngay, không gõ nhầm vào đó
            if (letter == '\n') Tap(0x0D);
            else Send(Key(0, letter, Unicode), Key(0, letter, Unicode | KeyUp));
            Thread.Sleep(8);
        }
        Thread.Sleep(200);
        return new TestReply("Đã gõ xong.");
    }

    public TestReply Press(string key)
    {
        var (code, control) = ReadKey(key);
        Activate(Window());
        CheckFront();
        if (control) Send(Key(0x11, 0, 0), Key(code, 0, 0), Key(code, 0, KeyUp), Key(0x11, 0, KeyUp));
        else Tap(code);
        Thread.Sleep(300);
        return new TestReply($"Đã bấm phím {key}. {After()}");
    }

    /// <summary>Chỉ nhận các phím trong danh sách, để không mở được menu của Windows, dán bộ nhớ tạm hay chuyển ứng dụng.</summary>
    internal static (ushort Code, bool Control) ReadKey(string key)
    {
        key = key.Trim().ToLowerInvariant();
        if (key is "ctrl+a" or "ctrl+z" or "ctrl+y") return ((ushort)char.ToUpperInvariant(key[^1]), true);
        if (key.Length == 1 && (key[0] is >= 'a' and <= 'z' or >= '0' and <= '9')) return ((ushort)char.ToUpperInvariant(key[0]), false);
        if (key.Length is 2 or 3 && key[0] == 'f' && int.TryParse(key[1..], out var number) && number is >= 1 and <= 11) return ((ushort)(0x6F + number), false);
        return (key switch
        {
            "enter" => 0x0D, "tab" => 0x09, "escape" or "esc" => 0x1B, "space" => 0x20, "backspace" => 0x08, "delete" => 0x2E,
            "left" => 0x25, "up" => 0x26, "right" => 0x27, "down" => 0x28, "home" => 0x24, "end" => 0x23, "pageup" => 0x21, "pagedown" => 0x22,
            _ => throw new ToolException($"Không hỗ trợ phím {key}.")
        }, false);
    }

    private string After() => FindWindow() is var window && window == 0 ? "Sản phẩm không còn cửa sổ nào." : $"Cửa sổ đang hiện: \"{Title(window)}\".";

    private static void Tap(ushort code) => Send(Key(code, 0, 0), Key(code, 0, KeyUp));

    /// <summary>Đưa chuột tới một điểm trong ảnh chụp, sau khi chắc chắn điểm đó thuộc sản phẩm.</summary>
    private void Point(int x, int y)
    {
        var window = Window();
        GetWindowRect(window, out var area);
        var spot = new Spot { X = area.Left + (int)(x * _scale), Y = area.Top + (int)(y * _scale) };
        if (x < 0 || y < 0 || spot.X >= area.Right || spot.Y >= area.Bottom) throw new ToolException("Tọa độ nằm ngoài cửa sổ sản phẩm. Hãy chụp lại màn hình.");
        Activate(window);
        if (!Owns(GetAncestor(WindowFromPoint(spot), RootWindow))) throw new ToolException("Điểm này đang bị cửa sổ khác che. Hãy chụp lại màn hình rồi thử lại.");
        SetCursorPos(spot.X, spot.Y);
        Thread.Sleep(60);
    }

    private void Activate(nint window)
    {
        SetWindowPos(window, -1, 0, 0, 0, 0, 0x13); // luôn ở trên cùng, không đổi chỗ và cỡ
        if (Owns(GetForegroundWindow())) return;
        Send(new Input()); // Windows chỉ cho đổi cửa sổ phía trước khi chương trình vừa có thao tác
        SetForegroundWindow(window);
        Thread.Sleep(150);
    }

    private void CheckFront()
    {
        if (!Owns(GetForegroundWindow())) throw new ToolException("Người dùng đang dùng cửa sổ khác nên đã dừng thao tác. Hãy bấm vào sản phẩm bằng click rồi thử lại.");
    }

    // ----- Cửa sổ của sản phẩm -----

    private bool Owns(nint window)
    {
        if (window == 0 || _job is null) return false;
        GetWindowThreadProcessId(window, out var id);
        return _job.Contains(id);
    }

    private nint Window() => _job is null ? throw new ToolException("Chưa mở sản phẩm. Hãy dùng open_app trước.")
        : FindWindow() is var window && window != 0 ? window : throw new ToolException("Sản phẩm không còn cửa sổ nào. Có thể nó đã tắt.");

    /// <summary>Cửa sổ nằm trên cùng của sản phẩm, nên hộp thoại của nó được thấy trước.</summary>
    private nint FindWindow()
    {
        nint found = 0;
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || IsIconic(window) || !GetWindowRect(window, out var area) || area.Width < 60 || area.Height < 40 || !Owns(window)) return true;
            found = window;
            return false;
        }, 0);
        return found;
    }

    private static string Title(nint window)
    {
        var text = new StringBuilder(200);
        GetWindowText(window, text, text.Capacity);
        return text.ToString();
    }

    // ----- Lời gọi Windows -----

    private const uint MouseDown = 2, MouseUp = 4, MouseWheel = 0x800, KeyUp = 2, Unicode = 4, RenderFullContent = 2, RootWindow = 2;

    private static Input Mouse(uint flags, int data = 0) => new() { Type = 0, Data = new InputData { Mouse = new MouseData { Flags = flags, Data = data } } };
    private static Input Key(ushort code, ushort letter, uint flags) => new() { Type = 1, Data = new InputData { Key = new KeyData { Code = code, Scan = letter, Flags = flags } } };
    private static void Send(params Input[] inputs) => SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());

    [StructLayout(LayoutKind.Sequential)] private struct Spot { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Area { public int Left, Top, Right, Bottom; public readonly int Width => Right - Left; public readonly int Height => Bottom - Top; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseData { public int X, Y, Data; public uint Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct KeyData { public ushort Code, Scan; public uint Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Explicit)] private struct InputData { [FieldOffset(0)] public MouseData Mouse; [FieldOffset(0)] public KeyData Key; }
    [StructLayout(LayoutKind.Sequential)] private struct Input { public uint Type; public InputData Data; }

    private delegate bool WindowCallback(nint window, nint data);

    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, nint data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Area area);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetWindowTextW")] private static extern int GetWindowText(nint window, StringBuilder text, int size);
    [DllImport("user32.dll")] private static extern bool PrintWindow(nint window, nint target, uint flags);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Spot spot);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint kind);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(nint context);
}
