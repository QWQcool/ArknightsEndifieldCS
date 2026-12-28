$script:RequiredZigVersion = "0.17.0"
$script:ZigDistName = "zig-x86_64-windows-$script:RequiredZigVersion"
$script:ZigDownloadUrl = "https://ziglang.org/download/$script:RequiredZigVersion/$script:ZigDistName.zip"

function Get-WorkspaceRoot {
    return (Split-Path -Parent $PSScriptRoot)
}

function Get-LocalStateDir {
    $dir = Join-Path (Get-WorkspaceRoot) ".local"
    if (-not (Test-Path -LiteralPath $dir -PathType Container)) {
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
    }
    return $dir
}

function Get-FileSha256 {
    param([Parameter(Mandatory = $true)][string]$Path)
    $resolved = (Resolve-Path -LiteralPath $Path).Path
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $stream = [System.IO.File]::OpenRead($resolved)
    try {
        $hash = $sha.ComputeHash($stream)
        return ([System.BitConverter]::ToString($hash)).Replace("-", "")
    } finally {
        $stream.Dispose()
        $sha.Dispose()
    }
}

function Test-ZigVersion {
    param([Parameter(Mandatory = $true)][string]$ZigPath)
    try {
        $ver = (& $ZigPath version 2>$null | Out-String).Trim()
        if ($LASTEXITCODE -eq 0 -and $ver -eq $script:RequiredZigVersion) {
            return $true
        }
    } catch {
        return $false
    }
    return $false
}

function Get-ZigExe {
    $root = Get-WorkspaceRoot
    $localZig = Join-Path $root "tools\$script:ZigDistName\zig.exe"
    if ((Test-Path -LiteralPath $localZig -PathType Leaf) -and (Test-ZigVersion -ZigPath $localZig)) {
        return (Resolve-Path -LiteralPath $localZig).Path
    }

    $cmd = Get-Command zig -ErrorAction SilentlyContinue
    if ($cmd -and $cmd.Source -and (Test-ZigVersion -ZigPath $cmd.Source)) {
        return $cmd.Source
    }

    return $null
}

function Ensure-Zig {
    $existing = Get-ZigExe
    if ($existing) {
        Write-Host "==> Using Zig $script:RequiredZigVersion at: $existing" -ForegroundColor DarkGray
        return $existing
    }

    $root = Get-WorkspaceRoot
    $toolsDir = Join-Path $root "tools"
    if (-not (Test-Path -LiteralPath $toolsDir -PathType Container)) {
        New-Item -ItemType Directory -Path $toolsDir -Force | Out-Null
    }

    $localDir = Get-LocalStateDir
    $zipPath = Join-Path $localDir "$script:ZigDistName.zip"
    $extractTarget = Join-Path $toolsDir $script:ZigDistName
    $zigExe = Join-Path $extractTarget "zig.exe"

    if (Test-Path -LiteralPath $extractTarget -PathType Container) {
        Write-Host "==> Removing incomplete Zig directory: $extractTarget" -ForegroundColor Yellow
        Remove-Item -LiteralPath $extractTarget -Recurse -Force
    }

    Write-Host "==> Downloading Zig $script:RequiredZigVersion from $script:ZigDownloadUrl ..." -ForegroundColor Cyan
    $downloaded = $false
    $curl = Get-Command curl.exe -ErrorAction SilentlyContinue
    if ($curl) {
        & $curl.Source -fL --retry 3 --retry-delay 2 -o $zipPath $script:ZigDownloadUrl
        if ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath $zipPath -PathType Leaf)) {
            $downloaded = $true
        }
    }

    if (-not $downloaded) {
        Write-Host "==> curl.exe failed or unavailable, falling back to Invoke-WebRequest..." -ForegroundColor Yellow
        Invoke-WebRequest -Uri $script:ZigDownloadUrl -OutFile $zipPath -UseBasicParsing
        if (-not (Test-Path -LiteralPath $zipPath -PathType Leaf)) {
            throw "Failed to download Zig $script:RequiredZigVersion from $script:ZigDownloadUrl"
        }
    }

    try {
        Write-Host "==> Extracting Zig $script:RequiredZigVersion to $toolsDir ..." -ForegroundColor Cyan
        $extracted = $false
        $tar = Get-Command tar.exe -ErrorAction SilentlyContinue
        if ($tar) {
            & $tar.Source -xf $zipPath -C $toolsDir
            if ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath $zigExe -PathType Leaf)) {
                $extracted = $true
            }
        }
        if (-not $extracted) {
            Expand-Archive -LiteralPath $zipPath -DestinationPath $toolsDir -Force
        }
    } finally {
        if (Test-Path -LiteralPath $zipPath -PathType Leaf) {
            Remove-Item -LiteralPath $zipPath -Force -ErrorAction SilentlyContinue
        }
    }

    if (-not (Test-Path -LiteralPath $zigExe -PathType Leaf)) {
        throw "Zig extraction finished, but zig.exe was not found at: $zigExe"
    }
    if (-not (Test-ZigVersion -ZigPath $zigExe)) {
        $actual = (& $zigExe version 2>&1 | Out-String).Trim()
        throw "Unexpected Zig version at $zigExe (expected $script:RequiredZigVersion, got '$actual')"
    }

    Write-Host "==> Installed portable Zig $script:RequiredZigVersion at: $zigExe" -ForegroundColor Green
    return (Resolve-Path -LiteralPath $zigExe).Path
}

