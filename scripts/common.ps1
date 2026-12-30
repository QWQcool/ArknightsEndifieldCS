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
    $delaysMs = @(0, 40, 80, 150, 250)
    $lastErr = $null
    for ($attempt = 0; $attempt -lt $delaysMs.Count; $attempt++) {
        if ($delaysMs[$attempt] -gt 0) {
            Start-Sleep -Milliseconds $delaysMs[$attempt]
        }
        $sha = [System.Security.Cryptography.SHA256]::Create()
        $stream = $null
        try {
            $share = [System.IO.FileShare]::ReadWrite -bor [System.IO.FileShare]::Delete
            $stream = [System.IO.File]::Open($resolved, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, $share)
            $hash = $sha.ComputeHash($stream)
            return ([System.BitConverter]::ToString($hash)).Replace("-", "")
        } catch [System.IO.IOException] {
            $lastErr = $_
        } catch [System.UnauthorizedAccessException] {
            $lastErr = $_
        } finally {
            if ($stream) { $stream.Dispose() }
            $sha.Dispose()
        }
    }
    if ($lastErr) { throw $lastErr }
    throw "Failed to compute SHA256 for: $resolved"
}

function Write-JsonFileAtomic {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)]$Data,
        [int]$Depth = 6
    )
    $fullPath = [System.IO.Path]::GetFullPath($Path)
    $parentDir = Split-Path -Parent $fullPath
    if ($parentDir -and -not (Test-Path -LiteralPath $parentDir -PathType Container)) {
        New-Item -ItemType Directory -Path $parentDir -Force | Out-Null
    }

    $json = ($Data | ConvertTo-Json -Depth $Depth) + [Environment]::NewLine
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    $tmpPath = "$fullPath.$([Guid]::NewGuid().ToString('N')).tmp"
    try {
        [System.IO.File]::WriteAllText($tmpPath, $json, $utf8NoBom)
        # Validate written JSON before replacing target
        $null = ([System.IO.File]::ReadAllText($tmpPath, $utf8NoBom) | ConvertFrom-Json)

        $delaysMs = @(0, 50, 100, 200, 350, 500)
        $moved = $false
        $lastErr = $null
        for ($attempt = 0; $attempt -lt $delaysMs.Count; $attempt++) {
            if ($delaysMs[$attempt] -gt 0) {
                Start-Sleep -Milliseconds $delaysMs[$attempt]
            }
            try {
                Move-Item -LiteralPath $tmpPath -Destination $fullPath -Force -ErrorAction Stop
                $moved = $true
                break
            } catch {
                $lastErr = $_
            }
        }
        if (-not $moved) {
            if ($lastErr) { throw $lastErr }
            throw "Failed to atomically replace '$fullPath'"
        }
    } finally {
        if (Test-Path -LiteralPath $tmpPath -PathType Leaf) {
            Remove-Item -LiteralPath $tmpPath -Force -ErrorAction SilentlyContinue
        }
    }
}

function Get-KnownPatchHashesPath {
    return (Join-Path (Get-LocalStateDir) "known_patch_hashes.json")
}

function Get-KnownPatchHashes {
    $path = Get-KnownPatchHashesPath
    $set = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::OrdinalIgnoreCase)
    if (Test-Path -LiteralPath $path -PathType Leaf) {
        try {
            $raw = Get-Content -LiteralPath $path -Raw -Encoding UTF8
            $parsed = $raw | ConvertFrom-Json
            if ($parsed -and $parsed.hashes) {
                foreach ($h in @($parsed.hashes)) {
                    $s = ([string]$h).Trim()
                    if ($s.Length -eq 64) { $null = $set.Add($s.ToUpperInvariant()) }
                }
            }
        } catch {
            # Ignore corrupt cache file; caller still has state + built DLL + binary signature checks
        }
    }
    return ,$set
}

function Add-KnownPatchHash {
    param([Parameter(Mandatory = $true)][string]$Sha256)
    $normalized = $Sha256.Trim().ToUpperInvariant()
    if ($normalized.Length -ne 64) { return }
    try {
        $set = Get-KnownPatchHashes
        if ($set.Add($normalized)) {
            $payload = [ordered]@{
                updatedAtUtc = (Get-Date).ToUniversalTime().ToString("o")
                hashes       = @($set | Sort-Object)
            }
            Write-JsonFileAtomic -Path (Get-KnownPatchHashesPath) -Data $payload -Depth 4
        }
    } catch {
        # Best-effort historical hash tracking
    }
}

