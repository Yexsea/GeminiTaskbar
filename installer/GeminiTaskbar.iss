; GeminiTaskbar Installer Script (Inno Setup 6)
#ifndef MyAppVersion
  #define MyAppVersion "1.4.0"
#endif

#define MyAppName "GeminiTaskbar"
#define MyAppPublisher "Yakishi"
#define MyAppURL "https://github.com/Yexsea/GeminiTaskbar"
#define MyAppExeName "GeminiTaskbar.exe"
#define MyStagingDir "staging"

[Setup]
AppId={{8F3B6D2C-9E41-4A7B-B5D2-3C8F1A6E9B04}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
DefaultDirName={localappdata}\Programs\{#MyAppName}
DefaultGroupName={#MyAppName}
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir=dist
OutputBaseFilename={#MyAppName}-Setup-{#MyAppVersion}
SetupIconFile=..\src\GeminiTaskbar\Assets\gemini_logo.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
DisableProgramGroupPage=yes
CloseApplications=yes
RestartApplications=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
turkish.StartupTask=Windows başlatıldığında GeminiTaskbar'ı otomatik başlat
english.StartupTask=Launch GeminiTaskbar automatically when Windows starts
turkish.DesktopTask=Masaüstü kısayolu oluştur
english.DesktopTask=Create a desktop shortcut
turkish.LaunchApp=GeminiTaskbar'ı şimdi başlat
english.LaunchApp=Launch GeminiTaskbar now
turkish.ShortcutsGroup=Kısayollar ve Başlangıç:
english.ShortcutsGroup=Shortcuts and Startup:

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopTask}"; GroupDescription: "{cm:ShortcutsGroup}"; Flags: unchecked
Name: "startup"; Description: "{cm:StartupTask}"; GroupDescription: "{cm:ShortcutsGroup}"

[Files]
Source: "{#MyStagingDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#MyAppName}"; ValueData: """{app}\{#MyAppExeName}"""; Flags: uninsdeletevalue; Tasks: startup

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchApp}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{app}"
Type: files; Name: "{userstartup}\GeminiTaskbar.lnk"

[Code]
const
  WM_CLOSE = $0010;

procedure CloseRunningApp;
var
  Hwnd: HWND;
  Retries: Integer;
  ResultCode: Integer;
begin
  Hwnd := FindWindowByWindowName('{#MyAppName}');
  if Hwnd <> 0 then
  begin
    PostMessage(Hwnd, WM_CLOSE, 0, 0);
    Retries := 0;
    while (Retries < 20) and (FindWindowByWindowName('{#MyAppName}') <> 0) do
    begin
      Sleep(100);
      Retries := Retries + 1;
    end;
  end;

  if FindWindowByWindowName('{#MyAppName}') <> 0 then
  begin
    Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#MyAppExeName}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Sleep(150);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  CloseRunningApp;
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  CloseRunningApp;
  Result := True;
end;

function TryParseOriginalMode(const JsonText: string; var Mode: Cardinal): Boolean;
var
  KeyPos, ColonPos, StartPos, EndPos, Parsed: Integer;
  NumStr: string;
  Ch: Char;
begin
  Result := False;
  KeyPos := Pos('"OriginalMode"', JsonText);
  if KeyPos = 0 then Exit;

  ColonPos := Pos(':', Copy(JsonText, KeyPos, Length(JsonText) - KeyPos + 1));
  if ColonPos = 0 then Exit;

  StartPos := KeyPos + ColonPos;
  while (StartPos <= Length(JsonText)) and
        ((JsonText[StartPos] = ' ') or (JsonText[StartPos] = #9) or
         (JsonText[StartPos] = #13) or (JsonText[StartPos] = #10)) do
    StartPos := StartPos + 1;

  EndPos := StartPos;
  while EndPos <= Length(JsonText) do
  begin
    Ch := JsonText[EndPos];
    if (Ch >= '0') and (Ch <= '9') then
      EndPos := EndPos + 1
    else
      Break;
  end;

  if EndPos = StartPos then Exit;
  NumStr := Copy(JsonText, StartPos, EndPos - StartPos);
  Parsed := StrToIntDef(NumStr, -1);
  if (Parsed < 0) or (Parsed > 3) then Exit;
  Mode := Cardinal(Parsed);
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  BackupPath: string;
  JsonAnsi: AnsiString;
  OriginalMode: Cardinal;
begin
  if CurUninstallStep <> usPostUninstall then Exit;

  RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', '{#MyAppName}');
  RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run', '{#MyAppName}');
  RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder', 'GeminiTaskbar.lnk');

  BackupPath := ExpandConstant('{localappdata}\Yakishi\GeminiTaskbar\search_slot_backup.json');
  if FileExists(BackupPath) then
  begin
    if LoadStringFromFile(BackupPath, JsonAnsi) and TryParseOriginalMode(string(JsonAnsi), OriginalMode) then
    begin
      RegWriteDWordValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Search', 'SearchboxTaskbarMode', OriginalMode);
    end;
    DeleteFile(BackupPath);
  end;
end;
