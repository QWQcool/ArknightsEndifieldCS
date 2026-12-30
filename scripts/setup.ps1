param(
    [ValidateSet("New", "Legacy", "Both")]
    [string]$Server = "New",
    [switch]$SkipServer,
    [switch]$SkipClient,
    [switch]$UsePrebuilt,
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
$prebuiltDll = Join-Path $Root "prebuilt\gfsdk.dll"
$prebuiltMeta = Get-PrebuiltPatchMetaInfo -Root $Root
$prebuiltMetaSha = if ($prebuiltMeta.Status -eq "Valid") { $prebuiltMeta.Sha256 } else { "" }
$prebuiltExists = Test-Path -LiteralPath $prebuiltDll -PathType Leaf
$prebuiltIsPointer = $prebuiltExists -and (Test-IsGitLfsPointerFile -Path $prebuiltDll)
$prebuiltHasMz = $prebuiltExists -and (-not $prebuiltIsPointer) -and (Test-HasValidPeMzHeader -Path $prebuiltDll)
$prebuiltActualSha = if ($prebuiltHasMz) { Get-FileSha256 -Path $prebuiltDll } else { "" }
$prebuiltShaMatchesMeta = ($prebuiltActualSha -ne "") -and (
    ($prebuiltMeta.Status -eq "Missing") -or
    ($prebuiltMeta.Status -eq "Valid" -and ($prebuiltActualSha -ieq $prebuiltMeta.Sha256))
)
$prebuiltValid = $prebuiltHasMz -and $prebuiltShaMatchesMeta
$prebuiltCorruptReason = ""
if ($prebuiltExists -and (-not $prebuiltIsPointer) -and (-not $prebuiltValid)) {
    if (-not $prebuiltHasMz) {
        $prebuiltCorruptReason = "prebuilt\gfsdk.dll does not have a valid PE 'MZ' header (truncated or corrupt file)"
    } elseif ($prebuiltMeta.Status -eq "Invalid") {
        $prebuiltCorruptReason = $prebuiltMeta.ErrorReason
    } else {
        $prebuiltCorruptReason = "prebuilt\gfsdk.dll SHA256 ($prebuiltActualSha) does not match prebuilt\gfsdk.meta.json ($prebuiltMetaSha)"
    }
}

$usingPrebuiltClient = $false
if ((-not $SkipBuild) -and (-not $SkipClient)) {
    if ($UsePrebuilt) {
        if ($prebuiltIsPointer) {
            throw "Prebuilt client patch DLL at $prebuiltDll is an unpulled Git LFS pointer. Run 'git lfs pull' first, or omit -UsePrebuilt to compile locally with Zig."
        }
        if ($prebuiltCorruptReason) {
            throw "Prebuilt client patch DLL validation failed: $prebuiltCorruptReason. Run 'git lfs pull' to repair or omit -UsePrebuilt to compile locally with Zig."
        }
        if (-not $prebuiltValid) {
            throw "-UsePrebuilt was specified, but prebuilt\gfsdk.dll was not found at $prebuiltDll. Run 'git lfs pull' or omit -UsePrebuilt to compile locally with Zig."
        }
        $usingPrebuiltClient = $true
        Write-Host "==> -UsePrebuilt enabled: using verified prebuilt\gfsdk.dll and skipping client Zig compile." -ForegroundColor Cyan
    } elseif (($Server -eq "New") -and (-not (Get-ZigExe))) {
        if ($prebuiltValid) {
            $usingPrebuiltClient = $true
            Write-Host "==> Zig $script:RequiredZigVersion is not installed and verified prebuilt\gfsdk.dll exists; skipping client Zig compile (using prebuilt DLL)." -ForegroundColor Cyan
        } elseif ($prebuiltIsPointer) {
            Write-Host "[WARN] prebuilt\gfsdk.dll is an unpulled Git LFS pointer (run 'git lfs pull' to skip Zig). Proceeding with local Zig build..." -ForegroundColor Yellow
        } elseif ($prebuiltCorruptReason) {
            Write-Host "[WARN] $prebuiltCorruptReason. Proceeding with local Zig build..." -ForegroundColor Yellow
        }
    }
}

$buildClientWithZig = (-not $SkipBuild) -and (-not $SkipClient) -and (-not $usingPrebuiltClient)
$needZig = (-not $SkipBuild) -and ($buildClientWithZig -or ((-not $SkipServer) -and ($Server -in @("Legacy", "Both"))))
$efAssetsReady = (Test-Path -LiteralPath (Join-Path $EfServerDir "assets\tables\CharacterTable.json") -PathType Leaf) -and
                 (Test-Path -LiteralPath (Join-Path $EfServerDir "proto\endfield.proto") -PathType Leaf)
$needSubmoduleAndPatches = $SkipBuild -or $needZig -or (-not $efAssetsReady)

if ($needSubmoduleAndPatches) {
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
}

$ZigExe = if ($needZig) { Ensure-Zig } else { $null }

if (-not $SkipBuild) {
    # 3. Build unified .NET 9 server (ef-server)
    if ((-not $SkipServer) -and ($Server -in @("New", "Both"))) {
        $serverProtoExists = Test-Path -LiteralPath (Join-Path $ServerDir "proto\pb\endfield.proto") -PathType Leaf
        $pythonCmd = Get-Command python -ErrorAction SilentlyContinue
        if ((-not $efAssetsReady) -or ($serverProtoExists -and $pythonCmd)) {
            Write-Host "==> Syncing assets into ef-server..." -ForegroundColor Cyan
            python (Join-Path $EfServerDir "scripts\sync-assets.py")
            if ($LASTEXITCODE -ne 0) { throw "ef-server sync-assets.py failed" }
        } else {
            Write-Host "==> Bundled ef-server assets already present; skipping sync-assets.py." -ForegroundColor DarkGray
        }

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
        if ($usingPrebuiltClient) {
            $prebuiltSha = Get-FileSha256 -Path $prebuiltDll
            $prebuiltMetaCheck = Get-PrebuiltPatchMetaInfo -Root $Root
            if (-not (Test-HasValidPeMzHeader -Path $prebuiltDll)) {
                throw "prebuilt\gfsdk.dll failed PE 'MZ' header verification."
            }
            if ($prebuiltMetaCheck.Status -eq "Invalid") {
                throw "prebuilt\gfsdk.meta.json verification failed: $($prebuiltMetaCheck.ErrorReason)."
            }
            if ($prebuiltMetaCheck.Status -eq "Valid" -and ($prebuiltSha -ine $prebuiltMetaCheck.Sha256)) {
                throw "prebuilt\gfsdk.dll failed gfsdk.meta.json SHA256 verification ($prebuiltSha vs $($prebuiltMetaCheck.Sha256))."
            }
            Write-Host "==> Using verified prebuilt LR/C client patch DLL (skipping Zig compile): $prebuiltDll" -ForegroundColor Cyan
        } else {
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
    if ($usingPrebuiltClient) {
        Write-Host "    Patch:    $prebuiltDll (prebuilt)"
    } else {
        Write-Host "    Patch:    $(Join-Path $ClientDir 'zig-out\bin\gfsdk.dll') (built)"
    }
}
Write-Host "    Next:     .\scripts\test-server.ps1 -Server $Server"
$global:LASTEXITCODE = 0
