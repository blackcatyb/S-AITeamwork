# Tải Codex CLI (ChatGPT) chính hãng từ GitHub của OpenAI để kèm vào bộ cài. Khoảng 200 MB.
# Chạy lại khi muốn kèm bản mới hơn. Không ghi phiên bản thì lấy bản phát hành mới nhất.
param([string]$PhienBan)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue' # thanh tiến độ làm PowerShell 5.1 tải rất chậm
[Net.ServicePointManager]::SecurityProtocol = 'Tls12'

$api = 'https://api.github.com/repos/openai/codex/releases/' + $(if ($PhienBan) { "tags/rust-v$PhienBan" } else { 'latest' })
$release = Invoke-RestMethod $api
if ($release.tag_name -notmatch '^rust-v(\d+\.\d+\.\d+)$') { throw "Bản phát hành lạ: $($release.tag_name)" }
$version = $Matches[1]
$name = 'codex-x86_64-pc-windows-msvc.exe'
$asset = $release.assets | Where-Object name -eq "$name.zip"
if ($asset.digest -notmatch '^sha256:([0-9a-f]{64})$') { throw 'Không có mã SHA-256 để kiểm tra, dừng lại.' }
$hash = $Matches[1]

$root = Join-Path $PSScriptRoot 'goi-kem'
$work = Join-Path $root "tai-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory $work | Out-Null
try {
    "Đang tải Codex $version, $([math]::Round($asset.size / 1MB)) MB..."
    Invoke-WebRequest $asset.browser_download_url -OutFile "$work\codex.zip" -UseBasicParsing
    if ((Get-FileHash "$work\codex.zip" -Algorithm SHA256).Hash -ne $hash) { throw 'File tải về sai mã SHA-256, đã bỏ.' }

    New-Item -ItemType Directory "$work\codex" | Out-Null
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory("$work\codex.zip", "$work\codex")
    foreach ($file in Get-ChildItem "$work\codex" -Recurse -File) {
        $sign = Get-AuthenticodeSignature $file.FullName
        "  $($file.FullName.Substring("$work\codex\".Length)), $([math]::Round($file.Length / 1MB, 1)) MB, chữ ký: $($sign.Status) $($sign.SignerCertificate.Subject)"
    }
    $main = Get-ChildItem "$work\codex" -Recurse -File | Where-Object { $_.Name -in $name, 'codex.exe' }
    if (@($main).Count -ne 1) { throw 'Không thấy đúng một file codex.exe trong gói.' }
    $sign = Get-AuthenticodeSignature $main.FullName
    if ($sign.Status -ne 'Valid' -or $sign.SignerCertificate.Subject -notmatch 'O="?OpenAI') { throw 'codex.exe không có chữ ký hợp lệ của OpenAI.' }

    # Bỏ phần giọng nói: S-AITeamwork không dùng, và thư viện trong đó (LGPL, Microsoft) có điều kiện phân phối riêng.
    $voice = "$work\codex\codex-resources\voice"
    if (Test-Path $voice) { Remove-Item -LiteralPath $voice -Recurse -Force }
    Copy-Item "$PSScriptRoot\Giay phep kem Codex.txt" "$work\codex\THIRD-PARTY.txt"

    # Giấy phép Apache-2.0 yêu cầu kèm hai file này khi phân phối lại.
    foreach ($text in 'LICENSE', 'NOTICE') {
        Invoke-WebRequest "https://raw.githubusercontent.com/openai/codex/rust-v$version/$text" -OutFile "$work\codex\$text.txt" -UseBasicParsing
    }
    [IO.File]::WriteAllText("$work\codex\version.txt", $version)

    $target = Join-Path $root 'codex'
    if (Test-Path $target) { Remove-Item -LiteralPath $target -Recurse -Force }
    Move-Item "$work\codex" $target
    "Đã sẵn sàng Codex $version trong $target"
}
finally { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