function Test-HasLrcPatchBinarySignature {
    param([Parameter(Mandatory = $true)][string]$Path)
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $false }
    try {
        $item = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
        if ($item.Length -le 0 -or $item.Length -gt 20MB) { return $false }
        $share = [System.IO.FileShare]::ReadWrite -bor [System.IO.FileShare]::Delete
        $fs = [System.IO.File]::Open($item.FullName, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, $share)
        try {
            $bytes = New-Object byte[] $item.Length
            $offset = 0
            while ($offset -lt $bytes.Length) {
                $read = $fs.Read($bytes, $offset, $bytes.Length - $offset)
                if ($read -le 0) { break }
                $offset += $read
            }
        } finally {
            $fs.Dispose()
        }
        $ascii = [System.Text.Encoding]::ASCII.GetString($bytes, 0, $offset)
        return $ascii.Contains("lrc_server.txt") -and $ascii.Contains("lrc.log")
    } catch {
        return $false
    }
}

function Test-IsGitLfsPointerFile {
    param([Parameter(Mandatory = $true)][string]$Path)
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $false }
    try {
        $item = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
        if ($item.Length -le 0 -or $item.Length -gt 1024) { return $false }
        $share = [System.IO.FileShare]::ReadWrite -bor [System.IO.FileShare]::Delete
        $fs = [System.IO.File]::Open($item.FullName, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, $share)
        try {
            $bytes = New-Object byte[] $item.Length
            $offset = 0
            while ($offset -lt $bytes.Length) {
                $read = $fs.Read($bytes, $offset, $bytes.Length - $offset)
                if ($read -le 0) { break }
                $offset += $read
            }
        } finally {
            $fs.Dispose()
        }
        $text = [System.Text.Encoding]::UTF8.GetString($bytes, 0, $offset)
        if ($text.Length -gt 0 -and [int]$text[0] -eq 0xFEFF) {
            $text = $text.Substring(1)
        }
        return $text.StartsWith("version https://git-lfs.github.com/spec/v1", [System.StringComparison]::Ordinal)
    } catch {
        return $false
    }
}

function Test-HasValidPeMzHeader {
    param([Parameter(Mandatory = $true)][string]$Path)
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $false }
    try {
        $item = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
        if ($item.Length -lt 2) { return $false }
        $share = [System.IO.FileShare]::ReadWrite -bor [System.IO.FileShare]::Delete
        $fs = [System.IO.File]::Open($item.FullName, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, $share)
        try {
            $header = New-Object byte[] 2
            $read = $fs.Read($header, 0, 2)
            return ($read -eq 2 -and $header[0] -eq 0x4D -and $header[1] -eq 0x5A)
        } finally {
            $fs.Dispose()
        }
    } catch {
        return $false
    }
}

