param(
    [string]$ExePath = "",
    [ValidateSet("Auto", "CN", "Global")]
    [string]$Region = "Auto",
    [switch]$AllowOfficialDir,
    [switch]$Force
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "common.ps1")

$Root = Get-WorkspaceRoot
$patchInfo = Resolve-EndfieldPatchDll -Root $Root
if ($patchInfo.Source -eq "missing") {
    if ($patchInfo.IsLfsPointer) {
        throw "Prebuilt client patch DLL at $($patchInfo.Path) is an unpulled Git LFS pointer. Run 'git lfs pull' to fetch the prebuilt gfsdk.dll, or run '.\scripts\setup.ps1' to compile it locally with Zig."
    }
    if ($patchInfo.IsCorruptPrebuilt) {
        throw "Prebuilt client patch DLL validation failed ($($patchInfo.CorruptReason)). Run 'git lfs pull' to repair prebuilt\gfsdk.dll, or run '.\scripts\setup.ps1' to compile it locally with Zig."
    }
    throw "Client patch DLL not found (checked client\zig-out\bin\gfsdk.dll and prebuilt\gfsdk.dll). Run 'git lfs pull' or '.\scripts\setup.ps1' first."
}
$PatchDll = $patchInfo.Path
Write-Host "==> Resolved client patch DLL ($($patchInfo.Source)): $PatchDll" -ForegroundColor DarkGray

$running = Get-Process -Name "Endfield" -ErrorAction SilentlyContinue
if ($running) {
    throw "Endfield.exe appears to be running (PID: $($running.Id -join ', ')). Close the game before patching."
}

$ResolvedExe = ""
if ($ExePath) {
    if (-not (Test-Path -LiteralPath $ExePath -PathType Leaf)) {
        throw "Game executable not found at: $ExePath"
    }
    $ResolvedExe = (Resolve-Path -LiteralPath $ExePath).Path
} else {
    Add-Type -AssemblyName System.Windows.Forms
    $dialog = New-Object System.Windows.Forms.OpenFileDialog
    $dialog.Title = "Select Endfield.exe in your ISOLATED CLONE directory"
    $dialog.Filter = "Endfield.exe|Endfield.exe|Executable (*.exe)|*.exe"
    $dialog.CheckFileExists = $true
    if ($dialog.ShowDialog() -ne [System.Windows.Forms.DialogResult]::OK) {
        Write-Host "==> Cancelled by user." -ForegroundColor Yellow
        return
    }
    $ResolvedExe = (Resolve-Path -LiteralPath $dialog.FileName).Path
}

if ((Split-Path -Leaf $ResolvedExe) -ine "Endfield.exe") {
    if (-not $Force) {
        throw "Selected file is not Endfield.exe: $ResolvedExe (pass -Force to override)."
    }
    Write-Host "[WARN] Proceeding with non-standard executable name: $ResolvedExe" -ForegroundColor Yellow
}

Write-Host "[INFO] Original SDK DLL will be backed up as .bak; when patching in-place, run .\restore-pc.bat before launching the official launcher/server." -ForegroundColor Yellow
Write-Host ""

$GameDir = Split-Path -Parent $ResolvedExe
$statePath = Join-Path (Get-LocalStateDir) "client_state.json"
$prevState = $null
$prevAllowOfficial = $false
if (Test-Path -LiteralPath $statePath -PathType Leaf) {
    try {
        $prevState = Get-Content -LiteralPath $statePath -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($prevState -and $prevState.allowOfficialDir -eq $true -and $prevState.exePath -and ([string]$prevState.exePath -ieq $ResolvedExe)) {
            $prevAllowOfficial = $true
        }
    } catch {
    }
}
$effectiveAllowOfficial = $true

$sdk = Find-EndfieldSdkDll -GameDir $GameDir -Region $Region
$TargetDll = $sdk.FullPath
$BackupDll = "$TargetDll.bak"
$deployTmp = "$TargetDll.deploy.tmp"
$rollbackTmp = "$TargetDll.rollback.tmp"

foreach ($candidatePath in @($TargetDll, $BackupDll, $deployTmp, $rollbackTmp)) {
    if (Test-PathEscapesRootViaReparse -TargetPath $candidatePath -RootDir $GameDir) {
        throw "Refusing to patch '$TargetDll': path '$candidatePath' traverses a junction/symlink outside '$GameDir' (protecting shared official data)."
    }
}

$patchSha = $patchInfo.Sha256
Add-KnownPatchHash -Sha256 $patchSha
$currentTargetSha = Get-FileSha256 -Path $TargetDll

