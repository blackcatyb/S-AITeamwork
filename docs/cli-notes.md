# Ghi chú kiểm tra CLI

Kiểm tra ngày 28/12/2026. Chỉ gửi yêu cầu cho AI ở các mục ghi "Chạy thật". Chưa chạy lệnh đăng nhập hay đăng xuất.

Ký hiệu nguồn:
- **[Máy]**: đã chạy lệnh thật trên máy này.
- **[Tài liệu]**: chỉ đọc trong tài liệu chính thức, chưa chạy.
- **[Chưa rõ]**: chưa xác nhận được, phải kiểm tra trước khi dựa vào.

## Môi trường

| Mục | Kết quả |
|---|---|
| Windows | 10 Pro 22H2, build 19045, 64-bit |
| .NET SDK | 10.0.405, cài ngày 28/12/2026 bằng winget (gói `Microsoft.DotNet.SDK.10`), kèm Desktop Runtime 10.0.16 |
| LTS mới nhất | .NET 10, hỗ trợ đến 14/11/2028 |
| Git, Node.js | Không có trong PATH (ứng dụng không bắt buộc cần) |

Danh sách hệ điều hành của .NET 10 không ghi Windows 10 22H2, chỉ ghi vài bản Windows 10 khác (có 21H2 bản E và IoT). Vì vậy không coi 22H2 là được hỗ trợ chính thức. Đã build, kiểm thử và mở ứng dụng thật trên máy này, chưa gặp lỗi.

| CLI | Trong PATH | File tìm thấy | Đăng nhập |
|---|---|---|---|
| Claude Code | Không | 2.1.358, nằm trong dữ liệu của ứng dụng Claude Desktop | Chưa (`authMethod: none`) |
| Codex | Không | 0.180.0-alpha.5.1, đi kèm ứng dụng Codex: `%LOCALAPPDATA%\OpenAI\Codex\bin\<mã>\codex.exe` | Rồi, bằng ChatGPT |
| Antigravity | Không | Không tìm thấy | Không kiểm tra được |

Cập nhật chiều 28/12/2026: đã cài bằng winget `Anthropic.ClaudeCode` 2.1.356 và `Google.AntigravityCLI` 1.6.4 (nằm trong `%LOCALAPPDATA%\Microsoft\WinGet\Packages`, có trong PATH). Người dùng đã đăng nhập thật cả ba qua ứng dụng, luồng đăng nhập chạy đúng.

Hai file `.exe` trên có chữ ký số hợp lệ của Anthropic và OpenAI. Thư mục `<mã>` có thể đổi khi ứng dụng cập nhật, nên phải dò lại mỗi lần, không lưu cứng đường dẫn.

## Claude Code

- Cài đặt [Tài liệu]: `irm https://claude.ai/install.ps1 | iex`. Trang: https://code.claude.com/docs/en/setup. Vị trí suy ra từ phần gỡ cài đặt: `%USERPROFILE%\.local\bin\claude.exe`. Git for Windows chỉ được khuyên dùng, không bắt buộc.
- Đăng nhập [Máy, chỉ xem trợ giúp]: `claude auth login --claudeai` (thuê bao, là mặc định). Không dùng `--console` vì tính tiền API.
- Trạng thái [Máy]: `claude auth status` in JSON, có `loggedIn` và `authMethod`. Mã thoát 1 khi chưa đăng nhập; tài liệu ghi 0 khi đã đăng nhập.
- Chạy việc [Máy, chỉ xem trợ giúp]: `-p --output-format stream-json --verbose --include-partial-messages`.
- Yêu cầu qua stdin: tài liệu ghi chế độ `-p` đọc stdin. Lời báo lỗi khi stdin rỗng xác nhận nhận yêu cầu "either through stdin or as a prompt argument". [Máy]
- Mô hình: `--model`, nhận bí danh (`opus`, `sonnet`, `haiku`, `fable`) hoặc tên đầy đủ. Không thấy lệnh liệt kê mô hình, nên đọc từ `models.json`.
- Mức: `--effort low|medium|high|xhigh|max`, tùy mô hình. [Tài liệu] Opus 5.6, Sonnet 5.6 và Haiku 5.5 đều có đủ năm mức, mặc định là `medium`. Mức không được hỗ trợ thì CLI tự hạ xuống mức gần nhất. Chỉ truyền `--effort` mà không truyền `--model` cũng được. `ultracode` không phải là mức mà là chế độ tự chia việc cho nhiều quy trình, ứng dụng không dùng.
- Phiên: `--session-id <uuid>` khi tạo, `--resume <mã>` khi tiếp tục. Không dùng `--continue`.
- Quyền: `--permission-mode acceptEdits`, `--tools`, `--allowedTools`, `--permission-prompts none` (việc cần hỏi thì tự từ chối, không treo). `--restricted` giới hạn công cụ file trong thư mục làm việc và bỏ công cụ chạy lệnh: cần xem xét ở giai đoạn 2.
- Không dùng `--bare`: chế độ này bỏ qua đăng nhập thuê bao và đòi API key.
- Hạn mức:
  - `statusLine` có `rate_limits.five_hour` và `rate_limits.seven_day`, gồm `used_percentage` (0-100) và `resets_at` (**giây**). Chỉ có sau phản hồi đầu tiên.
  - `statusLine` có chạy trong chế độ `-p` không: [Chưa rõ], tài liệu không nói.
  - `claude -p /usage --output-format stream-json --verbose` [Máy, bản 2.1.356]: CLI tự trả lời, 0 lượt, 0 token. Dòng `assistant` có `usage_report.rate_limits.limits[]` gồm `kind` (`session` là 5 giờ, `weekly_all` là 7 ngày), `percent` (**đã dùng**, 0-100), `resets_at` (ISO 8601). Ứng dụng dùng cách này.