function Split-HostPort {
    param([Parameter(Mandatory = $true)][string]$Endpoint)
    $idx = $Endpoint.LastIndexOf(":")
    if ($idx -lt 1 -or $idx -ge ($Endpoint.Length - 1)) {
        throw "Invalid address:port endpoint '$Endpoint'"
    }
    $addr = $Endpoint.Substring(0, $idx).Trim("[", "]")
    $portStr = $Endpoint.Substring($idx + 1)
    $port = 0
    if (-not [int]::TryParse($portStr, [ref]$port) -or $port -lt 1 -or $port -gt 65535) {
        throw "Invalid port in endpoint '$Endpoint'"
    }
    return [PSCustomObject]@{
        Addr = $addr
        Port = $port
    }
}

function ConvertTo-ProbeHost {
    param([Parameter(Mandatory = $true)][string]$Addr)
    $trimmed = $Addr.Trim().Trim("[", "]")
    switch ($trimmed) {
        "0.0.0.0" { return "127.0.0.1" }
        "::"      { return "127.0.0.1" }
        "*"       { return "127.0.0.1" }
        default   { return $trimmed }
    }
}

function Resolve-PhysicalPath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $full = [System.IO.Path]::GetFullPath($Path)
    $current = $full
    $segments = New-Object System.Collections.Generic.Stack[string]
    while ($current -and -not (Test-Path -LiteralPath $current)) {
        $parent = Split-Path -Parent $current
        if ($parent -eq $current) { break }
        $segments.Push((Split-Path -Leaf $current))
        $current = $parent
    }
    if ($current -and (Test-Path -LiteralPath $current)) {
        try {
            $item = Get-Item -LiteralPath $current -Force -ErrorAction Stop
            if ($item.LinkType -and $item.Target) {
                $target = @($item.Target)[0]
                if (-not [System.IO.Path]::IsPathRooted($target)) {
                    $target = Join-Path (Split-Path -Parent $current) $target
                }
                $current = [System.IO.Path]::GetFullPath($target)
            }
        } catch {
        }
    }
    $result = $current
    while ($segments.Count -gt 0) {
        $result = Join-Path $result $segments.Pop()
    }
    return [System.IO.Path]::GetFullPath($result)
}

function Test-IsOfficialGamePath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $phys = Resolve-PhysicalPath -Path $Path
    return ($Path -match "Hypergryph Launcher[\\/]+games[\\/]+") -or
           ($phys -match "Hypergryph Launcher[\\/]+games[\\/]+")
}

