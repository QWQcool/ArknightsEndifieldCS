param(
    [string]$ExePath = "",
    [ValidateSet("Auto", "CN", "Global")]
    [string]$Region = "Auto"
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "common.ps1")

$running = Get-Process -Name "Endfield" -ErrorAction SilentlyContinue
if ($running) {
    throw "Endfield.exe appears to be running (PID: $($running.Id -join ', ')). Close the game before restoring."
}

$statePath = Join-Path (Get-LocalStateDir) "client_state.json"
$state = $null
if (Test-Path -LiteralPath $statePath -PathType Leaf) {
    $state = Get-Content -LiteralPath $statePath -Raw -Encoding UTF8 | ConvertFrom-Json
}

$targetDll = ""
$backupDll = ""
$expectedSha = ""
$clearState = $false

if ($ExePath) {
    if (-not (Test-Path -LiteralPath $ExePath -PathType Leaf)) {
        throw "Game executable not found at: $ExePath"
    }
    $gameDir = Split-Path -Parent (Resolve-Path -LiteralPath $ExePath).Path
    $sdk = Find-EndfieldSdkDll -GameDir $gameDir -Region $Region
    $targetDll = $sdk.FullPath
    $backupDll = "$targetDll.bak"
    if ($state -and $state.targetDllPath -and ($state.targetDllPath -ieq $targetDll)) {
        $expectedSha = [string]$state.originalSha256
        $clearState = $true
    }
} elseif ($state -and $state.targetDllPath -and $state.backupDllPath) {
    $targetDll = [string]$state.targetDllPath
    $backupDll = [string]$state.backupDllPath
    $expectedSha = [string]$state.originalSha256
    $clearState = $true
} else {
    throw "No saved client_state.json found. Pass -ExePath <path\to\Endfield.exe> to restore."
}

if (-not (Test-Path -LiteralPath $backupDll -PathType Leaf)) {
    throw "Backup DLL not found at: $backupDll"
}

$backupSha = Get-FileSha256 -Path $backupDll
if ($expectedSha -and ($backupSha -ine $expectedSha)) {
    throw "Backup SHA256 mismatch BEFORE restore! Expected $expectedSha, got $backupSha. Target DLL left untouched; keeping backup at $backupDll."
}

Write-Host "==> Restoring original DLL from verified backup..." -ForegroundColor Cyan
$restoreTmp = "$targetDll.restore.tmp"
Copy-Item -LiteralPath $backupDll -Destination $restoreTmp -Force
$tmpSha = Get-FileSha256 -Path $restoreTmp
if ($tmpSha -ine $backupSha) {
    Remove-Item -LiteralPath $restoreTmp -Force -ErrorAction SilentlyContinue
    throw "Temp restore file SHA256 verification failed! Target DLL left untouched."
}
Move-Item -LiteralPath $restoreTmp -Destination $targetDll -Force
$restoredSha = Get-FileSha256 -Path $targetDll

if ($expectedSha -and ($restoredSha -ine $expectedSha)) {
    throw "SHA256 mismatch after restore! Expected $expectedSha, got $restoredSha. Keeping backup at $backupDll."
}

Remove-Item -LiteralPath $backupDll -Force
if ($clearState -and (Test-Path -LiteralPath $statePath -PathType Leaf)) {
    Remove-Item -LiteralPath $statePath -Force
}

Write-Host "==> Client DLL restored cleanly!" -ForegroundColor Green
Write-Host "    Target: $targetDll"
Write-Host "    SHA256: $restoredSha"
