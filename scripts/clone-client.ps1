param(
    [Parameter(Mandatory = $true)][string]$SourceDir,
    [Parameter(Mandatory = $true)][string]$TargetDir,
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

Write-Host "==> Cloning official client into isolated directory..." -ForegroundColor Cyan
Write-Host "    Source: $srcFull"
Write-Host "    Target: $dstFull"

if (-not (Test-Path -LiteralPath $dstFull -PathType Container)) {
    New-Item -ItemType Directory -Path $dstFull -Force | Out-Null
}

& robocopy.exe $srcFull $dstFull /E /MT:16 /R:2 /W:2 /NP /NFL /NDL
$rc = $LASTEXITCODE
if ($rc -ge 8) {
    throw "robocopy failed with exit code $rc"
}

Write-Host "==> Clone completed (robocopy exit code $rc)." -ForegroundColor Green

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
