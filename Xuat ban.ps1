# Tự tăng phiên bản, chạy kiểm thử rồi xuất bản một file .exe chạy được trên máy chưa cài .NET.
# Tùy chọn: -Phan minor (thêm chức năng lớn) hoặc -Phan none (giữ nguyên số).
param([ValidateSet('patch', 'minor', 'none')][string]$Phan = 'patch')
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:PATH = "$env:ProgramFiles\dotnet;$env:PATH"

$file = Join-Path $PSScriptRoot 'src\AITeam\version.txt'
$old = [version][IO.File]::ReadAllText($file).Trim()
$new = switch ($Phan) {
    'minor' { "$($old.Major).$($old.Minor + 1).0" }
    'none' { "$old" }
    default { "$($old.Major).$($old.Minor).$($old.Build + 1)" }
}

# Lan mo dau sau khi cap nhat, ung dung hien phan nay cho nguoi dung.
foreach ($guide in 'docs\HUONG-DAN.md', 'docs\USER-GUIDE.md') {
    if (-not [IO.File]::ReadAllText((Join-Path $PSScriptRoot $guide)).Contains("**$new** (")) { Write-Warning "Chua viet thay doi cua ban $new trong $guide, nguoi dung cap nhat xong se khong thay co gi moi." }
}

dotnet test --nologo -v q --blame-hang-timeout 40s
if ($LASTEXITCODE -ne 0) { throw 'Kiem thu chua dat, khong xuat ban.' }

# Khong nen (EnableCompressionInSingleFile) va khong lam roi ma, vi phan mem diet virus hay nghi ngo file kieu do.
dotnet publish src\AITeam -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=embedded "-p:Version=$new" -o publish --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Xuat ban loi. Hay tat S-AITeamwork roi thu lai.' }

# File trung gian nay doi cai .NET va trung ten voi ban that, bo di de khoi mo nham.
Remove-Item -LiteralPath 'src\AITeam\bin\Release\net10.0-windows\win-x64\S-AITeamwork.exe' -ErrorAction SilentlyContinue

# Dong goi bo cai bang Inno Setup.
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe" |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if ($iscc) {
    $codex = Join-Path $PSScriptRoot 'cai-dat\goi-kem\codex\version.txt'
    if (Test-Path $codex) { "Kem Codex $([IO.File]::ReadAllText($codex)) vao bo cai." }
    else { Write-Warning 'Chua co Codex de kem vao bo cai. Chay "cai-dat\Lay Codex.ps1" de tai.' }
    & $iscc /Qp "/DVersion=$new" cai-dat\S-AITeamwork.iss
    if ($LASTEXITCODE -ne 0) { throw 'Dong goi bo cai loi.' }
    & '.\cai-dat\Don bo cai cu.ps1' -ThuMuc (Join-Path $PSScriptRoot 'bo-cai') -Giu 2
}
else { Write-Warning 'Chua co Inno Setup 6 nen khong tao bo cai. Cai bang: winget install --id JRSoftware.InnoSetup -e' }

[IO.File]::WriteAllText($file, $new) # chi ghi so moi khi da xuat ban xong
Write-Output "Da xuat ban phien ban $new"