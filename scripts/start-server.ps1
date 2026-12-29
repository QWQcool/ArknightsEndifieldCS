param(
    [ValidateSet("New", "Legacy")]
    [string]$Server = "New",
    [string]$ConfAddr = "127.0.0.1:10001",
    [string]$GameAddr = "127.0.0.1:30000",
    [string]$AdminAddr = "127.0.0.1:10088",
    [string]$PublicHost = "",
    [switch]$NoAdmin,
    [switch]$SeparateWindows,
    [switch]$Overlay,
    [switch]$NoBuild
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "common.ps1")

$Root = Get-WorkspaceRoot
$EfServerDir = Join-Path $Root "ef-server"
$EfServerDll = Join-Path $EfServerDir "src\Endfield.Server\bin\Release\net9.0\Endfield.Server.dll"
$OverlayCsproj = Join-Path $EfServerDir "src\Endfield.Overlay\Endfield.Overlay.csproj"
$OverlayExe = Join-Path $EfServerDir "src\Endfield.Overlay\bin\Release\net9.0-windows\Endfield.Overlay.exe"
$ServerDir = Join-Path $Root "server"
$BinDir = Join-Path $ServerDir "zig-out\bin"
$ConfsvExe = Join-Path $BinDir "lr-confsv.exe"
$GamesvExe = Join-Path $BinDir "lr-gamesv.exe"

$confEp = Split-HostPort -Endpoint $ConfAddr
$gameEp = Split-HostPort -Endpoint $GameAddr
$adminEp = Split-HostPort -Endpoint $AdminAddr

if ($ConfAddr -ne "127.0.0.1:10001") {
    Write-Host "[INFO] Non-default ConfAddr '$ConfAddr': place lrc_server.txt (e.g. http://<LAN-IP>:10001) beside Endfield.exe or hgsdk.dll (patch #7) so remote clients redirect here." -ForegroundColor Yellow
}
if ($GameAddr -ne "127.0.0.1:30000") {
    Write-Host "[WARN] Non-default GameAddr '$GameAddr': client expects default 127.0.0.1:30000 unless server list redirects." -ForegroundColor Yellow
}

if (Test-TcpPortListening -Addr $confEp.Addr -Port $confEp.Port) {
    throw "confsv endpoint $ConfAddr is already in use. Stop the existing process or pass a different -ConfAddr."
}
if (Test-TcpPortListening -Addr $gameEp.Addr -Port $gameEp.Port) {
    throw "gamesv endpoint $GameAddr is already in use. Stop the existing process or pass a different -GameAddr."
}
if (($Server -eq "New") -and (-not $NoAdmin) -and (Test-TcpPortListening -Addr $adminEp.Addr -Port $adminEp.Port)) {
    throw "Web Admin endpoint $AdminAddr is already in use. Stop the existing process or pass a different -AdminAddr (or -NoAdmin)."
}

