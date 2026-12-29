@echo off
setlocal
set "ROOT=%~dp0"
set "SRC_DIR=%ROOT%ef-server\src\Endfield.Launcher"
set "PROJ=%SRC_DIR%\Endfield.Launcher.csproj"
set "OUT_DIR=%SRC_DIR%\bin\Release\net9.0-windows"
set "EXE=%OUT_DIR%\Endfield.Launcher.exe"

set "NEEDS_BUILD=0"
if not exist "%EXE%" set "NEEDS_BUILD=1"
if not exist "%OUT_DIR%\Endfield.Launcher.dll" set "NEEDS_BUILD=1"
if not exist "%OUT_DIR%\Endfield.Launcher.runtimeconfig.json" set "NEEDS_BUILD=1"
if not exist "%OUT_DIR%\Endfield.Launcher.deps.json" set "NEEDS_BUILD=1"
if not exist "%OUT_DIR%\Ui\index.html" set "NEEDS_BUILD=1"
if not exist "%OUT_DIR%\Ui\app.js" set "NEEDS_BUILD=1"
if not exist "%OUT_DIR%\Ui\style.css" set "NEEDS_BUILD=1"

if "%NEEDS_BUILD%"=="0" (
    set "EF_LAUNCHER_EXE=%EXE%"
    set "EF_LAUNCHER_OUT_DIR=%OUT_DIR%"
    set "EF_LAUNCHER_SRC_DIR=%SRC_DIR%"
    powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "$ErrorActionPreference='Stop'; try { $exe = Get-Item -LiteralPath $env:EF_LAUNCHER_EXE; $dll = Get-Item -LiteralPath (Join-Path $env:EF_LAUNCHER_OUT_DIR 'Endfield.Launcher.dll'); $refTime = if ($dll.LastWriteTimeUtc -lt $exe.LastWriteTimeUtc) { $dll.LastWriteTimeUtc } else { $exe.LastWriteTimeUtc }; $newer = Get-ChildItem -LiteralPath $env:EF_LAUNCHER_SRC_DIR -File -Recurse -ErrorAction Stop | Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' -and ($_.Extension -in '.cs','.xaml','.csproj','.manifest','.ico','.js','.css' -or $_.Name -ieq 'index.html') -and $_.LastWriteTimeUtc -gt $refTime } | Select-Object -First 1; if ($newer) { exit 2 } else { exit 0 } } catch { exit 1 }"
    if errorlevel 1 set "NEEDS_BUILD=1"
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

if not exist "%EXE%" (
    echo [ERROR] Endfield.Launcher.exe not found at "%EXE%".
    pause
    exit /b 1
)

start "" /D "%OUT_DIR%" "%EXE%" %*
set "LAUNCH_RC=%errorlevel%"
exit /b %LAUNCH_RC%
