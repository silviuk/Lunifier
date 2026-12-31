# Only run on a disposable hosted machine. Exercise the official published installers.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'This test requires a fresh GitHub-hosted Windows runner.'
}
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$dest = "$env:RUNNER_TEMP\stable"
$preview = "$env:RUNNER_TEMP\preview4"
function Install-Previous($version, $folder, $digest) {
    $name = "Lunifier-Setup-$version.exe"
    Invoke-WebRequest "https://github.com/silviuk/Lunifier/releases/download/v$version/$name" -OutFile "$env:RUNNER_TEMP\$name"
    if ((Get-FileHash "$env:RUNNER_TEMP\$name").Hash -ne $digest) { throw "Invalid $name" }
    $p = Start-Process "$env:RUNNER_TEMP\$name" -WindowStyle Hidden -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CURRENTUSER /DIR=`"$folder`"" -Wait -PassThru
    if ($p.ExitCode) { throw "Install failed for $version" }
}
Install-Previous '2.2.5' $dest '3892426bf6e1c9c6b335c44e95f936ca24ba4ae7ed3c7ee5b447d4011dc0bf9d'
Install-Previous '3.0.0-rc.4' $preview 'b7b80a451922ceead99b3e56e827b38ebb4b350b445735cb188888e0f9498197'
$shortcut = Join-Path ([Environment]::GetFolderPath('Startup')) 'Lunifier.lnk'
if (!(Test-Path $shortcut) -or !(Test-Path "$preview\Lunifier3.exe")) { throw 'Upgrade prerequisites missing' }
if (!(Test-Path $run)) { New-Item -Path $run | Out-Null }
Set-ItemProperty $run Lunifier3Preview "`"$preview\Lunifier3.exe`""
$settings = "$env:LOCALAPPDATA\Lunifier3\desk.json"
New-Item -ItemType Directory -Force (Split-Path $settings) | Out-Null
Set-Content $settings '{"channel":2}'
$hash = (Get-FileHash $settings).Hash
$p = Start-Process dist/Lunifier-Setup-3.0.0-rc.5.exe -WindowStyle Hidden -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CURRENTUSER' -Wait -PassThru
if ($p.ExitCode -or !(Test-Path "$dest\Lunifier.pri")) { throw 'In-place upgrade failed' }
$login = Get-ItemProperty $run
if ($login.Lunifier3Preview -or (Test-Path $shortcut) -or $login.Lunifier -ne "`"$dest\Lunifier.exe`" --minimized") { throw 'Login migration failed' }
if ((Get-FileHash $settings).Hash -ne $hash) { throw 'Settings changed' }
$p = Start-Process "$preview\unins000.exe" -WindowStyle Hidden -ArgumentList '/VERYSILENT /NORESTART' -Wait -PassThru
if ($p.ExitCode -or !(Get-ItemProperty $run).Lunifier) { throw 'Removing RC4 broke startup' }
$p = Start-Process "$dest\Lunifier.exe" -WindowStyle Hidden -ArgumentList '--smoke' -PassThru
if (!$p.WaitForExit(30000) -or $p.ExitCode) { throw 'Upgraded launch failed' }
Write-Host '2.2.5 and RC4 upgrade, login, settings, RC4 uninstall and WinUI smoke passed'