## Codex

- Trạng thái [Máy]: `codex login status` in `Logged in using ChatGPT`, mã thoát 0.
- Chạy việc [Máy, chỉ xem trợ giúp]: `codex exec --json --skip-git-repo-check -s workspace-write -C <thư mục> -`. Dấu `-` là đọc yêu cầu từ stdin. Bước chỉ đọc dùng `-s read-only`.
- Mức: có tham số riêng `--effort <mức>`. `-c` đã bị đánh dấu **Deprecated**.
- Tiếp tục phiên: `codex exec resume <mã> -`. Trợ giúp của `resume` không liệt kê `-s` và `-C`; tài liệu ghi đặt chúng trước chữ `resume`. Không dùng `--last`.
- Không dùng `--trust` vì lưu quyền lâu dài.
- Sandbox trên Windows 10 [Tài liệu]: chỉ hỗ trợ ở mức cố gắng tối đa, khuyên dùng Windows 11.

### `codex app-server --stdio`

Mỗi dòng là một JSON-RPC, không có trường `jsonrpc`. Trợ giúp ghi là **experimental**, nên phải chịu được việc thiếu trường.

1. Gửi `initialize` với `clientInfo {name, title, version}`, rồi thông báo `initialized`. [Máy]
2. `account/read` với `{refreshToken: false}`: trả `account.type`, `email`, `planType`. [Máy]
3. `account/rateLimits/read` [Máy]: `rateLimits` và `rateLimitsByLimitId`. Mỗi cửa sổ `primary`/`secondary` có `usedPercent` (đã dùng), `windowDurationMins`, `resetsAt` (**giây**). Cửa sổ có thể là `null`. Máy này chỉ có một chu kỳ 10080 phút, tức 7 ngày.
4. `model/list` [Máy]: `model`, `displayName`, `isDefault`, `defaultReasoningEffort`, `supportedReasoningEfforts[].reasoningEffort`, `inputModalities`.
5. Đăng nhập [Máy, chỉ xem schema]: `account/login/start` với `{type: "chatgpt"}` trả `authUrl` và `loginId`. Kết thúc bằng thông báo `account/login/completed {loginId, success, error}`. Hủy bằng `account/login/cancel {loginId}`. Đăng xuất: `account/logout`.

Ứng dụng tự mở `authUrl`, nên luồng này cho trạng thái rõ hơn `codex login`.
Không dùng kiểu `chatgptAuthTokens` (schema ghi chỉ dành cho nội bộ OpenAI) và `apiKey`.

Mô hình đọc được trên máy:

| Mô hình | Mức mặc định | Các mức |
|---|---|---|
| gpt-6.3-astra (mặc định) | medium | low, medium, high, xhigh, max, ultra, persistent |
| gpt-6.2-astra, gpt-6.2-sol, gpt-6.1-terra, gpt-6.1-sol | low | low, medium, high, xhigh, max, ultra |
| gpt-6-astra, gpt-6-sol | medium | low, medium, high, xhigh, max, ultra |
| gpt-6-luna, gpt-5.6-luna | medium | low, medium, high, xhigh, max |

### Tạo ảnh

