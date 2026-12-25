param(
    [ValidateSet("New", "Legacy", "Both")]
    [string]$Server = "New",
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
$EfServerDir = Join-Path $Root "ef-server"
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

$needZig = (-not $SkipBuild) -and ((-not $SkipClient) -or ((-not $SkipServer) -and ($Server -in @("Legacy", "Both"))))
$ZigExe = if ($needZig) { Ensure-Zig } else { $null }

if (-not $SkipBuild) {
    # 3. Build unified .NET 9 server (ef-server)
    if ((-not $SkipServer) -and ($Server -in @("New", "Both"))) {
        Write-Host "==> Syncing assets into ef-server..." -ForegroundColor Cyan
        python (Join-Path $EfServerDir "scripts\sync-assets.py")
        if ($LASTEXITCODE -ne 0) { throw "ef-server sync-assets.py failed" }

        Write-Host "==> Building .NET 9 unified server (Release)..." -ForegroundColor Cyan
        dotnet build (Join-Path $EfServerDir "src\Endfield.Server\Endfield.Server.csproj") -c Release -v minimal
        if ($LASTEXITCODE -ne 0) { throw "ef-server dotnet build failed" }

        $efDll = Join-Path $EfServerDir "src\Endfield.Server\bin\Release\net9.0\Endfield.Server.dll"
        if (-not (Test-Path -LiteralPath $efDll -PathType Leaf)) {
            throw "Expected binary missing after build: $efDll"
        }
    }

    # 4. Build legacy LR/S (confsv + gamesv)
    if ((-not $SkipServer) -and ($Server -in @("Legacy", "Both"))) {
        Write-Host "==> Building legacy LR/S server ($Optimize)..." -ForegroundColor Cyan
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
Write-Host "==> Setup complete! (Server mode: $Server)" -ForegroundColor Green
if ($ZigExe) { Write-Host "    Zig:      $ZigExe" }
if (-not $SkipBuild -and -not $SkipServer -and ($Server -in @("New", "Both"))) {
    Write-Host "    EfServer: $(Join-Path $EfServerDir 'src\Endfield.Server\bin\Release\net9.0\Endfield.Server.dll')"
}
if (-not $SkipBuild -and -not $SkipServer -and ($Server -in @("Legacy", "Both"))) {
    Write-Host "    Confsv:   $(Join-Path $ServerDir 'zig-out\bin\lr-confsv.exe')"
    Write-Host "    Gamesv:   $(Join-Path $ServerDir 'zig-out\bin\lr-gamesv.exe')"
}
if (-not $SkipBuild -and -not $SkipClient) {
    Write-Host "    Patch:    $(Join-Path $ClientDir 'zig-out\bin\gfsdk.dll')"
}
Write-Host "    Next:     .\scripts\test-server.ps1 -Server $Server"
