@echo off
setlocal
set "ROOT=%~dp0"
set "PROJ=%ROOT%ef-server\src\Endfield.Launcher\Endfield.Launcher.csproj"
set "OUT_DIR=%ROOT%ef-server\src\Endfield.Launcher\bin\Release\net9.0-windows"
set "EXE=%OUT_DIR%\Endfield.Launcher.exe"

set "NEEDS_BUILD=0"
if not exist "%EXE%" (
    set "NEEDS_BUILD=1"
) else (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "$exe = Get-Item -LiteralPath '%EXE%'; $src = '%ROOT%ef-server\src\Endfield.Launcher'; $newer = Get-ChildItem -LiteralPath $src -File -Recurse -Include '*.cs','*.xaml','*.csproj','*.manifest','*.ico','*.js','*.css','index.html' -ErrorAction SilentlyContinue | Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' -and $_.LastWriteTimeUtc -gt $exe.LastWriteTimeUtc } | Select-Object -First 1; if ($newer) { exit 2 } else { exit 0 }"
    if errorlevel 2 set "NEEDS_BUILD=1"
)

if "%NEEDS_BUILD%"=="1" (
    echo [Endfield.Launcher] Building Release desktop launcher...
    dotnet build "%PROJ%" -c Release --nologo -v minimal
    if errorlevel 1 (
        echo.
        echo [ERROR] Failed to build Endfield.Launcher.
        pause
        exit /b 1
    )
)

start "" /D "%OUT_DIR%" "%EXE%" %*
exit /b 0
