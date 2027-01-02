param([string]$CompilerPath = 'ISCC.exe')
$ErrorActionPreference = 'Stop'
function Invoke-Fixture($Program, $Options) {
    $proc = Start-Process -FilePath $Program -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART $Options" -Wait -WindowStyle Hidden -PassThru
    if ($proc.ExitCode) { throw "$Program exited with $($proc.ExitCode)" }
}
foreach ($case in 'keep', 'purge', 'locked', 'unknown', 'absent', 'program', 'junction') {
    $root = Join-Path ([IO.Path]::GetTempPath()) "Lunifier test $([guid]::NewGuid())"
    $app = "$root\App"
    $profile = "$root\Roaming\Lunifier"
    $legacy = "$root\Local\Lunifier3"
    New-Item -ItemType Directory -Path $legacy | Out-Null
    Set-Content "$legacy\config.json" 'legacy'
    & $CompilerPath /Q "/O$root" "/DTestRoot=$root" "$PSScriptRoot\uninstall-fixture.iss"
    if ($LASTEXITCODE) { throw 'Fixture compilation failed' }
    Invoke-Fixture "$root\fixture.exe" ('/DIR="{0}"' -f $app)
    $settings = "$profile\config.json"
    $files = @($settings, "$profile\lunifier.log", "$profile\lunifier.log.old")
    if ($case -notin 'absent','junction') {
        New-Item -ItemType Directory -Path $profile | Out-Null
        Set-Content -Path $files -Value 'dummy'
    }
    $options = '/LOG="{0}\report.log"' -f $root
    if ($case -ne 'keep') { $options += ' /PURGE' }
    if ($case -eq 'unknown') {
        Set-Content "$profile\personal.txt","$app\personal.txt" 'keep'
    }
    if ($case -eq 'junction') {
        Set-Content "$legacy\desk.json" 'preserve'
        New-Item -ItemType Junction -Path $profile -Target $legacy | Out-Null
    }
    $lock = $null
    try {
        if ($case -eq 'program') { $lock = [IO.File]::Open("$app\dummy.txt",'Open','Read','None') }
        if ($case -eq 'locked') { $lock = [IO.File]::Open($settings,'Open','Read','None') }
        Invoke-Fixture "$app\unins000.exe" $options
    } finally { if ($lock) { $lock.Dispose() } }
    $report = Get-Content "$root\report.log" -Raw
    if ($report.Contains('raised an exception')) { throw "Uninstall exception in $root" }
    if ($case -eq 'program') {
        if (!$report.Contains("Review after uninstall: $app\dummy.txt")) { throw "Missing locked program in $root" }
        Write-Output 'Passed program'
        continue
    }
    if ($case -eq 'junction') {
        if (!(Test-Path "$legacy\desk.json") -or !$report.Contains("Review after uninstall: $profile")) { throw "Junction failure in $root" }
        Write-Output 'Passed junction'
        continue
    }
    if ((Test-Path "$app\dummy.txt") -or !(Test-Path "$legacy\config.json")) { throw "Install/legacy failure in $root" }
    foreach ($file in $files) {
        $keep = $case -eq 'keep' -or ($case -eq 'locked' -and $file -eq $settings)
        if ((Test-Path $file) -ne $keep) { throw "Unexpected file state in $case for $file" }
    }
    if ($case -eq 'unknown') {
        foreach ($file in "$profile\personal.txt","$app\personal.txt") {
            if (!(Test-Path $file) -or !$report.Contains("Review after uninstall: $file")) { throw "Missing $file or report" }
        }
    } elseif ($case -eq 'locked') {
        if (!$report.Contains("Review after uninstall: $settings")) { throw "Missing locked file in $root" }
    } elseif ($report.Contains('Review after uninstall:')) { throw "Unexpected leftovers in $root" }
    if ($case -eq 'purge' -and ((Test-Path $profile))) { throw "Empty folders in $root" }
    Write-Output "Passed $case"
}