- `codex features list` ghi `image_generation stable true`. [Máy]
- Gọi bằng lời hoặc `$imagegen`, tính vào hạn mức chung của Codex. [Tài liệu] https://learn.chatgpt.com/codex/image-generation
- Máy này có sẵn ảnh cũ ở `%USERPROFILE%\.codex\generated_images\<mã phiên>\exec-<mã>.png`. [Máy] Ứng dụng chỉ lấy ảnh trong thư mục của đúng phiên vừa chạy.
- `codex exec` tạo được ảnh và lưu đúng chỗ trên, PNG 1254×1254, nền trong suốt thật. [Máy, chạy thật 28/12/2026]

## Antigravity (theo tài liệu, trừ mục ghi [Máy])

- Cài đặt: `irm https://antigravity.google/cli/install.ps1 | iex`, vào `%LOCALAPPDATA%\agy\bin`. Trang: https://antigravity.google/docs/cli/install
- `agy login` có thật và tự mở trình duyệt. `agy login --status` thoát 0 khi đã đăng nhập, 1 khi chưa. `agy logout` xóa đăng nhập.
- `agy login --no-browser` in liên kết và đòi dán mã. Chỉ dùng làm phương án dự phòng.
- `agy models` [Máy]: dòng đầu là `Fetching available models...`, sau đó mỗi dòng gồm mã và tên, ngăn bằng **một dấu tab**. Mức nằm trong mã, ví dụ `gemini-helium-high`.
- `agy usage --json` [Máy]: `command.data.groups[].buckets[]` có `window` (`weekly`), `remaining_fraction` (phần **còn lại**, 0-1) và `reset_time` (ISO 8601). Không tốn lượt.
- Chạy việc [Máy, chạy thật 28/12/2026]: `agy --input-format stream-json --output-format stream-json`. **Không dùng `-p`**: cờ này đòi yêu cầu ngay sau nó, nên nuốt mất tham số kế tiếp. Sự kiện `init` (mã phiên nằm ở cấp ngoài cùng), `step_update`, `result`.
- `--mode plan` thêm `/plan` vào đầu yêu cầu, kết quả JSON vẫn đúng. [Máy] Sandbox chỉ có trên Windows 11 24H2 trở lên, trên Windows 10 cờ `--sandbox` không có tác dụng. [Tài liệu]
- **Stdin**: tài liệu chỉ mô tả stdin với `--input-format stream-json`, mỗi dòng dạng `{"event":"user","message":{"content":"..."}}`. Ưu tiên cách này để không đưa yêu cầu vào dòng lệnh.
- Phiên: `--conversation <id>`. Không dùng `--continue`.
- Quyền: `--sandbox`, `--mode accept-edits|auto|plan`. Trong chế độ `-p`, việc cần hỏi quyền bị từ chối nhưng **vẫn thoát mã 0**, nên không được coi mã 0 là đã làm đủ việc.
- Viết code, chạy thật 28/12/2026 (Gemini Helium mức thấp): mô hình đọc `index.html` và cùng lúc gọi `run_command` để liệt kê file. CLI từ chối quyền, **bỏ luôn cả lượt**, không ghi file nào nhưng vẫn trả `SUCCESS` và mã 0. [Máy] Tài liệu lại ghi là lượt vẫn chạy tiếp. Ứng dụng xử lý bằng ba cách:
  - `--settings {"permissions":{"deny":["command(*)"]}}` cấm hẳn lệnh trong phiên đó, không ghi vào cấu hình chung. CLI nhận luật này. [Máy, stdin rỗng]
  - Lời dặn trong yêu cầu: không chạy lệnh, dùng công cụ đọc và ghi file có sẵn.
  - Không có câu trả lời sau thao tác cuối thì báo "dừng giữa chừng", không coi là xong.- Tạo ảnh: tài liệu có nhắc công cụ tạo ảnh nội bộ, không có tham số riêng. `CanGenerateImages` để `false` đến khi thử được.
  - Chạy lại cùng yêu cầu với ba cách trên: xong sau 15 giây, sửa `index.html`, tạo `chia-tien.js`, không gọi lệnh nào. Hoàn tác trả lại đúng bản cũ. [Máy]

## Chạy việc ở chế độ Nhanh (giai đoạn 2)

Thử với stdin rỗng nên không có gì được gửi tới AI. CLI nhận hết tham số và chỉ báo thiếu nội dung. [Máy]

