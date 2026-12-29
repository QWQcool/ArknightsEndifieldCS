param(
    [switch]$NoBuild,
    [ValidateSet("Debug", "ReleaseSafe", "ReleaseSmall", "ReleaseFast")]
    [string]$Optimize = "ReleaseSafe",
    [switch]$Force
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "common.ps1")

$Root = Get-WorkspaceRoot
$ApplyPatchesScript = Join-Path $Root "patches\apply_patches.py"

function Get-UnexpectedSubmoduleChanges {
    param(
        [Parameter(Mandatory = $true)][string]$SubDir,
        [string[]]$AllowedUntracked = @()
    )
    if (-not (Test-Path -LiteralPath (Join-Path $SubDir ".git"))) { return @() }
    $lines = @(& git -C $SubDir status --porcelain --untracked-files=all 2>$null)
    if ($LASTEXITCODE -ne 0) { return @() }
    $unexpected = New-Object System.Collections.Generic.List[string]
    foreach ($line in $lines) {
        if ([string]::IsNullOrWhiteSpace($line) -or $line.Length -lt 4) { continue }
        $xy = $line.Substring(0, 2)
        $rel = $line.Substring(3).Trim()
        # Any staged change is always unexpected manual work
        if ($xy[0] -ne ' ' -and $xy[0] -ne '?') {
            $unexpected.Add("[$xy] $rel")
            continue
        }
        # Untracked files outside known build/patch outputs are unexpected
        if ($xy -eq '??') {
            $norm = $rel.Replace('\', '/')
            $allowed = $false
            foreach ($prefix in $AllowedUntracked) {
                if ($norm.Equals($prefix, [System.StringComparison]::OrdinalIgnoreCase) -or
                    $norm.StartsWith("$prefix/", [System.StringComparison]::OrdinalIgnoreCase)) {
                    $allowed = $true
                    break
                }
            }
            if (-not $allowed) {
                $unexpected.Add("[$xy] $rel")
            }
        }
    }
    return @($unexpected)
}

if (-not $Force) {
    $dirtyServer = @(Get-UnexpectedSubmoduleChanges -SubDir (Join-Path $Root "server") -AllowedUntracked @("zig-out", ".zig-cache"))
    $dirtyClient = @(Get-UnexpectedSubmoduleChanges -SubDir (Join-Path $Root "client") -AllowedUntracked @("zig-out", ".zig-cache", "src/trainer_bridge.zig"))
    if ($dirtyServer.Count -gt 0 -or $dirtyClient.Count -gt 0) {
        $details = @()
        if ($dirtyServer.Count -gt 0) { $details += "server/: $($dirtyServer -join ', ')" }
        if ($dirtyClient.Count -gt 0) { $details += "client/: $($dirtyClient -join ', ')" }
        throw "Detected uncommitted/staged/untracked local edits in submodules ($($details -join '; ')). Commit or stash your edits first, or pass -Force to discard."
    }
}

Write-Host "==> Resetting local patches in server/ and client/..." -ForegroundColor Cyan
$resetArgs = @($ApplyPatchesScript, "--reset")
if ($Force) {
    $helpText = (& python $ApplyPatchesScript --help 2>&1 | Out-String)
    if ($helpText -match "--force") {
        $resetArgs += "--force"
    }
}
& python @resetArgs
if ($LASTEXITCODE -ne 0) {
    throw "Safe patch reset failed (local modifications may exist). Inspect changes or pass -Force to discard unknown edits."
}

if (-not $Force) {
    foreach ($subName in @("server", "client")) {
        $subPath = Join-Path $Root $subName
        if (-not (Test-Path -LiteralPath (Join-Path $subPath ".git"))) { continue }
        $remaining = @(& git -C $subPath status --porcelain --untracked-files=no 2>$null | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
        if ($remaining.Count -gt 0) {
            throw "Submodule '$subName' still has uncommitted tracked modifications after patch reset: $($remaining -join '; '). Refusing to overwrite; stash/commit or pass -Force."
        }
    }
}

Write-Host "==> Updating submodules from upstream..." -ForegroundColor Cyan
& git -C $Root submodule update --remote --merge
if ($LASTEXITCODE -ne 0) { throw "git submodule update failed" }

Write-Host "==> Re-applying local patches..." -ForegroundColor Cyan
& python $ApplyPatchesScript
if ($LASTEXITCODE -ne 0) { throw "patch re-apply failed" }

if (-not $NoBuild) {
    Write-Host "==> Rebuilding server and client binaries ($Optimize)..." -ForegroundColor Cyan
    & (Join-Path $PSScriptRoot "setup.ps1") -Optimize $Optimize
    if ($LASTEXITCODE -ne 0) { throw "rebuild failed" }
}

Write-Host "==> Update complete!" -ForegroundColor Green
$global:LASTEXITCODE = 0