$extraKnownPatches = @()
if ($prevState) {
    if ($prevState.patchedSha256) { $extraKnownPatches += [string]$prevState.patchedSha256 }
    if ($prevState.knownPatchSha256s) { $extraKnownPatches += @($prevState.knownPatchSha256s | ForEach-Object { [string]$_ }) }
}
if ($patchInfo.PrebuiltMetaSha256) {
    $extraKnownPatches += $patchInfo.PrebuiltMetaSha256
}
$prebuiltDllPath = Join-Path $Root "prebuilt\gfsdk.dll"
if ((Test-Path -LiteralPath $prebuiltDllPath -PathType Leaf) -and
    (-not (Test-IsGitLfsPointerFile -Path $prebuiltDllPath)) -and
    (Test-HasValidPeMzHeader -Path $prebuiltDllPath)) {
    # Always include any PE 'MZ'-valid prebuilt\gfsdk.dll SHA256 for historical patch recognition
    # even when it mismatches gfsdk.meta.json, so an older installed patch is never backed up as original.
    $candidatePrebuiltSha = Get-FileSha256 -Path $prebuiltDllPath
    if ($candidatePrebuiltSha) {
        $extraKnownPatches += $candidatePrebuiltSha
    }
}

$targetIsKnownPatch = Test-IsKnownPatchDll -FilePath $TargetDll -FileSha256 $currentTargetSha -BuiltPatchSha256 $patchSha -ExtraKnownPatchHashes $extraKnownPatches

$originalSha = ""
$createdBackup = $false
$timestamp = (Get-Date).ToUniversalTime().ToString("yyyyMMdd_HHmmss")

if (-not (Test-Path -LiteralPath $BackupDll -PathType Leaf)) {
    if ($targetIsKnownPatch) {
        throw "Target DLL ($TargetDll, SHA256=$currentTargetSha) appears to be an existing or older LR/C patch DLL and no .bak backup exists at $BackupDll. Refusing to back up a patch DLL as original. Restore or verify the official SDK DLL first."
    }
    Write-Host "==> Backing up original $($sdk.DllName) -> $BackupDll" -ForegroundColor Cyan
    Copy-Item -LiteralPath $TargetDll -Destination $BackupDll -Force
    $originalSha = Get-FileSha256 -Path $BackupDll
    if ($originalSha -ine $currentTargetSha) {
        Remove-Item -LiteralPath $BackupDll -Force -ErrorAction SilentlyContinue
        throw "Backup SHA256 verification failed after copying $TargetDll -> $BackupDll."
    }
    $createdBackup = $true
} else {
    $originalSha = Get-FileSha256 -Path $BackupDll
    $backupIsKnownPatch = Test-IsKnownPatchDll -FilePath $BackupDll -FileSha256 $originalSha -BuiltPatchSha256 $patchSha -ExtraKnownPatchHashes $extraKnownPatches
    if ($backupIsKnownPatch -and (-not $Force)) {
        throw "[BACKUP_CHECK_FAILED] Existing backup $BackupDll (SHA256=$originalSha) appears to be a patch DLL rather than an official SDK backup. Verify your official SDK files before passing -Force."
    }

    $backupStateMismatch = (
        $prevState -and
        $prevState.targetDllPath -and
        ([string]$prevState.targetDllPath -ieq $TargetDll) -and
        $prevState.originalSha256 -and
        ($originalSha -ine [string]$prevState.originalSha256)
    )
    if ($backupStateMismatch -and (-not $Force)) {
        throw "[BACKUP_CHECK_FAILED] Existing backup SHA256 mismatch at $BackupDll (expected $($prevState.originalSha256), got $originalSha). Pass -Force after verifying client files."
    }

    $targetChangedExternally = (
        ($currentTargetSha -ine $originalSha) -and
        (-not $targetIsKnownPatch)
    )
    if ($targetChangedExternally -and (-not $Force)) {
        throw "[BACKUP_CHECK_FAILED] Existing backup $BackupDll may be stale: target DLL SHA256 ($currentTargetSha) matches neither backup ($originalSha) nor any known patch ($patchSha). Client may have updated; verify version before passing -Force."
    }

    if ($Force -and ($backupStateMismatch -or $targetChangedExternally -or $backupIsKnownPatch)) {
        $archivedBak = "$BackupDll.pre_force_$timestamp.bak"
        Write-Host "[WARN] -Force specified with backup/target mismatch; archiving prior backup -> $archivedBak" -ForegroundColor Yellow
        Copy-Item -LiteralPath $BackupDll -Destination $archivedBak -Force

        if ($targetChangedExternally -and (-not $targetIsKnownPatch)) {
            $archivedTarget = "$TargetDll.pre_force_$timestamp.bak"
            Write-Host "[WARN] Saving current non-patch target DLL -> $archivedTarget and refreshing verified .bak" -ForegroundColor Yellow
            Copy-Item -LiteralPath $TargetDll -Destination $archivedTarget -Force
            Copy-Item -LiteralPath $TargetDll -Destination $BackupDll -Force
            $originalSha = Get-FileSha256 -Path $BackupDll
        }
    } else {
        Write-Host "==> Preserving verified backup: $BackupDll" -ForegroundColor DarkGray
    }
}

