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
$PatchDll = Join-Path $Root "client\zig-out\bin\gfsdk.dll"
if (-not (Test-Path -LiteralPath $PatchDll -PathType Leaf)) {
    throw "Client patch DLL not found at $PatchDll. Run .\scripts\setup.ps1 first."
}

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

Write-Host ""
Write-Host "[WARNING] NEVER patch a game directory used with live official accounts!" -ForegroundColor Yellow
Write-Host "          Always make an isolated cold copy first with .\scripts\clone-client.ps1." -ForegroundColor Yellow
Write-Host ""

$GameDir = Split-Path -Parent $ResolvedExe
$sdk = Find-EndfieldSdkDll -GameDir $GameDir -Region $Region
$TargetDll = $sdk.FullPath
$BackupDll = "$TargetDll.bak"

$originalSha = ""
if (-not (Test-Path -LiteralPath $BackupDll -PathType Leaf)) {
    Write-Host "==> Backing up original $($sdk.DllName) -> $BackupDll" -ForegroundColor Cyan
    Copy-Item -LiteralPath $TargetDll -Destination $BackupDll -Force
    $originalSha = Get-FileSha256 -Path $BackupDll
} else {
    $originalSha = Get-FileSha256 -Path $BackupDll
    Write-Host "==> Preserving existing backup: $BackupDll" -ForegroundColor DarkGray
}

Write-Host "==> Deploying open-source LR/C patch as $($sdk.Region) $($sdk.DllName)..." -ForegroundColor Cyan
Copy-Item -LiteralPath $PatchDll -Destination $TargetDll -Force
$patchedSha = Get-FileSha256 -Path $TargetDll

$statePath = Join-Path (Get-LocalStateDir) "client_state.json"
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
$effectiveAllowOfficial = [bool]($AllowOfficialDir -or $prevAllowOfficial)

$state = [ordered]@{
    exePath          = $ResolvedExe
    gameDir          = $GameDir
    region           = $sdk.Region
    dllName          = $sdk.DllName
    targetDllPath    = $TargetDll
    backupDllPath    = $BackupDll
    originalSha256   = $originalSha
    patchedSha256    = $patchedSha
    allowOfficialDir = $effectiveAllowOfficial
    patchedAtUtc     = (Get-Date).ToUniversalTime().ToString("o")
}
$state | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $statePath -Encoding UTF8

Write-Host ""
Write-Host "==> Client patch installed!" -ForegroundColor Green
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