| | Tham số |
|---|---|
| Claude | `-p --output-format stream-json --verbose --include-partial-messages --restricted --strict-mcp-config --permission-mode acceptEdits --permission-prompts none --tools Read,Edit,Write,Glob,Grep`, thêm `--model`, `--effort`, `--resume <mã>` |
| Codex | `exec --sandbox workspace-write --cd <thư mục> [resume] [-i ảnh] --json --skip-git-repo-check [--model] [--effort] [mã phiên] -` |
| Antigravity | `--input-format stream-json --output-format stream-json --mode accept-edits --sandbox --settings <luật cấm lệnh>` |

- Claude: `--resume` với mã không tồn tại trả `startup_failure_reason: resume_target_not_found`. [Máy] Khi đó ứng dụng mở phiên mới kèm tóm tắt.
- Claude không được cấp công cụ chạy lệnh, nên không tự chạy thử hay cài thư viện được.
- Claude: tài liệu SDK có sự kiện `rate_limit_event` nhưng không ghi đơn vị của `utilization`, nên chỉ dùng trạng thái `rejected` và giờ đặt lại. Hạn mức đọc bằng `/usage`.
- Sandbox của Codex [Máy, bằng `codex sandbox`, không gọi AI]: ghi trong dự án được; ghi vào thư mục người dùng bị chặn. Nhưng **cả `%TEMP%` cũng ghi được**, nên ứng dụng đặt `TEMP`/`TMP` của CLI về một thư mục riêng trong dữ liệu của mình. Thử lại: `%TEMP%` thật bị chặn.
- Tên trường của sự kiện Codex `file_change`, `aggregated_output`: trang tài liệu không ghi, bộ đọc bỏ qua an toàn nếu thiếu. Lần chạy thật dưới đây xác nhận `aggregated_output`; `file_change` thì chưa gặp, vì mô hình ghi file bằng lệnh PowerShell. [Chưa rõ]

### Chạy thật với Codex, 28/12/2026 (2 yêu cầu, `gpt-6-luna`, mức `low`)

- Tạo rồi sửa một trang trong thư mục có dấu cách và tiếng Việt: đúng cả hai, chữ không lỗi. Yêu cầu đầu mất 13 giây.
- Yêu cầu thứ hai tiếp tục đúng mã phiên của yêu cầu đầu.
- Câu trả lời về theo từng đoạn hoàn chỉnh, không về từng chữ.
- File thay đổi do ứng dụng tự so sánh thư mục, nên vẫn đúng dù CLI không gửi `file_change`.
- Câu trả lời có thể chứa liên kết dạng `[tên](</C:/đường dẫn/file>)`; ứng dụng chỉ hiện tên.

## Chế độ Đầy đủ (giai đoạn 3)

Lập kế hoạch và rà soát chỉ được đọc. Thử với stdin rỗng, Claude và Codex đều nhận tham số và chỉ báo thiếu nội dung. [Máy]

| | Tham số chỉ đọc |
|---|---|
| Claude | `--tools Read,Glob,Grep`, bỏ `--permission-mode` |
| Codex | `--sandbox read-only` |
| Antigravity | `--mode plan` [Tài liệu] |

- Mỗi ảnh là một lượt gọi riêng, chạy trong một thư mục tạm nằm ngoài dự án. Ứng dụng kiểm tra đó đúng là ảnh, thu nhỏ vừa khung rồi mới chép vào dự án.
- Kế hoạch và kết quả rà soát là JSON do ứng dụng tự kiểm tra. Sai định dạng thì yêu cầu làm lại một lần.

### Chạy thật với Codex, 28/12/2026 (1 yêu cầu Đầy đủ, 1 ảnh, 7 lượt gọi, `gpt-6-luna`, mức `low`)

- Kế hoạch và kết quả rà soát đúng định dạng ngay lần đầu. Từ lúc duyệt đến lúc xong mất 169 giây, riêng tạo ảnh khoảng 55 giây. Hạn mức 7 ngày từ 100% còn 98%.
- Trong sandbox `read-only`, PowerShell bị giới hạn: chữ có dấu hiện thành `�` và không gọi được `[IO.File]`. Vì vậy bên rà soát báo nhầm file tiếng Việt và ảnh PNG bị hỏng, dù cả hai đều đúng. Từ đó ứng dụng tự kiểm tra mã hóa chữ và ảnh rồi báo kết quả cho bên rà soát.
- Bước sửa lỗi tự tạo thêm một ảnh thừa. Từ đó lời nhắc sửa lỗi cấm tạo ảnh.

### Chạy thật lần hai, cùng ngày (7 lượt gọi, cùng mô hình và mức)

