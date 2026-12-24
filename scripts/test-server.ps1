param(
    [string]$ConfAddr = "127.0.0.1:10001",
    [string]$GameAddr = "127.0.0.1:30000"
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "common.ps1")

$Root = Get-WorkspaceRoot
$ServerDir = Join-Path $Root "server"
$ConfsvExe = Join-Path $ServerDir "zig-out\bin\lr-confsv.exe"
$GamesvExe = Join-Path $ServerDir "zig-out\bin\lr-gamesv.exe"
$PatchDll = Join-Path $Root "client\zig-out\bin\gfsdk.dll"

foreach ($artifact in @($ConfsvExe, $GamesvExe, $PatchDll)) {
    if (-not (Test-Path -LiteralPath $artifact -PathType Leaf)) {
        throw "Required build artifact missing: $artifact. Run .\scripts\setup.ps1 first."
    }
}

$confEp = Split-HostPort -Endpoint $ConfAddr
$gameEp = Split-HostPort -Endpoint $GameAddr

if (Test-TcpPortListening -Addr $confEp.Addr -Port $confEp.Port) {
    throw "Port $ConfAddr is already occupied before test."
}
if (Test-TcpPortListening -Addr $gameEp.Addr -Port $gameEp.Port) {
    throw "Port $GameAddr is already occupied before test."
}

$logDir = Join-Path (Get-LocalStateDir) "logs"
if (-not (Test-Path -LiteralPath $logDir -PathType Container)) {
    New-Item -ItemType Directory -Path $logDir -Force | Out-Null
}

$confOut = Join-Path $logDir "test-confsv.stdout.log"
$confErr = Join-Path $logDir "test-confsv.stderr.log"
$gameOut = Join-Path $logDir "test-gamesv.stdout.log"
$gameErr = Join-Path $logDir "test-gamesv.stderr.log"

$confProc = $null
$gameProc = $null
$failed = $false

function Wait-ForPort([System.Diagnostics.Process]$Proc, [string]$Name, [string]$Addr, [int]$Port, [int]$TimeoutSec, [string]$ErrLog) {
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ((Get-Date) -lt $deadline) {
        if ($Proc.HasExited) {
            $errText = if (Test-Path -LiteralPath $ErrLog) { (Get-Content -LiteralPath $ErrLog -Raw -ErrorAction SilentlyContinue) } else { "" }
            throw "$Name exited early (exit code $($Proc.ExitCode)). $errText"
        }
        if (Test-TcpPortListening -Addr $Addr -Port $Port -TimeoutMs 250) {
            return
        }
        Start-Sleep -Milliseconds 150
    }
    throw "Timed out after ${TimeoutSec}s waiting for $Name on ${Addr}:${Port}."
}

function Invoke-HttpCheck([string]$Url, [string]$Label, [scriptblock]$AssertBlock) {
    $resp = Invoke-WebRequest -Uri $Url -TimeoutSec 5 -UseBasicParsing
    if ($resp.StatusCode -ne 200) {
        throw "[$Label] Expected HTTP 200, got $($resp.StatusCode)"
    }
    & $AssertBlock $resp.Content
    Write-Host "[PASS] $Label (HTTP 200)" -ForegroundColor Green
}

try {
    Write-Host "==> Starting temporary LR/S processes for smoke test..." -ForegroundColor Cyan
    $confProc = Start-Process -FilePath $ConfsvExe `
        -ArgumentList @("-l", $ConfAddr) `
        -WorkingDirectory $ServerDir `
        -NoNewWindow -PassThru `
        -RedirectStandardOutput $confOut `
        -RedirectStandardError $confErr

    $gameProc = Start-Process -FilePath $GamesvExe `
        -ArgumentList @("-l", $GameAddr) `
        -WorkingDirectory $ServerDir `
        -NoNewWindow -PassThru `
        -RedirectStandardOutput $gameOut `
        -RedirectStandardError $gameErr

    Wait-ForPort -Proc $confProc -Name "lr-confsv" -Addr $confEp.Addr -Port $confEp.Port -TimeoutSec 5 -ErrLog $confErr
    Write-Host "[PASS] lr-confsv listening on $ConfAddr" -ForegroundColor Green

    $baseUrl = "http://$ConfAddr"

    Invoke-HttpCheck "$baseUrl/get_server_list" "GET /get_server_list" {
        param($body)
        $json = $body | ConvertFrom-Json
        $match = $json.servers | Where-Object { $_.addr -eq "127.0.0.1" -and $_.port -eq 30000 }
        if (-not $match) { throw "Server list missing 127.0.0.1:30000. Body: $body" }
    }

    Invoke-HttpCheck "$baseUrl/api/game/get_latest" "GET /api/game/get_latest" {
        param($body)
        $json = $body | ConvertFrom-Json
        if ($json.version -ne "1.7.2") { throw "Expected version 1.7.2, got '$($json.version)'" }
    }

    Invoke-HttpCheck "$baseUrl/api/game/get_latest_resources" "GET /api/game/get_latest_resources" {
        param($body)
        $json = $body | ConvertFrom-Json
        if ($body -notlike "*12641590-7*") { throw "Expected resource version 12641590-7 in response. Body: $body" }
    }

    foreach ($cfgName in @("game_config", "network_config")) {
        $url = "$baseUrl/api/remote_config/v2/canary?appId=3&configName=$cfgName"
        Invoke-HttpCheck $url "GET canary CN appId=3 ($cfgName)" {
            param($body)
            $trimmed = $body.Trim()
            if ([string]::IsNullOrWhiteSpace($trimmed)) {
                throw "Empty base64 response for $cfgName"
            }
            $decoded = [Convert]::FromBase64String($trimmed)
            if ($decoded.Length -eq 0) {
                throw "Decoded base64 payload is empty for $cfgName"
            }
        }
    }

    Wait-ForPort -Proc $gameProc -Name "lr-gamesv" -Addr $gameEp.Addr -Port $gameEp.Port -TimeoutSec 15 -ErrLog $gameErr
    if ($gameProc.HasExited) {
        throw "lr-gamesv exited right after opening port $GameAddr"
    }
    Write-Host "[PASS] lr-gamesv listening on $GameAddr (assets loaded)" -ForegroundColor Green
} catch {
    $failed = $true
    Write-Host "[FAIL] $($_.Exception.Message)" -ForegroundColor Red
} finally {
    foreach ($p in @($gameProc, $confProc)) {
        if ($p -and -not $p.HasExited) {
            Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
        }
    }
    $releaseDeadline = (Get-Date).AddSeconds(3)
    while ((Get-Date) -lt $releaseDeadline) {
        $cBusy = Test-TcpPortListening -Addr $confEp.Addr -Port $confEp.Port -TimeoutMs 150
        $gBusy = Test-TcpPortListening -Addr $gameEp.Addr -Port $gameEp.Port -TimeoutMs 150
        if (-not $cBusy -and -not $gBusy) { break }
        Start-Sleep -Milliseconds 150
    }
    if ((Test-TcpPortListening -Addr $confEp.Addr -Port $confEp.Port -TimeoutMs 150) -or
        (Test-TcpPortListening -Addr $gameEp.Addr -Port $gameEp.Port -TimeoutMs 150)) {
        $failed = $true
        Write-Host "[FAIL] Ports still occupied after shutdown ($ConfAddr / $GameAddr)." -ForegroundColor Red
    } else {
        Write-Host "[PASS] Clean shutdown: ports $ConfAddr and $GameAddr released" -ForegroundColor Green
    }
}

