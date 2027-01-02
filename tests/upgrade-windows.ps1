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
$legacyDir = $dest
$dest = Join-Path $env:LOCALAPPDATA 'Programs\Lunifier 3'
Install-Previous '2.2.5' $legacyDir '3892426bf6e1c9c6b335c44e95f936ca24ba4ae7ed3c7ee5b447d4011dc0bf9d'
Install-Previous '3.0.0-rc.4' $preview 'b7b80a451922ceead99b3e56e827b38ebb4b350b445735cb188888e0f9498197'
$legacyExe = (Get-FileHash "$legacyDir\Lunifier.exe").Hash
$shortcut = Join-Path ([Environment]::GetFolderPath('Startup')) 'Lunifier.lnk'
if (!(Test-Path $shortcut) -or !(Test-Path "$preview\Lunifier3.exe")) { throw 'Upgrade prerequisites missing' }
if (!(Test-Path $run)) { New-Item -Path $run | Out-Null }
Set-ItemProperty $run Lunifier3Preview "`"$preview\Lunifier3.exe`""
$settings = "$env:LOCALAPPDATA\Lunifier3\desk.json"
New-Item -ItemType Directory -Force (Split-Path $settings) | Out-Null
Set-Content $settings '{"Home":0,"Theme":1,"Delay":350,"Edges":{},"Provider":0}'
$hash = (Get-FileHash $settings).Hash
Install-Previous '3.0.0-rc.8' $dest '5f6c0143738e7e57e50a3c27c49af3322a632843972bc9499affcfb36fb75078'
if ((Get-Item "$dest\Lunifier.dll").VersionInfo.ProductVersion -notlike '3.0.0-rc.8*') { throw 'RC8 baseline missing' }
Install-Previous '3.0.0-rc.9' $dest '1f33003d46497b7dd7a7b95cf9f209054a3b314cbdb4b613294de748896a3731'
if ((Get-Item "$dest\Lunifier.dll").VersionInfo.ProductVersion -notlike '3.0.0-rc.9*') { throw 'RC9 baseline missing' }
Install-Previous '3.0.0-rc.10' $dest '6048da985a2deb0ccb297a3eaf70db055028cc70763a0ba649ab2c145b869527'
if ((Get-Item "$dest\Lunifier.dll").VersionInfo.ProductVersion -notlike '3.0.0-rc.10*') { throw 'RC10 baseline missing' }
Install-Previous '3.0.0-rc.11' $dest '6318f741af1325df778d3aef25ab827109e124266c26f470df8651d48b7dd71a'
if ((Get-Item "$dest\Lunifier.dll").VersionInfo.ProductVersion -notlike '3.0.0-rc.11*') { throw 'RC11 baseline missing' }
$p = Start-Process dist/Lunifier-Setup-3.0.0-rc.12.exe -WindowStyle Hidden -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CURRENTUSER' -Wait -PassThru
if ($p.ExitCode -or !(Test-Path "$dest\Lunifier.pri")) { throw 'Side by side installation failed' }
$login = Get-ItemProperty $run
if ($login.Lunifier3Preview -or !(Test-Path $shortcut) -or $login.Lunifier3 -ne "`"$dest\Lunifier.exe`"") { throw 'Login migration failed' }
if ((Get-FileHash "$legacyDir\Lunifier.exe").Hash -ne $legacyExe) { throw '2.x was overwritten' }
if ((Get-FileHash $settings).Hash -ne $hash) { throw 'Settings changed' }
$p = Start-Process "$preview\unins000.exe" -WindowStyle Hidden -ArgumentList '/VERYSILENT /NORESTART' -Wait -PassThru
if ($p.ExitCode -or !(Get-ItemProperty $run).Lunifier3) { throw 'Removing RC4 broke startup' }
$legacy = "$env:APPDATA\Lunifier\config.json"
New-Item -ItemType Directory -Force (Split-Path $legacy) | Out-Null
Set-Content $legacy '{"my_channel":2,"target_channel":3,"hold_delay_ms":225,"start_minimized":true,"connection_support":"unifying","sync_clipboard":true,"bt_p2p_enabled":true,"edge_channels":{"left":3},"theme":"dark"}'
$original = (Get-FileHash $legacy).Hash
function Invoke-InstalledDesk {
    $app = Start-Process "$dest\Lunifier.exe" -WindowStyle Hidden -ArgumentList '--gui' -PassThru
    try {
        for ($i=0; $i -lt 80; $i++) {
            Start-Sleep -Milliseconds 250
            $app.Refresh()
            if ($app.HasExited) { throw 'Unexpected exit' }
            if ($app.MainWindowTitle.StartsWith('Lunifier 3') -and (Test-Path $settings)) {
                if ($Damaged) { return (Get-Content $settings -Raw).Trim() }
                return (Get-Content $settings -Raw | ConvertFrom-Json)
            }
        }
        throw 'Startup timed out'
    } finally { if (!$app.HasExited) { $app.Kill(); $app.WaitForExit() } }
}
$existing = Invoke-InstalledDesk
if ($existing.Theme -ne 1 -or $existing.Home -ne 0) { throw 'Existing settings lost' }
# A second setup must leave 2.x and its login shortcut untouched.
$p = Start-Process dist/Lunifier-Setup-3.0.0-rc.12.exe -WindowStyle Hidden -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CURRENTUSER' -Wait -PassThru
if ($p.ExitCode -or !(Test-Path $shortcut) -or
    (Get-ItemProperty $run).Lunifier3 -ne $login.Lunifier3 -or
    (Get-Item "$dest\Lunifier.dll").VersionInfo.ProductVersion -notlike '3.0.0-rc.12*') { throw 'Reinstallation failed' }
