param(
    [ValidateSet("New", "Legacy", "Both")]
    [string]$Server = "New",
    [string]$ConfAddr = "127.0.0.1:10001",
    [string]$GameAddr = "127.0.0.1:30000",
    [string]$AdminAddr = "127.0.0.1:10080"
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "common.ps1")

$Root = Get-WorkspaceRoot
$EfServerDir = Join-Path $Root "ef-server"
$ServerDir = Join-Path $Root "server"
$ConfsvExe = Join-Path $ServerDir "zig-out\bin\lr-confsv.exe"
$GamesvExe = Join-Path $ServerDir "zig-out\bin\lr-gamesv.exe"
$PatchDll = Join-Path $Root "client\zig-out\bin\gfsdk.dll"

if (-not (Test-Path -LiteralPath $PatchDll -PathType Leaf)) {
    throw "Required client patch DLL missing: $PatchDll. Run .\scripts\setup.ps1 first."
}

$confEp = Split-HostPort -Endpoint $ConfAddr
$gameEp = Split-HostPort -Endpoint $GameAddr
$adminEp = Split-HostPort -Endpoint $AdminAddr

if (Test-TcpPortListening -Addr $confEp.Addr -Port $confEp.Port) {
    throw "Port $ConfAddr is already occupied before test."
}
if (Test-TcpPortListening -Addr $gameEp.Addr -Port $gameEp.Port) {
    throw "Port $GameAddr is already occupied before test."
}
if (($Server -in @("New", "Both")) -and (Test-TcpPortListening -Addr $adminEp.Addr -Port $adminEp.Port)) {
    throw "Port $AdminAddr is already occupied before test."
}

$logDir = Join-Path (Get-LocalStateDir) "logs"
if (-not (Test-Path -LiteralPath $logDir -PathType Container)) {
    New-Item -ItemType Directory -Path $logDir -Force | Out-Null
}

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

