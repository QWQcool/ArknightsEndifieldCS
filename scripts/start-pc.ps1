param(
    [ValidateSet("New", "Legacy")]
    [string]$Server = "New",
    [string]$ExePath = "",
    [ValidateSet("Auto", "CN", "Global")]
    [string]$Region = "Auto",
    [string]$ConfAddr = "127.0.0.1:10001",
    [string]$GameAddr = "127.0.0.1:30000",
    [string]$AdminAddr = "127.0.0.1:10080",
    [string]$PublicHost = "",
    [switch]$NoAdmin,
    [switch]$NoLaunch,
    [switch]$AllowOfficialDir,
    [switch]$ForceD3D11,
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
$PatchDll = Join-Path $Root "client\zig-out\bin\gfsdk.dll"

# 1. Auto-build if fresh clone or stale Release server binary
$needsBuild = -not (Test-Path -LiteralPath $PatchDll -PathType Leaf)
if ($Server -eq "New") {
    $assetsReady = Test-Path -LiteralPath (Join-Path $EfServerDir "assets\tables\CharacterTable.json") -PathType Leaf
    $fresh = Test-EndfieldServerBuildFresh -EfServerDir $EfServerDir -DllPath $EfServerDll
    if (-not $assetsReady -or -not $fresh.IsFresh) {
        if ($NoBuild -and (Test-Path -LiteralPath $EfServerDll -PathType Leaf) -and $assetsReady) {
            Write-Host "[WARN] Release server DLL is STALE ($($fresh.Reason))." -ForegroundColor Yellow
            Write-Host "       DLL UTC: $($fresh.DllTimeUtc.ToString('u')) | Newest source UTC: $($fresh.NewestSourceUtc.ToString('u')) | Version: $($fresh.ProductVersion)" -ForegroundColor Yellow
        } elseif (-not $NoBuild) {
            $lockers = Get-EndfieldDllLockingProcess -DllPath $EfServerDll
            if ($lockers) {
                $pidList = ($lockers | ForEach-Object { if ($_.ProcessId -gt 0) { "PID $($_.ProcessId)" } else { $_.CommandLine } }) -join ", "
                throw "Release server DLL is stale ($($fresh.Reason)) and currently locked by running process: $pidList. Stop it first or pass -NoBuild to launch with the existing DLL."
            }
            if (-not $fresh.IsFresh -and (Test-Path -LiteralPath $EfServerDll -PathType Leaf)) {
                Write-Host "==> Release server DLL is stale ($($fresh.Reason)); rebuilding..." -ForegroundColor Cyan
            }
            $needsBuild = $true
        } else {
            $needsBuild = $true
        }
    }
} else {
    if (-not (Test-Path -LiteralPath $ConfsvExe -PathType Leaf) -or
        -not (Test-Path -LiteralPath $GamesvExe -PathType Leaf)) {
        $needsBuild = $true
    }
}
if ($needsBuild) {
    Write-Host "==> Build artifacts missing or stale (Server=$Server). Running .\scripts\setup.ps1 automatically..." -ForegroundColor Cyan
    $global:LASTEXITCODE = 0
    & (Join-Path $PSScriptRoot "setup.ps1") -Server $Server
    if ($null -ne $LASTEXITCODE -and $LASTEXITCODE -ne 0) { throw "Auto-setup failed." }
}
if ($Server -eq "New") {
    $dllInfo = Get-EndfieldServerVersionInfo -DllPath $EfServerDll
    if ($dllInfo.Exists) {
        Write-Host "==> Server DLL: $EfServerDll (Version: $($dllInfo.ProductVersion), Built UTC: $($dllInfo.LastWriteTimeUtc.ToString('u')))" -ForegroundColor DarkGray
    }
}

# 2. Resolve isolated client Endfield.exe path
$localDir = Get-LocalStateDir
$statePath = Join-Path $localDir "client_state.json"
$state = $null
if (Test-Path -LiteralPath $statePath -PathType Leaf) {
    try {
        $state = Get-Content -LiteralPath $statePath -Raw -Encoding UTF8 | ConvertFrom-Json
    } catch {
        Write-Host "[WARN] Failed to parse $statePath, ignoring saved state." -ForegroundColor Yellow
        $state = $null
    }
}

$targetExe = ""
if ($ExePath) {
    if (-not (Test-Path -LiteralPath $ExePath -PathType Leaf)) {
        throw "Game executable not found at: $ExePath"
    }
    $targetExe = (Resolve-Path -LiteralPath $ExePath).Path
} elseif ($state -and $state.exePath -and (Test-Path -LiteralPath ([string]$state.exePath) -PathType Leaf)) {
    $targetExe = (Resolve-Path -LiteralPath ([string]$state.exePath)).Path
    Write-Host "==> Using saved isolated client: $targetExe" -ForegroundColor DarkGray
} else {
    Write-Host ""
    Write-Host "==> First-time client setup:" -ForegroundColor Cyan
    Write-Host "    Select Endfield.exe from an ISOLATED COPY of your official client." -ForegroundColor Cyan
    Write-Host "    (Do NOT pick the live Hypergryph Launcher directory unless you want to clone it.)" -ForegroundColor Yellow
    Write-Host ""
    Add-Type -AssemblyName System.Windows.Forms
    $dialog = New-Object System.Windows.Forms.OpenFileDialog
    $dialog.Title = "Select Endfield.exe (isolated copy recommended)"
    $dialog.Filter = "Endfield.exe|Endfield.exe|Executable (*.exe)|*.exe"
    $dialog.CheckFileExists = $true
    if ($dialog.ShowDialog() -ne [System.Windows.Forms.DialogResult]::OK) {
        Write-Host "==> Cancelled by user." -ForegroundColor Yellow
        return
    }
    $targetExe = (Resolve-Path -LiteralPath $dialog.FileName).Path
}

# 3. Guard against accidentally patching the live Hypergryph Launcher directory
$savedAllowOfficial = ($state -and $state.allowOfficialDir -eq $true -and $state.exePath -and ([string]$state.exePath -ieq $targetExe))
if ((-not $AllowOfficialDir) -and (-not $savedAllowOfficial) -and (Test-IsOfficialGamePath -Path $targetExe)) {
    $srcDir = Split-Path -Parent $targetExe
    $driveRoot = [System.IO.Path]::GetPathRoot($srcDir)
    $defaultJunctionDir = Join-Path $driveRoot "ArknightsEndifieldClient_Junction"
    $defaultCloneDir = Join-Path $driveRoot "ArknightsEndifieldClient_1.7.2"
    Write-Host ""
    Write-Host "[WARNING] Selected path looks like the LIVE Hypergryph Launcher game directory:" -ForegroundColor Yellow
    Write-Host "          $srcDir" -ForegroundColor Yellow
    Write-Host "          Patching it directly is NOT recommended (official accounts / auto-update risk)." -ForegroundColor Yellow
    Write-Host ""
    Write-Host "  [J] Lightweight NTFS Junction copy (<1 GB extra, shares Endfield_Data & CefView; official hgsdk.dll untouched)" -ForegroundColor Green
    Write-Host "      -> $defaultJunctionDir"
    Write-Host "  [F] Full isolated cold backup (~71 GB extra, immune to future official major updates)" -ForegroundColor Cyan
    Write-Host "      -> $defaultCloneDir"
    Write-Host "  [D] Direct in-place patch (0 GB extra; remember to run restore-pc.bat before official play)" -ForegroundColor Yellow
    Write-Host "  [N] Cancel"
    Write-Host ""
    $answer = (Read-Host "Choose mode [J/F/D/N] (default N)").Trim().ToUpperInvariant()
    switch ($answer) {
        "J" {
            $global:LASTEXITCODE = 0
            & (Join-Path $PSScriptRoot "clone-client.ps1") -SourceDir $srcDir -TargetDir $defaultJunctionDir -Junction -Force
            if ($null -ne $LASTEXITCODE -and $LASTEXITCODE -ne 0) { throw "clone-client.ps1 -Junction failed." }
            $clonedExe = Join-Path $defaultJunctionDir (Split-Path -Leaf $targetExe)
            if (-not (Test-Path -LiteralPath $clonedExe -PathType Leaf)) {
                throw "Cloned executable not found at: $clonedExe"
            }
            $targetExe = (Resolve-Path -LiteralPath $clonedExe).Path
        }
        "F" {
            $global:LASTEXITCODE = 0
            & (Join-Path $PSScriptRoot "clone-client.ps1") -SourceDir $srcDir -TargetDir $defaultCloneDir -Force
            if ($null -ne $LASTEXITCODE -and $LASTEXITCODE -ne 0) { throw "clone-client.ps1 failed." }
            $clonedExe = Join-Path $defaultCloneDir (Split-Path -Leaf $targetExe)
            if (-not (Test-Path -LiteralPath $clonedExe -PathType Leaf)) {
                throw "Cloned executable not found at: $clonedExe"
            }
            $targetExe = (Resolve-Path -LiteralPath $clonedExe).Path
        }
        "D" {
            Write-Host "[WARN] Proceeding with direct in-place patch. Run restore-pc.bat BEFORE launching official server!" -ForegroundColor Yellow
            $AllowOfficialDir = $true
        }
        default {
            Write-Host "==> Aborted to protect official client directory." -ForegroundColor Yellow
            return
        }
    }
}

# 4. Ensure open-source LR/C patch DLL is deployed and up to date
$builtPatchSha = Get-FileSha256 -Path $PatchDll
$needsPatch = $true
if ($state -and
    $state.exePath -and
    ([string]$state.exePath -ieq $targetExe) -and
    $state.targetDllPath -and
    $state.backupDllPath -and
    (($Region -eq "Auto") -or ([string]$state.region -ieq $Region)) -and
    (Test-Path -LiteralPath ([string]$state.targetDllPath) -PathType Leaf) -and
    (Test-Path -LiteralPath ([string]$state.backupDllPath) -PathType Leaf)) {
    $currentDllSha = Get-FileSha256 -Path ([string]$state.targetDllPath)
    $stateShaMatches = (-not $state.patchedSha256) -or ([string]$state.patchedSha256 -ieq $currentDllSha)
    $regionDllMatches = (-not $state.dllName) -or ((Split-Path -Leaf ([string]$state.targetDllPath)) -ieq [string]$state.dllName)
    if (($currentDllSha -ieq $builtPatchSha) -and $stateShaMatches -and $regionDllMatches) {
        $needsPatch = $false
        Write-Host "==> Client patch is up to date ($($state.region) $($state.dllName))." -ForegroundColor DarkGray
    } else {
        Write-Host "==> Rebuilt LR/C DLL or region mismatch detected; refreshing client patch (preserving .bak)..." -ForegroundColor Cyan
    }
}

if ($needsPatch) {
    $global:LASTEXITCODE = 0
    & (Join-Path $PSScriptRoot "setup-pc.ps1") -ExePath $targetExe -Region $Region -AllowOfficialDir:$AllowOfficialDir
    if ($null -ne $LASTEXITCODE -and $LASTEXITCODE -ne 0) { throw "setup-pc.ps1 failed." }
}

# 5. Validate ports before launching servers
$confEp = Split-HostPort -Endpoint $ConfAddr
$gameEp = Split-HostPort -Endpoint $GameAddr
$adminEp = Split-HostPort -Endpoint $AdminAddr

if ($ConfAddr -ne "127.0.0.1:10001") {
    Write-Host "[INFO] Non-default ConfAddr '$ConfAddr': place lrc_server.txt (e.g. http://<LAN-IP>:10001) beside Endfield.exe or hgsdk.dll (patch #7) so remote clients redirect here." -ForegroundColor Yellow
}
if (($Server -eq "Legacy") -and ($GameAddr -ne "127.0.0.1:30000")) {
    Write-Host "[WARN] Non-default GameAddr '$GameAddr': upstream confsv /get_server_list advertises 127.0.0.1:30000." -ForegroundColor Yellow
}

if (Test-TcpPortListening -Addr $confEp.Addr -Port $confEp.Port) {
    throw "confsv endpoint $ConfAddr is already in use. Stop the existing process or pass a different -ConfAddr."
}
if (Test-TcpPortListening -Addr $gameEp.Addr -Port $gameEp.Port) {
    throw "gamesv endpoint $GameAddr is already in use. Stop the existing process or pass a different -GameAddr."
}
if (($Server -eq "New") -and (-not $NoAdmin) -and (Test-TcpPortListening -Addr $adminEp.Addr -Port $adminEp.Port)) {
    throw "Web Admin endpoint $AdminAddr is already in use. Stop the existing process or pass -AdminAddr / -NoAdmin."
}

$logDir = Join-Path $localDir "logs"
if (-not (Test-Path -LiteralPath $logDir -PathType Container)) {
    New-Item -ItemType Directory -Path $logDir -Force | Out-Null
}
$confOutLog = Join-Path $logDir "confsv.stdout.log"
$confErrLog = Join-Path $logDir "confsv.stderr.log"

$confProc = $null
$launchHelperProc = $null
$overlayProc = $null
$gameDir = Split-Path -Parent $targetExe

function Start-ClientAutoLaunchHelper {
    if ($NoLaunch) { return $null }
    $existingGame = Get-Process -Name "Endfield" -ErrorAction SilentlyContinue
    if ($existingGame) {
        Write-Host "[WARN] Endfield.exe is already running (PID: $($existingGame.Id -join ', ')); skipping auto-launch." -ForegroundColor Yellow
        return $null
    }

    $safeExe = $targetExe.Replace("'", "''")
    $safeDir = $gameDir.Replace("'", "''")
    $safeAddr = (ConvertTo-ProbeHost -Addr $gameEp.Addr).Replace("'", "''")
    $launchLine = if ($ForceD3D11) {
        "Start-Process -FilePath '$safeExe' -ArgumentList @('-force-d3d11') -WorkingDirectory '$safeDir'"
    } else {
        "Start-Process -FilePath '$safeExe' -WorkingDirectory '$safeDir'"
    }
    $helperCmd = @"
`$deadline = (Get-Date).AddSeconds(20)
while ((Get-Date) -lt `$deadline) {
    `$c = New-Object System.Net.Sockets.TcpClient
    try {
        `$iar = `$c.BeginConnect('$safeAddr', $($gameEp.Port), `$null, `$null)
        if (`$iar.AsyncWaitHandle.WaitOne(250, `$false)) {
            `$c.EndConnect(`$iar)
            $launchLine
            exit 0
        }
    } catch {
    } finally {
        `$c.Close()
        `$c.Dispose()
    }
    Start-Sleep -Milliseconds 250
}
[Console]::Error.WriteLine("[ERROR] Timed out waiting for gamesv on $safeAddr`:$($gameEp.Port) after 20s; Endfield.exe was not launched.")
exit 1
"@
    $encoded = [Convert]::ToBase64String([System.Text.Encoding]::Unicode.GetBytes($helperCmd))
    $shellExe = (Get-Process -Id $PID).Path
    $proc = Start-Process -FilePath $shellExe `
        -ArgumentList @("-NoProfile", "-WindowStyle", "Hidden", "-EncodedCommand", $encoded) `
        -PassThru
    if ($ForceD3D11) {
        Write-Host "==> Launching Endfield.exe with -force-d3d11 (DX11 mode for ef-overlay learning)." -ForegroundColor Cyan
    }
    Write-Host "==> Will auto-launch Endfield.exe once gamesv listens on $GameAddr" -ForegroundColor Green
    return $proc
}

if ($Server -eq "New") {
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
        }
        $launchHelperProc = Start-ClientAutoLaunchHelper
        if ($Overlay -and -not $NoAdmin) {
            $overlayDir = Split-Path -Parent $OverlayExe
            $overlayAdminUrl = "http://$(ConvertTo-ProbeHost -Addr $adminEp.Addr):$($adminEp.Port)"
            $overlayProc = Start-Process -FilePath $OverlayExe `
                -ArgumentList @("--admin-url", $overlayAdminUrl) `
                -WorkingDirectory $overlayDir `
                -PassThru
        } elseif ($Overlay -and $NoAdmin) {
            Write-Host "[WARN] -Overlay skipped because -NoAdmin is set." -ForegroundColor Yellow
        }
        Write-Host "==> Unified .NET 9 Server endpoints:" -ForegroundColor Green
        Write-Host "    confsv HTTP: http://$ConfAddr"
        Write-Host "    gamesv TCP:  tcp://$GameAddr (assets: $assetsDir, saves: $storeDir)"
        if (-not [string]::IsNullOrWhiteSpace($PublicHost)) { Write-Host "    Public Host: $($PublicHost.Trim())" -ForegroundColor Cyan }
        if (-not $NoAdmin) { Write-Host "    Web Admin:   http://$AdminAddr (GM Console / Box Importer / Save Export)" -ForegroundColor Yellow }
        if ($overlayProc) { Write-Host "    Overlay:     PID $($overlayProc.Id) (Insert/F1 menu, F2 fly, F3 kill nearby, F4 skip mission)" -ForegroundColor Cyan }
        Write-Host "    Client exe:  $targetExe"
        Write-Host "    Login tip:   Enter a digits-only or alphanumeric UID in the game's debug login window."
        Write-Host "==> Starting Endfield.Server (press Ctrl+C to stop)..." -ForegroundColor Cyan
        & dotnet @serverArgs
    } finally {
        if ($overlayProc -and -not $overlayProc.HasExited) {
            Write-Host "==> Stopping Endfield.Overlay (PID $($overlayProc.Id))..." -ForegroundColor DarkGray
            Stop-Process -Id $overlayProc.Id -Force -ErrorAction SilentlyContinue
        }
        if ($launchHelperProc -and -not $launchHelperProc.HasExited) {
            Stop-Process -Id $launchHelperProc.Id -Force -ErrorAction SilentlyContinue
        }
    }
    return
}

if ($Overlay -and -not $NoAdmin) {
    Write-Host "[WARN] -Overlay requires -Server New (Web Admin API on $AdminAddr); skipping overlay launch." -ForegroundColor Yellow
}

Push-Location $ServerDir
try {
    Write-Host "==> Starting legacy lr-confsv on http://$ConfAddr ..." -ForegroundColor Cyan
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

    $launchHelperProc = Start-ClientAutoLaunchHelper

    Write-Host "==> Legacy LR/S endpoints:" -ForegroundColor Green
    Write-Host "    confsv HTTP: http://$ConfAddr (logs: $confOutLog, $confErrLog)"
    Write-Host "    gamesv TCP:  tcp://$GameAddr (working dir: $ServerDir, saves: store/)"
    Write-Host "    Client exe:  $targetExe"
    Write-Host "    Login tip:   Wait for ASCII art console, then enter a digits-only numeric UID."
    Write-Host "==> Starting legacy lr-gamesv (press Ctrl+C here to stop both servers)..." -ForegroundColor Cyan
    & $GamesvExe -l $GameAddr
} finally {
    Pop-Location
    if ($launchHelperProc -and -not $launchHelperProc.HasExited) {
        Stop-Process -Id $launchHelperProc.Id -Force -ErrorAction SilentlyContinue
    }
    if ($confProc -and -not $confProc.HasExited) {
        Write-Host "==> Stopping lr-confsv (PID $($confProc.Id))..." -ForegroundColor DarkGray
        Stop-Process -Id $confProc.Id -Force -ErrorAction SilentlyContinue
    }
}
