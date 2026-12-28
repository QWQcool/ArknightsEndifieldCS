<#
.SYNOPSIS
    One-click Arknights: Endfield version upgrade pipeline orchestrator.

.DESCRIPTION
    Safely runs a 5-stage upgrade workflow against an isolated client clone
    (NEVER touching the live Hypergryph Launcher directory):
      1. Client version sniff & 5-check LR/C + VFS compatibility preflight (inspect-client.py)
      2. Full self-contained core (21) + extended (133) table extraction & snapshot diff (extract-client-tables.py --include-core)
      3. IL2CPP Protobuf & gameplay enum extraction, diff & optional Day-0 proto emission (extract-il2cpp-diff.py)
      4. Snapshot archival & unified Markdown upgrade report assembly (ef-server/.upgrade/upgrade-report-<ver>.md)
      5. Release build & automated xUnit gatekeeper test verification (dotnet build / dotnet test)

.EXAMPLE
    .\scripts\upgrade-version.ps1 -ClientDir D:\ArknightsEndifieldClient_1.8.0

.EXAMPLE
    .\scripts\upgrade-version.ps1 -CloneFromOfficial -EmitProto
#>
param(
    [string]$ClientDir = "",
    [switch]$CloneFromOfficial,
    [string]$BaselineDir = "",
    [switch]$CompareSameVersion,
    [switch]$EmitProto,
    [switch]$SkipTests,
    [string]$OfficialDir = "D:\Hypergryph Launcher\games\Arknights Endfield"
)

$ErrorActionPreference = "Stop"
try {
    [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
} catch {
}

. (Join-Path $PSScriptRoot "common.ps1")

$script:Utf8NoBom = New-Object System.Text.UTF8Encoding($false)

# ---------------------------------------------------------------------------
# Helpers (Windows PowerShell 5.1 & PowerShell 7+ compatible)
# ---------------------------------------------------------------------------

function Write-Utf8NoBom {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Content
    )
    $parent = Split-Path -Parent $Path
    if ($parent -and -not (Test-Path -LiteralPath $parent -PathType Container)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }
    [System.IO.File]::WriteAllText($Path, $Content, $script:Utf8NoBom)
}

function Read-Utf8Text {
    param([Parameter(Mandatory = $true)][string]$Path)
    return [System.IO.File]::ReadAllText($Path, [System.Text.Encoding]::UTF8)
}

function Assert-SafeClientDir {
    param([Parameter(Mandatory = $true)][string]$Path)
    $candidates = New-Object System.Collections.Generic.List[string]
    $candidates.Add($Path)
    try {
        $candidates.Add([System.IO.Path]::GetFullPath($Path))
    } catch {
    }
    if (Test-Path -LiteralPath $Path) {
        try {
            $candidates.Add((Resolve-Path -LiteralPath $Path).Path)
        } catch {
        }
    }
    foreach ($cand in $candidates) {
        if ($cand -and ($cand.IndexOf("Hypergryph Launcher", [System.StringComparison]::OrdinalIgnoreCase) -ge 0)) {
            throw "[SAFETY BLOCK] Refusing to use ClientDir inside 'Hypergryph Launcher': '$cand'. Point -ClientDir to an isolated client clone (e.g. D:\ArknightsEndifieldClient_1.8.0) or pass -CloneFromOfficial."
        }
    }
}

function Resolve-DefaultClientDir {
    $statePath = Join-Path (Get-LocalStateDir) "client_state.json"
    if (Test-Path -LiteralPath $statePath -PathType Leaf) {
        try {
            $state = (Read-Utf8Text -Path $statePath) | ConvertFrom-Json
            if ($state) {
                foreach ($propName in @("ClientDir", "clientDir", "gameDir", "GameDir")) {
                    $prop = $state.PSObject.Properties[$propName]
                    if ($prop -and $prop.Value -and -not [string]::IsNullOrWhiteSpace([string]$prop.Value)) {
                        return ([string]$prop.Value).Trim()
                    }
                }
                $exeProp = $state.PSObject.Properties["exePath"]
                if ($exeProp -and $exeProp.Value -and -not [string]::IsNullOrWhiteSpace([string]$exeProp.Value)) {
                    $parent = Split-Path -Parent ([string]$exeProp.Value).Trim()
                    if (-not [string]::IsNullOrWhiteSpace($parent)) {
                        return $parent
                    }
                }
            }
        } catch {
            Write-Host "[WARN] Failed to parse $statePath; falling back to default ClientDir." -ForegroundColor Yellow
        }
    }
    return "D:\ArknightsEndifieldClient_1.7.2"
}

function Invoke-NativeCommand {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [string[]]$Arguments = @(),
        [switch]$CaptureOutput
    )
    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    $PSNativeCommandUseErrorActionPreference = $false
    try {
        if ($CaptureOutput) {
            $lines = New-Object System.Collections.Generic.List[string]
            & $FilePath @Arguments 2>&1 | ForEach-Object {
                $text = if ($_ -is [System.Management.Automation.ErrorRecord]) { $_.ToString() } else { "$_" }
                $lines.Add($text)
                Write-Host $text
            }
            $code = $LASTEXITCODE
            return [PSCustomObject]@{
                ExitCode = $code
                Output   = ($lines -join "`n")
            }
        } else {
            & $FilePath @Arguments
            return [PSCustomObject]@{
                ExitCode = $LASTEXITCODE
                Output   = ""
            }
        }
    } finally {
        $ErrorActionPreference = $prevEap
    }
}

