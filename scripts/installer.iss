; Inno Setup Script for Lunifier Native
#ifndef MyAppName
#define MyAppName "Lunifier"
#endif
#ifndef MyAppVersion
#define MyAppVersion "2.2.5"
#endif
#define MyAppPublisher "silviuk"
#define MyAppURL "https://github.com/silviuk/Lunifier"
#define MyAppExeName "Lunifier.exe"
#ifndef OutputBaseFilename
#define OutputBaseFilename "Lunifier-Setup-" + MyAppVersion
#endif
#ifndef SourceDir
#define SourceDir "..\dist\windows"
#endif

[Setup]
AppId={{6B5A137D-D980-4D5E-A430-8C846FA6A512}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppCopyright=Copyright (C) 2026 Silviu Vlasceanu
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
VersionInfoCompany={#MyAppPublisher}
VersionInfoCopyright=Copyright (C) 2026 Silviu Vlasceanu
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
LicenseFile=..\LICENSE
OutputDir=..\dist
OutputBaseFilename={#OutputBaseFilename}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern dynamic
ArchitecturesInstallIn64BitMode=x64compatible
ArchitecturesAllowed=x64compatible
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
DisableDirPage=auto
DisableProgramGroupPage=auto
SetupIconFile=..\src\windows\Lunifier.Windows\Resources\icon.ico
UninstallDisplayIcon={app}\{#MyAppExeName}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
#ifdef Preview3
Name: "nosync"; Description: "Disable Bluetooth sync"; Flags: unchecked
#else
Name: "startupicon"; Description: "Start Lunifier automatically when Windows starts"; GroupDescription: "Windows Integration:"
#endif

[Files]
#ifdef Preview3
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "no-btsync"; DestDir: "{app}"; Tasks: nosync; Flags: ignoreversion
[InstallDelete]
Type: files; Name: "{app}\no-btsync"
[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "Lunifier"; Flags: uninsdeletevalue
#else
Source: "{#SourceDir}\Lunifier.exe"; DestDir: "{app}"; Flags: ignoreversion
#endif

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon
#ifndef Preview3
Name: "{autostartup}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Parameters: "--minimized"; Tasks: startupicon
#endif

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[Code]
var
  DownloadPage: TDownloadWizardPage;

#ifdef Preview3
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
procedure CurStepChanged(Step: TSetupStep);
var
  Link, Command, Previous: String;
  FromPreview, FromStable, FromShortcut: Boolean;
begin
  if Step <> ssPostInstall then Exit;
  Link := ExpandConstant('{userstartup}\Lunifier.lnk');
  FromShortcut := FileExists(Link);
  FromPreview := RegValueExists(HKCU, RunKey, 'Lunifier3Preview');
  FromStable := RegQueryStringValue(HKCU, RunKey, 'Lunifier', Previous);
  if not (FromShortcut or FromPreview or FromStable) then Exit;
  Command := ExpandConstant('"{app}\Lunifier.exe"');
  if FromShortcut or (Pos('--minimized', Previous) > 0) then
    Command := Command + ' --minimized';
  if RegWriteStringValue(HKCU, RunKey, 'Lunifier', Command) then
  begin
    if FromPreview then RegDeleteValue(HKCU, RunKey, 'Lunifier3Preview');
    if FromShortcut then DeleteFile(Link);
  end;
end;
#endif

function HasFramework(const Root, Framework, LibraryName: String): Boolean;
var
  Dir, Patch: String;
  Entry: TFindRec;
begin
  Result := False;
  Dir := AddBackslash(Root) + 'shared\' + Framework + '\';
  if FindFirst(Dir + '10.0.*', Entry) then
  try
    repeat
      Patch := Copy(Entry.Name, 6, 20);
      if (IntToStr(StrToIntDef(Patch, -1)) = Patch) and
         (StrToIntDef(Patch, -1) >= 0) and
         FileExists(Dir + Entry.Name + '\' + LibraryName) and
         FileExists(Dir + Entry.Name + '\' + Framework + '.deps.json') then
      begin
        Result := True;
        Exit;
      end;
    until not FindNext(Entry);
  finally
    FindClose(Entry);
  end;
end;

function DesktopInstalled: Boolean;
var
  Root: String;
begin
  if not RegQueryStringValue(HKLM32, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64',
    'InstallLocation', Root) or (Root = '') then
  begin
    Root := ExpandConstant('{pf64}\dotnet');
    if IsArm64 then Root := Root + '\x64';
  end;
  Result := HasFramework(Root, 'Microsoft.NETCore.App', 'coreclr.dll') and
            HasFramework(Root, 'Microsoft.WindowsDesktop.App', 'PresentationFramework.dll');
end;

procedure InitializeWizard;
begin
  DownloadPage := CreateDownloadPage('Downloading .NET 10 Desktop Runtime',
    'Lunifier needs the x64 desktop runtime from Microsoft.', nil);
  DownloadPage.ShowBaseNameInsteadOfUrl := True;
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo,
  MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
begin
  Result := MemoDirInfo + NewLine + MemoGroupInfo + NewLine + MemoTasksInfo;
  if not DesktopInstalled then
    Result := Result + NewLine + 'Setup will download and install .NET 10 Desktop Runtime (x64) from Microsoft. Windows may ask for administrator approval.';
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
  Params, FileName: String;
begin
  Result := '';
#ifndef TestRuntimeDownload
  if DesktopInstalled then
  begin
    Log('Lunifier: using installed .NET 10 Desktop Runtime x64');
    Exit;
  end;
#endif
  FileName := 'windowsdesktop-runtime.exe';
  Log('Lunifier: fetching .NET 10 Desktop Runtime x64');
  DownloadPage.Clear;
  DownloadPage.Add('{#RuntimeUrl}', FileName, '{#RuntimeHash}');
  DownloadPage.Show;
  try
    try
      DownloadPage.Download;
    except
      Result := 'Could not download or verify the Microsoft runtime. ' +
        GetExceptionMessage + ' Retry with an internet connection or use the portable ZIP.';
      Exit;
    end;
  finally
    DownloadPage.Hide;
  end;
  Params := '/install /passive /norestart';
  if WizardSilent then Params := '/install /quiet /norestart';
  Log('Lunifier: installing verified Microsoft runtime');
  if not ShellExec('runas', ExpandConstant('{tmp}\') + FileName, Params, '',
    SW_SHOWNORMAL, ewWaitUntilTerminated, Code) then
    Result := 'Windows could not start the .NET installer. ' + SysErrorMessage(Code)
  else if (Code = 3010) or (Code = 1641) then
  begin
    NeedsRestart := True;
    Result := 'Restart Windows, then run Lunifier setup again to finish.';
  end
  else if ((Code <> 0) and (Code <> 1638)) or not DesktopInstalled then
    Result := Format('The .NET 10 Desktop Runtime (x64) installation did not complete (code %d). Retry setup or use the portable ZIP.', [Code])
  else
    Log('Lunifier: verified desktop runtime after setup');
end;
