param(
    [switch]$NoBuild,
    [ValidateSet("Debug", "ReleaseSafe", "ReleaseSmall", "ReleaseFast")]
    [string]$Optimize = "ReleaseSafe"
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "common.ps1")

$Root = Get-WorkspaceRoot

Write-Host "==> Resetting local patches in server/ and client/..." -ForegroundColor Cyan
python (Join-Path $Root "patches\apply_patches.py") --reset
if ($LASTEXITCODE -ne 0) { throw "patch reset failed" }

Write-Host "==> Updating submodules from upstream..." -ForegroundColor Cyan
git -C $Root submodule update --remote --merge
if ($LASTEXITCODE -ne 0) { throw "git submodule update failed" }

Write-Host "==> Re-applying local patches..." -ForegroundColor Cyan
python (Join-Path $Root "patches\apply_patches.py")
if ($LASTEXITCODE -ne 0) { throw "patch re-apply failed" }

if (-not $NoBuild) {
    Write-Host "==> Rebuilding server and client binaries ($Optimize)..." -ForegroundColor Cyan
    & (Join-Path $PSScriptRoot "setup.ps1") -Optimize $Optimize
    if ($LASTEXITCODE -ne 0) { throw "rebuild failed" }
}

Write-Host "==> Update complete!" -ForegroundColor Green