# Verify PE export table of built LR/C DLL contains CN (HgSdkInit, HgSdkLogOutAndRemove) and Global (GFSdkInit)
$peCheckScript = @'
import struct, sys

path = sys.argv[1]
required = {"HgSdkInit", "HgSdkLogOutAndRemove", "GFSdkInit"}

with open(path, "rb") as f:
    data = f.read()

if data[:2] != b"MZ":
    raise SystemExit("Not a valid MZ/PE file")

e_lfanew = struct.unpack_from("<I", data, 0x3C)[0]
if data[e_lfanew:e_lfanew + 4] != b"PE\x00\x00":
    raise SystemExit("Missing PE signature")

coff_off = e_lfanew + 4
num_sections = struct.unpack_from("<H", data, coff_off + 2)[0]
opt_size = struct.unpack_from("<H", data, coff_off + 16)[0]
opt_off = coff_off + 20
magic = struct.unpack_from("<H", data, opt_off)[0]
if magic == 0x20B:  # PE32+
    dd_off = opt_off + 112
elif magic == 0x10B:  # PE32
    dd_off = opt_off + 96
else:
    raise SystemExit(f"Unsupported PE optional header magic: {hex(magic)}")

export_rva, export_size = struct.unpack_from("<II", data, dd_off)
if export_rva == 0 or export_size == 0:
    raise SystemExit("PE has no export directory")

sec_off = opt_off + opt_size
sections = []
for i in range(num_sections):
    s = sec_off + i * 40
    vsize, vaddr, raw_size, raw_ptr = struct.unpack_from("<IIII", data, s + 8)
    sections.append((vaddr, max(vsize, raw_size), raw_ptr))

def rva_to_off(rva: int) -> int:
    for vaddr, span, raw_ptr in sections:
        if vaddr <= rva < vaddr + span:
            return raw_ptr + (rva - vaddr)
    raise SystemExit(f"RVA out of section range: {hex(rva)}")

exp_off = rva_to_off(export_rva)
num_names = struct.unpack_from("<I", data, exp_off + 24)[0]
names_rva = struct.unpack_from("<I", data, exp_off + 32)[0]
names_off = rva_to_off(names_rva)

exports = set()
for i in range(num_names):
    name_rva = struct.unpack_from("<I", data, names_off + i * 4)[0]
    n_off = rva_to_off(name_rva)
    end = data.index(b"\x00", n_off)
    exports.add(data[n_off:end].decode("ascii", errors="replace"))

missing = sorted(required - exports)
if missing:
    raise SystemExit(f"Missing required exports: {missing}")

print(f"OK ({len(exports)} named exports; found {', '.join(sorted(required))})")
'@

$peOut = & python -c $peCheckScript $PatchDll 2>&1
if ($LASTEXITCODE -ne 0) {
    $failed = $true
    Write-Host "[FAIL] gfsdk.dll PE export check: $peOut" -ForegroundColor Red
} else {
    Write-Host "[PASS] gfsdk.dll PE exports: $peOut" -ForegroundColor Green
}

if ($failed) {
    throw "Smoke test failed. Inspect logs under $logDir"
}

Write-Host ""
Write-Host "==> All smoke tests passed!" -ForegroundColor Green