function Test-CommonHttpEndpoints([string]$Prefix) {
    $baseUrl = "http://$ConfAddr"

    Invoke-HttpCheck "$baseUrl/get_server_list" "[$Prefix] GET /get_server_list" {
        param($body)
        $json = $body | ConvertFrom-Json
        $match = $json.servers | Where-Object { $_.addr -eq $gameEp.Addr -and $_.port -eq $gameEp.Port }
        if (-not $match) { throw "Server list missing $GameAddr. Body: $body" }
    }

    Invoke-HttpCheck "$baseUrl/api/game/get_latest" "[$Prefix] GET /api/game/get_latest" {
        param($body)
        $json = $body | ConvertFrom-Json
        if ($json.version -ne "1.7.2") { throw "Expected version 1.7.2, got '$($json.version)'" }
    }

    Invoke-HttpCheck "$baseUrl/api/game/get_latest_resources" "[$Prefix] GET /api/game/get_latest_resources" {
        param($body)
        $json = $body | ConvertFrom-Json
        if ($body -notlike "*12641590-7*") { throw "Expected resource version 12641590-7 in response. Body: $body" }
    }

    foreach ($cfgName in @("game_config", "network_config")) {
        $url = "$baseUrl/api/remote_config/v2/canary?appId=3&configName=$cfgName"
        Invoke-HttpCheck $url "[$Prefix] GET canary CN appId=3 ($cfgName)" {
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
}

function Wait-PortsReleased([bool]$CheckAdmin = $false) {
    $releaseDeadline = (Get-Date).AddSeconds(4)
    while ((Get-Date) -lt $releaseDeadline) {
        $cBusy = Test-TcpPortListening -Addr $confEp.Addr -Port $confEp.Port -TimeoutMs 150
        $gBusy = Test-TcpPortListening -Addr $gameEp.Addr -Port $gameEp.Port -TimeoutMs 150
        $aBusy = if ($CheckAdmin) { Test-TcpPortListening -Addr $adminEp.Addr -Port $adminEp.Port -TimeoutMs 150 } else { $false }
        if (-not $cBusy -and -not $gBusy -and -not $aBusy) { return $true }
        Start-Sleep -Milliseconds 150
    }
    return (-not (Test-TcpPortListening -Addr $confEp.Addr -Port $confEp.Port -TimeoutMs 150)) -and
           (-not (Test-TcpPortListening -Addr $gameEp.Addr -Port $gameEp.Port -TimeoutMs 150)) -and
           ((-not $CheckAdmin) -or (-not (Test-TcpPortListening -Addr $adminEp.Addr -Port $adminEp.Port -TimeoutMs 150)))
}

if ($Server -in @("New", "Both")) {
    Write-Host "==> Running .NET 9 headless unit + TCP Protobuf E2E + M1/M2 + process-restart tests..." -ForegroundColor Cyan
    & dotnet test (Join-Path $EfServerDir "ArknightsEndfield.sln") --nologo
    if ($LASTEXITCODE -ne 0) {
        $failed = $true
        Write-Host "[FAIL] dotnet test failed." -ForegroundColor Red
    } else {
        Write-Host "[PASS] dotnet test suite passed (M0+M1+M2 full E2E + Web Admin + Box Importer + restart persistence)" -ForegroundColor Green
    }

    $efDll = Join-Path $EfServerDir "src\Endfield.Server\bin\Release\net9.0\Endfield.Server.dll"
    if (-not (Test-Path -LiteralPath $efDll -PathType Leaf)) {
        Write-Host "==> Building Endfield.Server (Release) for live smoke check..." -ForegroundColor Cyan
        & dotnet build (Join-Path $EfServerDir "src\Endfield.Server\Endfield.Server.csproj") -c Release -v minimal
        if ($LASTEXITCODE -ne 0) { throw "Release build of Endfield.Server failed." }
    }

    $efOut = Join-Path $logDir "test-efserver.stdout.log"
    $efErr = Join-Path $logDir "test-efserver.stderr.log"
    $tempStore = Join-Path ([System.IO.Path]::GetTempPath()) ("ef_smoke_" + [guid]::NewGuid().ToString("N"))
    $efProc = $null

    try {
        Write-Host "==> Starting temporary unified Endfield.Server on $ConfAddr, $GameAddr & $AdminAddr..." -ForegroundColor Cyan
        $efProc = Start-Process -FilePath "dotnet" `
            -ArgumentList @("`"$efDll`"", "--conf-addr", $ConfAddr, "--game-addr", $GameAddr, "--admin-addr", $AdminAddr, "--assets-dir", "`"$(Join-Path $EfServerDir 'assets')`"", "--store-dir", "`"$tempStore`"", "--no-hot-reload") `
            -WorkingDirectory $EfServerDir `
            -NoNewWindow -PassThru `
            -RedirectStandardOutput $efOut `
            -RedirectStandardError $efErr

        Wait-ForPort -Proc $efProc -Name "Endfield.Server (HTTP)" -Addr $confEp.Addr -Port $confEp.Port -TimeoutSec 15 -ErrLog $efErr
        Wait-ForPort -Proc $efProc -Name "Endfield.Server (TCP)" -Addr $gameEp.Addr -Port $gameEp.Port -TimeoutSec 15 -ErrLog $efErr
        Wait-ForPort -Proc $efProc -Name "Endfield.Server (Admin)" -Addr $adminEp.Addr -Port $adminEp.Port -TimeoutSec 15 -ErrLog $efErr
        Write-Host "[PASS] [New] Unified Endfield.Server listening on $ConfAddr, $GameAddr & $AdminAddr" -ForegroundColor Green

        Test-CommonHttpEndpoints "New"

        Invoke-HttpCheck "http://$AdminAddr/api/admin/status" "[New] GET /api/admin/status (Web GM Console)" {
            param($body)
            $json = $body | ConvertFrom-Json
            if ($json.tables.items -lt 3000) { throw "Expected >=3000 extracted items in admin status. Body: $body" }
        }

        try {
            $isoResp = Invoke-WebRequest -Uri "http://$ConfAddr/api/admin/status" -TimeoutSec 5 -UseBasicParsing -ErrorAction Stop
            throw "Expected HTTP 404 on ConfAddr /api/admin/status, got $($isoResp.StatusCode)"
        } catch {
            if ($_.Exception.Response -and ([int]$_.Exception.Response.StatusCode -eq 404)) {
                Write-Host "[PASS] [New] Port isolation: ConfAddr :$($confEp.Port) rejects /api/admin/status (HTTP 404)" -ForegroundColor Green
            } else {
                throw
            }
        }
    } catch {
        $failed = $true
        Write-Host "[FAIL] [New] $($_.Exception.Message)" -ForegroundColor Red
    } finally {
        if ($efProc -and -not $efProc.HasExited) {
            Stop-Process -Id $efProc.Id -Force -ErrorAction SilentlyContinue
        }
        if (Test-Path -LiteralPath $tempStore) {
            Remove-Item -LiteralPath $tempStore -Recurse -Force -ErrorAction SilentlyContinue
        }
        if (Wait-PortsReleased -CheckAdmin $true) {
            Write-Host "[PASS] [New] Clean shutdown: ports $ConfAddr, $GameAddr and $AdminAddr released" -ForegroundColor Green
        } else {
            $failed = $true
            Write-Host "[FAIL] [New] Ports still occupied after shutdown ($ConfAddr / $GameAddr / $AdminAddr)." -ForegroundColor Red
        }
    }
}

if ($Server -in @("Legacy", "Both")) {
    foreach ($artifact in @($ConfsvExe, $GamesvExe)) {
        if (-not (Test-Path -LiteralPath $artifact -PathType Leaf)) {
            throw "Required legacy build artifact missing: $artifact. Run .\scripts\setup.ps1 -Server Legacy first."
        }
    }

    $confOut = Join-Path $logDir "test-confsv.stdout.log"
    $confErr = Join-Path $logDir "test-confsv.stderr.log"
    $gameOut = Join-Path $logDir "test-gamesv.stdout.log"
    $gameErr = Join-Path $logDir "test-gamesv.stderr.log"

    $confProc = $null
    $gameProc = $null

    try {
        Write-Host "==> Starting temporary legacy LR/S processes for smoke test..." -ForegroundColor Cyan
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
        Write-Host "[PASS] [Legacy] lr-confsv listening on $ConfAddr" -ForegroundColor Green

        Test-CommonHttpEndpoints "Legacy"

        Wait-ForPort -Proc $gameProc -Name "lr-gamesv" -Addr $gameEp.Addr -Port $gameEp.Port -TimeoutSec 15 -ErrLog $gameErr
        if ($gameProc.HasExited) {
            throw "lr-gamesv exited right after opening port $GameAddr"
        }
        Write-Host "[PASS] [Legacy] lr-gamesv listening on $GameAddr (assets loaded)" -ForegroundColor Green
    } catch {
        $failed = $true
        Write-Host "[FAIL] [Legacy] $($_.Exception.Message)" -ForegroundColor Red
    } finally {
        foreach ($p in @($gameProc, $confProc)) {
            if ($p -and -not $p.HasExited) {
                Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
            }
        }
        if (Wait-PortsReleased) {
            Write-Host "[PASS] [Legacy] Clean shutdown: ports $ConfAddr and $GameAddr released" -ForegroundColor Green
        } else {
            $failed = $true
            Write-Host "[FAIL] [Legacy] Ports still occupied after shutdown ($ConfAddr / $GameAddr)." -ForegroundColor Red
        }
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
