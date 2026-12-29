using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using AITeam.Models;
using AITeam.Services;

namespace AITeam.Tools;

/// <summary>Phần chung của các công cụ chạy bằng CLI: tìm file, chạy lệnh, đăng nhập bằng lệnh.</summary>
/// <param name="manualPath">Đường dẫn người dùng tự chọn trong Cài đặt, hoặc null.</param>
public abstract partial class CliTool(AppPaths paths, Func<string?> manualPath) : IAiTool
{
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(30);
    private static readonly SemaphoreSlim OneLookup = new(1); // ba thẻ cùng hỏi winget thì lần lượt cho nhẹ máy
    private volatile string? _path, _version;

    public abstract string Id { get; }
    public abstract string DisplayName { get; }
    public virtual string FullName => DisplayName;
    public abstract Uri InstallPage { get; }
    public abstract IReadOnlyList<string> LoginHosts { get; }
    public virtual bool OpensBrowserItself => true;
    public virtual bool CanPollAuthStatus => true;
    public virtual bool CanGenerateImages => false;
    public virtual bool CanRunCommands => false;
    public virtual bool CanTestApps => false;
    public virtual string AccessNote => T($"{DisplayName} vẫn chỉ tạo và sửa file, không chạy lệnh.");

    /// <summary>Lệnh mở nhóm công cụ kiểm thử, dành cho CLI tự chạy.</summary>
    protected (string File, List<string> Arguments) TestCommand(RunRequest request) => Testing.TestServer.Command(request.Folder, paths.Temp);

    /// <summary>Tên lệnh, ví dụ "claude".</summary>
    protected abstract string CommandName { get; }

    /// <summary>Các vị trí cài phổ biến ngoài PATH.</summary>
    protected abstract IEnumerable<string> KnownLocations();

    /// <summary>Mã gói chính thức của hãng trong winget, trình cài đặt có sẵn của Windows.</summary>
    protected virtual string? PackageId => null;

    public bool CanInstall => PackageId is not null;

    /// <summary>
    /// Nhờ winget của Microsoft tải và kiểm tra gói, ứng dụng không tự tải hay tự bung file .exe nào.
    /// Vì vậy file luôn là bản mới nhất của hãng, và không bị phần mềm diệt virus nghi ngờ.
    /// </summary>
    public async Task InstallAsync(bool reinstall, Action<InstallProgress> onProgress, CancellationToken cancel)
    {
        int code;
        try
        {
            code = await RunWingetAsync(InstallArguments(PackageId!, reinstall), onProgress, cancel);

            // Lần trước cài dở: winget ghi là đã cài nhưng file thiếu hoặc hỏng, nên phải cài đè.
            if (code == NothingNewer && !(await FindAsync(cancel)).Installed) code = await RunWingetAsync(InstallArguments(PackageId!, true), onProgress, cancel);
        }
        catch (ToolException)
        {
            throw new ToolException(T("Chưa cài tự động được: winget không chạy được, hoặc mạng quá chậm. Hãy thử lại, hoặc bấm Hướng dẫn để cài từ trang của hãng."));
        }
        if (code is not (0 or NothingNewer))
            throw new ToolException(T($"Chưa cài được {DisplayName} (mã 0x{code:X8}). Hãy kiểm tra mạng rồi thử lại, hoặc bấm Hướng dẫn để cài từ trang của hãng."));
    }

    /// <summary>Mã của winget: đã cài và không có bản mới hơn.</summary>
    private const int NothingNewer = unchecked((int)0x8A15002B);

    public async Task<string?> FindUpdateAsync(CancellationToken cancel = default)
    {
        // Bản cài kiểu khác thì tự cập nhật hoặc có cách riêng, winget không thay được.
        if (PackageId is null || _version is not { } version || _path is not { } path || !(IsBundled(path) || CliLocator.IsFromWinget(path, PackageId))) return null;
        await OneLookup.WaitAsync(cancel);
        try
        {
            var result = await ProcessRunner.RunAsync(new ProcessOptions("winget.exe", VersionArguments(PackageId), WorkFolder), TimeSpan.FromMinutes(1), cancel: cancel);
            return result.ExitCode == 0 ? ToolVersions.Newer(result.Output, version) : null;
        }
        catch (ToolException) { return null; } // không có mạng hay winget thì thôi, lần sau xem lại
        finally { OneLookup.Release(); }
    }

