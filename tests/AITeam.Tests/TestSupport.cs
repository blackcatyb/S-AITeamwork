using AITeam.Models;
using AITeam.Services;
using AITeam.ViewModels;

using System.Windows.Threading;

namespace AITeam.Tests;

/// <summary>Thư mục tạm, có dấu cách và tiếng Việt để thử luôn đường dẫn kiểu này.</summary>
public sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateDirectory(
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"AI Team thử nghiệm {Guid.NewGuid():N}")).FullName;

    public string Sub(string name) => Directory.CreateDirectory(System.IO.Path.Combine(Path, name)).FullName;

    /// <summary>
    /// Windows có thể nhả thư mục chậm một chút sau khi tiến trình bị tắt, nên thử lại tối đa 2 giây.
    /// Lâu hơn nghĩa là còn tiến trình sót, khi đó kiểm thử phải hỏng.
    /// </summary>
    public void Dispose()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Delete(Path, recursive: true);
                return;
            }
            catch (IOException) when (attempt < 40)
            {
                Thread.Sleep(50);
            }
        }
    }
}

/// <summary>Hộp thoại giả, trả lời theo giá trị đặt sẵn.</summary>
internal sealed class FakeDialogs : IDialogs
{
    public int Answer { get; set; }
    public string? Text { get; set; }
    public NewProjectResult? Project { get; set; }
    public List<string> Asked { get; } = [];
    public int BroughtToFront { get; private set; }

    public NewProjectResult? NewProject(AppSettings settings) => Project;
    public string? PickFolder(string title) => null;
    /// <summary>Trả lời riêng theo tiêu đề hộp thoại. Không có thì dùng Answer.</summary>
    public Dictionary<string, int> Answers { get; } = [];
    public List<string> Messages { get; } = [];
    public List<string> Recycled { get; } = [];
    public IReadOnlyList<DiffLine>? Diff { get; private set; }
    public List<string> Opened { get; } = [];

    /// <summary>Thùng rác giả: ghi lại nội dung rồi mới bỏ file.</summary>
    public void Recycle(IReadOnlyList<string> files)
    {
        foreach (var file in files)
        {
            if (Directory.Exists(file))
            {
                Recycled.AddRange(Directory.GetFiles(file, "*", SearchOption.AllDirectories).Order()
                    .Select(f => $"{Path.GetRelativePath(file, f)}={(f.EndsWith("ban-ke.json") ? "" : File.ReadAllText(f))}"));
                Directory.Delete(file, recursive: true);
                continue;
            }
            Recycled.Add($"{Path.GetFileName(file)}={File.ReadAllText(file)}");
            File.Delete(file);
        }
    }

    public int Ask(string title, string message, params string[] buttons)
    {
        Asked.Add(title);
        Messages.Add(message);
        return Answers.GetValueOrDefault(title, Answer);
    }

    public void OpenFile(string file) => Opened.Add("mở " + Path.GetFileName(file));
    public void ViewText(string file) => Opened.Add("xem " + Path.GetFileName(file));
    public IReadOnlyList<string> PickFiles(string title) => [];
    public void ShowDiff(string title, string note, IReadOnlyList<DiffLine> lines) => Diff = lines;
    public void NotifyFinished() { }
    public List<string> Notified { get; } = [];
    public void Notify(string text) => Notified.Add(text);
    public string? Shown { get; private set; }
    public List<string> Texts { get; } = [];
    public void ShowText(string title, string markdown)
    {
        Shown = markdown;
        Texts.Add(title + "\n" + markdown);
    }

    /// <summary>Việc người dùng làm trong cửa sổ sửa phân công. Null nghĩa là bấm Hủy.</summary>
    public Action<TeamEditViewModel>? EditingTeam { get; set; }
    public bool EditTeam(TeamEditViewModel edit)
    {
        EditingTeam?.Invoke(edit);
        return EditingTeam is not null;
    }
    public string? AskText(string title, string label, string value) => Text;
    public void ShowSettings(BackupListViewModel backups, AppUpdateViewModel update) { }
    public bool HasOpenWindow { get; set; }
    public bool IsOutOfSight { get; set; }
    public List<string> Installers { get; } = [];
    public List<string> OnExit { get; } = [];
    public void StartInstallerOnExit(string file)
    {
        if (InstallerProblem is not null) throw new ToolException(InstallerProblem);
        OnExit.Add(Path.GetFileName(file));
    }
    public string? InstallerProblem { get; set; }
    public bool StartInstaller(string file)
    {
        if (InstallerProblem is not null) throw new ToolException(InstallerProblem);
        Installers.Add($"{Path.GetFileName(file)} {new FileInfo(file).Length}");
        return true;
    }
    public void OpenFolder(string folder) { }
    public List<Uri> Pages { get; } = [];
    public void OpenWebPage(Uri page) => Pages.Add(page);
    public void BringToFront() => BroughtToFront++;
}

/// <summary>Chạy kiểm thử trên một luồng giao diện, đúng như ứng dụng thật.</summary>
internal static class Ui
{
    public static Task Run(Func<Task> test)
    {
        var done = new TaskCompletionSource();
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try { await test(); done.SetResult(); }
                catch (Exception e) { done.SetException(e); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        return done.Task;
    }
}