using System.IO;
using System.Net;
using System.Net.Http;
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

/// <summary>Nơi lấy bản mới của chính ứng dụng. Tách riêng để giả lập và kiểm thử không phải dùng mạng.</summary>
public interface IUpdateSource
{
    /// <summary>Bản phát hành mới nhất có bộ cài dùng được, hoặc null. Lỗi mạng thì ném ToolException.</summary>
    Task<AppRelease?> LatestAsync(CancellationToken cancel = default);

    /// <summary>Tải bộ cài vào <paramref name="file"/>, báo số byte đã tải.</summary>
    Task DownloadAsync(AppRelease release, string file, IProgress<long> progress, CancellationToken cancel);
}

/// <summary>Đọc trang phát hành công khai trên GitHub. Không đăng nhập và không gửi thông tin nào của người dùng.</summary>
public sealed partial class GitHubUpdates(HttpMessageHandler? handler = null) : IUpdateSource
{
    private static readonly Uri Latest = new("https://api.github.com/repos/blackcatyb/S-AITeamwork/releases/latest");
    private const string Files = "https://github.com/blackcatyb/S-AITeamwork/releases/download/";
    private static readonly TimeSpan Stall = TimeSpan.FromSeconds(60);

    private readonly HttpClient _http = Create(handler);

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

    public async Task DownloadAsync(AppRelease release, string file, IProgress<long> progress, CancellationToken cancel)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancel); // mạng đứng im quá lâu thì dừng, chậm mà vẫn chạy thì chờ
        try
        {
            using var response = await _http.GetAsync(release.Installer, HttpCompletionOption.ResponseHeadersRead, cancel);
            if (!response.IsSuccessStatusCode) throw Busy(response);
            await using var source = await response.Content.ReadAsStreamAsync(cancel);
            await using var target = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
            var buffer = new byte[1 << 17];
            long done = 0;
            while (true)
            {
                idle.CancelAfter(Stall);
                var read = await source.ReadAsync(buffer, idle.Token);
                if (read == 0) break;
                done += read;
                if (done > release.Size) break; // dài hơn GitHub báo thì chắc chắn sai, bước kiểm tra sẽ loại
                await target.WriteAsync(buffer.AsMemory(0, read), cancel);
                progress.Report(done);
            }
        }
        catch (Exception e) when (IsNetwork(e, cancel)) { throw new ToolException(T("Mất kết nối khi đang tải. Hãy kiểm tra mạng rồi thử lại.")); }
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

public enum MockUpdate { None, Available, BadFile, Offline }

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

    public async Task DownloadAsync(AppRelease release, string file, IProgress<long> progress, CancellationToken cancel)
    {
        const int Steps = 16;
        await using var target = new FileStream(file, FileMode.Create);
        for (var i = 1; i <= Steps; i++)
        {
            await Task.Delay(Step, cancel);
            await target.WriteAsync(Content.AsMemory(0, Content.Length / Steps), cancel);
            progress.Report(target.Position);
        }
        if (Scenario != MockUpdate.BadFile) return;
        target.Position = 0;
        target.WriteByte(1);
    }
}