    public async Task UpdateAsync(Action<InstallProgress> onProgress, CancellationToken cancel)
    {
        // Bản kèm bộ cài thì để nguyên, bản winget tải về sẽ được dùng trước nó.
        var bundled = _path is { } path && IsBundled(path);

        // Thay file đang chạy có thể làm hỏng bản cài, và việc ở cửa sổ kia sẽ dừng ngang.
        if (!bundled && IsRunningOnPc())
            throw new ToolException(T($"{DisplayName} đang mở ở một cửa sổ khác trên máy. Hãy đóng nó rồi bấm Cập nhật lại."));
        int code;
        try { code = await RunWingetAsync(bundled ? InstallArguments(PackageId!, force: false) : UpdateArguments(PackageId!), onProgress, cancel); }
        catch (ToolException) { throw new ToolException(T("Chưa cập nhật được: winget không chạy được, hoặc mạng quá chậm. Hãy thử lại sau.")); }
        if (code is not (0 or NothingNewer))
            throw new ToolException(T($"Chưa cập nhật được {DisplayName} (mã 0x{code:X8}). Hãy kiểm tra mạng, đóng các cửa sổ đang dùng {DisplayName} rồi thử lại."));
    }

    /// <summary>Bản chính hãng kèm sẵn trong bộ cài, nằm cạnh S-AITeamwork.exe. Chỉ dùng khi máy không có bản nào khác.</summary>
    protected virtual string BundledFile => Path.Combine(AppContext.BaseDirectory, "cong-cu", Id, CommandName + ".exe");

    private bool IsBundled(string path) => string.Equals(path, BundledFile, StringComparison.OrdinalIgnoreCase);