function Get-PrebuiltPatchMetaInfo {
    param([string]$Root = "")
    if ([string]::IsNullOrWhiteSpace($Root)) {
        $Root = Get-WorkspaceRoot
    }
    $metaPath = Join-Path $Root "prebuilt\gfsdk.meta.json"
    if (-not (Test-Path -LiteralPath $metaPath -PathType Leaf)) {
        return [PSCustomObject]@{
            Status      = "Missing"
            Exists      = $false
            IsValid     = $false
            Sha256      = ""
            ErrorReason = ""
        }
    }
    try {
        $raw = Get-Content -LiteralPath $metaPath -Raw -Encoding UTF8
        if ([string]::IsNullOrWhiteSpace($raw)) {
            return [PSCustomObject]@{
                Status      = "Invalid"
                Exists      = $true
                IsValid     = $false
                Sha256      = ""
                ErrorReason = "prebuilt\gfsdk.meta.json is empty or truncated"
            }
        }
        $meta = $raw | ConvertFrom-Json
        if (-not ($meta -is [System.Management.Automation.PSCustomObject])) {
            return [PSCustomObject]@{
                Status      = "Invalid"
                Exists      = $true
                IsValid     = $false
                Sha256      = ""
                ErrorReason = "prebuilt\gfsdk.meta.json root is not a JSON object"
            }
        }
        $shaProp = $meta.PSObject.Properties | Where-Object { $_.Name -ieq "sha256" } | Select-Object -First 1
        if (-not $shaProp) {
            return [PSCustomObject]@{
                Status      = "Invalid"
                Exists      = $true
                IsValid     = $false
                Sha256      = ""
                ErrorReason = "prebuilt\gfsdk.meta.json is missing required 'sha256' field"
            }
        }
        if ($shaProp.Value -isnot [string]) {
            return [PSCustomObject]@{
                Status      = "Invalid"
                Exists      = $true
                IsValid     = $false
                Sha256      = ""
                ErrorReason = "prebuilt\gfsdk.meta.json 'sha256' is not a string"
            }
        }
        $sha = $shaProp.Value.Trim().ToUpperInvariant()
        if ($sha.Length -ne 64 -or $sha -notmatch '^[0-9A-F]{64}$') {
            return [PSCustomObject]@{
                Status      = "Invalid"
                Exists      = $true
                IsValid     = $false
                Sha256      = ""
                ErrorReason = "prebuilt\gfsdk.meta.json 'sha256' is not a valid 64-character hex SHA256 ('$sha')"
            }
        }
        return [PSCustomObject]@{
            Status      = "Valid"
            Exists      = $true
            IsValid     = $true
            Sha256      = $sha
            ErrorReason = ""
        }
    } catch {
        return [PSCustomObject]@{
            Status      = "Invalid"
            Exists      = $true
            IsValid     = $false
            Sha256      = ""
            ErrorReason = "prebuilt\gfsdk.meta.json could not be parsed: $($_.Exception.Message)"
        }
    }
}

function Get-PrebuiltPatchMetaSha256 {
    param([string]$Root = "")
    $info = Get-PrebuiltPatchMetaInfo -Root $Root
    if ($info.Status -eq "Valid") {
        return $info.Sha256
    }
    return ""
}

function Resolve-EndfieldPatchDll {
    param([string]$Root = "")
    if ([string]::IsNullOrWhiteSpace($Root)) {
        $Root = Get-WorkspaceRoot
    }
    $builtPath = Join-Path $Root "client\zig-out\bin\gfsdk.dll"
    $prebuiltPath = Join-Path $Root "prebuilt\gfsdk.dll"
    $prebuiltMeta = Get-PrebuiltPatchMetaInfo -Root $Root
    $prebuiltMetaSha = if ($prebuiltMeta.Status -eq "Valid") { $prebuiltMeta.Sha256 } else { "" }

    # Priority 1: locally built client\zig-out\bin\gfsdk.dll
    if ((Test-Path -LiteralPath $builtPath -PathType Leaf) -and (-not (Test-IsGitLfsPointerFile -Path $builtPath))) {
        $resolvedBuilt = (Resolve-Path -LiteralPath $builtPath).Path
        return [PSCustomObject]@{
            Path               = $resolvedBuilt
            Source             = "built"
            Sha256             = (Get-FileSha256 -Path $resolvedBuilt)
            IsLfsPointer       = $false
            IsCorruptPrebuilt  = $false
            CorruptReason      = ""
            PrebuiltMetaSha256 = $prebuiltMetaSha
        }
    }

    # Priority 2: prebuilt\gfsdk.dll checked in via Git LFS (requires valid 'MZ' PE header + valid gfsdk.meta.json SHA256 match)
    $prebuiltIsPointer = $false
    $prebuiltCorrupt = $false
    $prebuiltCorruptReason = ""
    $resolvedPrebuilt = ""
    if (Test-Path -LiteralPath $prebuiltPath -PathType Leaf) {
        $resolvedPrebuilt = (Resolve-Path -LiteralPath $prebuiltPath).Path
        if (Test-IsGitLfsPointerFile -Path $prebuiltPath) {
            $prebuiltIsPointer = $true
        } elseif (-not (Test-HasValidPeMzHeader -Path $resolvedPrebuilt)) {
            $prebuiltCorrupt = $true
            $prebuiltCorruptReason = "prebuilt\gfsdk.dll does not have a valid PE 'MZ' header (truncated or corrupt file)"
            Write-Host "[WARN] $prebuiltCorruptReason." -ForegroundColor Yellow
        } elseif ($prebuiltMeta.Status -eq "Invalid") {
            $prebuiltCorrupt = $true
            $prebuiltCorruptReason = $prebuiltMeta.ErrorReason
            Write-Host "[WARN] $prebuiltCorruptReason." -ForegroundColor Yellow
        } else {
            $sha = Get-FileSha256 -Path $resolvedPrebuilt
            if ($prebuiltMeta.Status -eq "Valid" -and ($sha -ine $prebuiltMeta.Sha256)) {
                $prebuiltCorrupt = $true
                $prebuiltCorruptReason = "prebuilt\gfsdk.dll SHA256 ($sha) does not match prebuilt\gfsdk.meta.json ($($prebuiltMeta.Sha256))"
                Write-Host "[WARN] $prebuiltCorruptReason." -ForegroundColor Yellow
            } else {
                return [PSCustomObject]@{
                    Path               = $resolvedPrebuilt
                    Source             = "prebuilt"
                    Sha256             = $sha
                    IsLfsPointer       = $false
                    IsCorruptPrebuilt  = $false
                    CorruptReason      = ""
                    PrebuiltMetaSha256 = $prebuiltMetaSha
                }
            }
        }
    }

    $missingPath = if ($prebuiltIsPointer -or $prebuiltCorrupt) { $resolvedPrebuilt } else { "" }
    return [PSCustomObject]@{
        Path               = $missingPath
        Source             = "missing"
        Sha256             = ""
        IsLfsPointer       = $prebuiltIsPointer
        IsCorruptPrebuilt  = $prebuiltCorrupt
        CorruptReason      = $prebuiltCorruptReason
        PrebuiltMetaSha256 = $prebuiltMetaSha
    }
}