function Convert-EmbeddedMarkdown {
    param(
        [Parameter(Mandatory = $true)][string]$Markdown,
        [int]$DemoteLevels = 1
    )
    $rawLines = $Markdown -split "\r?\n"
    $out = New-Object System.Collections.Generic.List[string]
    $inFence = $false
    $skippedFirstH1 = $false

    foreach ($line in $rawLines) {
        if ($line -match '^\s*```') {
            $inFence = -not $inFence
            $out.Add($line)
            continue
        }
        if (-not $inFence) {
            if (-not $skippedFirstH1 -and $line -match '^#\s+') {
                $skippedFirstH1 = $true
                continue
            }
            if ($line -match '^(#{1,6})(\s+.*)$') {
                $hashes = $Matches[1]
                $rest = $Matches[2]
                $newLevel = [Math]::Min(6, $hashes.Length + $DemoteLevels)
                $out.Add(('#' * $newLevel) + $rest)
                continue
            }
        }
        $out.Add($line)
    }

    return ($out -join "`n").Trim()
}

function Format-BaselineTablesSummary {
    param([Parameter(Mandatory = $true)][pscustomobject]$SnapshotObj)
    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add("> First-run baseline snapshot created (no prior version baseline found to diff against).")
    $lines.Add("")

    if ($SnapshotObj.vfs) {
        $vfs = $SnapshotObj.vfs
        $lines.Add("### VFS Catalog Versions")
        $lines.Add("")
        $lines.Add("| VFS Block | Source | Catalog Version | Code Version |")
        $lines.Add("| :--- | :--- | ---: | ---: |")
        $lines.Add("| Table (``42A8FCA6``) | ``$($vfs.tableCatalogSource)`` | ``$($vfs.tableCatalogVersion)`` | ``$($vfs.tableCodeVersion)`` |")
        if ($vfs.PSObject.Properties["jsonDataCatalogVersion"]) {
            $lines.Add("| JsonData (``775A31D1``) | ``$($vfs.jsonDataCatalogSource)`` | ``$($vfs.jsonDataCatalogVersion)`` | ``$($vfs.jsonDataCodeVersion)`` |")
        }
        $lines.Add("")
    }

    if ($SnapshotObj.counts) {
        $lines.Add("### Tracked Domain Counts")
        $lines.Add("")
        $lines.Add("| Domain | Count |")
        $lines.Add("| :--- | ---: |")
        foreach ($prop in $SnapshotObj.counts.PSObject.Properties) {
            $lines.Add("| ``$($prop.Name)`` | $($prop.Value) |")
        }
    }

    return ($lines -join "`n").Trim()
}