    private bool IsRunningOnPc()
    {
        if (_path is not { } path) return false;
        var target = CliLocator.RealPath(path);
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(target)))
        {
            using (process)
            {
                try { if (string.Equals(process.MainModule?.FileName, target, StringComparison.OrdinalIgnoreCase)) return true; }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException) { } // vừa thoát, hoặc của tài khoản khác
            }
        }
        return false;
    }

    private Task<int> RunWingetAsync(IReadOnlyList<string> arguments, Action<InstallProgress> onProgress, CancellationToken cancel)
    {
        var progress = new WingetProgress();
        return HiddenTerminal.RunAsync("winget.exe", arguments, WorkFolder,
            line => { if (progress.Read(line) is { } step) onProgress(step); }, TimeSpan.FromMinutes(30), cancel);
    }

    public static IReadOnlyList<string> InstallArguments(string packageId, bool force) =>
    [
        "install", "--id", packageId, "--exact", "--source", "winget", "--silent",
        "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity",
        .. force ? ["--force"] : Array.Empty<string>()
    ];

    public static IReadOnlyList<string> UpdateArguments(string packageId) => ["upgrade", .. InstallArguments(packageId, force: false).Skip(1)];

    /// <summary>Chỉ liệt kê các phiên bản có trong winget, không tải gì.</summary>
    public static IReadOnlyList<string> VersionArguments(string packageId) =>
        ["show", "--id", packageId, "--exact", "--source", "winget", "--versions", "--accept-source-agreements", "--disable-interactivity"];

    public IWinget Winget { get; } = new Winget(paths.Work);

    /// <summary>Địa chỉ script cài đặt chính thức cho Windows.</summary>
    protected abstract Uri VendorScript { get; }

    public string VendorCommand => $"irm {VendorScript} | iex";

    public async Task InstallByVendorAsync(CancellationToken cancel)
    {
        // Script của hãng tự thoát khi lỗi, nên chạy lồng một lớp để cửa sổ còn đó cho người dùng đọc.
        // Font của cửa sổ PowerShell thiếu chữ tiếng Việt, nên câu hỏi viết không dấu.
        var command = $"powershell.exe -NoProfile -Command '{VendorCommand}'; $code = $LASTEXITCODE; "
            + "if ($code) { Read-Host 'Chua cai duoc. Nhan Enter de dong cua so' }; exit $code";
        var code = await VisibleTerminal.RunAsync(command, WorkFolder, cancel);
        if (code != 0) throw new ToolException(T($"Lệnh cài của {DisplayName} chưa xong (mã {code}). Hãy thử lại, hoặc bấm Hướng dẫn để cài từ trang của hãng."));
    }

    protected string WorkFolder => paths.Work;

    public async Task<ToolDetection> DetectAsync(CancellationToken cancel = default)
    {
        var found = await FindAsync(cancel);
        _version = found.Version;
        _path = found.Installed ? found.Path : null; // chỉ đổi khi đã có kết quả, để không ảnh hưởng việc đang chạy
        return found;
    }

    private async Task<ToolDetection> FindAsync(CancellationToken cancel)
    {
        var manual = manualPath();
        if (!string.IsNullOrWhiteSpace(manual) && !File.Exists(manual))
            return new ToolDetection(false, Problem: T($"Không tìm thấy file đã chọn trong Cài đặt: {manual}"));

        if (!string.IsNullOrWhiteSpace(manual)) return await TryVersionAsync(manual, cancel); // file tự chọn thì cài lại không sửa được

        // Máy có thể có vài bản, ví dụ từ npm và từ winget. Bản đầu bị hỏng thì thử bản kế tiếp.
        var files = await Task.Run(() => CliLocator.FindAll(CommandName, KnownLocations()).Where(f => !IsBundled(f)).Take(4)
            .Concat(new[] { BundledFile }.Where(CliLocator.IsRealFile)).ToList(), cancel);
        ToolDetection? broken = null;
        foreach (var file in files)
        {
            var found = await TryVersionAsync(file, cancel);
            if (found.Installed) return found;
            broken ??= found with { Broken = true };
        }
        return broken ?? new ToolDetection(false);
    }

    private async Task<ToolDetection> TryVersionAsync(string path, CancellationToken cancel)
    {
        try
        {
            var result = await RunAsync(path, ["--version"], cancel);
            if (result.ExitCode != 0)
                return new ToolDetection(false, Path: path, Problem: T($"{CommandName} có trên máy nhưng không chạy được (mã {result.ExitCode})."));
            var version = VersionNumber().Match(result.Output);
            return new ToolDetection(true, version.Success ? version.Value : null, path);
        }
        catch (ToolException e)
        {
            return new ToolDetection(false, Path: path, Problem: e.Message);
        }
    }

    public async Task<AuthStatus> GetAuthStatusAsync(CancellationToken cancel = default)
    {
        try { return await ReadAuthStatusAsync(cancel); }
        catch (ToolException e) { return new AuthStatus(AuthState.Unknown, Problem: e.Message); }
    }

    protected abstract Task<AuthStatus> ReadAuthStatusAsync(CancellationToken cancel);
    public abstract Task LoginAsync(Action<LoginUpdate> onUpdate, CancellationToken cancel);
    public abstract Task LogoutAsync(CancellationToken cancel = default);
    public abstract Task<Quota> GetQuotaAsync(CancellationToken cancel = default);

    public virtual Task<IReadOnlyList<ModelInfo>> ListModelsAsync(CancellationToken cancel = default) =>
        Task.FromResult<IReadOnlyList<ModelInfo>>([]);

    public virtual IReadOnlyList<string> BuildModelArguments(ToolChoice choice, ModelInfo? model)
    {
        var arguments = new List<string>();
        if (choice.Model is not null) arguments.AddRange(["--model", CheckModelName(choice.Model)]);
        if (choice.Effort is not null) arguments.AddRange(["--effort", CheckModelName(choice.Effort)]);
        return arguments;
    }

    /// <summary>Tên mô hình có thể do người dùng tự nhập, nên chỉ cho các ký tự an toàn và không bắt đầu bằng dấu "-".</summary>
    public static bool IsValidModelName(string name) => ModelName().IsMatch(name);

    protected static string CheckModelName(string name) =>
        IsValidModelName(name) ? name : throw new ToolException(T($"Tên mô hình hoặc mức không hợp lệ: {name}"));

    // ----- Chạy yêu cầu -----

    protected abstract IReadOnlyList<string> BuildRunArguments(RunRequest request);

    /// <summary>Nội dung gửi qua stdin. Yêu cầu của người dùng không bao giờ nằm trong tham số dòng lệnh.</summary>
    protected virtual string BuildInput(RunRequest request) => request.Prompt;

    protected abstract IRunParser CreateParser(RunRequest request);

    /// <summary>Ảnh mà CLI tự lưu ngoài thư mục làm việc trong phiên này.</summary>
    protected virtual IReadOnlyList<string> FindImages(string sessionId) => [];

    public abstract bool CanReadAttachment(string file);

    public async Task<RunResult> RunAsync(RunRequest request, Action<AiEvent> onEvent, CancellationToken cancel)
    {
        if (!Directory.Exists(request.Folder)) throw new ToolException(T("Không tìm thấy thư mục dự án."));
        var options = new ProcessOptions(RequirePath(), BuildRunArguments(request), request.Folder) { TempFolder = paths.Temp };
        var parser = CreateParser(request);
        var errors = new StringBuilder();
        string? session = null;

        void Receive(string line)
        {
            if (!JsonLines.TryParse(line, out var json)) return; // không phải sự kiện, bỏ qua
            foreach (var item in parser.Read(json))
            {
                if (item is SessionStarted started) session = started.SessionId;
                onEvent(item);
            }
        }

        using var child = ChildProcess.Start(options, Receive, line =>
        {
            lock (errors)
                if (errors.Length < 4000) errors.AppendLine(line);
        });
        var writing = child.WriteAndCloseAsync(BuildInput(request)); // không chờ, để vẫn hủy được khi CLI không đọc stdin
        var exitCode = await child.WaitAsync(cancel).ConfigureAwait(false);
        await Task.WhenAny(writing, Task.Delay(500, CancellationToken.None)).ConfigureAwait(false);
        RunResult result;
        lock (errors) result = parser.Finish(exitCode, errors.ToString().Trim());
        return request.Task == AiTask.Image && session is not null ? result with { Images = FindImages(session) } : result;
    }

    protected virtual string RequirePath() => _path ?? throw new ToolException(T($"Chưa tìm thấy {DisplayName} trên máy."));

    protected Task<ProcessResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancel) =>
        RunAsync(RequirePath(), arguments, cancel);

    private Task<ProcessResult> RunAsync(string path, IReadOnlyList<string> arguments, CancellationToken cancel) =>
        ProcessRunner.RunAsync(new ProcessOptions(path, arguments, WorkFolder), CommandTimeout, cancel: cancel);

    protected async Task LogoutByCommandAsync(IReadOnlyList<string> arguments, CancellationToken cancel)
    {
        var result = await RunAsync(arguments, cancel);
        if (result.ExitCode != 0) throw new ToolException(T($"{DisplayName} không đăng xuất được (mã {result.ExitCode})."));
    }

    /// <summary>
    /// Chạy lệnh đăng nhập của CLI và chờ nó kết thúc. Không ghi nội dung in ra vào nhật ký,
    /// vì liên kết đăng nhập có thể chứa mã tạm thời.
    /// </summary>
    protected async Task LoginByCommandAsync(IReadOnlyList<string> arguments, Action<LoginUpdate> onUpdate, CancellationToken cancel)
    {
        ChildProcess? child = null;
        var text = new StringBuilder();
        Uri? sentUrl = null;
        var askedForCode = false;

        void Receive(string chunk)
        {
            LoginUpdate? update = null;
            lock (text)
            {
                if (text.Length > 20_000) text.Remove(0, 10_000);
                text.Append(chunk);
                var plain = LoginText.Clean(text.ToString());
                var url = LoginText.FindUrl(plain);
                var needsCode = LoginText.AsksForCode(plain);
                if ((url is not null && url != sentUrl) || (needsCode && !askedForCode))
                {
                    sentUrl = url;
                    askedForCode = needsCode;
                    update = new LoginUpdate(url, needsCode ? SubmitAsync : null);
                }
            }
            if (update is not null) onUpdate(update);
        }

        Task SubmitAsync(string code) => child?.WriteLineAsync(code.Trim()) ?? Task.CompletedTask;

        using (child = ChildProcess.Start(
            new ProcessOptions(RequirePath(), arguments, WorkFolder) { RawOutput = true, ReleaseChildren = true }, Receive, Receive))
        {
            var exitCode = await child.WaitAsync(cancel);
            if (exitCode != 0) throw new ToolException(T($"{DisplayName} chưa đăng nhập được (mã {exitCode}). Hãy thử lại."));
        }
    }

    [GeneratedRegex(@"\d+\.\d+\.\d+\S*")]
    private static partial Regex VersionNumber();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._:/\[\]-]{0,119}$")]
    private static partial Regex ModelName();
}

