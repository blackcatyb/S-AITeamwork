# S-AITeamwork

**A Windows desktop app that puts Claude, ChatGPT (Codex) and Google Antigravity to work together on a real folder on your PC.**

**Ứng dụng Windows cho Claude, ChatGPT (Codex) và Google Antigravity cùng làm việc trên một thư mục thật trong máy bạn.**

[English](#english) · [Tiếng Việt](#tiếng-việt) · [Download / Tải về](../../releases/latest) · [MIT License](LICENSE)

![A team run in progress](docs/images/team-en.png)

---

## English

S-AITeamwork turns the AI subscriptions you already have into a small team. You describe what you want in plain words. One AI plans and splits the work, others write code and create images at the same time, and another reviews the result. You approve the plan first, watch every step, and can undo the whole run.

It drives the official command-line tools from Anthropic, OpenAI and Google with your own accounts. No API key is needed.

### Features

- **Three ways to work.** *Fast*: one AI edits files right away. *Full*: plan, your approval, code and images in parallel, review, fixes. *Team*: a team lead splits the product into up to 5 parts and different AIs build them at the same time.
- **Your choice of AI for every role.** Pick the tool, model and effort separately for coding, images, review and team lead, plus a backup AI for each part in Team mode.
- **Quota at a glance.** Remaining usage and reset times are read from the official tools. If a value is unavailable, the app says so instead of guessing.
- **Picks up where it stopped.** When a quota runs out, unfinished work continues after the reset, as long as the app is open.
- **Backup and undo.** The app takes a snapshot before AI edits your files. Files removed by an undo go to the Recycle Bin.
- **Controlled access.** By default AI may only edit files in the project folder. The review step runs in read-only mode. Wider access is opt-in for each project.
- **Made for everyday use.** Attach files by drag and drop, queue or redirect a request while AI is working, get Windows notifications, run from the system tray, and choose light, dark or pastel themes.
- **Easy updates.** The app tells you when a new version is out. Click **Update** and it downloads the installer from GitHub, checks it and installs it. You can also choose to install when you quit. Nothing is downloaded without your approval.
- **English and Vietnamese.** Switch in **Settings > General > Language**.

![Approving the assignments](docs/images/plan-en.png)

### Install

1. Download `S-AITeamwork-Setup-<version>.exe` from [Releases](../../releases/latest) (about 181 MB).
2. Run it. No administrator rights are needed. The installer can also set up the Claude, ChatGPT and Antigravity tools for you.
3. Open the app, click **Sign in** for at least one AI, choose a folder and type a request.

**Requirements:** Windows 10 version 1809 or later, 64-bit, and an account with at least one of the three AI services. .NET does not need to be installed.

> The installer is not code-signed yet, so Windows SmartScreen may warn you the first time. You can compare the file's SHA-256 with the one on the release page, or build it yourself from this source.

See the [user guide](docs/USER-GUIDE.md) and [version history](docs/USER-GUIDE.md#version-history).

### Privacy

- You sign in on the provider's own page in your browser. The app never asks for passwords and never reads the tools' sign-in tokens.
- No telemetry. Projects, chats and backups stay on your PC. Once a day the app reads the public GitHub release page to look for a new version; you can turn this off.
- Your requests, and the project files the AI reads, go to the AI providers you choose, under their terms.

### Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). The app has no third-party NuGet dependencies; the tests use xUnit.

```powershell
dotnet build AITeam.sln
dotnet test AITeam.sln
dotnet run --project src/AITeam -- --mock --lang en
```

`--mock` starts a simulation that calls no AI and uses no quota. To build the `.exe` and the installer, install [Inno Setup 6](https://jrsoftware.org/isinfo.php) and run `Xuat ban.cmd`.

| Folder | Contents |
|---|---|
| `src/AITeam` | The app: C#, WPF, .NET 10 |
| `src/AITeam/Localization` | English translation table |
| `tests/AITeam.Tests` | Automated tests |
| `cai-dat` | Installer script |
| `docs` | User guide in [English](docs/USER-GUIDE.md) and [Vietnamese](docs/HUONG-DAN.md), [CLI notes](docs/cli-notes.md) in Vietnamese |

### Known limits

- Windows only. On Windows 10, some of the sandboxing offered by the AI tools is limited or unavailable.
- Image creation currently works through ChatGPT only.
- AI output can be wrong. Check the result before you rely on it.

### License

[MIT](LICENSE) © 2026 Vũ Hà Sơn. The installer includes the OpenAI Codex CLI under the Apache License 2.0, see [its notices](cai-dat/Giay%20phep%20kem%20Codex.txt).

This is an independent project. It is not affiliated with or endorsed by Anthropic, OpenAI or Google. Their product names are trademarks of their owners.

---

## Tiếng Việt

S-AITeamwork biến các tài khoản AI bạn đang có thành một nhóm làm việc nhỏ. Bạn mô tả điều mình muốn bằng lời thường. Một AI lập kế hoạch và chia việc, các AI khác viết code và tạo ảnh cùng lúc, rồi một AI khác rà soát. Bạn duyệt kế hoạch trước, theo dõi từng bước, và hoàn tác được cả lần chạy.

Ứng dụng điều khiển công cụ dòng lệnh chính hãng của Anthropic, OpenAI và Google bằng tài khoản của chính bạn. Không cần API key.

![Chia nhóm đang chạy](docs/images/team-vi.png)

### Tính năng

- **Ba chế độ làm việc.** *Nhanh*: một AI sửa file ngay. *Đầy đủ*: lập kế hoạch, bạn duyệt, viết code và tạo ảnh song song, rà soát, sửa lỗi. *Chia nhóm*: trưởng nhóm chia sản phẩm thành tối đa 5 phần để nhiều AI cùng làm một lúc.
- **Tự chọn AI cho từng vai trò.** Chọn riêng công cụ, mô hình và mức sử dụng cho viết code, tạo ảnh, rà soát và trưởng nhóm. Chế độ Chia nhóm có thêm AI dự phòng cho từng phần.
- **Xem hạn mức ngay trên màn hình.** Số còn lại và giờ đặt lại được đọc từ công cụ chính hãng. Không đọc được thì ứng dụng ghi rõ, không đoán.
- **Tự làm tiếp việc dở.** Khi hết hạn mức, việc đang dở được làm tiếp sau giờ đặt lại, miễn là ứng dụng đang mở.
- **Sao lưu và hoàn tác.** Ứng dụng sao lưu trước khi AI sửa file. File bị bỏ khi hoàn tác được đưa vào Thùng rác.
- **Kiểm soát quyền.** Mặc định AI chỉ được sửa file trong thư mục dự án. Bước rà soát được chạy ở chế độ chỉ đọc. Muốn mở rộng quyền thì bạn tự bật cho từng dự án.
- **Tiện dùng hằng ngày.** Kéo thả file đính kèm, gửi thêm hoặc chuyển hướng khi AI đang làm, thông báo của Windows, chạy nền dưới khay, giao diện sáng, tối hoặc màu pastel.
- **Cập nhật dễ dàng.** Có bản mới thì ứng dụng báo. Bấm **Cập nhật** thì ứng dụng tải bộ cài từ GitHub, kiểm tra rồi cài, hoặc chờ đến lúc bạn thoát mới cài. Bạn chưa đồng ý thì không tải gì.
- **Tiếng Việt và tiếng Anh.** Đổi trong **Cài đặt > Chung > Ngôn ngữ**.

![Duyệt bảng phân công](docs/images/plan-vi.png)

### Cài đặt

1. Tải `S-AITeamwork-Setup-<phiên bản>.exe` ở trang [Releases](../../releases/latest) (khoảng 181 MB).
2. Chạy file. Không cần quyền quản trị. Bộ cài có thể cài giúp luôn công cụ Claude, ChatGPT và Antigravity.
3. Mở ứng dụng, bấm **Đăng nhập** cho ít nhất một AI, chọn thư mục rồi nhập yêu cầu.

**Yêu cầu:** Windows 10 bản 1809 trở lên, 64-bit, và tài khoản của ít nhất một trong ba dịch vụ AI. Không cần cài .NET.

> Bộ cài chưa có chữ ký số nên Windows SmartScreen có thể cảnh báo ở lần đầu. Bạn có thể so mã SHA-256 của file với mã trên trang phát hành, hoặc tự build từ mã nguồn này.

Xem [hướng dẫn chi tiết](docs/HUONG-DAN.md) và [lịch sử cập nhật](docs/HUONG-DAN.md#lịch-sử-cập-nhật).

### Riêng tư

- Bạn đăng nhập trên trang của chính hãng trong trình duyệt. Ứng dụng không hỏi mật khẩu và không đọc token đăng nhập của các công cụ.
- Không thu thập dữ liệu sử dụng. Dự án, trò chuyện và bản sao lưu nằm trong máy bạn. Mỗi ngày một lần, ứng dụng đọc trang phát hành công khai trên GitHub để tìm bản mới; bạn tắt được việc này.
- Yêu cầu của bạn và các file dự án mà AI đọc được gửi tới hãng AI bạn chọn, theo điều khoản của hãng đó.

### Tự build

Cần [.NET SDK 10](https://dotnet.microsoft.com/download). Ứng dụng không dùng gói NuGet của bên thứ ba; phần kiểm thử dùng xUnit.

```powershell
dotnet build AITeam.sln
dotnet test AITeam.sln
dotnet run --project src/AITeam -- --mock --lang vi
```

`--mock` mở chế độ giả lập, không gọi AI và không tốn hạn mức. Muốn tạo file `.exe` và bộ cài thì cài [Inno Setup 6](https://jrsoftware.org/isinfo.php) rồi chạy `Xuat ban.cmd`.

### Giới hạn hiện tại

- Chỉ chạy trên Windows. Trên Windows 10, một số lớp cách ly của các công cụ AI bị hạn chế hoặc không có.
- Hiện chỉ tạo ảnh được qua ChatGPT.
- AI có thể làm sai. Hãy kiểm tra kết quả trước khi dùng.

### Giấy phép

[MIT](LICENSE) © 2026 Vũ Hà Sơn. Bộ cài kèm theo OpenAI Codex CLI theo giấy phép Apache 2.0, xem [thông tin bản quyền](cai-dat/Giay%20phep%20kem%20Codex.txt).

Đây là dự án độc lập, không thuộc và không được bảo trợ bởi Anthropic, OpenAI hay Google. Tên sản phẩm là nhãn hiệu của các chủ sở hữu tương ứng.
