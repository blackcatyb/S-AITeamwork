using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using AITeam.Models;

namespace AITeam.Services;

/// <summary>Một bản phát hành trên GitHub mới hơn bản đang dùng.</summary>
/// <param name="Sha256">Mã do GitHub tính cho bộ cài, dùng để biết file tải về có nguyên vẹn không.</param>
/// <param name="Notes">Nội dung phát hành, viết bằng cả hai ngôn ngữ.</param>
public sealed record AppRelease(string Version, Uri Installer, long Size, string Sha256, string Notes)
{
    public string FileName => $"S-AITeamwork-Setup-{Version}.exe";

    public bool IsNewerThan(string current) =>
        System.Version.TryParse(Version, out var mine) && System.Version.TryParse(current, out var other) && mine > other;

    /// <summary>Các gạch đầu dòng ở phần của một ngôn ngữ. Không tách được thì trả về chữ rỗng.</summary>
    public string Changes(bool english)
    {
        var lines = Notes.Replace("\r", "").Split('\n')
            .SkipWhile(l => l.Trim() != (english ? "## English" : "## Tiếng Việt")).Skip(1)
            .TakeWhile(l => !l.StartsWith("## ") && !l.StartsWith("---"))
            .Where(l => l.StartsWith("- ")).Take(8).Select(l => "• " + l[2..].Replace("**", "").Replace("`", ""));
        return string.Join('\n', lines);
    }
}

/// <param name="Done">Số byte đã có, tính cả phần tải từ lần trước.</param>
/// <param name="Waiting">Đang mất mạng, chờ để tải tiếp.</param>
public readonly record struct DownloadProgress(long Done, bool Waiting = false);

/// <summary>Nơi lấy bản mới của chính ứng dụng. Tách riêng để giả lập và kiểm thử không phải dùng mạng.</summary>
public interface IUpdateSource
{
    /// <summary>Bản phát hành mới nhất có bộ cài dùng được, hoặc null. Lỗi mạng thì ném ToolException.</summary>
    Task<AppRelease?> LatestAsync(CancellationToken cancel = default);

    /// <summary>Tải bộ cài vào <paramref name="file"/>. Đã có một phần (xem UpdateFile.Partial) thì chỉ tải phần còn lại.</summary>
    Task DownloadAsync(AppRelease release, string file, IProgress<DownloadProgress> progress, CancellationToken cancel);
}

/// <summary>Đọc trang phát hành công khai trên GitHub. Không đăng nhập và không gửi thông tin nào của người dùng.</summary>
public sealed partial class GitHubUpdates(HttpMessageHandler? handler = null, Func<TimeSpan, CancellationToken, Task>? wait = null) : IUpdateSource
{
    private static readonly Uri Latest = new("https://api.github.com/repos/blackcatyb/S-AITeamwork/releases/latest");
    private const string Files = "https://github.com/blackcatyb/S-AITeamwork/releases/download/";
    private static readonly TimeSpan Stall = TimeSpan.FromSeconds(30);

    /// <summary>Khoảng nghỉ giữa các lần thử khi mất mạng, tổng cộng khoảng 10 phút. Nhận thêm được dữ liệu thì tính lại từ đầu.</summary>
    private static readonly IReadOnlyList<TimeSpan> Waits = [.. new[] { 2, 5, 10, 20 }.Concat(Enumerable.Repeat(30, 19)).Select(s => TimeSpan.FromSeconds(s))];

    private readonly HttpClient _http = Create(handler);
    private readonly Func<TimeSpan, CancellationToken, Task> _wait = wait ?? Task.Delay;

    private static HttpClient Create(HttpMessageHandler? handler)
    {
        var http = handler is null ? new HttpClient() : new HttpClient(handler);
        http.Timeout = TimeSpan.FromSeconds(30); // khi tải file thì chỉ tính tới lúc bắt đầu nhận
        http.MaxResponseContentBufferSize = 4 << 20;
        http.DefaultRequestHeaders.UserAgent.ParseAdd("S-AITeamwork"); // GitHub bắt buộc có tên phần mềm
        return http;
    }

    public async Task<AppRelease?> LatestAsync(CancellationToken cancel = default)
    {
        try
        {
            using var response = await _http.GetAsync(Latest, cancel);
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            if (!response.IsSuccessStatusCode) throw Busy(response);
            return Parse(await response.Content.ReadAsStringAsync(cancel));
        }
        catch (Exception e) when (IsNetwork(e, cancel)) { throw new ToolException(T("Không kết nối được GitHub. Hãy kiểm tra mạng rồi thử lại.")); }
    }