/// <summary>So sánh số phiên bản.</summary>
public static partial class ToolVersions
{
    /// <summary>Tìm số lớn nhất trong danh sách mỗi dòng một phiên bản. Bản thử nghiệm (có thêm chữ) được bỏ qua.</summary>
    /// <returns>Null nếu không lớn hơn bản đang dùng, hoặc không đọc được.</returns>
    public static string? Newer(string list, string current)
    {
        if (!Version.TryParse(Leading().Match(current).Value, out var installed)) return null;
        var latest = list.Split('\n').Select(l => l.Trim()).Where(l => Plain().IsMatch(l)).Select(Version.Parse).Max();
        return latest > installed ? latest.ToString() : null;
    }

    [GeneratedRegex(@"^\d{1,8}(\.\d{1,8}){2}")] private static partial Regex Leading();
    [GeneratedRegex(@"^\d{1,8}(\.\d{1,8}){2}$")] private static partial Regex Plain();
}

/// <summary>Đọc chữ do lệnh đăng nhập in ra.</summary>
public static partial class LoginText
{
    public static string Clean(string text) => ControlCodes().Replace(text, "");

    /// <summary>Chỉ nhận liên kết đã in trọn vẹn, tức là có khoảng trắng hoặc xuống dòng theo sau.</summary>
    public static Uri? FindUrl(string text)
    {
        var match = Link().Match(text);
        return match.Success && Uri.TryCreate(match.Value, UriKind.Absolute, out var url) ? url : null;
    }

