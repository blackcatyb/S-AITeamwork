; Bộ cài S-AITeamwork, đóng gói bằng Inno Setup 6. "Xuat ban.cmd" tự gọi file này và truyền số phiên bản.
; Cài cho riêng người dùng nên không cần quyền quản trị. Không đụng tới dữ liệu dự án, cả khi cài lẫn khi gỡ.

#ifndef Version
  #define Version "0.0.0"
#endif
#define Name "S-AITeamwork"
#define Exe "S-AITeamwork.exe"
; "Lay Codex.ps1" tải Codex vào goi-kem\codex. Chưa có thư mục này thì bộ cài vẫn đóng gói được, ChatGPT sẽ tải lúc cài.
#define Codex "goi-kem\codex"
#if FileExists(AddBackslash(SourcePath) + Codex + "\codex-x86_64-pc-windows-msvc.exe")
  #define HasCodex
  #define CodexNote "ToolIncluded"
#else
  #define CodexNote "ToolOnline"
#endif

[Setup]
; Giữ nguyên AppId ở mọi phiên bản, để bản mới cài đè đúng bản cũ.
AppId={{6B0E6D0B-6A5B-4C0E-9E57-2F1B7C3A94D1}
AppName={#Name}
AppVersion={#Version}
AppVerName={#Name} {#Version}
AppPublisher=Vũ Hà Sơn
AppCopyright=© 2026 Vũ Hà Sơn. MIT License.
VersionInfoVersion={#Version}
VersionInfoDescription={#Name} Setup
PrivilegesRequired=lowest
DefaultDirName={autopf}\{#Name}
DisableProgramGroupPage=yes
DisableWelcomePage=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
; Ứng dụng đang mở thì nhắc người dùng tự thoát, không tự đóng, vì có thể AI đang sửa file dở.
AppMutex=S-AITeamwork-dang-chay
CloseApplications=no
SetupIconFile=..\src\AITeam\icon.ico
UninstallDisplayIcon={app}\{#Exe}
UninstallDisplayName={#Name}
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
; Nén 4 phần cùng lúc cho nhanh. Tiến trình nén riêng để đủ bộ nhớ.
LZMANumBlockThreads=4
LZMAUseSeparateProcess=yes
OutputDir=..\bo-cai
OutputBaseFilename={#Name}-Setup-{#Version}

[Languages]
; Tên phải trùng với mã ngôn ngữ trong ứng dụng (vi, en).
Name: "vi"; MessagesFile: "compiler:Default.isl,TiengViet.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
vi.ToolGroup=Cài luôn công cụ AI nếu máy chưa có (tải qua mạng thì mỗi công cụ vài trăm MB). Chọn công cụ nào là bạn đồng ý với điều khoản sử dụng của hãng đó:
en.ToolGroup=Also install AI tools this PC does not have yet (each download is several hundred MB). By choosing a tool you agree to its provider's terms of use:
vi.ToolOnline=%1, cần mạng
en.ToolOnline=%1, needs internet
vi.ToolIncluded=%1, có sẵn trong bộ cài
en.ToolIncluded=%1, included in this installer
vi.InstallingTools=Đang kiểm tra và cài công cụ AI...
en.InstallingTools=Checking and installing AI tools...
vi.DataKept=Trò chuyện, cài đặt và bản sao lưu vẫn được giữ tại:%n%1%n%nCài lại thì dùng tiếp được. Không cần nữa thì bạn tự xóa thư mục này.
en.DataKept=Your chats, settings and backups are kept in:%n%1%n%nThey are used again if you reinstall. Delete this folder yourself if you no longer need it.

[Registry]
; Ngôn ngữ cho lần mở đầu tiên. Đã chọn trong Cài đặt thì không ghi đè.
Root: HKCU; Subkey: "Software\{#Name}"; ValueType: string; ValueName: "Language"; ValueData: "{language}"; Flags: createvalueifdoesntexist

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
; Tên ba mục dưới đây phải trùng với Id của công cụ trong ứng dụng.
Name: "claude"; Description: "{cm:ToolOnline,Claude (Anthropic)}"; GroupDescription: "{cm:ToolGroup}"
Name: "codex"; Description: "{cm:{#CodexNote},ChatGPT (OpenAI)}"; GroupDescription: "{cm:ToolGroup}"
Name: "antigravity"; Description: "{cm:ToolOnline,Antigravity (Google)}"; GroupDescription: "{cm:ToolGroup}"

[Files]
Source: "..\publish\{#Exe}"; DestDir: "{app}"; Flags: ignoreversion
#ifdef HasCodex
Source: "{#Codex}\*"; DestDir: "{app}\cong-cu\codex"; Flags: ignoreversion recursesubdirs; Tasks: codex; Check: not HasCodex

[InstallDelete]
; Máy đã có bản Codex riêng thì bỏ bản kèm sẵn của lần cài trước cho đỡ tốn chỗ.
Type: filesandordirs; Name: "{app}\cong-cu\codex"; Check: HasCodex
#endif

[Icons]
Name: "{autoprograms}\{#Name}"; Filename: "{app}\{#Exe}"
Name: "{autodesktop}\{#Name}"; Filename: "{app}\{#Exe}"; Tasks: desktopicon

[Run]
; Dùng chính ứng dụng để cài, nên công cụ luôn là bản chính hãng mới nhất do winget tải. Bộ cài chờ xong bước này.
Filename: "{app}\{#Exe}"; Parameters: "--install-tools {code:ChosenTools}"; StatusMsg: "{cm:InstallingTools}"; Tasks: claude codex antigravity; Flags: skipifsilent
Filename: "{app}\{#Exe}"; Description: "{cm:LaunchProgram,{#Name}}"; Flags: nowait postinstall skipifsilent
; Ứng dụng tự gọi bộ cài khi cập nhật thì xong là mở lại. Tên CAPNHAT dùng chung với UpdateFile.Arguments trong mã nguồn.
Filename: "{app}\{#Exe}"; Flags: nowait skipifnotsilent; Check: IsUpdate

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';

var
  CodexFound: Boolean;

function IsUpdate: Boolean;
begin
  Result := ExpandConstant('{param:CAPNHAT|0}') = '1';
end;

function HasCodex: Boolean;
begin
  Result := CodexFound;
end;

{ Nhờ chính ứng dụng xem máy đã có Codex chạy được chưa. Chạy từ thư mục tạm nên không tính bản kèm sẵn của lần cài trước. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Result := '';
#ifdef HasCodex
  { Thêm /KEMCODEX=1 khi chạy bộ cài thì luôn cài bản kèm sẵn, dùng để thử như máy chưa có Codex. }
  if WizardIsTaskSelected('codex') and (ExpandConstant('{param:KEMCODEX|0}') <> '1') then
  try
    ExtractTemporaryFile('{#Exe}');
    CodexFound := Exec(ExpandConstant('{tmp}\{#Exe}'), '--has-tool codex', '', SW_SHOWNORMAL, ewWaitUntilTerminated, Code) and (Code = 0);
    DeleteFile(ExpandConstant('{tmp}\{#Exe}'));
  except
    Log('Không xem được Codex: ' + GetExceptionMessage);
  end;
#endif
end;

{ Danh sách công cụ đã đánh dấu, ví dụ "claude,codex". }
function ChosenTools(Param: String): String;
begin
  Result := '';
  if WizardIsTaskSelected('claude') then Result := Result + ',claude';
  if WizardIsTaskSelected('codex') then Result := Result + ',codex';
  if WizardIsTaskSelected('antigravity') then Result := Result + ',antigravity';
  Delete(Result, 1, 1);
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  Command, Folder: String;
begin
  if Step <> usPostUninstall then Exit;

  // Bỏ mục khởi động cùng Windows, chỉ khi nó trỏ tới đúng bản vừa gỡ.
  if RegQueryStringValue(HKCU, RunKey, '{#Name}', Command) and (Pos(Lowercase(ExpandConstant('{app}\')), Lowercase(Command)) > 0) then
    RegDeleteValue(HKCU, RunKey, '{#Name}');

  // Giữ lại dữ liệu và cho biết nó ở đâu. Cài lại thì ứng dụng tự tìm thấy.
  if RegQueryStringValue(HKCU, 'Software\{#Name}', 'DataFolder', Folder) and DirExists(Folder) then
    SuppressibleMsgBox(FmtMessage(CustomMessage('DataKept'), [Folder]), mbInformation, MB_OK, IDOK);
end;