if ($Server -eq "New") {
    $fresh = Test-EndfieldServerBuildFresh -EfServerDir $EfServerDir -DllPath $EfServerDll
    if (-not $fresh.IsFresh) {
        if ($NoBuild -and (Test-Path -LiteralPath $EfServerDll -PathType Leaf)) {
            Write-Host "[WARN] Release server DLL is STALE ($($fresh.Reason))." -ForegroundColor Yellow
            Write-Host "       DLL UTC: $($fresh.DllTimeUtc.ToString('u')) | Newest source UTC: $($fresh.NewestSourceUtc.ToString('u')) | Version: $($fresh.ProductVersion)" -ForegroundColor Yellow
        } else {
            $lockers = Get-EndfieldDllLockingProcess -DllPath $EfServerDll
            if ($lockers) {
                $pidList = ($lockers | ForEach-Object { if ($_.ProcessId -gt 0) { "PID $($_.ProcessId)" } else { $_.CommandLine } }) -join ", "
                throw "Release server DLL is stale ($($fresh.Reason)) and currently locked by running process: $pidList. Stop it first or pass -NoBuild to launch with the existing DLL."
            }
            Write-Host "==> Unified .NET 9 server missing or stale ($($fresh.Reason)). Building Release..." -ForegroundColor Cyan
            & (Join-Path $PSScriptRoot "setup.ps1") -Server New -SkipClient
            if ($LASTEXITCODE -ne 0) { throw "Auto-build of ef-server failed." }
        }
    }
    $dllInfo = Get-EndfieldServerVersionInfo -DllPath $EfServerDll
    if ($dllInfo.Exists) {
        Write-Host "==> Server DLL: $EfServerDll (Version: $($dllInfo.ProductVersion), Built UTC: $($dllInfo.LastWriteTimeUtc.ToString('u')))" -ForegroundColor DarkGray
    }

    $assetsDir = Join-Path $EfServerDir "assets"
    $storeDir = Join-Path $EfServerDir "store"
    $serverArgs = @($EfServerDll, "--conf-addr", $ConfAddr, "--game-addr", $GameAddr, "--assets-dir", $assetsDir, "--store-dir", $storeDir)
    if (-not [string]::IsNullOrWhiteSpace($PublicHost)) {
        $serverArgs += @("--public-host", $PublicHost.Trim())
    }
    if ($NoAdmin) {
        $serverArgs += "--no-admin"
    } else {
        $serverArgs += @("--admin-addr", $AdminAddr)
    }

    Write-Host "==> Starting unified .NET 9 Endfield.Server..." -ForegroundColor Green
    Write-Host "    HTTP ConfSv : http://$ConfAddr"
    Write-Host "    TCP  GameSv : tcp://$GameAddr"
    if (-not [string]::IsNullOrWhiteSpace($PublicHost)) { Write-Host "    Public Host : $($PublicHost.Trim())" -ForegroundColor Cyan }
    if (-not $NoAdmin) { Write-Host "    Web  Admin  : http://$AdminAddr" -ForegroundColor Yellow }
    Write-Host "    Assets Dir  : $assetsDir"
    Write-Host "    Store  Dir  : $storeDir"
    $overlayProc = $null
    try {
        if ($Overlay -and -not $NoAdmin) {
            if (-not (Test-Path -LiteralPath $OverlayExe -PathType Leaf)) {
                if (-not (Test-Path -LiteralPath $OverlayCsproj -PathType Leaf)) {
                    throw "Endfield.Overlay project not found at: $OverlayCsproj"
                }
                Write-Host "==> Endfield.Overlay not built yet. Building Release..." -ForegroundColor Cyan
                & dotnet build $OverlayCsproj -c Release -v minimal
                if ($LASTEXITCODE -ne 0) { throw "Auto-build of Endfield.Overlay failed." }
            }
            $overlayDir = Split-Path -Parent $OverlayExe
            $overlayAdminUrl = "http://$(ConvertTo-ProbeHost -Addr $adminEp.Addr):$($adminEp.Port)"
            $overlayProc = Start-Process -FilePath $OverlayExe `
                -ArgumentList @("--admin-url", $overlayAdminUrl) `
                -WorkingDirectory $overlayDir `
                -PassThru
            Write-Host "    Overlay     : PID $($overlayProc.Id) (Insert/F1 menu, F2 fly, F3 kill nearby, F4 skip mission)" -ForegroundColor Cyan
        } elseif ($Overlay -and $NoAdmin) {
            Write-Host "[WARN] -Overlay skipped because -NoAdmin is set." -ForegroundColor Yellow
        }
        Write-Host "    Press Ctrl+C to stop." -ForegroundColor Cyan
        & dotnet @serverArgs
    } finally {
        if ($overlayProc -and -not $overlayProc.HasExited) {
            Write-Host "==> Stopping Endfield.Overlay (PID $($overlayProc.Id))..." -ForegroundColor DarkGray
            Stop-Process -Id $overlayProc.Id -Force -ErrorAction SilentlyContinue
        }
    }
    return
}

if ($Overlay -and -not $NoAdmin) {
    Write-Host "[WARN] -Overlay requires -Server New (Web Admin API on $AdminAddr); skipping overlay launch." -ForegroundColor Yellow
}

if (-not (Test-Path -LiteralPath $ConfsvExe -PathType Leaf) -or
    -not (Test-Path -LiteralPath $GamesvExe -PathType Leaf)) {
    throw "Legacy LR/S binaries not found in $BinDir. Run .\scripts\setup.ps1 -Server Legacy first."
}

if ($SeparateWindows) {
    $shellExe = (Get-Process -Id $PID).Path
    $confCmd = "Set-Location -LiteralPath '$ServerDir'; `$Host.UI.RawUI.WindowTitle = 'LR-S confsv ($ConfAddr)'; & '$ConfsvExe' -l '$ConfAddr'"
    $gameCmd = "Set-Location -LiteralPath '$ServerDir'; `$Host.UI.RawUI.WindowTitle = 'LR-S gamesv ($GameAddr)'; & '$GamesvExe' -l '$GameAddr'"

    Start-Process -FilePath $shellExe -ArgumentList @("-NoExit", "-Command", $confCmd) -WorkingDirectory $ServerDir | Out-Null
    Start-Process -FilePath $shellExe -ArgumentList @("-NoExit", "-Command", $gameCmd) -WorkingDirectory $ServerDir | Out-Null

    Write-Host "==> Launched LR/S in separate PowerShell windows." -ForegroundColor Green
    Write-Host "    confsv: http://$ConfAddr"
    Write-Host "    gamesv: tcp://$GameAddr"
    Write-Host "    Tip: In the patched game's debug login window, replace random text with digits-only UID."
    return
}

$logDir = Join-Path (Get-LocalStateDir) "logs"
if (-not (Test-Path -LiteralPath $logDir -PathType Container)) {
    New-Item -ItemType Directory -Path $logDir -Force | Out-Null
}
$confOutLog = Join-Path $logDir "confsv.stdout.log"
$confErrLog = Join-Path $logDir "confsv.stderr.log"

$confProc = $null
Push-Location $ServerDir
try {
    Write-Host "==> Starting lr-confsv on http://$ConfAddr ..." -ForegroundColor Cyan
    $confProc = Start-Process -FilePath $ConfsvExe `
        -ArgumentList @("-l", $ConfAddr) `
        -WorkingDirectory $ServerDir `
        -NoNewWindow `
        -PassThru `
        -RedirectStandardOutput $confOutLog `
        -RedirectStandardError $confErrLog

    $deadline = (Get-Date).AddSeconds(5)
    $ready = $false
    while ((Get-Date) -lt $deadline) {
        if ($confProc.HasExited) {
            $errText = if (Test-Path -LiteralPath $confErrLog) { (Get-Content -LiteralPath $confErrLog -Raw -ErrorAction SilentlyContinue) } else { "" }
            throw "lr-confsv exited early (exit code $($confProc.ExitCode)). $errText"
        }
        if (Test-TcpPortListening -Addr $confEp.Addr -Port $confEp.Port -TimeoutMs 200) {
            $ready = $true
            break
        }
        Start-Sleep -Milliseconds 150
    }
    if (-not $ready) {
        throw "Timed out waiting for lr-confsv to listen on $ConfAddr. See logs in $logDir"
    }

    Write-Host "==> LR/S endpoints:" -ForegroundColor Green
    Write-Host "    confsv HTTP: http://$ConfAddr (logs: $confOutLog, $confErrLog)"
    Write-Host "    gamesv TCP:  tcp://$GameAddr (working dir: $ServerDir, saves: store/)"
    Write-Host "    Login tip:   Enter a digits-only numeric UID in the game's debug login window."
    Write-Host "==> Starting lr-gamesv (Ctrl+C stops both gamesv and confsv)..." -ForegroundColor Cyan
    & $GamesvExe -l $GameAddr
} finally {
    Pop-Location
    if ($confProc -and -not $confProc.HasExited) {
        Write-Host "==> Stopping lr-confsv (PID $($confProc.Id))..." -ForegroundColor DarkGray
        Stop-Process -Id $confProc.Id -Force -ErrorAction SilentlyContinue
    }
}
