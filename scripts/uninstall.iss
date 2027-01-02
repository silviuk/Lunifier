{ Never recursively delete a custom install folder. }
#ifndef CleanupFixture
#define SettingsRoot "{userappdata}\Lunifier"
#endif

var
  PurgeData: Boolean;
  Remaining: String;
  RemainingCount: Integer;

function PathAttributes(Path: String): LongWord;
  external 'GetFileAttributesW@kernel32.dll stdcall uninstallonly';

procedure ReportPath(Path: String);
begin
  Log('Review after uninstall: ' + Path);
  RemainingCount := RemainingCount + 1;
  if RemainingCount <= 8 then Remaining := Remaining + #13#10 + Path;
end;

function CanInspect(Dir: String): Boolean;
var
  Attr, Err: LongWord;
begin
  Result := False;
  Attr := PathAttributes(Dir);
  if Attr = $FFFFFFFF then begin
    Err := DLLGetLastError;
    if (Err <> 2) and (Err <> 3) then ReportPath(Dir);
  end else if (Attr and $410) <> $10 then
    ReportPath(Dir)  { Never follow a junction or symbolic link. }
  else Result := True;
end;

procedure InspectDirectory(Dir: String; IsApp: Boolean);
var
  Entry: TFindRec;
  Path, Name: String;
  Before: Integer;
  Owned: Boolean;
begin
  if not CanInspect(Dir) then Exit;
  Before := RemainingCount;
  if FindFirst(AddBackslash(Dir) + '*', Entry) then begin
    try
      repeat
        Name := Lowercase(Entry.Name);
        Path := AddBackslash(Dir) + Entry.Name;
        if (Name <> '.') and (Name <> '..') then begin
          Owned := not IsApp and ((Name = 'config.json') or
                     (Name = 'lunifier.log') or (Name = 'lunifier.log.old'));
          if not (PurgeData and Owned and ((Entry.Attributes and $410) = 0) and
                  DeleteFile(Path)) then ReportPath(Path);
        end;
      until not FindNext(Entry);
    finally
      FindClose(Entry);
    end;
  end else if DLLGetLastError <> 2 then ReportPath(Dir);
  if Before = RemainingCount then begin
    if not IsApp then RemoveDir(Dir);
    if DirExists(Dir) then ReportPath(Dir);
  end;
  if (RemainingCount > 8) and (RemainingCount > Before) then
    Remaining := Remaining + #13#10 + Dir + '\...';
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  I: Integer;
  MessageText, Command: String;
begin
  if Step = usUninstall then begin
    PurgeData := False;
    if UninstallSilent then begin
      for I := 1 to ParamCount do
        if CompareText(ParamStr(I), '/PURGE') = 0 then PurgeData := True;
    end else
      PurgeData := MsgBox('Also delete your Lunifier 2 settings and logs?' + #13#10#13#10 +
        'Choose Yes to remove saved channels, screen edges, Bluetooth sync settings and logs for this Windows account. Portable copies share these settings. Some 3.x previews also used these logs.' + #13#10#13#10 +
        'Choose No to keep them for later. Lunifier 3 settings stay in place either way.',
        mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
  end;
  if Step <> usPostUninstall then Exit;
  InspectDirectory(ExpandConstant('{app}'), True);
  if PurgeData then InspectDirectory(ExpandConstant('{#SettingsRoot}'), False);
#ifndef CleanupFixture
  { Keep startup entries pointing to portable copies or another version. }
  if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Lunifier', Command) and
     (CompareText(Command, ExpandConstant('"{app}\Lunifier.exe" --minimized')) = 0) then
    if not RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Lunifier') then
      ReportPath('Windows Settings > Apps > Startup > Lunifier');
#endif
  if RemainingCount = 0 then Exit;
  MessageText := 'These files or folders remain. Exit Lunifier from the system tray and manually remove only items that belong to Lunifier 2.' + #13#10 + Remaining;
  if RemainingCount > 8 then MessageText := MessageText + #13#10 + '... and ' + IntToStr(RemainingCount - 8) + ' more items.';

  Log(MessageText);
  if not UninstallSilent then MsgBox(MessageText, mbInformation, MB_OK);
end;