Move-Item -LiteralPath $settings -Destination "$settings.before"
$first = Invoke-InstalledDesk
if ($first.Home -ne 1 -or $first.Theme -ne 2 -or $first.Provider -ne 7 -or $first.Remote -ne 2 -or
    $first.Delay -ne 225 -or $first.Layout.monitor_configs.'0'.edges.left -ne 3 -or !$first.Layout.start_minimized -or
    $first.Resume -or $first.Listen -or $first.Layout.sync_clipboard -or $first.Layout.bt_p2p_enabled) { throw 'First launch migration failed' }
if ((Get-FileHash $legacy).Hash -ne $original) { throw 'Changed 2.x settings' }
Set-Content $legacy '{"my_channel":1}'
if ((Invoke-InstalledDesk).Home -ne 1) { throw 'Reimported on restart' }
Set-Content $settings '{bad'
$Damaged = $true
if ((Invoke-InstalledDesk) -ne '{bad') { throw 'Overwrote damaged profile' }
$Damaged = $false
Move-Item -LiteralPath $settings -Destination "$settings.damaged"
Set-Content $legacy '{bad'
$fallback = Invoke-InstalledDesk
if ($fallback.Home -ne 0 -or $fallback.Resume -or (Get-Content $legacy) -ne '{bad') { throw 'Unsafe legacy fallback' }
Write-Host 'First launch migration, consent defaults, damaged files and profile precedence passed'
$p = Start-Process "$dest\Lunifier.exe" -WindowStyle Hidden -ArgumentList '--smoke' -PassThru
if (!$p.WaitForExit(30000) -or $p.ExitCode) { throw 'Upgraded launch failed' }
$p = Start-Process "$dest\unins000.exe" -WindowStyle Hidden -ArgumentList '/VERYSILENT /NORESTART' -Wait -PassThru
if ($p.ExitCode -or !(Test-Path $shortcut) -or (Get-ItemProperty $run).Lunifier3 -or
    (Get-FileHash "$legacyDir\Lunifier.exe").Hash -ne $legacyExe) { throw 'Uninstall damaged 2.x or left login behind' }
# Exercise the old shared identity after removing the separate 3.x installation.
$dest = $legacyDir
Install-Previous '3.0.0-rc.7' $dest '066a6ee8775ac54ad640f612af742ff46108e1a3483d87e8bb5afa322fada596'
$hash = (Get-FileHash $settings).Hash
Install-Previous '3.0.0-rc.8' $dest '5f6c0143738e7e57e50a3c27c49af3322a632843972bc9499affcfb36fb75078'
if ((Get-Item "$dest\Lunifier.dll").VersionInfo.ProductVersion -notlike '3.0.0-rc.8*') { throw 'RC8 baseline missing' }
Install-Previous '3.0.0-rc.9' $dest '1f33003d46497b7dd7a7b95cf9f209054a3b314cbdb4b613294de748896a3731'
if ((Get-Item "$dest\Lunifier.dll").VersionInfo.ProductVersion -notlike '3.0.0-rc.9*') { throw 'RC9 baseline missing' }
Install-Previous '3.0.0-rc.10' $dest '6048da985a2deb0ccb297a3eaf70db055028cc70763a0ba649ab2c145b869527'
if ((Get-Item "$dest\Lunifier.dll").VersionInfo.ProductVersion -notlike '3.0.0-rc.10*') { throw 'RC10 baseline missing' }
Install-Previous '3.0.0-rc.11' $dest '6318f741af1325df778d3aef25ab827109e124266c26f470df8651d48b7dd71a'
if ((Get-Item "$dest\Lunifier.dll").VersionInfo.ProductVersion -notlike '3.0.0-rc.11*') { throw 'RC11 baseline missing' }
$p = Start-Process dist/Lunifier-Setup-3.0.0-rc.12.exe -WindowStyle Hidden -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CURRENTUSER' -Wait -PassThru
if ($p.ExitCode -or (Get-FileHash $settings).Hash -ne $hash -or
    (Get-ItemProperty $run).Lunifier3 -notlike "*$dest\Lunifier.exe*" -or
    (Get-Item "$dest\Lunifier.dll").VersionInfo.ProductVersion -notlike '3.0.0-rc.12*') { throw 'RC7 upgrade failed' }
Write-Host '2.x coexistence, login, independent uninstall, profile migration and RC7 upgrade passed'