    public static bool AsksForCode(string text) => CodePrompt().IsMatch(text);

    [GeneratedRegex(@"\x1B\][^\x07\x1B]*(\x07|\x1B\\)|\x1B\[[0-?]*[ -/]*[@-~]|\x1B[@-Z\\-_]")]
    private static partial Regex ControlCodes();

    [GeneratedRegex(@"https://[^\s""'<>]+(?=\s)")]
    private static partial Regex Link();

    [GeneratedRegex(@"(paste|enter)\b[^\r\n]{0,40}\bcode\b", RegexOptions.IgnoreCase)]
    private static partial Regex CodePrompt();
}

/// <summary>Tìm CLI trên máy. Ưu tiên file .exe thật hơn file .cmd do npm tạo.</summary>
public static class CliLocator
{
    public static string? Find(string command, IEnumerable<string> knownLocations) => FindAll(command, knownLocations).FirstOrDefault();

    /// <summary>Mọi bản có trên máy, theo thứ tự ưu tiên.</summary>
    public static IEnumerable<string> FindAll(string command, IEnumerable<string> knownLocations)
    {
        var folders = PathFolders().ToList();
        return folders.Select(f => Path.Combine(f, command + ".exe"))
            .Concat(knownLocations)
            .Concat(folders.Select(f => Path.Combine(f, command + ".cmd")))
            .Where(IsRealFile)
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>File .exe nằm bên trong gói npm, theo thứ tự mới nhất trước.</summary>
    public static IEnumerable<string> InNpmPackage(string package, string fileName) =>
        Search(Path.Combine(Folder(Environment.SpecialFolder.ApplicationData), "npm", "node_modules", package), fileName, depth: 9);

    public static IEnumerable<string> Search(string folder, string fileName, int depth)
    {
        if (!Directory.Exists(folder)) return [];
        var options = new EnumerationOptions { RecurseSubdirectories = depth > 0, MaxRecursionDepth = depth, IgnoreInaccessible = true };
        return Directory.EnumerateFiles(folder, fileName, options).OrderByDescending(File.GetLastWriteTimeUtc);
    }

    public static string Folder(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);

    /// <summary>Đọc cả PATH mới nhất của Windows, để thấy CLI vừa cài mà không phải mở lại ứng dụng.</summary>
    private static IEnumerable<string> PathFolders() =>
        new[] { EnvironmentVariableTarget.Process, EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine }
            .Select(t => Environment.GetEnvironmentVariable("PATH", t) ?? "")
            .SelectMany(p => p.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(p => Environment.ExpandEnvironmentVariables(p.Trim('"')))
            .Where(p => Path.IsPathFullyQualified(p) && p.IndexOfAny(Path.GetInvalidPathChars()) < 0)
            .Distinct(StringComparer.OrdinalIgnoreCase);

    private static string WingetPackages => Path.Combine(Folder(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Packages");

    /// <summary>File này có phải bản do winget cài cho riêng tài khoản này không.</summary>
    public static bool IsFromWinget(string path, string packageId, string? root = null) =>
        RealPath(path).StartsWith(Path.Combine(root ?? WingetPackages, packageId + "_"), StringComparison.OrdinalIgnoreCase);

    /// <summary>Lối tắt thì trả về file đích.</summary>
    public static string RealPath(string path)
    {
        try { return new FileInfo(path).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? Path.GetFullPath(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Path.GetFullPath(path); }
    }

    /// <summary>File do winget cài, tính cả khi winget không tạo được lối tắt trong PATH.</summary>
    public static IEnumerable<string> InWinget(string packageId, string fileName, string? root = null)
    {
        root ??= WingetPackages;
        return Directory.Exists(root)
            ? Directory.EnumerateDirectories(root, packageId + "_*").SelectMany(folder => Search(folder, fileName, depth: 0))
            : [];
    }

    /// <summary>Lối tắt do winget tạo có kích thước 0 nên phải xem file đích. Bí danh rỗng của Microsoft Store thì bỏ qua.</summary>
    public static bool IsRealFile(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return false;
            return file.Length > 0 || file.ResolveLinkTarget(returnFinalTarget: true) is FileInfo { Exists: true, Length: > 0 };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
