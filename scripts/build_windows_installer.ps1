param (
    [string]$version = "2.2.5",
    [switch]$NoBtSync,
    [switch]$Preview3,
    [switch]$InstallerOnly,
    [string]$CompilerPath,
    [switch]$TestRuntimeDownload
)
$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$rootDir = (Get-Item $scriptDir).Parent.FullName
$distDir = Join-Path $rootDir "dist"
if ($Preview3 -and $NoBtSync) { throw "Select No Sync during preview setup" }
$targetDirName = if ($Preview3) { "rc12-portable" } elseif ($NoBtSync) { "windows-nobtsync" } else { "windows" }
$distWindowsDir = Join-Path $distDir $targetDirName
$editionName = if ($NoBtSync) { "No-BtSync Edition" } else { "Standard Edition" }
$fileSuffix = if ($NoBtSync) { "-nobtsync" } else { "" }

Write-Host "===================================================" -ForegroundColor Cyan
Write-Host "  Lunifier Windows Package Builder ($editionName)" -ForegroundColor Cyan
Write-Host "===================================================" -ForegroundColor Cyan

# 1. Build and Publish Native .NET 10 Binary
Write-Host "[1/3] Building & Publishing Native .NET 10 Binary..." -ForegroundColor Yellow
# Respect the SDK selected by the caller instead of preferring a stale local SDK.
$dotnetExe = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source

$csprojPath = Join-Path $rootDir "src\windows\Lunifier.Windows\Lunifier.Windows.csproj"
$buildArgs = @("publish", "-c", "Release", $csprojPath, "-r", "win-x64", "-p:PublishSingleFile=true")
if ($Preview3) {
    $buildArgs = @("publish", "-c", "Release", (Join-Path $rootDir "src/windows/Desk"), "-r", "win-x64")
}
if ($NoBtSync) {
    $buildArgs += "-p:DefineConstants=NO_BTSYNC"
}
$setupDir = Join-Path $distDir "$targetDirName-thin"
if ($Preview3) { $setupDir = Join-Path $distDir "rc12-thin" }
# Match DesktopInstalled in installer.iss even when DOTNET_ROOT points to an older SDK.
& $dotnetExe @buildArgs --self-contained false -p:AppHostDotNetSearch=Global -o $setupDir
if ($LASTEXITCODE -ne 0) {
    Write-Host "[ERROR] dotnet publish failed with exit code $LASTEXITCODE" -ForegroundColor Red
    exit 1
}

# 2. Compile Inno Setup Installer
Write-Host "[2/3] Compiling Inno Setup Installer..." -ForegroundColor Yellow
$isccCandidates = @(
    $CompilerPath,
    "$env:LocalAppData\Programs\Inno Setup 6\ISCC.exe",
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe"
)

$isccExe = $null
foreach ($cand in $isccCandidates) {
    if ($cand -and (Test-Path -LiteralPath $cand -PathType Leaf)) {
        $isccExe = $cand
        break
    }
}

if (-not $isccExe) {
    Write-Host "[ERROR] Inno Setup compiler (ISCC.exe) not found." -ForegroundColor Red
    exit 1
}

$issPath = Join-Path $scriptDir "installer.iss"
$outBase = "Lunifier-Setup-$version$fileSuffix"
# Resolve and validate the official runtime once per build. Only its URL
# and SHA-256 are embedded in setup. No network request on equipped PCs.
$metadata = Invoke-RestMethod 'https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json'
$latest = $metadata.'latest-runtime'
if ($latest -notmatch '^10\.0\.\d+$') { throw "Invalid .NET 10 release" }
$desktop = $metadata.releases | Where-Object { $_.windowsdesktop.version -eq $latest } | Select-Object -First 1
$file = $desktop.windowsdesktop.files | Where-Object name -eq 'windowsdesktop-runtime-win-x64.exe'
$url = "https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/$latest/windowsdesktop-runtime-$latest-win-x64.exe"
if ($file.url -ne $url -or !$file.hash) { throw 'Unexpected desktop runtime metadata' }
$runtime = Join-Path $distDir "windowsdesktop-runtime-$latest-win-x64.exe"
if (!(Test-Path $runtime) -or (Get-FileHash $runtime -Algorithm SHA512).Hash -ne $file.hash) {
    Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $runtime
}
if ((Get-FileHash $runtime -Algorithm SHA512).Hash -ne $file.hash) { throw 'Runtime checksum mismatch' }
$signature = Get-AuthenticodeSignature $runtime
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch '(^|, )O=Microsoft Corporation(,|$)') {
    throw 'Expected a Microsoft-signed runtime installer'
}
$hash = (Get-FileHash $runtime -Algorithm SHA256).Hash
$defines = @("/DMyAppVersion=$version", "/DSourceDir=$setupDir", "/DRuntimeUrl=$url", "/DRuntimeHash=$hash")
if ($Preview3) { $defines += @("/DPreview3") }
& $isccExe /Q @defines "/DOutputBaseFilename=$outBase" $issPath
if ($LASTEXITCODE) { throw 'Setup compilation failed' }
if ($TestRuntimeDownload) {
    & $isccExe /Q @defines /DTestRuntimeDownload "/DOutputBaseFilename=TestRuntimeDownload" $issPath
    if ($LASTEXITCODE) { throw 'Runtime test compilation failed' }
}
if ($InstallerOnly) { return }

# Keep portable builds self-contained and isolated from the thin installer.
& $dotnetExe @buildArgs --self-contained true -p:IncludeNativeLibrariesForSelfExtract=true -o $distWindowsDir
if ($LASTEXITCODE) { throw 'Portable publish failed' }

# 3. Create Portable ZIP
Write-Host "[3/3] Creating Portable Windows ZIP..." -ForegroundColor Yellow
$zipOutput = Join-Path $distDir "Lunifier-Windows-$version$fileSuffix.zip"
if ($Preview3) { $zipOutput = Join-Path $distDir "Lunifier-$version-win-x64.zip" }
if (Test-Path $zipOutput) { Remove-Item $zipOutput -Force }
Get-ChildItem -Path $distWindowsDir -Filter "*.pdb" -Recurse -ErrorAction SilentlyContinue | Remove-Item -Force
Compress-Archive -Path "$distWindowsDir\*" -DestinationPath $zipOutput -Force

$installerExe = Join-Path $distDir "Lunifier-Setup-$version$fileSuffix.exe"
$installerHash = (Get-FileHash $installerExe -Algorithm SHA256).Hash
$zipHash = (Get-FileHash $zipOutput -Algorithm SHA256).Hash

Write-Host " [OK] Lunifier-Setup-$version$fileSuffix.exe SHA256: $installerHash" -ForegroundColor Green
Write-Host " [OK] $zipOutput SHA256: $zipHash" -ForegroundColor Green

Write-Host "===================================================" -ForegroundColor Cyan
Write-Host "  Windows Packaging Complete ($editionName)!" -ForegroundColor Green
Write-Host "  Installer: $installerExe"
Write-Host "  Portable:  $zipOutput"
Write-Host "===================================================" -ForegroundColor Cyan