function Test-IsKnownPatchDll {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [string]$FileSha256 = "",
        [string]$BuiltPatchSha256 = "",
        [string[]]$ExtraKnownPatchHashes = @()
    )
    if ([string]::IsNullOrWhiteSpace($FileSha256)) {
        if (-not (Test-Path -LiteralPath $FilePath -PathType Leaf)) { return $false }
        $FileSha256 = Get-FileSha256 -Path $FilePath
    }

    if ($BuiltPatchSha256 -and ($FileSha256 -ieq $BuiltPatchSha256)) {
        return $true
    }
    foreach ($extra in @($ExtraKnownPatchHashes)) {
        if ($extra -and ($FileSha256 -ieq ([string]$extra).Trim())) {
            return $true
        }
    }
    $prebuiltMetaSha = Get-PrebuiltPatchMetaSha256
    if ($prebuiltMetaSha -and ($FileSha256 -ieq $prebuiltMetaSha)) {
        return $true
    }
    $known = Get-KnownPatchHashes
    if ($known -and $known.Contains($FileSha256)) {
        return $true
    }
    return (Test-HasLrcPatchBinarySignature -Path $FilePath)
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

function Normalize-ComparablePath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $full = [System.IO.Path]::GetFullPath($Path)
    $root = [System.IO.Path]::GetPathRoot($full)
    if ($root -and $full.Equals($root, [System.StringComparison]::OrdinalIgnoreCase)) {
        return $root
    }
    return $full.TrimEnd('\', '/')
}

