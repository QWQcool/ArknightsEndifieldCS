[CmdletBinding()]
param(
    [ValidateSet('Release', 'Debug')]
    [string]$Config = 'Release',

    [switch]$Clean,

    [switch]$Deploy,

    [string]$ClientDir = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectDir = Split-Path -Parent $scriptDir
$buildDir = Join-Path $projectDir 'build'
$dllPath = Join-Path $buildDir 'ef-overlay.dll'

# ---------------------------------------------------------------------------
# Safety check for -Deploy before doing anything
# ---------------------------------------------------------------------------
if ($Deploy) {
    if ([string]::IsNullOrWhiteSpace($ClientDir)) {
        throw '-Deploy requires -ClientDir <isolated private-server client directory>.'
    }

    $rawCheck = $ClientDir.Replace('/', '\')
    if ($rawCheck -match 'Hypergryph Launcher') {
        throw "Blocked: refusing to deploy into official Hypergryph Launcher path: $ClientDir"
    }

    if (-not (Test-Path -LiteralPath $ClientDir -PathType Container)) {
        throw "ClientDir does not exist: $ClientDir"
    }

    $resolvedClientDir = (Resolve-Path -LiteralPath $ClientDir).Path
    if ($resolvedClientDir -match 'Hypergryph Launcher') {
        throw "Blocked: resolved ClientDir points inside Hypergryph Launcher: $resolvedClientDir"
    }
    $ClientDir = $resolvedClientDir
}

# ---------------------------------------------------------------------------
# Locate Visual Studio 2022 + VsDevCmd.bat via vswhere.exe
# ---------------------------------------------------------------------------
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path -LiteralPath $vswhere)) {
    throw "vswhere.exe not found at: $vswhere. Please install Visual Studio 2022 with C++ Desktop workload."
}

$vsInstallPath = & $vswhere -latest -products * `
    -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 `
    -property installationPath | Select-Object -First 1

if ([string]::IsNullOrWhiteSpace($vsInstallPath)) {
    throw 'Visual Studio 2022 with MSVC x64 tools (VC.Tools.x86.x64) was not found.'
}

$vsDevCmd = Join-Path $vsInstallPath 'Common7\Tools\VsDevCmd.bat'
if (-not (Test-Path -LiteralPath $vsDevCmd)) {
    throw "VsDevCmd.bat not found at: $vsDevCmd"
}

Write-Host "[ef-overlay] Visual Studio: $vsInstallPath" -ForegroundColor Cyan
Write-Host "[ef-overlay] Project Dir  : $projectDir" -ForegroundColor Cyan
Write-Host "[ef-overlay] Build Config : $Config" -ForegroundColor Cyan

if ($Clean -and (Test-Path -LiteralPath $buildDir)) {
    Write-Host "[ef-overlay] Cleaning build directory: $buildDir" -ForegroundColor Yellow
    Remove-Item -LiteralPath $buildDir -Recurse -Force
}

# ---------------------------------------------------------------------------
# Configure & build via Ninja inside x64 VS Developer Environment
# ---------------------------------------------------------------------------
$cmdLine = "call `"$vsDevCmd`" -arch=amd64 -host_arch=amd64 -no_logo && " +
           "cmake -S `"$projectDir`" -B `"$buildDir`" -G Ninja -DCMAKE_BUILD_TYPE=$Config && " +
           "cmake --build `"$buildDir`" --parallel"

Write-Host '[ef-overlay] Running CMake configure + Ninja build...' -ForegroundColor Cyan
& cmd.exe /d /c $cmdLine
if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE."
}

if (-not (Test-Path -LiteralPath $dllPath)) {
    throw "Expected output DLL not found: $dllPath"
}

$dllInfo = Get-Item -LiteralPath $dllPath
Write-Host ("[ef-overlay] Build succeeded: {0} ({1:N0} bytes)" -f $dllInfo.FullName, $dllInfo.Length) -ForegroundColor Green

# ---------------------------------------------------------------------------
# Optional deploy to isolated private-server client directory
# ---------------------------------------------------------------------------
if ($Deploy) {
    $destDll = Join-Path $ClientDir 'ef-overlay.dll'
    Copy-Item -LiteralPath $dllPath -Destination $destDll -Force
    Write-Host "[ef-overlay] Deployed DLL -> $destDll" -ForegroundColor Green

    $destCfg = Join-Path $ClientDir 'ef-overlay.txt'
    if (-not (Test-Path -LiteralPath $destCfg)) {
        $cfgLines = @(
            '# ef-overlay.txt — 放在隔离私服客户端目录（Endfield.exe 同级）'
            '# 每行填写一个允许加载 ef-overlay.dll 的本地私服客户端目录（支持多台电脑各自的路径）'
            '# 可选：dll=<自定义 ef-overlay.dll 绝对路径>（不填则默认加载同级目录 ef-overlay.dll）'
            $ClientDir
        )
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        [System.IO.File]::WriteAllLines($destCfg, $cfgLines, $utf8NoBom)
        Write-Host "[ef-overlay] Created default allowlist -> $destCfg" -ForegroundColor Green
    } else {
        Write-Host "[ef-overlay] Preserved existing allowlist -> $destCfg" -ForegroundColor Yellow
    }

    $exeCheck = Join-Path $ClientDir 'Endfield.exe'
    if (-not (Test-Path -LiteralPath $exeCheck)) {
        Write-Warning "Note: Endfield.exe was not found in $ClientDir. Verify this is your isolated client directory."
    }
}