function Test-PathEscapesRootViaReparse {
    param(
        [Parameter(Mandatory = $true)][string]$TargetPath,
        [Parameter(Mandatory = $true)][string]$RootDir
    )
    $rootFull = [System.IO.Path]::GetFullPath($RootDir).TrimEnd('\', '/')
    $cursor = Split-Path -Parent ([System.IO.Path]::GetFullPath($TargetPath))
    while ($cursor -and $cursor.Length -ge $rootFull.Length) {
        if (Test-Path -LiteralPath $cursor) {
            try {
                $item = Get-Item -LiteralPath $cursor -Force -ErrorAction Stop
                if ($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) {
                    $target = @($item.Target)[0]
                    if (-not $target) { return $true }
                    if (-not [System.IO.Path]::IsPathRooted($target)) {
                        $target = Join-Path (Split-Path -Parent $cursor) $target
                    }
                    $resolvedTarget = [System.IO.Path]::GetFullPath($target).TrimEnd('\', '/')
                    if (-not $resolvedTarget.StartsWith($rootFull, [System.StringComparison]::OrdinalIgnoreCase)) {
                        return $true
                    }
                }
            } catch {
                return $true
            }
        }
        if ($cursor -ieq $rootFull) { break }
        $parent = Split-Path -Parent $cursor
        if ($parent -eq $cursor) { break }
        $cursor = $parent
    }
    return $false
}

function Test-TcpPortListening {
    param(
        [Parameter(Mandatory = $true)][string]$Addr,
        [Parameter(Mandatory = $true)][int]$Port,
        [int]$TimeoutMs = 300
    )
    $probeHost = ConvertTo-ProbeHost -Addr $Addr
    $client = New-Object System.Net.Sockets.TcpClient
    try {
        $iar = $client.BeginConnect($probeHost, $Port, $null, $null)
        $connected = $iar.AsyncWaitHandle.WaitOne($TimeoutMs, $false)
        if (-not $connected) {
            return $false
        }
        try {
            $client.EndConnect($iar)
            return $true
        } catch {
            return $false
        }
    } catch {
        return $false
    } finally {
        $client.Close()
        $client.Dispose()
    }
}

function Find-EndfieldSdkDll {
    param(
        [Parameter(Mandatory = $true)][string]$GameDir,
        [ValidateSet("Auto", "CN", "Global")][string]$Region = "Auto"
    )
    if (-not (Test-Path -LiteralPath $GameDir -PathType Container)) {
        throw "Game directory not found: $GameDir"
    }

    $resolvedDir = (Resolve-Path -LiteralPath $GameDir).Path
    $targets = switch ($Region) {
        "CN"     { @("hgsdk.dll") }
        "Global" { @("gfsdk.dll") }
        default  { @("hgsdk.dll", "gfsdk.dll") }
    }

    $found = New-Object System.Collections.Generic.List[string]
    $seen = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::OrdinalIgnoreCase)

    function Add-Candidate([string]$Path) {
        if (Test-Path -LiteralPath $Path -PathType Leaf) {
            $full = (Resolve-Path -LiteralPath $Path).Path
            if ($seen.Add($full)) {
                $found.Add($full)
            }
        }
    }

    # 1. Top-level game directory
    foreach ($name in $targets) {
        Add-Candidate (Join-Path $resolvedDir $name)
    }

    # 2. Standard Unity *_Data\Plugins\x86_64
    $dataDirs = Get-ChildItem -LiteralPath $resolvedDir -Directory -Filter "*_Data" -ErrorAction SilentlyContinue
    foreach ($dd in $dataDirs) {
        foreach ($name in $targets) {
            Add-Candidate (Join-Path $dd.FullName "Plugins\x86_64\$name")
        }
    }

    # 3. Recursive fallback up to depth 4
    if ($found.Count -eq 0) {
        foreach ($name in $targets) {
            $matches = Get-ChildItem -LiteralPath $resolvedDir -File -Filter $name -Recurse -Depth 4 -ErrorAction SilentlyContinue
            foreach ($m in $matches) {
                Add-Candidate $m.FullName
            }
        }
    }

    if ($found.Count -eq 0) {
        throw "Could not find $($targets -join ' or ') under: $resolvedDir"
    }

    $cnMatches = @($found | Where-Object { (Split-Path -Leaf $_) -ieq "hgsdk.dll" })
    $globalMatches = @($found | Where-Object { (Split-Path -Leaf $_) -ieq "gfsdk.dll" })

    if ($Region -eq "CN") {
        if ($cnMatches.Count -gt 1) {
            throw "Ambiguous CN hgsdk.dll matches under $resolvedDir :`n  $($cnMatches -join "`n  ")"
        }
        return [PSCustomObject]@{
            Region   = "CN"
            DllName  = "hgsdk.dll"
            FullPath = $cnMatches[0]
        }
    }

    if ($Region -eq "Global") {
        if ($globalMatches.Count -gt 1) {
            throw "Ambiguous Global gfsdk.dll matches under $resolvedDir :`n  $($globalMatches -join "`n  ")"
        }
        return [PSCustomObject]@{
            Region   = "Global"
            DllName  = "gfsdk.dll"
            FullPath = $globalMatches[0]
        }
    }

    # Auto mode: prefer hgsdk.dll if present, else gfsdk.dll
    if ($cnMatches.Count -gt 1) {
        throw "Ambiguous hgsdk.dll matches under $resolvedDir (specify -Region or clean duplicates):`n  $($cnMatches -join "`n  ")"
    }
    if ($cnMatches.Count -eq 1) {
        return [PSCustomObject]@{
            Region   = "CN"
            DllName  = "hgsdk.dll"
            FullPath = $cnMatches[0]
        }
    }
    if ($globalMatches.Count -gt 1) {
        throw "Ambiguous gfsdk.dll matches under $resolvedDir (specify -Region or clean duplicates):`n  $($globalMatches -join "`n  ")"
    }
    return [PSCustomObject]@{
        Region   = "Global"
        DllName  = "gfsdk.dll"
        FullPath = $globalMatches[0]
    }
}

function Get-EndfieldServerVersionInfo {
    param([Parameter(Mandatory = $true)][string]$DllPath)
    if (-not (Test-Path -LiteralPath $DllPath -PathType Leaf)) {
        return [PSCustomObject]@{ Exists = $false; ProductVersion = ""; LastWriteTimeUtc = [DateTime]::MinValue }
    }
    $item = Get-Item -LiteralPath $DllPath
    $fvi = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($item.FullName)
    return [PSCustomObject]@{
        Exists           = $true
        ProductVersion   = [string]$fvi.ProductVersion
        LastWriteTimeUtc = $item.LastWriteTimeUtc
    }
}

function Test-EndfieldServerBuildFresh {
    param(
        [Parameter(Mandatory = $true)][string]$EfServerDir,
        [Parameter(Mandatory = $true)][string]$DllPath
    )
    $info = Get-EndfieldServerVersionInfo -DllPath $DllPath
    if (-not $info.Exists) {
        return [PSCustomObject]@{
            IsFresh          = $false
            Reason           = "Release DLL missing"
            DllTimeUtc       = $info.LastWriteTimeUtc
            NewestSourceUtc  = [DateTime]::MinValue
            NewestSourcePath = ""
            ProductVersion   = ""
        }
    }

    $newestUtc = [DateTime]::MinValue
    $newestPath = ""
    $scanSpecs = @(
        @{ Dir = (Join-Path $EfServerDir "src"); Patterns = @("*.cs", "*.csproj") },
        @{ Dir = (Join-Path $EfServerDir "proto"); Patterns = @("*.proto") },
        @{ Dir = (Join-Path $EfServerDir "assets\configs"); Patterns = @("*.json") },
        @{ Dir = (Join-Path $EfServerDir "assets\extracted"); Patterns = @("*.json") }
    )
    foreach ($spec in $scanSpecs) {
        if (-not (Test-Path -LiteralPath $spec.Dir -PathType Container)) { continue }
        $files = Get-ChildItem -LiteralPath $spec.Dir -File -Recurse -Include $spec.Patterns -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -notmatch "[\\/](bin|obj)[\\/]" }
        foreach ($f in $files) {
            if ($f.LastWriteTimeUtc -gt $newestUtc) {
                $newestUtc = $f.LastWriteTimeUtc
                $newestPath = $f.FullName
            }
        }
    }

    $isFresh = $info.LastWriteTimeUtc -ge $newestUtc
    return [PSCustomObject]@{
        IsFresh          = $isFresh
        Reason           = if ($isFresh) { "Up to date" } else { "Source newer than Release DLL ($newestPath)" }
        DllTimeUtc       = $info.LastWriteTimeUtc
        NewestSourceUtc  = $newestUtc
        NewestSourcePath = $newestPath
        ProductVersion   = $info.ProductVersion
    }
}

function Get-EndfieldDllLockingProcess {
    param([Parameter(Mandatory = $true)][string]$DllPath)
    if (-not (Test-Path -LiteralPath $DllPath -PathType Leaf)) { return $null }
    try {
        $fs = [System.IO.File]::Open($DllPath, [System.IO.FileMode]::Open, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
        $fs.Dispose()
        return $null
    } catch {
        $procs = Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" -ErrorAction SilentlyContinue |
            Where-Object { $_.CommandLine -and $_.CommandLine -like "*Endfield.Server.dll*" }
        if ($procs) {
            return @($procs | ForEach-Object { [PSCustomObject]@{ ProcessId = $_.ProcessId; CommandLine = $_.CommandLine } })
        }
        return @([PSCustomObject]@{ ProcessId = 0; CommandLine = "(locked by unknown process)" })
    }
}
