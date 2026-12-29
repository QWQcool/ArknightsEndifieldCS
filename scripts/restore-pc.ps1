param(
    [string]$ExePath = "",
    [ValidateSet("Auto", "CN", "Global")]
    [string]$Region = "Auto",
    [switch]$Force
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "common.ps1")

$running = Get-Process -Name "Endfield" -ErrorAction SilentlyContinue
if ($running) {
    throw "Endfield.exe appears to be running (PID: $($running.Id -join ', ')). Close the game before restoring."
}

$Root = Get-WorkspaceRoot
$patchInfo = Resolve-EndfieldPatchDll -Root $Root
$builtPatchSha = if ($patchInfo.Source -ne "missing") { $patchInfo.Sha256 } else { "" }

$statePath = Join-Path (Get-LocalStateDir) "client_state.json"
$state = $null
$stateCorrupt = $false
if (Test-Path -LiteralPath $statePath -PathType Leaf) {
    try {
        $state = Get-Content -LiteralPath $statePath -Raw -Encoding UTF8 | ConvertFrom-Json
    } catch {
        $state = $null
        $stateCorrupt = $true
        Write-Host "[WARN] Failed to parse $statePath ($($_.Exception.Message))." -ForegroundColor Yellow
    }
}

$gameDir = ""
$targetDll = ""
$backupDll = ""
$expectedOriginalSha = ""
$expectedPatchedSha = ""
$extraKnownPatches = @()
$clearState = $false

if ($ExePath) {
    if (-not (Test-Path -LiteralPath $ExePath -PathType Leaf)) {
        throw "Game executable not found at: $ExePath"
    }
    $resolvedExe = (Resolve-Path -LiteralPath $ExePath).Path
    $gameDir = Split-Path -Parent $resolvedExe
    $sdk = Find-EndfieldSdkDll -GameDir $gameDir -Region $Region
    $targetDll = $sdk.FullPath
    $backupDll = "$targetDll.bak"
    if ($state -and $state.targetDllPath -and ([string]$state.targetDllPath -ieq $targetDll)) {
        $expectedOriginalSha = [string]$state.originalSha256
        $expectedPatchedSha = [string]$state.patchedSha256
        if ($state.knownPatchSha256s) { $extraKnownPatches += @($state.knownPatchSha256s | ForEach-Object { [string]$_ }) }
        $clearState = $true
    } elseif ($stateCorrupt) {
        Write-Host "[WARN] Proceeding with explicit -ExePath restore despite corrupt client_state.json." -ForegroundColor Yellow
    }
} elseif ($state -and $state.targetDllPath -and $state.backupDllPath) {
    $targetDll = [string]$state.targetDllPath
    $backupDll = [string]$state.backupDllPath
    if ($state.gameDir) {
        $gameDir = [string]$state.gameDir
    } elseif ($state.exePath) {
        $gameDir = Split-Path -Parent ([string]$state.exePath)
    } else {
        $gameDir = Split-Path -Parent $targetDll
    }
    $expectedOriginalSha = [string]$state.originalSha256
    $expectedPatchedSha = [string]$state.patchedSha256
    if ($state.knownPatchSha256s) { $extraKnownPatches += @($state.knownPatchSha256s | ForEach-Object { [string]$_ }) }
    $clearState = $true
} else {
    if ($stateCorrupt) {
        throw "Saved client_state.json at $statePath is corrupt. Pass -ExePath <path\to\Endfield.exe> to restore safely."
    }
    throw "No saved client_state.json found. Pass -ExePath <path\to\Endfield.exe> to restore."
}

if ([string]::IsNullOrWhiteSpace($gameDir) -or -not (Test-Path -LiteralPath $gameDir -PathType Container)) {
    throw "Could not resolve valid game directory for restore: '$gameDir'."
}

$restoreTmp = "$targetDll.restore.tmp"
foreach ($candidatePath in @($targetDll, $backupDll, $restoreTmp)) {
    if (Test-PathEscapesRootViaReparse -TargetPath $candidatePath -RootDir $gameDir) {
        throw "Refusing to restore '$targetDll': path '$candidatePath' escapes game directory '$gameDir' via junction/symlink (protecting shared official data)."
    }
}

if (-not (Test-Path -LiteralPath $backupDll -PathType Leaf)) {
    throw "Backup DLL not found at: $backupDll"
}