function Test-IsPathWithinRoot {
    param(
        [Parameter(Mandatory = $true)][string]$CandidatePath,
        [Parameter(Mandatory = $true)][string]$RootDir
    )
    $rootNorm = Normalize-ComparablePath -Path $RootDir
    $candNorm = Normalize-ComparablePath -Path $CandidatePath
    if ($candNorm.Equals($rootNorm, [System.StringComparison]::OrdinalIgnoreCase)) {
        return $true
    }
    $rootPrefix = if ($rootNorm.EndsWith('\')) { $rootNorm } else { "$rootNorm\" }
    return $candNorm.StartsWith($rootPrefix, [System.StringComparison]::OrdinalIgnoreCase)
}

function ConvertFrom-ReparseTargetPath {
    param(
        [Parameter(Mandatory = $true)][string]$Target,
        [Parameter(Mandatory = $true)][string]$LinkPath
    )
    $cleaned = $Target.Trim()
    if ($cleaned.StartsWith("\??\UNC\", [System.StringComparison]::OrdinalIgnoreCase)) {
        $cleaned = "\\" + $cleaned.Substring(8)
    } elseif ($cleaned.StartsWith("\\?\UNC\", [System.StringComparison]::OrdinalIgnoreCase)) {
        $cleaned = "\\" + $cleaned.Substring(8)
    } elseif ($cleaned.StartsWith("\??\", [System.StringComparison]::OrdinalIgnoreCase) -or
              $cleaned.StartsWith("\\?\", [System.StringComparison]::OrdinalIgnoreCase)) {
        $cleaned = $cleaned.Substring(4)
    }

    if (-not [System.IO.Path]::IsPathRooted($cleaned)) {
        $cleaned = Join-Path (Split-Path -Parent $LinkPath) $cleaned
    }
    return [System.IO.Path]::GetFullPath($cleaned)
}

function Resolve-PhysicalPath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $current = [System.IO.Path]::GetFullPath($Path)
    $visited = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::OrdinalIgnoreCase)
    for ($hop = 0; $hop -lt 32; $hop++) {
        if (-not $visited.Add($current)) { break }
        $root = [System.IO.Path]::GetPathRoot($current)
        if (-not $root) { break }

        $remainder = $current.Substring($root.Length).TrimStart('\', '/')
        if ([string]::IsNullOrEmpty($remainder)) { break }

        $parts = $remainder -split '[\\/]+'
        $probe = $root
        $changed = $false
        for ($i = 0; $i -lt $parts.Length; $i++) {
            $probe = Join-Path $probe $parts[$i]
            if (-not (Test-Path -LiteralPath $probe)) {
                break
            }
            try {
                $item = Get-Item -LiteralPath $probe -Force -ErrorAction Stop
                if ($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) {
                    $rawTarget = @($item.Target)[0]
                    if ([string]::IsNullOrWhiteSpace([string]$rawTarget)) {
                        break
                    }
                    $resolvedTarget = ConvertFrom-ReparseTargetPath -Target ([string]$rawTarget) -LinkPath $probe
                    $nextPath = $resolvedTarget
                    for ($j = $i + 1; $j -lt $parts.Length; $j++) {
                        $nextPath = Join-Path $nextPath $parts[$j]
                    }
                    $current = [System.IO.Path]::GetFullPath($nextPath)
                    $changed = $true
                    break
                }
            } catch {
                break
            }
        }
        if (-not $changed) { break }
    }
    return [System.IO.Path]::GetFullPath($current)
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
    $rootFull = Normalize-ComparablePath -Path $RootDir
    $canonicalRoot = Normalize-ComparablePath -Path (Resolve-PhysicalPath -Path $RootDir)
    $targetFull = Normalize-ComparablePath -Path $TargetPath

    # 1. Lexical segment-boundary containment check (prevents D:\Game matching D:\GameOfficial)
    if (-not (Test-IsPathWithinRoot -CandidatePath $targetFull -RootDir $rootFull)) {
        return $true
    }

    # 2. Walk every existing component from TargetPath itself up to RootDir (strictly below root)
    $cursor = $targetFull
    while ($cursor -and -not $cursor.Equals($rootFull, [System.StringComparison]::OrdinalIgnoreCase)) {
        if (-not (Test-IsPathWithinRoot -CandidatePath $cursor -RootDir $rootFull)) {
            return $true
        }
        if (Test-Path -LiteralPath $cursor) {
            try {
                $item = Get-Item -LiteralPath $cursor -Force -ErrorAction Stop
                if ($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) {
                    $rawTarget = @($item.Target)[0]
                    if ([string]::IsNullOrWhiteSpace([string]$rawTarget)) { return $true }
                    $resolvedTarget = Resolve-PhysicalPath -Path (ConvertFrom-ReparseTargetPath -Target ([string]$rawTarget) -LinkPath $cursor)
                    if (-not (Test-IsPathWithinRoot -CandidatePath $resolvedTarget -RootDir $canonicalRoot)) {
                        return $true
                    }
                }
            } catch {
                return $true
            }
        }
        $parent = Split-Path -Parent $cursor
        if (-not $parent -or $parent.Equals($cursor, [System.StringComparison]::OrdinalIgnoreCase)) { break }
        $cursor = Normalize-ComparablePath -Path $parent
    }

    # 3. Verify final resolved physical path stays inside canonical root (with trailing separator semantics)
    $physicalTarget = Resolve-PhysicalPath -Path $targetFull
    if (-not (Test-IsPathWithinRoot -CandidatePath $physicalTarget -RootDir $canonicalRoot)) {
        return $true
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
