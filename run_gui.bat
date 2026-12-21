@echo off
if exist "%~dp0dist\windows\Lunifier.exe" (
    start "" "%~dp0dist\windows\Lunifier.exe"
) else if exist "%~dp0dist\windows\Lunifier.Windows.exe" (
    start "" "%~dp0dist\windows\Lunifier.Windows.exe"
) else (
    echo Building Lunifier native Windows binary...
    where dotnet >nul 2>nul
    if %errorlevel% neq 0 (
        if exist "%LocalAppData%\Microsoft\dotnet\dotnet.exe" (
            set "PATH=%LocalAppData%\Microsoft\dotnet;%PATH%"
        )
    )
    dotnet publish -c Release "%~dp0src\windows\Lunifier.Windows\Lunifier.Windows.csproj" -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "%~dp0dist\windows" || exit /b 1
    start "" "%~dp0dist\windows\Lunifier.exe"
)
