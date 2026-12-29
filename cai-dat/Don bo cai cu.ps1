# Giữ vài bộ cài mới nhất, đưa các bản cũ vào Thùng rác. "Xuat ban.ps1" gọi file này sau khi đóng gói xong.
param([Parameter(Mandatory)][string]$ThuMuc, [ValidateRange(1, 100)][int]$Giu = 2)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName Microsoft.VisualBasic

# Chỉ nhận đúng tên do script xuất bản đặt, file khác trong thư mục không bị động tới.
# Xếp theo số phiên bản, không theo ngày hay theo chữ, vì 1.10.0 mới hơn 1.9.0.
$old = Get-ChildItem -LiteralPath $ThuMuc -File |
    Where-Object { $_.Name -match '^S-AITeamwork-Setup-(\d+\.\d+\.\d+)\.exe$' } |
    Sort-Object { [version]($_.BaseName -replace '^S-AITeamwork-Setup-', '') } -Descending |
    Select-Object -Skip $Giu

foreach ($file in $old) {
    try {
        [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile($file.FullName, 'OnlyErrorDialogs', 'SendToRecycleBin')
        Write-Output "Da dua vao Thung rac: $($file.Name)"
    }
    catch { Write-Warning "Chua don duoc $($file.Name): $($_.Exception.Message)" } # dang mo thi de lan sau
}