    /// <summary>Chỉ nhận bộ cài đúng tên, đúng kho của ứng dụng và có mã SHA-256. Thiếu một thứ thì coi như chưa có bản mới.</summary>
    public static AppRelease? Parse(string json)
    {
        if (!JsonLines.TryParse(json, out var root)) return null;
        if (root.Get("draft") is { ValueKind: JsonValueKind.True } || root.Get("prerelease") is { ValueKind: JsonValueKind.True }) return null;
        if (root.GetText("tag_name") is not { } tag || !Tag().IsMatch(tag)) return null;
        if (root.Get("assets") is not { ValueKind: JsonValueKind.Array } assets) return null;
        var version = tag[1..];
        foreach (var asset in assets.EnumerateArray())
        {
            var release = new AppRelease(version, new Uri($"{Files}{tag}/S-AITeamwork-Setup-{version}.exe"), (long)(asset.GetNumber("size") ?? 0),
                (asset.GetText("digest") ?? "").Replace("sha256:", ""), root.GetText("body") ?? "");
            if (asset.GetText("name") == release.FileName && asset.GetText("state") == "uploaded" && release.Size > 0
                && Hash().IsMatch(release.Sha256) && asset.GetText("browser_download_url") == release.Installer.AbsoluteUri) return release;
        }
        return null;
    }

    /// <summary>
    /// Tải vào file .part cạnh <paramref name="file"/>, đủ rồi mới đổi tên. Mất mạng thì chờ rồi tải tiếp phần còn lại.
    /// Chờ mãi không được, người dùng bấm Hủy hoặc tắt ứng dụng thì file .part vẫn còn, lần gọi sau tải nốt từ đó.
    /// </summary>
    public async Task DownloadAsync(AppRelease release, string file, IProgress<DownloadProgress> progress, CancellationToken cancel)
    {
        var part = UpdateFile.Partial(file, release);
        await using (var target = new FileStream(part, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read, 1 << 16, useAsync: true))
        {
            target.Seek(0, SeekOrigin.End);
            var (canResume, failures) = (true, 0);
            while (target.Position < release.Size)
            {
                var before = target.Position;
                progress.Report(new(before));
                try
                {
                    if (await ReceiveAsync(release, target, canResume, progress, cancel)) continue;
                    target.SetLength(0); // máy chủ không cho tải tiếp, đành tải lại từ đầu
                    canResume = false;
                }
                catch (ConnectionLostException)
                {
                    if (target.Position > before) failures = 0;
                    if (failures >= Waits.Count) throw new ToolException(T("Mất kết nối khi đang tải. Phần đã tải được giữ lại, khi có mạng hãy bấm Tải tiếp ở cột trái."));
                    progress.Report(new(target.Position, Waiting: true));
                    await _wait(Waits[failures++], cancel);
                }
            }
        }
        File.Move(part, file, overwrite: true); // bước kiểm tra mã SHA-256 sẽ loại nếu có gì sai
    }

    /// <summary>Một lần kết nối, nhận tới khi hết. Trả về false nếu máy chủ không gửi đúng phần còn thiếu.</summary>
    private async Task<bool> ReceiveAsync(AppRelease release, FileStream target, bool canResume, IProgress<DownloadProgress> progress, CancellationToken cancel)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancel); // mạng đứng im quá lâu thì coi như mất, chậm mà vẫn chạy thì chờ
        using var request = new HttpRequestMessage(HttpMethod.Get, release.Installer);
        var start = canResume ? target.Position : 0;
        if (start > 0) request.Headers.Range = new RangeHeaderValue(start, null);

        using var response = await Network(() => _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel), cancel);
        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable) return false;
        if ((int)response.StatusCode >= 500) throw new ConnectionLostException();
        if (!response.IsSuccessStatusCode) throw Busy(response);
        if (response.StatusCode == HttpStatusCode.PartialContent)
        {
            if (response.Content.Headers.ContentRange is not { } range || range.From != start || (range.Length ?? release.Size) != release.Size) return false;
        }
        else target.SetLength(0); // gửi lại cả file

        await using var source = await Network(() => response.Content.ReadAsStreamAsync(cancel), cancel);
        var buffer = new byte[1 << 17];
        while (target.Position < release.Size)
        {
            idle.CancelAfter(Stall);
            var read = await Network(() => source.ReadAsync(buffer, idle.Token).AsTask(), cancel);
            if (read == 0) throw new ConnectionLostException();
            await target.WriteAsync(buffer.AsMemory(0, read), cancel);
            progress.Report(new(target.Position));
        }
        return true;
    }

    private sealed class ConnectionLostException : Exception;

    /// <summary>Chỉ bọc các bước dùng mạng, để lỗi ghi đĩa không bị hiểu nhầm là mất mạng.</summary>
    private static async Task<TResult> Network<TResult>(Func<Task<TResult>> step, CancellationToken cancel)
    {
        try { return await step(); }
        catch (Exception e) when (e is IOException || IsNetwork(e, cancel)) { throw new ConnectionLostException(); }
    }
    private static ToolException Busy(HttpResponseMessage response) => new(T($"GitHub chưa trả lời được (mã {(int)response.StatusCode}). Hãy thử lại sau."));

    /// <summary>Hết giờ cũng ném OperationCanceledException, chỉ khác ở chỗ người dùng không bấm Hủy.</summary>
    private static bool IsNetwork(Exception e, CancellationToken cancel) =>
        e is HttpRequestException or HttpIOException || (e is OperationCanceledException && !cancel.IsCancellationRequested);

    [GeneratedRegex(@"^v\d{1,5}\.\d{1,5}\.\d{1,5}$")] private static partial Regex Tag();
    [GeneratedRegex("^[0-9a-fA-F]{64}$")] private static partial Regex Hash();
}