Write-Host "==> Deploying open-source LR/C patch ($($patchInfo.Source)) as $($sdk.Region) $($sdk.DllName)..." -ForegroundColor Cyan
$targetReplaced = $false
try {
    Copy-Item -LiteralPath $TargetDll -Destination $rollbackTmp -Force
    Copy-Item -LiteralPath $PatchDll -Destination $deployTmp -Force
    $stagedSha = Get-FileSha256 -Path $deployTmp
    if ($stagedSha -ine $patchSha) {
        throw "Staged patch DLL SHA256 verification failed (expected $patchSha, got $stagedSha)."
    }

    Move-Item -LiteralPath $deployTmp -Destination $TargetDll -Force
    $targetReplaced = $true
    $patchedSha = Get-FileSha256 -Path $TargetDll
    if ($patchedSha -ine $patchSha) {
        throw "Deployed patch DLL SHA256 verification failed (expected $patchSha, got $patchedSha)."
    }

    $knownHashSet = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($kh in $extraKnownPatches) {
        if ($kh) { $null = $knownHashSet.Add($kh.ToUpperInvariant()) }
    }
    $null = $knownHashSet.Add($patchedSha.ToUpperInvariant())

    $state = [ordered]@{
        exePath          = $ResolvedExe
        gameDir          = $GameDir
        region           = $sdk.Region
        dllName          = $sdk.DllName
        patchSource      = $patchInfo.Source
        targetDllPath    = $TargetDll
        backupDllPath    = $BackupDll
        originalSha256   = $originalSha
        patchedSha256    = $patchedSha
        knownPatchSha256s = @($knownHashSet | Sort-Object)
        allowOfficialDir = $effectiveAllowOfficial
        patchedAtUtc     = (Get-Date).ToUniversalTime().ToString("o")
    }
    Write-JsonFileAtomic -Path $statePath -Data $state -Depth 4
    Add-KnownPatchHash -Sha256 $patchedSha
} catch {
    $deployErr = $_
    if ($targetReplaced -and (Test-Path -LiteralPath $rollbackTmp -PathType Leaf)) {
        Write-Host "[WARN] Deployment/state persistence failed; rolling back target DLL..." -ForegroundColor Yellow
        try {
            Move-Item -LiteralPath $rollbackTmp -Destination $TargetDll -Force
            if ($createdBackup -and (Test-Path -LiteralPath $BackupDll -PathType Leaf)) {
                Remove-Item -LiteralPath $BackupDll -Force -ErrorAction SilentlyContinue
            }
        } catch {
            Write-Host "[ERROR] Rollback of $TargetDll failed: $($_.Exception.Message)" -ForegroundColor Red
        }
    }
    throw $deployErr
} finally {
    foreach ($tmp in @($deployTmp, $rollbackTmp)) {
        if (Test-Path -LiteralPath $tmp -PathType Leaf) {
            Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
        }
    }
}

Write-Host ""
Write-Host "==> Client patch installed!" -ForegroundColor Green
Write-Host "    Source:   $($patchInfo.Source) ($PatchDll)"
Write-Host "    Region:   $($sdk.Region)"
Write-Host "    Target:   $TargetDll"
Write-Host "    Backup:   $BackupDll"
Write-Host "    Orig SHA: $originalSha"
Write-Host "    New  SHA: $patchedSha"
Write-Host "    State:    $statePath"
Write-Host ""
Write-Host "    How to launch:"
Write-Host "      1. Start the server: .\scripts\start-server.ps1"
Write-Host "      2. Run directly:     $ResolvedExe"
Write-Host "      3. Verify an ASCII art console spawns, then enter a digits-only UID in the debug login window."
Write-Host "    How to revert:"
Write-Host "      .\scripts\restore-pc.ps1"
$global:LASTEXITCODE = 0
