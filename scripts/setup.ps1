param(
    [switch]$SkipServer,
    [switch]$SkipClient,
    [ValidateSet("Debug", "ReleaseSafe", "ReleaseSmall", "ReleaseFast")]
    [string]$Optimize = "ReleaseSafe",
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "common.ps1")

$Root = Get-WorkspaceRoot
$ServerDir = Join-Path $Root "server"
$ClientDir = Join-Path $Root "client"

# 1. Initialize submodules if missing
if (-not (Test-Path -LiteralPath (Join-Path $ServerDir "build.zig") -PathType Leaf) -or
    -not (Test-Path -LiteralPath (Join-Path $ClientDir "build.zig") -PathType Leaf)) {
    Write-Host "==> Initializing submodules..." -ForegroundColor Cyan
    git -C $Root submodule update --init --recursive
    if ($LASTEXITCODE -ne 0) { throw "git submodule update failed" }
}

# 2. Apply local compatibility / feature patches
Write-Host "==> Applying local patches..." -ForegroundColor Cyan
python (Join-Path $Root "patches\apply_patches.py")
if ($LASTEXITCODE -ne 0) { throw "apply_patches.py failed" }

# 3. Ensure portable Zig 0.17.0
$ZigExe = Ensure-Zig

if (-not $SkipBuild) {
    # 4. Build LR/S (confsv + gamesv)
    if (-not $SkipServer) {
        Write-Host "==> Building LR/S server ($Optimize)..." -ForegroundColor Cyan
        Push-Location $ServerDir
        try {
            & $ZigExe build "-Doptimize=$Optimize"
            if ($LASTEXITCODE -ne 0) { throw "LR/S zig build failed" }
        } finally {
            Pop-Location
        }

        $confsv = Join-Path $ServerDir "zig-out\bin\lr-confsv.exe"
        $gamesv = Join-Path $ServerDir "zig-out\bin\lr-gamesv.exe"
        if (-not (Test-Path -LiteralPath $confsv -PathType Leaf)) {
            throw "Expected binary missing after build: $confsv"
        }
        if (-not (Test-Path -LiteralPath $gamesv -PathType Leaf)) {
            throw "Expected binary missing after build: $gamesv"
        }
    }

    # 5. Build LR/C (open-source proxy DLL with HgSdk* and GFSdk* exports)
    if (-not $SkipClient) {
        Write-Host "==> Building LR/C client patch DLL ($Optimize)..." -ForegroundColor Cyan
        Push-Location $ClientDir
        try {
            & $ZigExe build "-Doptimize=$Optimize"
            if ($LASTEXITCODE -ne 0) { throw "LR/C zig build failed" }
        } finally {
            Pop-Location
        }

        $patchDll = Join-Path $ClientDir "zig-out\bin\gfsdk.dll"
        if (-not (Test-Path -LiteralPath $patchDll -PathType Leaf)) {
            throw "Expected DLL missing after build: $patchDll"
        }
    }
}

Write-Host ""
Write-Host "==> Setup complete!" -ForegroundColor Green
Write-Host "    Zig:    $ZigExe"
if (-not $SkipBuild -and -not $SkipServer) {
    Write-Host "    Confsv: $(Join-Path $ServerDir 'zig-out\bin\lr-confsv.exe')"
    Write-Host "    Gamesv: $(Join-Path $ServerDir 'zig-out\bin\lr-gamesv.exe')"
}
if (-not $SkipBuild -and -not $SkipClient) {
    Write-Host "    Patch:  $(Join-Path $ClientDir 'zig-out\bin\gfsdk.dll')"
}
Write-Host "    Next:   .\scripts\test-server.ps1"