public static class UpdateFile
{
    /// <summary>File đang tải dở. Tên có mã của bộ cài, nên không bao giờ ghép nhầm hai bản khác nhau.</summary>
    public static string Partial(string file, AppRelease release) => $"{file}.{release.Sha256[..12]}.part";

    /// <summary>
    /// Kiểm tra bộ cài đúng dung lượng và mã SHA-256, rồi giữ file mở để không chương trình nào sửa được cho tới lúc chạy.
    /// Sai thì xóa file và ném ToolException.
    /// </summary>
    public static FileStream OpenVerified(string file, AppRelease release)
    {
        var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length == release.Size && Convert.ToHexString(SHA256.HashData(stream)).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase)) return stream;
        stream.Dispose();
        File.Delete(file);
        throw new ToolException(T("File tải về không khớp với bản trên GitHub nên đã bị xóa, chưa cài gì cả. Hãy thử lại."));
    }

    /// <summary>Bản do bộ cài đặt vào máy có file gỡ cài đặt nằm cạnh. Bản chạy từ thư mục khác thì không.</summary>
    public static bool IsInstalled(string executable) => File.Exists(Path.Combine(Path.GetDirectoryName(executable)!, "unins000.exe"));

    /// <summary>
    /// Bản đã cài: cài đè, chỉ hiện thanh tiến độ. <paramref name="reopen"/> thì cài xong bộ cài mở lại ứng dụng (xem CAPNHAT trong S-AITeamwork.iss).
    /// Bản chưa cài: mở bộ cài như bình thường để người dùng chọn nơi cài.
    /// </summary>
    public static IReadOnlyList<string> Arguments(bool installed, bool reopen, string language) =>
        !installed ? ["/SP-", "/NORESTART", $"/LANG={language}"]
        : reopen ? ["/SP-", "/SILENT", "/NORESTART", "/CAPNHAT=1", $"/LANG={language}"]
        : ["/SP-", "/SILENT", "/NORESTART", $"/LANG={language}"];
}

public enum MockUpdate { None, Available, BadFile, Drops, Offline }

/// <summary>Bản mới giả, không dùng mạng.</summary>
public sealed class MockUpdates : IUpdateSource
{
    private static readonly byte[] Content = new byte[1 << 20];

    public MockUpdate Scenario { get; set; }
    public TimeSpan Step { get; init; } = TimeSpan.FromMilliseconds(250);

    public Task<AppRelease?> LatestAsync(CancellationToken cancel = default) => Scenario switch
    {
        MockUpdate.None => Task.FromResult<AppRelease?>(null),
        MockUpdate.Offline => throw new ToolException(T("Không kết nối được GitHub. Hãy kiểm tra mạng rồi thử lại.")),
        _ => Task.FromResult<AppRelease?>(new("99.0.0", new Uri("https://example.com/"), Content.Length, Convert.ToHexString(SHA256.HashData(Content)),
            "## English\n\n- **New** feature for this simulation\n- Faster start\n\n## Tiếng Việt\n\n- Chức năng **mới** của bản giả lập\n- Mở nhanh hơn\n"))
    };

    public async Task DownloadAsync(AppRelease release, string file, IProgress<DownloadProgress> progress, CancellationToken cancel)
    {
        const int Steps = 16;
        var part = UpdateFile.Partial(file, release);
        await using (var target = new FileStream(part, FileMode.OpenOrCreate))
        {
            target.Seek(0, SeekOrigin.End);
            var resumed = target.Position > 0;
            while (target.Position < Content.Length)
            {
                await Task.Delay(Step, cancel);
                await target.WriteAsync(Content.AsMemory(0, Content.Length / Steps), cancel);
                progress.Report(new(target.Position));
                if (Scenario != MockUpdate.Drops || resumed || target.Position < Content.Length / 2) continue;
                progress.Report(new(target.Position, Waiting: true));
                await Task.Delay(Step * 12, cancel);
                throw new ToolException(T("Mất kết nối khi đang tải. Phần đã tải được giữ lại, khi có mạng hãy bấm Tải tiếp ở cột trái."));
            }
            if (Scenario == MockUpdate.BadFile)
            {
                target.Position = 0;
                target.WriteByte(1);
            }
        }
        File.Move(part, file, overwrite: true);
    }
}
