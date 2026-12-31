; Inno Setup Script for Lunifier Native
#ifndef MyAppName
#ifdef Preview3
#define MyAppName "Lunifier 3"
#else
#define MyAppName "Lunifier"
#endif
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
#ifdef Preview3
AppId={code:InstallIdentity}
UsePreviousLanguage=no
UsePreviousPrivileges=no
#else
AppId={{6B5A137D-D980-4D5E-A430-8C846FA6A512}
#endif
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
#ifdef Preview3
DisableDirPage=no
#else
DisableDirPage=auto
#endif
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
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "*.pdb,ui-*.png,smoke-error.txt"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "no-btsync"; DestDir: "{app}"; Tasks: nosync; Flags: ignoreversion
[InstallDelete]
Type: files; Name: "{app}\no-btsync"
[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "Lunifier3"; Flags: uninsdeletevalue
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
  LegacyId = '{6B5A137D-D980-4D5E-A430-8C846FA6A512}';
  NewId = '{165567E8-1E4F-4623-B60D-87A58F2852F2}';
  UninstallRoot = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\';

function InstallIdentity(Param: String): String;
var
  Version: String;
begin
  Result := NewId;
  { RC5 through RC7 used the stable AppId. Keep upgrading those in place. }
  if not RegKeyExists(HKA, UninstallRoot + NewId + '_is1') and
     RegQueryStringValue(HKA, UninstallRoot + LegacyId + '_is1', 'DisplayVersion', Version) and
     (Copy(Version, 1, 2) = '3.') then
    Result := LegacyId;
end;

procedure CurStepChanged(Step: TSetupStep);
var
  Previous, Command: String;
  OldRC: Boolean;
begin
  if Step <> ssPostInstall then Exit;
  Command := ExpandConstant('"{app}\Lunifier.exe"');
  OldRC := RegQueryStringValue(HKCU, RunKey, 'Lunifier', Previous) and
           (Pos(Lowercase(Command), Lowercase(Previous)) = 1);
  if not (OldRC or RegValueExists(HKCU, RunKey, 'Lunifier3Preview')) then Exit;
  if OldRC and (Pos('--minimized', Previous) > 0) then Command := Command + ' --minimized';
  if RegWriteStringValue(HKCU, RunKey, 'Lunifier3', Command) then
  begin
    RegDeleteValue(HKCU, RunKey, 'Lunifier3Preview');
    if OldRC then RegDeleteValue(HKCU, RunKey, 'Lunifier');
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
#ifdef Preview3
  Result := Result + NewLine + 'You can keep Lunifier 2 installed. Enable edge switching and global shortcuts in only one version at a time.';
#endif
  if not DesktopInstalled then
    Result := Result + NewLine + 'Setup will download and install .NET 10 Desktop Runtime (x64) from Microsoft. Windows may ask for administrator approval.';
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
  Params, FileName: String;
begin
  Result := '';
#ifdef Preview3
  if FileExists(ExpandConstant('{app}\Lunifier.exe')) and
     not FileExists(ExpandConstant('{app}\Lunifier.pri')) then
  begin
    Result := 'Choose a separate folder for Lunifier 3 to keep your existing installation.';
    Exit;
  end;
#endif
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
