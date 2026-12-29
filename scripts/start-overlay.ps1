param(
    [string]$AdminAddr = "127.0.0.1:10088",
    [int]$BridgePort = 10081,
    [switch]$Rebuild,
    [switch]$SelfTest
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "common.ps1")

$adminEp = Split-HostPort -Endpoint $AdminAddr
if ($BridgePort -lt 1 -or $BridgePort -gt 65535) {
    throw "Invalid BridgePort '$BridgePort' (must be 1..65535)."
}
if ($BridgePort -ne 10081) {
    Write-Host "[WARN] BridgePort '$BridgePort' differs from Zig trainer_bridge default (10081); in-game bridge may not connect." -ForegroundColor Yellow
}

$Root = Get-WorkspaceRoot
$csproj = Join-Path $Root "ef-server\src\Endfield.Overlay\Endfield.Overlay.csproj"
$exe = Join-Path $Root "ef-server\src\Endfield.Overlay\bin\Release\net9.0-windows\Endfield.Overlay.exe"

if ($Rebuild -or -not (Test-Path -LiteralPath $exe -PathType Leaf)) {
    if (-not (Test-Path -LiteralPath $csproj -PathType Leaf)) {
        throw "Endfield.Overlay project not found at: $csproj"
    }
    Write-Host "==> Building Endfield.Overlay (Release)..." -ForegroundColor Cyan
    & dotnet build $csproj -c Release -v minimal
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to build Endfield.Overlay (exit code $LASTEXITCODE)."
    }
}

if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) {
    throw "Endfield.Overlay executable not found after build: $exe"
}

if ($SelfTest) {
    Write-Host "==> Running Endfield.Overlay --self-test ..." -ForegroundColor Cyan
    & $exe --self-test
    exit $LASTEXITCODE
}

$adminUrl = "http://$(ConvertTo-ProbeHost -Addr $adminEp.Addr):$($adminEp.Port)"
$overlayDir = Split-Path -Parent $exe
$proc = Start-Process -FilePath $exe `
    -ArgumentList @("--admin-url", $adminUrl, "--bridge-port", "$BridgePort") `
    -WorkingDirectory $overlayDir `
    -PassThru

Write-Host "==> Started Endfield.Overlay (PID $($proc.Id))" -ForegroundColor Green
Write-Host "    Admin API : $adminUrl"
Write-Host "    Bridge    : 127.0.0.1:$BridgePort"
Write-Host "    Hotkeys   : Insert / F1 = Toggle Menu" -ForegroundColor Cyan
Write-Host "                F2          = Toggle Free Fly" -ForegroundColor Cyan
Write-Host "                F3          = Kill Nearby Enemies" -ForegroundColor Cyan
Write-Host "                F4          = Skip Current Mission" -ForegroundColor Cyan