function Build-ActionableChecklist {
    param(
        [Parameter(Mandatory = $true)][pscustomobject]$InspectObj,
        [pscustomobject]$Il2CppDiffObj,
        [bool]$EmitProtoEnabled,
        [string]$ProtoBackupUpgradePath,
        [string]$ProtoBackupRunPath,
        [string]$ResolvedClientDir,
        [bool]$IsNewClone
    )

    $items = New-Object System.Collections.Generic.List[string]

    # 1. Inspect-client 5-check actionable hints
    foreach ($chk in $InspectObj.checks) {
        if ($chk.status -eq "PASS") { continue }
        switch ([int]$chk.id) {
            1 {
                $missingOff = @()
                $missingU8 = @()
                if ($chk.details -and $chk.details.PSObject.Properties["missing_vs_official"] -and $chk.details.missing_vs_official) {
                    $missingOff = @($chk.details.missing_vs_official)
                }
                if ($chk.details -and $chk.details.PSObject.Properties["missing_vs_u8_iat"] -and $chk.details.missing_vs_u8_iat) {
                    $missingU8 = @($chk.details.missing_vs_u8_iat)
                }
                if ($missingOff.Count -gt 0 -or $missingU8.Count -gt 0) {
                    $allMissing = @($missingOff + $missingU8 | Select-Object -Unique)
                    $items.Add("- [ ] **[LR/C SDK Parity]** Missing SDK export(s) (``$($allMissing -join ', ')``): update ``patches/apply_patches.py`` (or ``client/src/``) and rebuild ``client/`` via ``.\scripts\setup.ps1 -SkipServer``.")
                } elseif ($chk.status -eq "FAIL") {
                    $items.Add("- [ ] **[LR/C SDK Parity]** Check #1 failed ($($chk.summary)): verify ``patches/apply_patches.py`` (``HgSdkLogOutAndRemove`` / ``beyond.hycdn.cn``) and rebuild ``client/zig-out/bin/gfsdk.dll``.")
                } else {
                    $items.Add("- [ ] **[LR/C SDK Parity Warning]** $($chk.summary) - verify ``hgsdk.dll.bak`` / ``gfsdk.dll.bak`` is preserved alongside the patched DLL.")
                }
            }
            2 {
                if ($chk.status -eq "FAIL") {
                    $items.Add("- [ ] **[OneChannelLC Hook]** Ordinal #1/#2 hook check failed ($($chk.summary)): inspect prologue bytes in ``inspect.json`` and update ``client/src/interceptor.zig`` / ``LauncherCheckBypass``.")
                } else {
                    $items.Add("- [ ] **[OneChannelLC Warning]** $($chk.summary)")
                }
            }
            3 {
                $items.Add("- [ ] **[GameAssembly il2cpp_*]** Missing required IL2CPP C exports ($($chk.summary)): update symbol bindings in ``client/src/``.")
            }
            4 {
                if ($chk.status -eq "FAIL") {
                    $items.Add("- [ ] **[Managed Hooks]** Critical ``global-metadata.dat`` hook target(s) changed ($($chk.summary)): update method names/arities in ``client/src/`` (or ``patches/apply_patches.py``) and rebuild ``LR/C``.")
                } else {
                    $items.Add("- [ ] **[Optional Managed Hooks]** Optional hook warning ($($chk.summary)): review camera/timescale/snapshot hooks in ``client/src/``.")
                }
            }
            5 {
                $items.Add("- [ ] **[VFS ChaCha20 BLC]** VFS BLC decrypt/parse failed ($($chk.summary)): check whether ``VFS_CHACHA_KEY`` or BLC catalog format changed in ``ef-server/scripts/extract-client-tables.py`` and ``inspect-client.py``.")
            }
        }
    }

    # 2. Protobuf schema drift hints
    if ($Il2CppDiffObj -and $Il2CppDiffObj.PSObject.Properties["proto_diff"] -and $Il2CppDiffObj.proto_diff) {
        $pd = $Il2CppDiffObj.proto_diff
        $ms = $pd.messages.summary
        $pes = $pd.proto_enums.summary
        $protoChanged = (
            [int]$ms.added_message_count -gt 0 -or
            [int]$ms.removed_message_count -gt 0 -or
            [int]$ms.tag_diffs -gt 0 -or
            [int]$ms.wire_type_diffs -gt 0 -or
            [int]$ms.oneof_diffs -gt 0 -or
            [int]$pes.added_value_count -gt 0 -or
            [int]$pes.removed_value_count -gt 0 -or
            [int]$pes.renumbered_value_count -gt 0
        )
        if ($protoChanged) {
            $stats = "msgs +$($ms.added_message_count)/-$($ms.removed_message_count)/~$($ms.modified_message_count), tag_diffs=$($ms.tag_diffs), wire_type_diffs=$($ms.wire_type_diffs), oneof_diffs=$($ms.oneof_diffs), proto_enums +$($pes.added_value_count)/-$($pes.removed_value_count)/renum=$($pes.renumbered_value_count)"
            if ($EmitProtoEnabled) {
                $bakNote = if ($ProtoBackupUpgradePath -and $ProtoBackupRunPath) {
                    " (backups: ``$ProtoBackupUpgradePath``, ``$ProtoBackupRunPath``)"
                } elseif ($ProtoBackupUpgradePath) {
                    " (backup: ``$ProtoBackupUpgradePath``)"
                } else {
                    ""
                }
                $items.Add("- [ ] **[Proto Regenerated]** ``ef-server/proto/endfield.proto`` was updated via ``-EmitProto`` ($stats)$bakNote. Review any handler updates needed in ``ef-server/src/Endfield.Server/``.")
            } else {
                $items.Add("- [ ] **[Protobuf Schema Drift]** Detected protocol differences vs ``ef-server/proto/endfield.proto`` ($stats). Re-run with ``-EmitProto`` for Day-0 regeneration via MSBuild + ``normalize_proto.py``, or sync updated ``endfield.proto`` from upstream ``server/``.")
            }
        }
    }

    # 3. Gameplay enum drift hints (UnlockSystemType / BitsetType / Factory / Mission)
    if ($Il2CppDiffObj -and $Il2CppDiffObj.PSObject.Properties["snapshot_diff"] -and $Il2CppDiffObj.snapshot_diff -and
        $Il2CppDiffObj.snapshot_diff.PSObject.Properties["gameplay_enums"] -and $Il2CppDiffObj.snapshot_diff.gameplay_enums) {
        $ge = $Il2CppDiffObj.snapshot_diff.gameplay_enums
        $modEnums = $ge.modified_enums
        $unlockOrBitsetChanged = New-Object System.Collections.Generic.List[string]
        $otherGameplayChanged = New-Object System.Collections.Generic.List[string]

        if ($modEnums) {
            foreach ($prop in $modEnums.PSObject.Properties) {
                if ($prop.Name -in @("Beyond.GEnums.UnlockSystemType", "Beyond.GEnums.BitsetType")) {
                    $unlockOrBitsetChanged.Add($prop.Name)
                } else {
                    $otherGameplayChanged.Add($prop.Name)
                }
            }
        }
        if ($unlockOrBitsetChanged.Count -gt 0) {
            $items.Add("- [ ] **[UnlockSystemType / BitsetType]** Changes detected in ``$($unlockOrBitsetChanged -join ', ')`` - update default unlock systems / bitset initialization in ``ef-server/src/Endfield.Server/Storage/DefaultPlayerFactory.cs``.")
        }
        if ($otherGameplayChanged.Count -gt 0) {
            $items.Add("- [ ] **[Gameplay Enums]** Changes detected in ``$($otherGameplayChanged -join ', ')`` - review Factory AIC / Mission handlers in ``ef-server/src/Endfield.Server/``.")
        }
    }

    # 4. ClientVersion.json update note
    if ($InspectObj.PSObject.Properties["writeConfig"] -and $InspectObj.writeConfig) {
        $wc = $InspectObj.writeConfig
        $keys = if ($wc.updatedKeys) { @($wc.updatedKeys) } else { @() }
        if ($keys.Count -gt 0) {
            $items.Add("- [ ] **[ClientVersion.json]** Updated keys ``$($keys -join ', ')`` in ``ef-server/assets/configs/ClientVersion.json`` - confirm ``domain`` / ``canaryKeys`` if CDN host or cipher key rotated.")
        }
    }

    # 5. New clone patch reminder
    if ($IsNewClone) {
        $exePath = Join-Path $ResolvedClientDir "Endfield.exe"
        $items.Add("- [ ] **[Deploy Patch to New Clone]** Before launching the newly cloned client, deploy ``LR/C`` to the clone via ``.\scripts\setup-pc.ps1 -ExePath `"$exePath`"``.")
    }

    if ($items.Count -eq 0) {
        $items.Add("- [x] All 5 LR/C & VFS compatibility checks passed and no breaking Protobuf or gameplay enum changes were detected.")
    }

    return ($items -join "`n")
}

# ---------------------------------------------------------------------------
# Entrypoint & Pre-flight Safety Checks
# ---------------------------------------------------------------------------

$Root = Get-WorkspaceRoot
$EfServerDir = Join-Path $Root "ef-server"
$UpgradeRoot = Join-Path $EfServerDir ".upgrade"
$SnapshotsRoot = Join-Path $UpgradeRoot "snapshots"
$runStamp = (Get-Date).ToString("yyyyMMdd-HHmmss")
$RunDir = Join-Path (Join-Path $UpgradeRoot "runs") $runStamp

$pythonCmd = Get-Command python -ErrorAction SilentlyContinue
if (-not $pythonCmd) {
    throw "Python 3.12+ is required on PATH to run upgrade-version.ps1."
}
if (-not $SkipTests) {
    $dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $dotnetCmd) {
        throw ".NET 9 SDK ('dotnet') is required on PATH (or pass -SkipTests to skip Stage 5)."
    }
}

$isNewClone = $false
if ($CloneFromOfficial) {
    if ([string]::IsNullOrWhiteSpace($ClientDir)) {
        $ClientDir = "D:\ArknightsEndifieldClient_$runStamp"
    }
    # Safety Guard BEFORE calling clone-client.ps1
    Assert-SafeClientDir -Path $ClientDir

    if (-not (Test-Path -LiteralPath $OfficialDir -PathType Container)) {
        throw "Official client directory not found: $OfficialDir (override with -OfficialDir if installed elsewhere)."
    }

    Write-Host "==> Cloning official client via NTFS Junction (official directory remains untouched)..." -ForegroundColor Cyan
    Write-Host "    Source: $OfficialDir"
    Write-Host "    Target: $ClientDir"
    $global:LASTEXITCODE = 0
    & (Join-Path $PSScriptRoot "clone-client.ps1") -SourceDir $OfficialDir -TargetDir $ClientDir -Junction -Force
    if ($null -ne $LASTEXITCODE -and $LASTEXITCODE -ne 0) {
        throw "clone-client.ps1 -Junction failed with exit code $LASTEXITCODE."
    }
    $isNewClone = $true
} else {
    if ([string]::IsNullOrWhiteSpace($ClientDir)) {
        $ClientDir = Resolve-DefaultClientDir
        Write-Host "==> Resolved ClientDir: $ClientDir" -ForegroundColor DarkGray
    }
    # Safety Guard BEFORE calling any script
    Assert-SafeClientDir -Path $ClientDir
}

if (-not (Test-Path -LiteralPath $ClientDir -PathType Container)) {
    throw "ClientDir not found: $ClientDir"
}
$ClientDir = (Resolve-Path -LiteralPath $ClientDir).Path
Assert-SafeClientDir -Path $ClientDir

$ResolvedBaselineDir = ""
$BaselineLabel = "(none - baseline creation mode)"
if (-not [string]::IsNullOrWhiteSpace($BaselineDir)) {
    if (-not (Test-Path -LiteralPath $BaselineDir -PathType Container)) {
        throw "BaselineDir not found: $BaselineDir"
    }
    $ResolvedBaselineDir = (Resolve-Path -LiteralPath $BaselineDir).Path
    $BaselineLabel = Split-Path -Leaf $ResolvedBaselineDir
}

New-Item -ItemType Directory -Path $RunDir -Force | Out-Null
New-Item -ItemType Directory -Path $SnapshotsRoot -Force | Out-Null

Write-Host ""
Write-Host "=============================================================================" -ForegroundColor Cyan
Write-Host " Arknights: Endfield Version Upgrade Pipeline" -ForegroundColor Cyan
Write-Host "=============================================================================" -ForegroundColor Cyan
Write-Host "  ClientDir : $ClientDir"
Write-Host "  RunDir    : $RunDir"
Write-Host "  EmitProto : $EmitProto"
Write-Host "  SkipTests : $SkipTests"
Write-Host ""

# ---------------------------------------------------------------------------
# Stage 1: Client Version Sniff & 5-Check LR/C Compat Preflight
# ---------------------------------------------------------------------------

Write-Host "==> [Stage 1/5] Client Version Sniff & 5-Check LR/C Compatibility Preflight..." -ForegroundColor Cyan

$inspectScript = Join-Path $EfServerDir "scripts\inspect-client.py"
$clientVersionConfig = Join-Path $EfServerDir "assets\configs\ClientVersion.json"
$inspectJson = Join-Path $RunDir "inspect.json"
$inspectMd = Join-Path $RunDir "inspect.md"

$stage1Args = @(
    "-X", "utf8",
    $inspectScript,
    "--client-dir", $ClientDir,
    "--write-config", $clientVersionConfig,
    "--json-out", $inspectJson,
    "--md-out", $inspectMd
)
$res1 = Invoke-NativeCommand -FilePath "python" -Arguments $stage1Args
$inspectExit = $res1.ExitCode

if (-not (Test-Path -LiteralPath $inspectJson -PathType Leaf)) {
    throw "Stage 1 failed (exit code $inspectExit) and did not produce inspect.json. Verify ClientDir is a valid Endfield client."
}

$compatFailed = ($inspectExit -ne 0)
if ($compatFailed) {
    Write-Host "[WARN] Stage 1 reported COMPAT_FAILED (exit code $inspectExit). Continuing pipeline to assemble full diagnostic report..." -ForegroundColor Yellow
}

$inspectObj = (Read-Utf8Text -Path $inspectJson) | ConvertFrom-Json
$meta = $inspectObj.metadata
$ver = if ($meta -and $meta.clientVersion) { [string]$meta.clientVersion } else { "unknown-$runStamp" }
$safeVer = ($ver -replace '[\\/:*?"<>|]', '_').Trim()
if ([string]::IsNullOrWhiteSpace($safeVer)) { $safeVer = "unknown-$runStamp" }
$resVer = if ($meta -and $meta.resVersion) { [string]$meta.resVersion } else { "unknown" }
$region = if ($meta -and $meta.region) { [string]$meta.region } else { "unknown" }
$appId = if ($meta -and $meta.appId) { [string]$meta.appId } else { "unknown" }
$inspectOverall = if ($inspectObj.summary -and $inspectObj.summary.overall) { [string]$inspectObj.summary.overall } else { "UNKNOWN" }

# Auto-discover baseline snapshot if not explicitly supplied
if ([string]::IsNullOrWhiteSpace($ResolvedBaselineDir)) {
    $candidates = @(
        Get-ChildItem -LiteralPath $SnapshotsRoot -Directory -ErrorAction SilentlyContinue |
            Sort-Object -Property LastWriteTime -Descending
    )
    foreach ($cand in $candidates) {
        if ((-not $CompareSameVersion) -and ($cand.Name -ieq $safeVer)) {
            continue
        }
        $candTables = Join-Path $cand.FullName "tables_snapshot.json"
        if (Test-Path -LiteralPath $candTables -PathType Leaf) {
            $ResolvedBaselineDir = $cand.FullName
            $BaselineLabel = $cand.Name
            break
        }
    }
}

$TargetSnapshotDir = Join-Path $SnapshotsRoot $safeVer
New-Item -ItemType Directory -Path $TargetSnapshotDir -Force | Out-Null

Write-Host "    Detected Version : $ver (resVersion=$resVer, region=$region, appId=$appId)" -ForegroundColor Green
Write-Host "    Compat Preflight : $inspectOverall (exit=$inspectExit)" -ForegroundColor $(if ($compatFailed) { "Red" } else { "Green" })
Write-Host "    Baseline         : $BaselineLabel" -ForegroundColor DarkGray
Write-Host ""

# ---------------------------------------------------------------------------
# Stage 2: Full Self-Contained Core (21) + Extended (133) Table Extraction & Diff
# ---------------------------------------------------------------------------

Write-Host "==> [Stage 2/5] Extracting Core (21) + Extended (133) Client Tables & Snapshot Diff..." -ForegroundColor Cyan

$extractTablesScript = Join-Path $EfServerDir "scripts\extract-client-tables.py"
$tablesSnapshotJson = Join-Path $RunDir "tables_snapshot.json"
$tablesDiffMd = Join-Path $RunDir "tables_diff.md"

$stage2Args = New-Object System.Collections.Generic.List[string]
foreach ($a in @("-X", "utf8", $extractTablesScript, "--client-dir", $ClientDir, "--include-core", "--write-snapshot", $tablesSnapshotJson)) {
    $stage2Args.Add($a)
}

$hasTablesBaseline = $false
if (-not [string]::IsNullOrWhiteSpace($ResolvedBaselineDir)) {
    $baselineTablesSnap = Join-Path $ResolvedBaselineDir "tables_snapshot.json"
    if (Test-Path -LiteralPath $baselineTablesSnap -PathType Leaf) {
        $stage2Args.Add("--diff-snapshot")
        $stage2Args.Add($baselineTablesSnap)
        $stage2Args.Add("--diff-md")
        $stage2Args.Add($tablesDiffMd)
        $hasTablesBaseline = $true
    }
}

$res2 = Invoke-NativeCommand -FilePath "python" -Arguments $stage2Args.ToArray()
if ($res2.ExitCode -ne 0) {
    throw "Stage 2 (extract-client-tables.py) failed with exit code $($res2.ExitCode)."
}
Write-Host ""

# ---------------------------------------------------------------------------
# Stage 3: IL2CPP Protobuf (2,277 msgs) & Gameplay Enum Extraction & Diff
# ---------------------------------------------------------------------------

Write-Host "==> [Stage 3/5] Extracting IL2CPP Protobuf & Gameplay Enums..." -ForegroundColor Cyan

$il2cppScript = Join-Path $EfServerDir "scripts\extract-il2cpp-diff.py"
$protoPath = Join-Path $EfServerDir "proto\endfield.proto"
$fallbackServerProto = Join-Path $Root "server\proto\pb\endfield.proto"
$il2cppSnapshotJson = Join-Path $RunDir "il2cpp_snapshot.json"
$il2cppDiffJson = Join-Path $RunDir "il2cpp_diff.json"
$il2cppDiffMd = Join-Path $RunDir "il2cpp_diff.md"

$protoBackupUpgrade = ""
$protoBackupRun = ""

$stage3Args = New-Object System.Collections.Generic.List[string]
foreach ($a in @("-X", "utf8", $il2cppScript, "--client-dir", $ClientDir)) {
    $stage3Args.Add($a)
}

if (Test-Path -LiteralPath $protoPath -PathType Leaf) {
    $stage3Args.Add("--diff-proto")
    $stage3Args.Add($protoPath)
} elseif (Test-Path -LiteralPath $fallbackServerProto -PathType Leaf) {
    Write-Host "[WARN] ef-server/proto/endfield.proto missing; diffing against reference server/proto/pb/endfield.proto." -ForegroundColor Yellow
    $stage3Args.Add("--diff-proto")
    $stage3Args.Add($fallbackServerProto)
} else {
    Write-Host "[WARN] No existing endfield.proto found; skipping --diff-proto." -ForegroundColor Yellow
}

foreach ($a in @("--write-snapshot", $il2cppSnapshotJson, "--json-out", $il2cppDiffJson, "--md-out", $il2cppDiffMd)) {
    $stage3Args.Add($a)
}

if (-not [string]::IsNullOrWhiteSpace($ResolvedBaselineDir)) {
    $baselineIl2cppSnap = Join-Path $ResolvedBaselineDir "il2cpp_snapshot.json"
    if (Test-Path -LiteralPath $baselineIl2cppSnap -PathType Leaf) {
        $stage3Args.Add("--diff-snapshot")
        $stage3Args.Add($baselineIl2cppSnap)
    }
}

if ($EmitProto) {
    $protoBackupUpgrade = Join-Path $UpgradeRoot "backup-$runStamp-endfield.proto"
    $protoBackupRun = Join-Path $RunDir "endfield.proto.bak"
    if (Test-Path -LiteralPath $protoPath -PathType Leaf) {
        Copy-Item -LiteralPath $protoPath -Destination $protoBackupUpgrade -Force
        Copy-Item -LiteralPath $protoPath -Destination $protoBackupRun -Force
        Write-Host "==> Backed up endfield.proto -> $protoBackupUpgrade" -ForegroundColor DarkGray
        $stage3Args.Add("--reference-proto")
        $stage3Args.Add($protoBackupRun)
    } elseif (Test-Path -LiteralPath $fallbackServerProto -PathType Leaf) {
        $stage3Args.Add("--reference-proto")
        $stage3Args.Add($fallbackServerProto)
    }
    $stage3Args.Add("--emit-proto")
    $stage3Args.Add($protoPath)
}

$res3 = Invoke-NativeCommand -FilePath "python" -Arguments $stage3Args.ToArray()
if ($res3.ExitCode -ne 0) {
    throw "Stage 3 (extract-il2cpp-diff.py) failed with exit code $($res3.ExitCode)."
}
Write-Host ""

# ---------------------------------------------------------------------------
# Stage 4: Save Snapshot & Assemble Unified Upgrade Report
# ---------------------------------------------------------------------------

Write-Host "==> [Stage 4/5] Saving Snapshot & Assembling Unified Upgrade Report..." -ForegroundColor Cyan

Copy-Item -LiteralPath $inspectJson -Destination (Join-Path $TargetSnapshotDir "inspect.json") -Force
Copy-Item -LiteralPath $tablesSnapshotJson -Destination (Join-Path $TargetSnapshotDir "tables_snapshot.json") -Force
Copy-Item -LiteralPath $il2cppSnapshotJson -Destination (Join-Path $TargetSnapshotDir "il2cpp_snapshot.json") -Force

$tablesSnapObj = (Read-Utf8Text -Path $tablesSnapshotJson) | ConvertFrom-Json
$il2cppDiffObj = if (Test-Path -LiteralPath $il2cppDiffJson -PathType Leaf) {
    (Read-Utf8Text -Path $il2cppDiffJson) | ConvertFrom-Json
} else {
    $null
}

$inspectBody = if (Test-Path -LiteralPath $inspectMd -PathType Leaf) {
    Convert-EmbeddedMarkdown -Markdown (Read-Utf8Text -Path $inspectMd) -DemoteLevels 1
} else {
    "_inspect.md was not generated._"
}

$tablesBody = if ($hasTablesBaseline -and (Test-Path -LiteralPath $tablesDiffMd -PathType Leaf)) {
    Convert-EmbeddedMarkdown -Markdown (Read-Utf8Text -Path $tablesDiffMd) -DemoteLevels 1
} else {
    Format-BaselineTablesSummary -SnapshotObj $tablesSnapObj
}

$il2cppBody = if (Test-Path -LiteralPath $il2cppDiffMd -PathType Leaf) {
    Convert-EmbeddedMarkdown -Markdown (Read-Utf8Text -Path $il2cppDiffMd) -DemoteLevels 1
} else {
    "_il2cpp_diff.md was not generated._"
}

$checklistBody = Build-ActionableChecklist `
    -InspectObj $inspectObj `
    -Il2CppDiffObj $il2cppDiffObj `
    -EmitProtoEnabled ([bool]$EmitProto) `
    -ProtoBackupUpgradePath $protoBackupUpgrade `
    -ProtoBackupRunPath $protoBackupRun `
    -ResolvedClientDir $ClientDir `
    -IsNewClone $isNewClone

$timestampIso = (Get-Date).ToString("yyyy-MM-dd HH:mm:ss zzz")
$baselineSummaryValue = if (-not [string]::IsNullOrWhiteSpace($ResolvedBaselineDir)) {
    "``$BaselineLabel`` (``$ResolvedBaselineDir``)"
} else {
    "_(none - baseline creation mode)_"
}
$emitProtoSummaryValue = if ($EmitProto) {
    if ($protoBackupUpgrade) { "``Enabled`` (backup: ``$protoBackupUpgrade``)" } else { "``Enabled``" }
} else {
    "``Disabled``"
}

$statusPlaceholder = "__OVERALL_STATUS__"
$prelimStatus = if ($compatFailed) { "COMPAT_FAILED" } elseif ($inspectOverall -eq "WARN") { "PASS (WITH WARNINGS)" } else { "PASS" }

$reportPath = Join-Path $UpgradeRoot "upgrade-report-$safeVer.md"
$reportSections = @(
    "# Endfield Version Upgrade Report - ``$ver``",
    "",
    "| Field | Value |",
    "| :--- | :--- |",
    "| **Overall Status** | **$statusPlaceholder** |",
    "| **Target Client Version** | ``$ver`` |",
    "| **Resource Version** | ``$resVer`` |",
    "| **Region / AppId** | ``$region`` / ``$appId`` |",
    "| **Client Dir** | ``$ClientDir`` |",
    "| **Baseline Compared** | $baselineSummaryValue |",
    "| **Snapshot Archived** | ``$TargetSnapshotDir`` |",
    "| **EmitProto Mode** | $emitProtoSummaryValue |",
    "| **Generated At** | ``$timestampIso`` |",
    "",
    "## 1. Client Inspection & LR/C Compatibility Preflight",
    "",
    $inspectBody,
    "",
    "## 2. Game Tables & Configs Diff (Core 21 + Extended 133)",
    "",
    $tablesBody,
    "",
    "## 3. IL2CPP Protobuf & Gameplay Enum Diff",
    "",
    $il2cppBody,
    "",
    "## 4. Actionable Checklist",
    "",
    $checklistBody,
    ""
)

$reportText = ($reportSections -join "`n").Replace($statusPlaceholder, $prelimStatus)
Write-Utf8NoBom -Path $reportPath -Content $reportText
Write-Host "    Archived snapshot : $TargetSnapshotDir" -ForegroundColor Green
Write-Host "    Report assembled  : $reportPath" -ForegroundColor Green
Write-Host ""

# ---------------------------------------------------------------------------
# Stage 5: Build & Automated Gatekeeper Verification
# ---------------------------------------------------------------------------

$buildFailed = $false
$testsFailed = $false
$buildStatusText = "SKIPPED (-SkipTests)"
$testStatusText = "SKIPPED (-SkipTests)"
$buildExcerpt = ""
$testExcerpt = ""

if ($SkipTests) {
    Write-Host "==> [Stage 5/5] Build & Automated Gatekeeper Verification skipped (-SkipTests)." -ForegroundColor Yellow
} else {
    Write-Host "==> [Stage 5/5] Building & Running Automated Gatekeeper Verification..." -ForegroundColor Cyan
    $slnPath = Join-Path $EfServerDir "ArknightsEndfield.sln"

    Write-Host "    -> dotnet build ef-server\ArknightsEndfield.sln -c Release -v minimal" -ForegroundColor DarkGray
    $buildRes = Invoke-NativeCommand -FilePath "dotnet" -Arguments @("build", $slnPath, "-c", "Release", "-v", "minimal") -CaptureOutput
    if ($buildRes.ExitCode -ne 0) {
        $buildFailed = $true
        $buildStatusText = "FAIL (exit code $($buildRes.ExitCode))"
        $testStatusText = "SKIPPED (build failed)"
        $tailLines = @($buildRes.Output -split "\r?\n" | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -Last 20)
        $buildExcerpt = $tailLines -join "`n"
    } else {
        $buildStatusText = "PASS (exit code 0)"

        Write-Host "    -> dotnet test ef-server\ArknightsEndfield.sln -c Release --no-build -v minimal" -ForegroundColor DarkGray
        $testRes = Invoke-NativeCommand -FilePath "dotnet" -Arguments @("test", $slnPath, "-c", "Release", "--no-build", "-v", "minimal") -CaptureOutput
        $summaryMatch = @($testRes.Output -split "\r?\n" | Where-Object { $_ -match '(Passed!|Failed!)\s+-' } | Select-Object -Last 1)
        if ($testRes.ExitCode -ne 0) {
            $testsFailed = $true
            $testStatusText = if ($summaryMatch.Count -gt 0) { "FAIL - $($summaryMatch[0].Trim().Replace('|', '\|'))" } else { "FAIL (exit code $($testRes.ExitCode))" }
            $tailLines = @($testRes.Output -split "\r?\n" | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -Last 25)
            $testExcerpt = $tailLines -join "`n"
        } else {
            $testStatusText = if ($summaryMatch.Count -gt 0) { "PASS - $($summaryMatch[0].Trim().Replace('|', '\|'))" } else { "PASS (exit code 0)" }
        }
    }
}

# Compute final overall status & update report
$failureTags = New-Object System.Collections.Generic.List[string]
if ($compatFailed) { $failureTags.Add("COMPAT_FAILED") }
if ($buildFailed) { $failureTags.Add("BUILD_FAILED") }
if ($testsFailed) { $failureTags.Add("TESTS_FAILED") }

$finalOverall = if ($failureTags.Count -gt 0) {
    $failureTags -join " + "
} elseif ($inspectOverall -eq "WARN") {
    "PASS (WITH WARNINGS)"
} else {
    "PASS"
}

$stage5Lines = New-Object System.Collections.Generic.List[string]
$stage5Lines.Add("## 5. Build & Gatekeeper Test Verification")
$stage5Lines.Add("")
$stage5Lines.Add("| Step | Status |")
$stage5Lines.Add("| :--- | :--- |")
$stage5Lines.Add("| ``dotnet build ef-server\ArknightsEndfield.sln -c Release`` | $buildStatusText |")
$stage5Lines.Add("| ``dotnet test ef-server\ArknightsEndfield.sln -c Release --no-build`` | $testStatusText |")
if (-not [string]::IsNullOrWhiteSpace($buildExcerpt)) {
    $stage5Lines.Add("")
    $stage5Lines.Add("### Build Failure Excerpt")
    $stage5Lines.Add("")
    $stage5Lines.Add('```text')
    $stage5Lines.Add($buildExcerpt)
    $stage5Lines.Add('```')
}
if (-not [string]::IsNullOrWhiteSpace($testExcerpt)) {
    $stage5Lines.Add("")
    $stage5Lines.Add("### Test Failure Excerpt")
    $stage5Lines.Add("")
    $stage5Lines.Add('```text')
    $stage5Lines.Add($testExcerpt)
    $stage5Lines.Add('```')
}
$stage5Lines.Add("")

$finalReportText = ($reportSections -join "`n").Replace($statusPlaceholder, $finalOverall) + "`n" + ($stage5Lines -join "`n")
Write-Utf8NoBom -Path $reportPath -Content $finalReportText

# ---------------------------------------------------------------------------
# Final Summary Banner
# ---------------------------------------------------------------------------

$hasAnyFailure = ($compatFailed -or $buildFailed -or $testsFailed)
$bannerColor = if ($hasAnyFailure) { "Red" } elseif ($inspectOverall -eq "WARN") { "Yellow" } else { "Green" }

Write-Host ""
Write-Host "=============================================================================" -ForegroundColor $bannerColor
Write-Host " Upgrade Pipeline Complete - $finalOverall" -ForegroundColor $bannerColor
Write-Host "=============================================================================" -ForegroundColor $bannerColor
Write-Host "  Version   : $ver ($resVer | $region appId=$appId)"
Write-Host "  Baseline  : $BaselineLabel"
Write-Host "  Compat    : $inspectOverall (exit=$inspectExit)"
Write-Host "  Build     : $buildStatusText"
Write-Host "  Tests     : $testStatusText"
Write-Host "  Snapshot  : $TargetSnapshotDir"
Write-Host "  Report    : $reportPath"
Write-Host "=============================================================================" -ForegroundColor $bannerColor

if ($hasAnyFailure) {
    exit 1
}
exit 0