if ($expectedPatchedSha) {
    $extraKnownPatches += $expectedPatchedSha
}
if ($patchInfo.PrebuiltMetaSha256) {
    $extraKnownPatches += $patchInfo.PrebuiltMetaSha256
}
$prebuiltDllPath = Join-Path $Root "prebuilt\gfsdk.dll"
if ((Test-Path -LiteralPath $prebuiltDllPath -PathType Leaf) -and (-not (Test-IsGitLfsPointerFile -Path $prebuiltDllPath))) {
    $extraKnownPatches += (Get-FileSha256 -Path $prebuiltDllPath)
}

$backupSha = Get-FileSha256 -Path $backupDll
if ($expectedOriginalSha -and ($backupSha -ine $expectedOriginalSha)) {
    throw "Backup SHA256 mismatch BEFORE restore! Expected $expectedOriginalSha, got $backupSha. Target DLL left untouched; keeping backup at $backupDll."
}

$backupLooksLikePatch = Test-IsKnownPatchDll -FilePath $backupDll -FileSha256 $backupSha -BuiltPatchSha256 $builtPatchSha -ExtraKnownPatchHashes $extraKnownPatches
if ($backupLooksLikePatch -and (-not $Force)) {
    throw "Refusing to restore from $backupDll (SHA256=$backupSha): backup appears to be an LR/C patch DLL rather than an original official SDK DLL. Pass -Force to override."
}

$alreadyRestored = $false
if (Test-Path -LiteralPath $targetDll -PathType Leaf) {
    $currentTargetSha = Get-FileSha256 -Path $targetDll
    if ($currentTargetSha -ieq $backupSha) {
        $alreadyRestored = $true
        Write-Host "==> Target DLL already matches verified backup ($backupSha)." -ForegroundColor DarkGray
    } else {
        $currentMatchesRecordedPatch = Test-IsKnownPatchDll -FilePath $targetDll -FileSha256 $currentTargetSha -BuiltPatchSha256 $builtPatchSha -ExtraKnownPatchHashes $extraKnownPatches
        if (-not $currentMatchesRecordedPatch -and (-not $Force)) {
            throw "Refusing to overwrite current target DLL ($targetDll, SHA256=$currentTargetSha): it does not match the recorded patch DLL or known LR/C patch builds (client may have been updated to a newer official SDK). Keeping backup at $backupDll. Pass -Force to override."
        }
        if (-not $currentMatchesRecordedPatch -and $Force) {
            $ts = (Get-Date).ToUniversalTime().ToString("yyyyMMdd_HHmmss")
            $savedCur = "$targetDll.pre_restore_$ts.bak"
            Write-Host "[WARN] -Force specified on unrecognized target DLL; saving current DLL -> $savedCur" -ForegroundColor Yellow
            Copy-Item -LiteralPath $targetDll -Destination $savedCur -Force
        }
    }
}

$restoredSha = $backupSha
if (-not $alreadyRestored) {
    Write-Host "==> Restoring original DLL from verified backup..." -ForegroundColor Cyan
    try {
        Copy-Item -LiteralPath $backupDll -Destination $restoreTmp -Force
        $tmpSha = Get-FileSha256 -Path $restoreTmp
        if ($tmpSha -ine $backupSha) {
            throw "Temp restore file SHA256 verification failed (expected $backupSha, got $tmpSha)! Target DLL left untouched."
        }
        Move-Item -LiteralPath $restoreTmp -Destination $targetDll -Force
        $restoredSha = Get-FileSha256 -Path $targetDll
    } finally {
        if (Test-Path -LiteralPath $restoreTmp -PathType Leaf) {
            Remove-Item -LiteralPath $restoreTmp -Force -ErrorAction SilentlyContinue
        }
    }
}

if ($restoredSha -ine $backupSha) {
    throw "SHA256 mismatch after restore! Expected backup SHA256 $backupSha, got $restoredSha. Keeping backup at $backupDll."
}
if ($expectedOriginalSha -and ($restoredSha -ine $expectedOriginalSha)) {
    throw "SHA256 mismatch after restore! Expected $expectedOriginalSha, got $restoredSha. Keeping backup at $backupDll."
}

Remove-Item -LiteralPath $backupDll -Force
if ($clearState -and (Test-Path -LiteralPath $statePath -PathType Leaf)) {
    Remove-Item -LiteralPath $statePath -Force
}

Write-Host "==> Client DLL restored cleanly!" -ForegroundColor Green
Write-Host "    Target: $targetDll"
Write-Host "    SHA256: $restoredSha"
$global:LASTEXITCODE = 0
