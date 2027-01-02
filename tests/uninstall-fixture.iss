#define CleanupFixture
#define SettingsRoot TestRoot + "\Roaming\Lunifier"
[Setup]
AppName=Lunifier cleanup fixture
AppId=Lunifier.Cleanup.Fixture
AppVersion=1
PrivilegesRequired=lowest
CreateUninstallRegKey=no
DefaultDirName={tmp}\Fixture
OutputBaseFilename=fixture
[Files]
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "dummy.txt"
[Code]
#include "..\scripts\uninstall.iss"