- Không còn báo nhầm file hỏng, bước sửa lỗi không vẽ ảnh thừa. Từ lúc duyệt đến lúc xong mất 97 giây.
- Vẫn có một lỗi báo nhầm: chữ `Ổ` bị cửa sổ lệnh hiện thành dấu nháy `"`, nên AI tưởng thẻ `<img>` bị vỡ. Từ đó ứng dụng gửi kèm nội dung các file chữ đã đổi (tổng tối đa 60.000 ký tự) để AI không phải đọc bằng lệnh.
- Thử lại riêng bước rà soát trên đúng nội dung đó: đạt, không báo nhầm.
- Cả trong sandbox ghi được, `Get-Content` không kèm `-Encoding utf8` vẫn đọc sai chữ có dấu. Lời nhắc viết code nay yêu cầu chỉ rõ UTF-8; điều này chưa thử lại với AI thật.
- Chưa thử xem bên rà soát có phát hiện được lỗi có thật không: [Chưa rõ].

## Liên kết đăng nhập

Ứng dụng chỉ mở liên kết `https` thuộc các tên miền sau (kể cả tên miền con). Danh sách này **chưa đối chiếu với lần đăng nhập thật**; nếu CLI dùng tên miền khác, ứng dụng chặn lại và báo tên miền đó.

| Công cụ | Tên miền cho phép | Ai mở trình duyệt |
|---|---|---|
| Claude | claude.ai, claude.com, anthropic.com | CLI |
| Codex | openai.com, chatgpt.com | Ứng dụng, từ `authUrl` |
| Antigravity | accounts.google.com, antigravity.google | CLI |

Khi CLI tự mở trình duyệt, danh sách trên chỉ kiểm soát nút **Mở lại trang**.
`claude auth login` và `agy login` có chạy được khi không có terminal hay không: [Chưa rõ]. Nếu không, phải thêm ConPTY.

## Khác với tài liệu yêu cầu

1. Codex: dùng `--effort`, không dùng `-c model_reasoning_effort`.
2. Codex: máy này chỉ có hạn mức 7 ngày, không có chu kỳ 5 giờ.
3. Codex: ngoài các mức chuẩn còn có `ultra` (đưa vào "Mức khác") và `persistent` (ẩn).
4. Antigravity: gửi yêu cầu qua stdin phải dùng `--input-format stream-json`.
5. Claude: hạn mức riêng của từng mô hình (nếu có) chưa hiện, vì chưa thấy dữ liệu thật.

## Toàn quyền và thử sản phẩm (29/12/2026)

- Claude 2.1.356 [Máy, bằng `/usage`, không gọi AI]: `--restricted --permission-mode auto` cùng `--tools ...,Bash,PowerShell` cho `permissionMode: auto`. Trên Windows chỉ còn công cụ `PowerShell`. Không có sandbox trên Windows, bộ phân loại của Anthropic xét từng lệnh.
- Claude [Máy]: `--mcp-config <JSON> --strict-mcp-config` báo `kiem_thu` là `connected`, đủ 8 công cụ `mcp__kiem_thu__*`. Chưa thử: `--allowedTools mcp__kiem_thu` có đủ để không bị hỏi quyền hay không.
- Codex 0.180.0-alpha.5.1 [Máy]: `codex mcp list` nhận `-c mcp_servers.kiem_thu.command`, `args`, `default_tools_approval_mode`, `startup_timeout_sec`. Lệnh này chỉ đọc cấu hình, chưa chứng minh Codex gọi được công cụ. Mạng trong sandbox: `-c sandbox_workspace_write.network_access=true`.
- Antigravity 1.6.4 (theo tài liệu): tự chạy lệnh trong sandbox cần Windows 11 24H2; MCP chỉ đọc từ cấu hình chung hoặc của dự án. Ứng dụng không sửa hai nơi đó nên giữ nguyên mức chỉ sửa file.
- Máy chủ kiểm thử là chính file `.exe` chạy với `--test-app <thư mục> --test-temp <thư mục tạm>` (`Testing/TestServer.cs`, `Testing/TestedApp.cs`).

## winget khi cài công cụ (28/12/2026)

- winget 1.30.320 chỉ in số MB đã tải khi chạy trong cửa sổ dòng lệnh. Đọc qua stdout chuyển hướng thì không có số nào, nên ứng dụng chạy nó trong ConPTY (`Services/HiddenTerminal.cs`).
- Không dùng được dung lượng file tạm: Delivery Optimization ghi không theo thứ tự, file báo 7,3 MB khi trên đĩa mới có 1 MB.
- Gửi Ctrl+C khi đang tải: winget thoát sau khoảng 0,1 giây và tự dọn file tạm.
