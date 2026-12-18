#ifndef ClientSource
  #error ClientSource is required
#endif
#ifndef InstallerOutput
  #error InstallerOutput is required
#endif
#ifndef GameIcon
  #error GameIcon is required
#endif
#ifndef BuildStamp
  #error BuildStamp is required
#endif
#ifndef AppVersionNumber
  #define AppVersionNumber "0.1.3"
#endif
#ifndef ReleaseAppId
  #define ReleaseAppId "{{D226AB43-70DE-446D-B94B-BE2F22C23584}"
#endif
#ifndef AppInstallDir
  #define AppInstallDir "{localappdata}\Programs\QiDao"
#endif
#ifndef DesktopFolder
  #define DesktopFolder "{userdesktop}"
#endif
#ifndef ProgramsFolder
  #define ProgramsFolder "{userprograms}"
#endif
#ifndef ProgramGroupName
  #define ProgramGroupName "齐道"
#endif
#ifdef IncludeLauncher
  #define GameEntry "Launcher\QiDaoLauncher.exe"
  #define GameWorkingDirectory "{app}\Launcher"
#else
  #define GameEntry "齐道.exe"
  #define GameWorkingDirectory "{app}"
#endif

[Setup]
AppId={#ReleaseAppId}
AppName=齐道
AppVersion={#AppVersionNumber}
VersionInfoVersion={#AppVersionNumber}
UninstallDisplayName=齐道
VersionInfoProductName=齐道
VersionInfoDescription=齐道安装程序
DefaultDirName={#AppInstallDir}
DefaultGroupName={#ProgramGroupName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#InstallerOutput}
OutputBaseFilename=齐道安装程序_{#BuildStamp}
SetupIconFile={#GameIcon}
UninstallDisplayIcon={app}\齐道.exe
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
UsePreviousAppDir=yes
UsePreviousTasks=yes

[Languages]
Name: "chinesesimp"; MessagesFile: "ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "快捷方式："

[Files]
Source: "{#ClientSource}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
Type: filesandordirs; Name: "{app}\齐道_Data\Managed"
Type: filesandordirs; Name: "{app}\齐道_Data\StreamingAssets\aa"

[Icons]
Name: "{#ProgramsFolder}\齐道"; Filename: "{app}\{#GameEntry}"; WorkingDir: "{#GameWorkingDirectory}"; IconFilename: "{app}\齐道.exe"
Name: "{#DesktopFolder}\齐道"; Filename: "{app}\{#GameEntry}"; WorkingDir: "{#GameWorkingDirectory}"; IconFilename: "{app}\齐道.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\{#GameEntry}"; WorkingDir: "{#GameWorkingDirectory}"; Description: "启动齐道"; Flags: nowait postinstall skipifsilent

[Code]
function SHGetFolderPathEx(const FolderId: TGUID; Flags: Cardinal; Token: THandle;
  Buffer: String; BufferSize: Cardinal): Integer;
  external 'SHGetFolderPathEx@shell32.dll stdcall';
function GetFileAttributes(Path: String): Cardinal;
  external 'GetFileAttributesW@kernel32.dll stdcall';

function LocalLowDirectory: String;
var
  Folder: TGUID;
  Buffer: String;
begin
  Folder := StringToGUID('{A520A1A4-1780-4FF6-BD18-167343C5AF16}');
  SetLength(Buffer, 32768);
  // KF_FLAG_DONT_VERIFY also resolves the path for a player who never launched the game.
  if SHGetFolderPathEx(Folder, $4000, 0, Buffer, Length(Buffer)) <> 0 then
    RaiseException('无法定位当前用户的 LocalLow 目录。');
  Result := Copy(Buffer, 1, Pos(#0, Buffer) - 1);
  if Result = '' then RaiseException('LocalLow 目录为空。');
end;

function PlainCacheDirectory(const Path: String): Boolean;
var
  Parent: String;
  Attributes: Cardinal;
  ErrorCode: LongInt;
begin
  Result := False;
  Parent := ExtractFileDir(Path);
  if (Parent <> Path) and (Parent <> '') then
    if not PlainCacheDirectory(Parent) then Exit;
  Attributes := GetFileAttributes(Path);
  if Attributes = $FFFFFFFF then begin
    ErrorCode := DllGetLastError;
    if (ErrorCode = 2) or (ErrorCode = 3) then Exit;
    RaiseException(Format('无法检查缓存目录（%d）：%s', [ErrorCode, Path]));
  end;
  if (Attributes and $400) <> 0 then begin
    Log('Skipped redirected cache path: ' + Path);
    Exit;
  end;
  if (Attributes and $10) = 0 then
    RaiseException('缓存路径不是目录：' + Path);
  Result := True;
end;

procedure ClearGameCache(const Base, RelativePath: String);
var
  Target: String;
begin
  Target := AddBackslash(Base) + RelativePath;
  if not PlainCacheDirectory(Target) then Exit;

  // Inno 6 DelTree removes nested junctions without descending into them.
  Log('Removing game cache: ' + Target);
  if not DelTree(Target, True, True, True) then
    RaiseException('缓存清理未完成，请关闭游戏后重试：' + Target);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  LocalData, LowData: String;
  Locator, Services, Players: Variant;
begin
  if CurUninstallStep <> usUninstall then Exit;
  Locator := CreateOleObject('WbemScripting.SWbemLocator');
  Services := Locator.ConnectServer('.', 'root\cimv2');
  Players := Services.ExecQuery('SELECT ProcessId FROM Win32_Process WHERE Name = ''齐道.exe'' OR Name = ''QiDaoLauncher.exe''');
  if Players.Count > 0 then
    RaiseException('请先退出齐道客户端，再重新运行卸载程序。');
  LocalData := ExpandConstant('{localappdata}');
  LowData := LocalLowDirectory;
  ClearGameCache(LocalData, 'QiDao\CodeExecution');
  ClearGameCache(LowData, 'QianGuang\齐道\CodeUpdates\windows-mono-v1');
  ClearGameCache(LowData, 'QianGuang\齐道\com.unity.addressables');
  ClearGameCache(LowData, 'Unity\QianGuang_齐道');
end;
