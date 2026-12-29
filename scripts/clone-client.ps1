param(
    [Parameter(Mandatory = $true)][string]$SourceDir,
    [Parameter(Mandatory = $true)][string]$TargetDir,
    [switch]$Junction,
    [switch]$Force
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "common.ps1")

if (-not (Test-Path -LiteralPath $SourceDir -PathType Container)) {
    throw "Source directory not found: $SourceDir"
}

$srcFull = [System.IO.Path]::GetFullPath((Resolve-Path -LiteralPath $SourceDir).Path).TrimEnd('\', '/')
$dstFull = [System.IO.Path]::GetFullPath($TargetDir).TrimEnd('\', '/')

if ($dstFull.Equals($srcFull, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "TargetDir cannot be the same as SourceDir: $dstFull"
}
if ($dstFull.StartsWith($srcFull + "\", [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "TargetDir cannot be inside SourceDir ($srcFull -> $dstFull)."
}

if ((Test-Path -LiteralPath $dstFull) -and -not $Force) {
    throw "TargetDir already exists: $dstFull. Choose a new path or pass -Force to merge/update."
}

$exeInRoot = Join-Path $srcFull "Endfield.exe"
$exeFound = $exeInRoot
if (-not (Test-Path -LiteralPath $exeInRoot -PathType Leaf)) {
    $nested = Get-ChildItem -LiteralPath $srcFull -File -Filter "Endfield.exe" -Recurse -Depth 2 -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($nested) {
        $exeFound = $nested.FullName
        Write-Host "[WARN] Endfield.exe is not at SourceDir root; found at: $exeFound" -ForegroundColor Yellow
    } else {
        Write-Host "[WARN] Endfield.exe not found under $srcFull (continuing copy anyway)." -ForegroundColor Yellow
        $exeFound = $null
    }
}

if ($Junction) {
    $junctionCandidates = @("Endfield_Data", "CefView")
    $junctionTargets = @()
    foreach ($sub in $junctionCandidates) {
        $srcSub = Join-Path $srcFull $sub
        if (Test-Path -LiteralPath $srcSub -PathType Container) {
            $junctionTargets += [PSCustomObject]@{
                Name    = $sub
                SrcPath = $srcSub
                DstPath = (Join-Path $dstFull $sub)
            }
        }
    }

    # Phase 1: Preflight validate ALL junction slots before making ANY destructive change
    $existingJunctionInfo = @{}
    if ((Test-Path -LiteralPath $dstFull) -and -not (Test-Path -LiteralPath $dstFull -PathType Container)) {
        throw "Target path '$dstFull' exists and is not a directory."
    }
    foreach ($jt in $junctionTargets) {
        if (Test-Path -LiteralPath $jt.DstPath) {
            $item = Get-Item -LiteralPath $jt.DstPath -Force
            $isReparse = [bool]($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint)
            if (-not $isReparse) {
                throw "Target path '$($jt.DstPath)' already exists as a real directory/file (not a junction). Choose a fresh TargetDir."
            }
            $rawOldTarget = @($item.Target)[0]
            $oldTarget = if (-not [string]::IsNullOrWhiteSpace([string]$rawOldTarget)) {
                ConvertFrom-ReparseTargetPath -Target ([string]$rawOldTarget) -LinkPath $jt.DstPath
            } else {
                ""
            }
            $existingJunctionInfo[$jt.Name] = [PSCustomObject]@{
                DstPath   = $jt.DstPath
                OldTarget = $oldTarget
            }
        }
    }

    Write-Host "==> Creating lightweight NTFS Junction isolation copy (<1 GB)..." -ForegroundColor Cyan
    Write-Host "    Source: $srcFull"
    Write-Host "    Target: $dstFull"
    if ($junctionTargets.Count -gt 0) {
        Write-Host "    Shared: $($junctionTargets.Name -join ', ')"
    }

    if (-not (Test-Path -LiteralPath $dstFull -PathType Container)) {
        New-Item -ItemType Directory -Path $dstFull -Force | Out-Null
    }

    # Phase 2: Copy non-junction files FIRST while excluding source & existing target junctions
    # If robocopy fails, all existing junctions remain completely untouched.
    $robocopyArgs = @($srcFull, $dstFull, "/E", "/XJ")
    if ($junctionTargets.Count -gt 0) {
        $robocopyArgs += "/XD"
        foreach ($jt in $junctionTargets) {
            $robocopyArgs += $jt.SrcPath
            $robocopyArgs += $jt.DstPath
        }
    }
    $robocopyArgs += @("/XF", "*.bak", "lrc.log", "/MT:8", "/R:2", "/W:2", "/NP", "/NFL", "/NDL")

    & robocopy.exe @robocopyArgs
    $rc = $LASTEXITCODE
    if ($rc -ge 8) {
        throw "robocopy failed with exit code $rc (existing junctions preserved)"
    }

    # Phase 3: Atomically-rolled-back junction creation/refresh
    $removedOldJunctions = New-Object System.Collections.Generic.List[object]
    $createdNewJunctions = New-Object System.Collections.Generic.List[string]
    try {
        foreach ($jt in $junctionTargets) {
            $expectedSrcNorm = Normalize-ComparablePath -Path $jt.SrcPath
            if ($existingJunctionInfo.ContainsKey($jt.Name)) {
                $oldInfo = $existingJunctionInfo[$jt.Name]
                $oldNorm = if ($oldInfo.OldTarget) { Normalize-ComparablePath -Path $oldInfo.OldTarget } else { "" }
                if ($oldNorm -and $oldNorm.Equals($expectedSrcNorm, [System.StringComparison]::OrdinalIgnoreCase)) {
                    Write-Host "==> Keeping verified junction: $($jt.DstPath) -> $($jt.SrcPath)" -ForegroundColor DarkGray
                    continue
                }
                Write-Host "==> Refreshing existing junction: $($jt.DstPath)" -ForegroundColor DarkGray
                [System.IO.Directory]::Delete($jt.DstPath, $false)
                $removedOldJunctions.Add($oldInfo)
            }

            & cmd.exe /c "mklink /J `"$($jt.DstPath)`" `"$($jt.SrcPath)`""
            if ($LASTEXITCODE -ne 0) {
                throw "mklink /J failed for $($jt.DstPath) -> $($jt.SrcPath)"
            }
            $createdNewJunctions.Add($jt.DstPath)

            $checkItem = Get-Item -LiteralPath $jt.DstPath -Force
            if (-not ($checkItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint)) {
                throw "Verification failed: $($jt.DstPath) is not a ReparsePoint/Junction."
            }
            $createdTargetRaw = @($checkItem.Target)[0]
            if (-not [string]::IsNullOrWhiteSpace([string]$createdTargetRaw)) {
                $createdTargetNorm = Normalize-ComparablePath -Path (ConvertFrom-ReparseTargetPath -Target ([string]$createdTargetRaw) -LinkPath $jt.DstPath)
                if (-not $createdTargetNorm.Equals($expectedSrcNorm, [System.StringComparison]::OrdinalIgnoreCase)) {
                    throw "Verification failed: junction $($jt.DstPath) resolves to '$createdTargetNorm' instead of '$expectedSrcNorm'."
                }
            }
        }
    } catch {
        $jErr = $_
        Write-Host "[WARN] Junction creation/refresh failed; rolling back junction changes..." -ForegroundColor Yellow
        foreach ($newDst in $createdNewJunctions) {
            try {
                if (Test-Path -LiteralPath $newDst) {
                    $ni = Get-Item -LiteralPath $newDst -Force
                    if ($ni.Attributes -band [System.IO.FileAttributes]::ReparsePoint) {
                        [System.IO.Directory]::Delete($newDst, $false)
                    }
                }
            } catch {
            }
        }
        foreach ($oldInfo in $removedOldJunctions) {
            if ($oldInfo.OldTarget -and (Test-Path -LiteralPath $oldInfo.OldTarget -PathType Container) -and -not (Test-Path -LiteralPath $oldInfo.DstPath)) {
                try {
                    & cmd.exe /c "mklink /J `"$($oldInfo.DstPath)`" `"$($oldInfo.OldTarget)`"" | Out-Null
                } catch {
                }
            }
        }
        throw $jErr
    }

    # Measure actual copied bytes excluding junction directories
    $copiedBytes = [int64]0
    $queue = New-Object System.Collections.Generic.Queue[string]
    $queue.Enqueue($dstFull)
    while ($queue.Count -gt 0) {
        $cur = $queue.Dequeue()
        foreach ($entry in (Get-ChildItem -LiteralPath $cur -Force -ErrorAction SilentlyContinue)) {
            if ($entry.Attributes -band [System.IO.FileAttributes]::ReparsePoint) {
                continue
            }
            if ($entry.PSIsContainer) {
                $queue.Enqueue($entry.FullName)
            } else {
                $copiedBytes += [int64]$entry.Length
            }
        }
    }
    $copiedMB = [math]::Round($copiedBytes / 1MB, 1)

    Write-Host "==> Lightweight junction clone completed (robocopy exit code $rc)." -ForegroundColor Green
    Write-Host "    Copied size:     $copiedMB MB (heavy data shared via NTFS Junction)"
    Write-Host "    [INFO] Official SDK DLL stays completely untouched." -ForegroundColor DarkGray
    Write-Host "    [NOTE] Future official launcher major updates will also update the shared Endfield_Data." -ForegroundColor Yellow
    Write-Host "    [SAFE DELETE] To remove later, unlink junctions first via 'rmdir `"<TargetDir>\Endfield_Data`"' and 'rmdir `"<TargetDir>\CefView`"' (do NOT use PowerShell 5.1 Remove-Item -Recurse on the parent)." -ForegroundColor Yellow
} else {
    Write-Host "==> Cloning official client into isolated directory..." -ForegroundColor Cyan
    Write-Host "    Source: $srcFull"
    Write-Host "    Target: $dstFull"

    if (-not (Test-Path -LiteralPath $dstFull -PathType Container)) {
        New-Item -ItemType Directory -Path $dstFull -Force | Out-Null
    }

    & robocopy.exe $srcFull $dstFull /E /XF "*.bak" "lrc.log" /MT:16 /R:2 /W:2 /NP /NFL /NDL
    $rc = $LASTEXITCODE
    if ($rc -ge 8) {
        throw "robocopy failed with exit code $rc"
    }

    Write-Host "==> Clone completed (robocopy exit code $rc)." -ForegroundColor Green
}

try {
    $sdk = Find-EndfieldSdkDll -GameDir $dstFull -Region Auto
    $sha = Get-FileSha256 -Path $sdk.FullPath
    Write-Host "    Detected region: $($sdk.Region)"
    Write-Host "    SDK DLL:         $($sdk.FullPath)"
    Write-Host "    SHA256:          $sha"
} catch {
    Write-Host "[WARN] Could not auto-detect SDK DLL in clone: $($_.Exception.Message)" -ForegroundColor Yellow
}

if ($exeFound) {
    $relExe = $exeFound.Substring($srcFull.Length).TrimStart('\', '/')
    $clonedExe = Join-Path $dstFull $relExe
    Write-Host ""
    Write-Host "==> Next step (patch ONLY this isolated clone, never the official directory):" -ForegroundColor Cyan
    Write-Host "    .\scripts\setup-pc.ps1 -ExePath `"$clonedExe`""
} else {
    Write-Host ""
    Write-Host "==> Next step: locate Endfield.exe inside `"$dstFull`" and run .\scripts\setup-pc.ps1 -ExePath <path>" -ForegroundColor Cyan
}
$global:LASTEXITCODE = 0
