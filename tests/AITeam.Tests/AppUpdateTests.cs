using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using AITeam.Models;
using AITeam.Services;
using AITeam.ViewModels;

namespace AITeam.Tests;

/// <summary>Cập nhật chính ứng dụng từ GitHub. Không bài nào dùng mạng thật.</summary>
public sealed class AppUpdateTests
{
    private static readonly byte[] Setup = [.. Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7))];
    private static readonly string SetupHash = Convert.ToHexString(SHA256.HashData(Setup)).ToLowerInvariant();

    private static string Json(string tag = "v2.0.0", string name = "S-AITeamwork-Setup-2.0.0.exe", string? digest = null, string state = "uploaded",
        string repository = "blackcatyb/S-AITeamwork", string flags = "\"draft\":false,\"prerelease\":false") =>
        $$"""{"tag_name":"{{tag}}",{{flags}},"body":"## English\r\n\r\n- New **thing**\r\n\r\n**Install:** x\r\n\r\n## Tiếng Việt\r\n\r\n- Thứ **mới**\r\n- `Hai`\r\n\r\n---\r\n\r\n- không lấy","assets":[{"name":"khac.zip","size":5},{"name":"{{name}}","size":{{Setup.Length}},"state":"{{state}}","digest":"{{digest ?? "sha256:" + SetupHash}}","browser_download_url":"https://github.com/{{repository}}/releases/download/{{tag}}/{{name}}"}]}""";

    private sealed class Server(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Requests.Add(request);
            return Task.FromResult(answer(request));
        }
    }

    // ----- Đọc trang phát hành -----

    [Fact]
    public void Doc_dung_ban_phat_hanh_va_noi_dung_theo_ngon_ngu()
    {
        var release = GitHubUpdates.Parse(Json())!;
        Assert.Equal(("2.0.0", (long)Setup.Length, SetupHash), (release.Version, release.Size, release.Sha256));
        Assert.Equal("• Thứ mới\n• Hai", release.Changes(english: false));
        Assert.Equal("• New thing", release.Changes(english: true));
    }

    [Theory]
    [InlineData("1.18.0", true)]
    [InlineData("1.9.9", true)]
    [InlineData("2.0.0", false)]
    [InlineData("10.0.0", false)]
    [InlineData("Không rõ", false)]
    public void So_sanh_phien_ban_theo_so(string current, bool newer) => Assert.Equal(newer, GitHubUpdates.Parse(Json())!.IsNewerThan(current));

    [Fact]
    public void Bo_qua_ban_phat_hanh_khong_dang_tin()
    {
        string[] bad =
        [
            "", "không phải json", "[]", "{}", "{\"tag_name\":\"v2.0.0\"}",
            Json(tag: "2.0.0"), Json(tag: "v2.0.0/../x"), Json(name: "khac.exe"), Json(state: "starter"),
            Json(digest: ""), Json(digest: "sha256:12"), Json(digest: "md5:" + SetupHash),
            Json(repository: "nguoi-khac/S-AITeamwork"),
            Json(flags: "\"draft\":true"), Json(flags: "\"prerelease\":true")
        ];
        Assert.All(bad, json => Assert.Null(GitHubUpdates.Parse(json)));
    }

    [Fact]
    public async Task Chi_hoi_GitHub_so_phien_ban_khong_gui_gi_them()
    {
        var server = new Server(_ => new(HttpStatusCode.OK) { Content = new StringContent(Json()) });
        Assert.NotNull(await new GitHubUpdates(server).LatestAsync());
        var request = Assert.Single(server.Requests);
        Assert.Equal((HttpMethod.Get, "https://api.github.com/repos/blackcatyb/S-AITeamwork/releases/latest"), (request.Method, request.RequestUri!.AbsoluteUri));
        Assert.Equal("S-AITeamwork", request.Headers.UserAgent.ToString());
        Assert.Null(request.Headers.Authorization);
        Assert.Null(request.Content);
    }

    [Fact]
    public async Task Loi_mang_thi_bao_ro_con_chua_co_ban_nao_thi_khong_phai_loi()
    {
        Assert.Null(await new GitHubUpdates(new Server(_ => new(HttpStatusCode.NotFound))).LatestAsync());
        Assert.Contains("403", (await Assert.ThrowsAsync<ToolException>(() => new GitHubUpdates(new Server(_ => new(HttpStatusCode.Forbidden))).LatestAsync())).Message);
        Assert.Contains("Không kết nối", (await Assert.ThrowsAsync<ToolException>(() => new GitHubUpdates(new Server(_ => throw new HttpRequestException())).LatestAsync())).Message);
    }

    // ----- Tải và kiểm tra file -----

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)] // sai một byte
    [InlineData(3, false)] // thừa
    public async Task Chi_nhan_file_dung_tung_byte(int change, bool good)
    {
        using var temp = new TempFolder();
        byte[] sent = change switch { 1 => [9, .. Setup[1..]], 3 => [.. Setup, 0], _ => Setup };
        var release = GitHubUpdates.Parse(Json())!;
        var file = Path.Combine(temp.Sub("tải"), release.FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var download = new GitHubUpdates(new Server(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(sent) }), (_, _) => Task.CompletedTask)
            .DownloadAsync(release, file, new Progress<DownloadProgress>(), CancellationToken.None);
        await download;
        if (!good)
        {
            Assert.Throws<ToolException>(() => UpdateFile.OpenVerified(file, release));
            Assert.False(File.Exists(file));
            return;
        }
        using var verified = UpdateFile.OpenVerified(file, release);
        Assert.Throws<IOException>(() => File.WriteAllText(file, "đổi sau khi kiểm tra")); // không ai sửa được trước khi chạy
    }

    [Fact]
    public void Tham_so_bo_cai_khop_voi_file_iss()
    {
        Assert.Contains("/SILENT", UpdateFile.Arguments(true, true, "vi"));
        Assert.Contains("/CAPNHAT=1", UpdateFile.Arguments(true, true, "vi"));
        Assert.Contains("/LANG=en", UpdateFile.Arguments(true, true, "en"));
        Assert.DoesNotContain("/SILENT", UpdateFile.Arguments(false, true, "vi"));
        Assert.Contains("/SILENT", UpdateFile.Arguments(true, false, "vi"));
        Assert.DoesNotContain("/CAPNHAT=1", UpdateFile.Arguments(true, false, "vi")); // cài lúc thoát thì không tự mở lại
        var script = File.ReadAllText(Path.Combine(Here(), "..", "..", "cai-dat", "S-AITeamwork.iss"));
        Assert.Contains("{param:CAPNHAT|0}", script);
        Assert.Contains("OutputBaseFilename={#Name}-Setup-{#Version}", script);
    }

    private static string Here([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;

    // ----- Nút Cập nhật -----

    private sealed class Counted(MockUpdates source) : IUpdateSource
    {
        public int Checks { get; private set; }
        public Task<AppRelease?> LatestAsync(CancellationToken cancel = default) { Checks++; return source.LatestAsync(cancel); }
        public Task DownloadAsync(AppRelease release, string file, IProgress<DownloadProgress> progress, CancellationToken cancel) => source.DownloadAsync(release, file, progress, cancel);
    }

    private sealed class Case : IDisposable
    {
        private readonly TempFolder _temp = new();
        public MockUpdates Source { get; } = new() { Scenario = MockUpdate.Available, Step = TimeSpan.FromMilliseconds(5) };
        public Counted Counter { get; }
        public FakeDialogs Dialogs { get; } = new();
        public AppSettings Settings { get; } = new();
        public AppPaths Paths { get; }
        public DateTimeOffset Now { get; set; } = new(2026, 12, 29, 8, 0, 0, TimeSpan.Zero);
        public bool Busy { get; set; }

        public Case() => (Paths, Counter) = (new AppPaths(_temp.Sub("dữ liệu")), new Counted(Source));
        public AppUpdateViewModel Open(string current = "1.0.0") => new(Paths, Settings, Counter, Dialogs, () => Busy, current, () => Now);
        public void Dispose() => _temp.Dispose();
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 1000 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }

    private static Task Idle(AppUpdateViewModel update) => Until(() => update.CheckCommand.CanExecute(null));

    private static Task Click(AppUpdateViewModel update)
    {
        update.UpdateCommand.Execute(null);
        return Idle(update);
    }

    [Fact]
    public Task Bao_ban_moi_nhung_khong_tai_khi_chua_dong_y() => Ui.Run(async () =>
    {
        using var one = new Case();
        var update = one.Open();
        Assert.False(update.IsShown);
        await update.TickAsync();
        Assert.True(update is { IsShown: true, CanUpdate: true });
        Assert.Contains("99.0.0", update.Text);
        Assert.Single(one.Dialogs.Notified);
        Assert.False(Directory.Exists(one.Paths.Updates));

        one.Dialogs.Answer = 2; // Để sau
        await Click(update);
        Assert.Contains("Chức năng mới của bản giả lập", Assert.Single(one.Dialogs.Messages));
        Assert.False(Directory.Exists(one.Paths.Updates));
        Assert.Empty(one.Dialogs.Installers);
        Assert.True(update.CanUpdate);
    });

    [Fact]
    public Task Dong_y_thi_tai_kiem_tra_roi_cai() => Ui.Run(async () =>
    {
        using var one = new Case();
        var update = one.Open();
        await update.TickAsync();
        await Click(update);
        Assert.Equal(["S-AITeamwork-Setup-99.0.0.exe 1048576"], one.Dialogs.Installers);
    });

    [Fact]
    public Task File_hong_thi_xoa_va_khong_cai() => Ui.Run(async () =>
    {
        using var one = new Case();
        one.Source.Scenario = MockUpdate.BadFile;
        var update = one.Open();
        await update.TickAsync();
        await Click(update);
        Assert.Empty(one.Dialogs.Installers);
        Assert.Empty(Directory.GetFiles(one.Paths.Updates));
        Assert.Contains("Chưa cập nhật được", one.Dialogs.Asked);
        Assert.Equal(AboutInfo.Releases, Assert.Single(one.Dialogs.Pages)); // trả lời 0 là Mở trang tải về
        Assert.Equal(UpdateStep.Available, update.Step);
    });

    [Theory]
    [InlineData(true)]  // AI đang làm
    [InlineData(false)] // đang mở Cài đặt
    public Task Dang_ban_thi_cho_bam_Cai_ngay(bool ai) => Ui.Run(async () =>
    {
        using var one = new Case { Busy = ai };
        one.Dialogs.HasOpenWindow = !ai;
        var update = one.Open();
        await update.TickAsync();
        await Click(update);
        Assert.Empty(one.Dialogs.Installers);
        Assert.Equal((UpdateStep.Ready, "Cài ngay"), (update.Step, update.ButtonText));
        one.Now += TimeSpan.FromDays(2);
        await update.TickAsync(); // không được dọn mất file đã tải
        await Click(update);
        Assert.Single(one.Dialogs.Installers);
        Assert.Single(one.Dialogs.Asked);
    });

    [Fact]
    public Task File_bi_doi_sau_khi_tai_thi_khong_chay() => Ui.Run(async () =>
    {
        using var one = new Case { Busy = true };
        var update = one.Open();
        await update.TickAsync();
        await Click(update);
        File.WriteAllText(Path.Combine(one.Paths.Updates, "S-AITeamwork-Setup-99.0.0.exe"), "khác");
        await Click(update);
        Assert.Empty(one.Dialogs.Installers);
        Assert.Contains("Chưa cập nhật được", one.Dialogs.Asked);
    });

    [Fact]
    public Task Huy_khi_dang_tai_thi_ve_nhu_cu() => Ui.Run(async () =>
    {
        using var one = new Case();
        var update = one.Open();
        await update.TickAsync();
        update.UpdateCommand.Execute(null);
        await Until(() => update.IsDownloading);
        update.CancelCommand.Execute(null);
        await Idle(update);
        Assert.Equal(UpdateStep.Available, update.Step);
        Assert.Empty(one.Dialogs.Installers);
        Assert.Single(one.Dialogs.Asked); // hủy không phải là lỗi
    });

    [Fact]
    public Task Khong_chay_duoc_bo_cai_thi_bao_va_van_thu_lai_duoc() => Ui.Run(async () =>
    {
        using var one = new Case();
        one.Dialogs.InstallerProblem = "bị chặn";
        one.Dialogs.Answers["Chưa cập nhật được"] = 1;
        var update = one.Open();
        await update.TickAsync();
        await Click(update);
        Assert.Contains("bị chặn", one.Dialogs.Messages);
        Assert.True(update.CanUpdate);
        one.Dialogs.InstallerProblem = null;
        await Click(update);
        Assert.Single(one.Dialogs.Installers);
    });

    [Fact]
    public Task Moi_ngay_chi_hoi_mot_lan_ke_ca_khi_mo_lai() => Ui.Run(async () =>
    {
        using var one = new Case();
        var update = one.Open();
        await update.TickAsync();
        await update.TickAsync();
        update = one.Open();
        await update.TickAsync();
        Assert.Equal(1, one.Counter.Checks);
        Assert.True(update.IsShown); // mở lại vẫn nhớ có bản mới
        Assert.Single(one.Dialogs.Notified);
        one.Now += TimeSpan.FromHours(25);
        await update.TickAsync();
        Assert.Equal(2, one.Counter.Checks);
        Assert.Single(one.Dialogs.Notified); // mỗi bản chỉ báo một lần

        update = one.Open("99.0.0"); // đã cập nhật xong
        await update.TickAsync();
        Assert.False(update.IsShown);
    });

    [Fact]
    public Task Mat_mang_thi_im_lang_va_mot_gio_sau_moi_thu_lai() => Ui.Run(async () =>
    {
        using var one = new Case();
        one.Source.Scenario = MockUpdate.Offline;
        var update = one.Open();
        await update.TickAsync();
        await update.TickAsync();
        Assert.Equal(1, one.Counter.Checks);
        Assert.Empty(one.Dialogs.Asked);
        one.Now += TimeSpan.FromMinutes(61);
        await update.TickAsync();
        Assert.Equal(2, one.Counter.Checks);
    });

    [Fact]
    public Task Tat_thong_bao_thi_khong_hoi_GitHub_nhung_van_tu_bam_kiem_tra_duoc() => Ui.Run(async () =>
    {
        using var one = new Case();
        one.Settings.NotifyNewVersion = false;
        var update = one.Open();
        await update.TickAsync();
        Assert.Equal((0, false), (one.Counter.Checks, update.IsShown));
        update.CheckCommand.Execute(null);
        await Idle(update);
        Assert.Equal((1, true), (one.Counter.Checks, update.IsShown));
        Assert.Contains("99.0.0", update.Status);
        one.Source.Scenario = MockUpdate.None;
        update.CheckCommand.Execute(null);
        await Idle(update);
        Assert.Equal("Bạn đang dùng bản mới nhất.", update.Status);
        Assert.False(update.IsShown);
    });

    // ----- Cài khi thoát -----

    private static async Task<AppUpdateViewModel> Downloaded(Case one, int answer)
    {
        one.Dialogs.Answer = answer;
        var update = one.Open();
        await update.TickAsync();
        await Click(update);
        Assert.Equal(UpdateStep.Ready, update.Step);
        return update;
    }

    [Fact]
    public Task Chon_cai_khi_thoat_thi_tai_ngay_nhung_chi_cai_luc_thoat() => Ui.Run(async () =>
    {
        using var one = new Case();
        var update = await Downloaded(one, answer: 1);
        Assert.Empty(one.Dialogs.Installers);
        Assert.True(update is { WillInstallOnExit: true, CanUpdate: true }); // đổi ý thì vẫn cài ngay được
        update.InstallOnExit();
        update.InstallOnExit();
        Assert.Equal(["S-AITeamwork-Setup-99.0.0.exe"], one.Dialogs.OnExit);
        Assert.Empty(one.Dialogs.Installers);
    });

    [Fact]
    public Task Khong_chon_thi_thoat_khong_cai_gi() => Ui.Run(async () =>
    {
        using var one = new Case { Busy = true };
        one.Open().InstallOnExit();
        var update = await Downloaded(one, answer: 0);
        update.InstallOnExit();
        Assert.Empty(one.Dialogs.OnExit);

        update.ExitCommand.Execute(null); // chọn sau khi đã tải
        Assert.True(update.WillInstallOnExit);
        update.ExitCommand.Execute(null); // thôi
        update.InstallOnExit();
        Assert.Empty(one.Dialogs.OnExit);
    });

    [Fact]
    public Task Mo_lai_van_nho_file_da_tai_va_lua_chon() => Ui.Run(async () =>
    {
        using var one = new Case();
        await Downloaded(one, answer: 1); // Windows tắt máy, hoặc mở lại để đổi ngôn ngữ, nên chưa cài
        var update = one.Open();
        await update.TickAsync();
        Assert.Equal((UpdateStep.Ready, true), (update.Step, update.WillInstallOnExit));
        update.InstallOnExit();
        Assert.Single(one.Dialogs.OnExit);

        update = one.Open(); // người dùng hủy bộ cài: vẫn còn nút Cài ngay, nhưng không tự cài lần nữa
        await update.TickAsync();
        Assert.Equal((UpdateStep.Ready, false), (update.Step, update.WillInstallOnExit));

        update = one.Open("99.0.0"); // đã cài xong thì dọn file
        await update.TickAsync();
        Assert.False(update.IsShown);
        Assert.False(Directory.Exists(one.Paths.Updates));
    });

    [Fact]
    public Task File_da_tai_bi_mat_hoac_bi_doi_thi_khong_chay_luc_thoat() => Ui.Run(async () =>
    {
        using var one = new Case();
        await Downloaded(one, answer: 1);
        var file = Path.Combine(one.Paths.Updates, "S-AITeamwork-Setup-99.0.0.exe");
        var bytes = File.ReadAllBytes(file);
        bytes[5]++;
        File.WriteAllBytes(file, bytes); // đúng dung lượng nhưng sai nội dung
        var update = one.Open();
        await update.TickAsync();
        update.InstallOnExit();
        Assert.Empty(one.Dialogs.OnExit);

        File.Delete(file);
        update = one.Open();
        await update.TickAsync();
        Assert.Equal(UpdateStep.Available, update.Step); // mất file thì về lại nút Cập nhật
    });

    [Fact]
    public Task Khong_chay_duoc_luc_thoat_thi_khong_lam_treo_viec_thoat() => Ui.Run(async () =>
    {
        using var one = new Case();
        var update = await Downloaded(one, answer: 1);
        one.Dialogs.InstallerProblem = "bị chặn";
        update.InstallOnExit();
        Assert.Single(one.Dialogs.Asked);
        Assert.False(update.WillInstallOnExit);
    });

    // ----- Nhắc khi tải xong -----

    [Fact]
    public Task Tai_xong_luc_cua_so_an_thi_bao_va_cho_nguoi_dung() => Ui.Run(async () =>
    {
        using var one = new Case();
        one.Dialogs.IsOutOfSight = true;
        var update = await Downloaded(one, answer: 0);
        Assert.Empty(one.Dialogs.Installers);
        Assert.Contains("Cài ngay", one.Dialogs.Notified[^1]);
        await Click(update); // mở cửa sổ rồi bấm Cài ngay
        Assert.Single(one.Dialogs.Installers);
    });

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)] // đang nhìn thấy dòng báo ở cột trái, không cần nhắc thêm
    public Task Cai_khi_thoat_chi_nhac_khi_cua_so_an(bool hidden, int extra) => Ui.Run(async () =>
    {
        using var one = new Case();
        one.Dialogs.IsOutOfSight = hidden;
        await Downloaded(one, answer: 1);
        Assert.Equal(extra, one.Dialogs.Notified.Count(n => n.Contains("cài khi bạn thoát")));
        Assert.Empty(one.Dialogs.Installers);
    });

    // ----- Tải nối tiếp -----

    /// <summary>Gửi được vài byte thì đứt mạng.</summary>
    private sealed class Broken(byte[] sent) : Stream
    {
        private int _at;
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_at == sent.Length) throw new IOException("đứt mạng");
            count = Math.Min(count, sent.Length - _at);
            Array.Copy(sent, _at, buffer, offset, count);
            _at += count;
            return count;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _at; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static HttpResponseMessage Send(HttpRequestMessage request, int? breakAfter = null, bool ranges = true)
    {
        var from = ranges ? (int)(request.Headers.Range?.Ranges.Single().From ?? 0) : 0;
        var body = Setup[from..];
        var response = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK)
        {
            Content = breakAfter is { } n && n < body.Length ? new StreamContent(new Broken(body[..n])) : new ByteArrayContent(body)
        };
        if (from > 0) response.Content.Headers.ContentRange = new(from, Setup.Length - 1, Setup.Length);
        return response;
    }

    private static List<long?> Starts(Server server) => [.. server.Requests.Select(r => r.Headers.Range?.Ranges.Single().From)];

    private sealed class Reports : IProgress<DownloadProgress>
    {
        public List<DownloadProgress> All { get; } = [];
        public void Report(DownloadProgress value) => All.Add(value);
    }

    [Fact]
    public async Task Dut_mang_thi_cho_roi_chi_tai_phan_con_lai()
    {
        using var temp = new TempFolder();
        var release = GitHubUpdates.Parse(Json())!;
        var file = Path.Combine(temp.Path, release.FileName);
        var (count, waits, reports) = (0, new List<double>(), new Reports());
        var server = new Server(r => count++ switch
        {
            0 => Send(r, breakAfter: 100_000),
            1 => throw new HttpRequestException(), // vẫn chưa có mạng
            2 => new(HttpStatusCode.ServiceUnavailable),
            3 => Send(r, breakAfter: 50_000),
            _ => Send(r)
        });
        await new GitHubUpdates(server, (time, _) => { waits.Add(time.TotalSeconds); return Task.CompletedTask; }).DownloadAsync(release, file, reports, default);
        Assert.Equal([null, 100_000, 100_000, 100_000, 150_000], Starts(server));
        Assert.Equal([2, 5, 10, 2], waits); // nhận thêm được dữ liệu thì chờ ngắn lại
        Assert.Equal(4, reports.All.Count(r => r.Waiting));
        Assert.Equal(reports.All.Select(r => r.Done).Order(), reports.All.Select(r => r.Done)); // phần trăm không tụt lại
        UpdateFile.OpenVerified(file, release).Dispose();
        Assert.Single(Directory.GetFiles(temp.Path));
    }

    [Theory]
    [InlineData(false)] // người dùng hủy hoặc tắt ứng dụng
    [InlineData(true)]  // tắt sau khi đã mất mạng cả giờ
    public async Task Dung_giua_chung_thi_lan_sau_tai_not(bool offline)
    {
        using var temp = new TempFolder();
        using var cancel = new CancellationTokenSource();
        var release = GitHubUpdates.Parse(Json())!;
        var file = Path.Combine(temp.Path, release.FileName);
        var (count, waited) = (0, TimeSpan.Zero);
        var first = new GitHubUpdates(new Server(r => count++ == 0 ? Send(r, breakAfter: 120_000) : throw new HttpRequestException()), (time, token) =>
        {
            waited += time;
            if (!offline || waited > TimeSpan.FromHours(1)) cancel.Cancel(); // tự nó thì chờ mãi, không bỏ cuộc
            token.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.DownloadAsync(release, file, new Reports(), cancel.Token));
        Assert.False(File.Exists(file));
        Assert.Equal(120_000, new FileInfo(UpdateFile.Partial(file, release)).Length);

        var server = new Server(r => Send(r));
        await new GitHubUpdates(server).DownloadAsync(release, file, new Reports(), default);
        Assert.Equal([120_000], Starts(server));
        UpdateFile.OpenVerified(file, release).Dispose();
    }

    [Theory]
    [InlineData("không hỗ trợ")] // gửi lại cả file
    [InlineData("416")]
    [InlineData("sai chỗ")]
    [InlineData("file khác")]
    public async Task May_chu_khong_cho_tai_tiep_thi_tai_lai_tu_dau(string kind)
    {
        using var temp = new TempFolder();
        var release = GitHubUpdates.Parse(Json())!;
        var file = Path.Combine(temp.Path, release.FileName);
        File.WriteAllBytes(UpdateFile.Partial(file, release), Setup[..70_000]);
        var server = new Server(r =>
        {
            if (kind == "416" && r.Headers.Range is not null) return new(HttpStatusCode.RequestedRangeNotSatisfiable);
            var response = Send(r, ranges: kind != "không hỗ trợ");
            if (response.StatusCode == HttpStatusCode.PartialContent) response.Content.Headers.ContentRange = kind == "sai chỗ" ? new(5, 9, Setup.Length) : new(70_000, 80_000, 80_001);
            return response;
        });
        await new GitHubUpdates(server).DownloadAsync(release, file, new Reports(), default);
        UpdateFile.OpenVerified(file, release).Dispose();
    }

    [Fact]
    public async Task Phan_tai_do_bi_hong_thi_kiem_tra_loai_va_lan_sau_tai_lai_tu_dau()
    {
        using var temp = new TempFolder();
        var release = GitHubUpdates.Parse(Json())!;
        var file = Path.Combine(temp.Path, release.FileName);
        File.WriteAllBytes(UpdateFile.Partial(file, release), new byte[70_000]);
        await new GitHubUpdates(new Server(r => Send(r))).DownloadAsync(release, file, new Reports(), default);
        Assert.Throws<ToolException>(() => UpdateFile.OpenVerified(file, release));
        var server = new Server(r => Send(r));
        await new GitHubUpdates(server).DownloadAsync(release, file, new Reports(), default);
        Assert.Equal([null], Starts(server));
        UpdateFile.OpenVerified(file, release).Dispose();
    }

    // ----- Tự tải tiếp -----

    /// <summary>Đồng ý tải rồi dừng lại đúng lúc mất mạng ở giữa chừng.</summary>
    private static async Task<AppUpdateViewModel> Halfway(Case one, int answer)
    {
        one.Source.Scenario = MockUpdate.Drops;
        one.Dialogs.Answer = answer;
        var update = one.Open();
        await update.TickAsync();
        update.UpdateCommand.Execute(null);
        await Until(() => update.Text.Contains("đang chờ để tải tiếp"));
        return update;
    }

    private static async Task CloseApp(AppUpdateViewModel update)
    {
        update.Close();
        await Idle(update);
    }

    [Fact]
    public Task Co_mang_lai_thi_tu_tai_not_roi_cai() => Ui.Run(async () =>
    {
        using var one = new Case();
        await Idle(await Halfway(one, answer: 0));
        Assert.Single(one.Dialogs.Asked); // không hỏi thêm, không báo lỗi
        Assert.Single(one.Dialogs.Installers);
    });

    [Fact]
    public Task Cho_mang_qua_lau_thi_tai_xong_khong_tu_dong_ung_dung() => Ui.Run(async () =>
    {
        using var one = new Case();
        var update = await Halfway(one, answer: 0);
        one.Now += TimeSpan.FromHours(1);
        await Idle(update);
        Assert.Empty(one.Dialogs.Installers);
        Assert.Contains("Cài ngay", one.Dialogs.Notified[^1]);
        Assert.Equal(UpdateStep.Ready, update.Step);
    });

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)] // vẫn nhớ lựa chọn Cài khi thoát
    public Task Mo_lai_thi_tu_tai_not_khong_hoi_nhung_khong_tu_cai(int answer, bool onExit) => Ui.Run(async () =>
    {
        using var one = new Case();
        await CloseApp(await Halfway(one, answer));
        one.Settings.NotifyNewVersion = false; // tắt thông báo bản mới thì việc đã đồng ý vẫn làm nốt
        var update = one.Open();
        await update.TickAsync();
        Assert.Equal((UpdateStep.Ready, onExit), (update.Step, update.WillInstallOnExit));
        Assert.Single(one.Dialogs.Asked);
        Assert.Empty(one.Dialogs.Installers);
        Assert.Single(Directory.GetFiles(one.Paths.Updates));
    });

    [Fact]
    public Task Bam_Huy_thi_khong_tu_tai_nua_nhung_van_tai_tiep_duoc() => Ui.Run(async () =>
    {
        using var one = new Case();
        var update = await Halfway(one, answer: 0);
        update.CancelCommand.Execute(null);
        await Idle(update);
        await update.TickAsync();
        update = one.Open();
        await update.TickAsync();
        Assert.Equal((UpdateStep.Available, "Tải tiếp"), (update.Step, update.ButtonText));
        Assert.Contains("50%", update.Text);
        await Click(update);
        Assert.Contains("đã tải 50%", one.Dialogs.Messages[^1]);
        Assert.Single(one.Dialogs.Installers);
    });

    [Fact]
    public Task Co_ban_moi_hon_thi_khong_tu_tai_ban_chua_dong_y() => Ui.Run(async () =>
    {
        using var one = new Case();
        await CloseApp(await Halfway(one, answer: 0));
        var json = File.ReadAllText(one.Paths.UpdateState); // như thể bản đã đồng ý là một bản khác
        var agreed = JsonLines.TryParse(json, out var root) ? root.GetText("agreed")! : "";
        File.WriteAllText(one.Paths.UpdateState, json.Replace($"\"agreed\": \"{agreed}\"", $"\"agreed\": \"{new string('0', 64)}\""));
        one.Now += TimeSpan.FromDays(2);
        var update = one.Open();
        await update.TickAsync();
        Assert.Equal(UpdateStep.Available, update.Step);
        Assert.DoesNotContain(new string('0', 64), File.ReadAllText(one.Paths.UpdateState));
        Assert.Single(one.Dialogs.Asked);
    });

    [Fact]
    public Task Tu_tai_not_ma_file_hong_thi_bao_mot_lan_roi_thoi() => Ui.Run(async () =>
    {
        using var one = new Case();
        await CloseApp(await Halfway(one, answer: 0));
        one.Source.Scenario = MockUpdate.BadFile;
        one.Dialogs.Answers["Chưa cập nhật được"] = 1;
        var update = one.Open();
        await update.TickAsync();
        await update.TickAsync();
        Assert.Single(one.Dialogs.Asked, "Chưa cập nhật được");
        Assert.Equal((UpdateStep.Available, "Cập nhật"), (update.Step, update.ButtonText));
    });

    [Fact]
    public Task Phan_tai_do_cua_ban_khac_hoac_qua_cu_thi_don() => Ui.Run(async () =>
    {
        using var one = new Case();
        var update = await Halfway(one, answer: 0);
        update.CancelCommand.Execute(null);
        await Idle(update);
        var part = Assert.Single(Directory.GetFiles(one.Paths.Updates));
        var other = Path.Combine(one.Paths.Updates, "S-AITeamwork-Setup-98.0.0.exe.abc.part");
        File.WriteAllText(other, "cũ");
        await one.Open().TickAsync();
        Assert.Equal([part], Directory.GetFiles(one.Paths.Updates));

        File.SetLastWriteTimeUtc(part, DateTime.UtcNow.AddDays(-8));
        update = one.Open();
        await update.TickAsync();
        Assert.False(Directory.Exists(one.Paths.Updates));
        Assert.Equal("Cập nhật", update.ButtonText);
    });
}
