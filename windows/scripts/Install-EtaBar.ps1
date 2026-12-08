param(
    [string]$SourceDir = $PSScriptRoot,
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA "Programs\eta-bar"),
    [string]$ShortcutDir = (Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs"),
    [switch]$Launch
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($SourceDir)) {
    throw "SourceDir cannot be empty."
}
if ([string]::IsNullOrWhiteSpace($InstallDir)) {
    throw "InstallDir cannot be empty."
}
if ([string]::IsNullOrWhiteSpace($ShortcutDir)) {
    throw "ShortcutDir cannot be empty."
}

function Resolve-UnresolvedFullPath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $unresolved = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
    return [System.IO.Path]::GetFullPath($unresolved)
}

function Test-IsReparsePoint {
    param([Parameter(Mandatory = $true)][string]$Path)
    $item = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    return (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0)
}

function Assert-NoReparsePointAncestorsOrSelf {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Label
    )
    $full = [System.IO.Path]::GetFullPath($Path).TrimEnd('\')
    $root = [System.IO.Path]::GetPathRoot($full)
    if ([string]::IsNullOrWhiteSpace($root) -or
        $root.StartsWith("\\", [System.StringComparison]::Ordinal) -or
        $root.StartsWith("//", [System.StringComparison]::Ordinal)) {
        throw "Refusing unsupported $Label path root: $full"
    }

    $rootItem = Get-Item -LiteralPath $root -Force -ErrorAction SilentlyContinue
    if ($null -ne $rootItem -and (($rootItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0)) {
        throw "Refusing reparse point at $Label root: $root"
    }

    $remainder = if ($full.Length -gt $root.Length) { $full.Substring($root.Length) } else { "" }
    $segments = @($remainder -split '[\\/]+' | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    $cursor = $root
    for ($i = 0; $i -lt $segments.Count; $i++) {
        $cursor = Join-Path $cursor $segments[$i]
        $item = Get-Item -LiteralPath $cursor -Force -ErrorAction SilentlyContinue
        if ($null -eq $item) {
            break
        }
        if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "Refusing to use reparse point in $Label path: $cursor"
        }
        if ($i -lt ($segments.Count - 1) -and -not $item.PSIsContainer) {
            throw "Refusing non-directory ancestor in $Label path: $cursor"
        }
    }
}

function Assert-NoReparsePointInTree {
    param(
        [Parameter(Mandatory = $true)][string]$RootPath,
        [Parameter(Mandatory = $true)][string]$Label
    )
    $rootItem = Get-Item -LiteralPath $RootPath -Force -ErrorAction SilentlyContinue
    if ($null -eq $rootItem) {
        return
    }
    $queue = [System.Collections.Generic.Queue[string]]::new()
    $queue.Enqueue($RootPath)
    while ($queue.Count -gt 0) {
        $dir = $queue.Dequeue()
        if (Test-IsReparsePoint -Path $dir) {
            throw "Refusing to process reparse point inside $Label tree: $dir"
        }
        foreach ($entry in @(Get-ChildItem -LiteralPath $dir -Force)) {
            if (($entry.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Refusing to process reparse point inside $Label tree: $($entry.FullName)"
            }
            if ($entry.PSIsContainer) {
                $queue.Enqueue($entry.FullName)
            }
        }
    }
}

function Test-ManagedInstallMarker {
    param([Parameter(Mandatory = $true)][string]$Path)
    $item = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if ($null -eq $item) {
        return $false
    }
    if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw "Refusing reparse point install marker: $Path"
    }
    if ($item.PSIsContainer -or $item.Length -gt 256) {
        return $false
    }
    $text = [System.IO.File]::ReadAllText($Path, [System.Text.Encoding]::UTF8).Trim()
    return [string]::Equals($text, "eta-bar managed install", [System.StringComparison]::Ordinal)
}

function Read-PackageManifest {
    param([Parameter(Mandatory = $true)][string]$ManifestPath)
    $item = Get-Item -LiteralPath $ManifestPath -Force -ErrorAction SilentlyContinue
    if ($null -eq $item) {
        throw "Required package manifest missing: $ManifestPath"
    }
    if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw "Refusing reparse point manifest: $ManifestPath"
    }
    if ($item.PSIsContainer -or $item.Length -gt 1048576) {
        throw "Invalid package manifest file: $ManifestPath"
    }

    $files = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    $dirs = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)

    foreach ($rawLine in [System.IO.File]::ReadAllLines($ManifestPath, [System.Text.Encoding]::UTF8)) {
        $trimmed = $rawLine.Trim()
        if ([string]::IsNullOrWhiteSpace($trimmed)) {
            continue
        }
        foreach ($ch in $trimmed.ToCharArray()) {
            $code = [int]$ch
            if ($code -lt 0x20 -or $code -eq 0x7F) {
                throw "Invalid control character in package manifest entry."
            }
        }

        $normalized = $trimmed.Replace('/', '\')
        if ($normalized.StartsWith('\') -or
            $normalized.EndsWith('\') -or
            $normalized.Contains(':') -or
            [System.IO.Path]::IsPathRooted($normalized)) {
            throw "Invalid non-relative manifest entry: $trimmed"
        }

        $parts = $normalized.Split('\')
        foreach ($part in $parts) {
            if ([string]::IsNullOrEmpty($part) -or $part -eq "." -or $part -eq "..") {
                throw "Invalid manifest path segment in entry: $trimmed"
            }
        }

        [void]$files.Add($normalized)
        for ($i = 1; $i -lt $parts.Length; $i++) {
            $dirPrefix = [string]::Join('\', $parts[0..($i - 1)])
            [void]$dirs.Add($dirPrefix)
        }
    }

    if ($files.Count -eq 0 -or
        -not $files.Contains("EtaBar.exe") -or
        -not $files.Contains("core\src\cli.mjs")) {
        throw "Package manifest is incomplete or missing core payload entries: $ManifestPath"
    }

    return [PSCustomObject]@{
        Files = $files
        Dirs = $dirs
    }
}

function Assert-SubtreeMatchesManifest {
    param(
        [Parameter(Mandatory = $true)][string]$RootPath,
        [Parameter(Mandatory = $true)]$Manifest,
        [Parameter(Mandatory = $true)][string]$ManifestName,
        [Parameter(Mandatory = $true)][string]$MarkerName,
        [Parameter(Mandatory = $true)][string]$Context
    )
    $trimmedRoot = $RootPath.TrimEnd('\')
    $treeQueue = [System.Collections.Generic.Queue[string]]::new()
    $treeQueue.Enqueue($trimmedRoot)
    while ($treeQueue.Count -gt 0) {
        $dir = $treeQueue.Dequeue()
        foreach ($entry in @(Get-ChildItem -LiteralPath $dir -Force)) {
            $rel = $entry.FullName.Substring($trimmedRoot.Length + 1).Replace('/', '\')
            if ($entry.PSIsContainer) {
                if (-not $Manifest.Dirs.Contains($rel)) {
                    throw "Refusing ${Context}: unexpected subdirectory '$rel' outside ${ManifestName}: $trimmedRoot"
                }
                $treeQueue.Enqueue($entry.FullName)
            }
            else {
                $isAllowed = $Manifest.Files.Contains($rel) -or
                    [string]::Equals($rel, $ManifestName, [System.StringComparison]::OrdinalIgnoreCase) -or
                    [string]::Equals($rel, $MarkerName, [System.StringComparison]::OrdinalIgnoreCase)
                if (-not $isAllowed) {
                    throw "Refusing ${Context}: unexpected file '$rel' outside ${ManifestName}: $trimmedRoot"
                }
            }
        }
    }
}

$markerName = ".eta-bar-install"
$manifestName = "eta-bar-manifest.txt"
$utf8NoBom = [System.Text.UTF8Encoding]::new($false)

$fullSource = Resolve-UnresolvedFullPath -Path $SourceDir
$sourceRootDrive = [System.IO.Path]::GetPathRoot($fullSource)
if ([string]::IsNullOrWhiteSpace($sourceRootDrive) -or
    $fullSource.TrimEnd('\').Equals($sourceRootDrive.TrimEnd('\'), [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Refusing to install directly from drive root: $fullSource"
}
$resolvedSource = $fullSource.TrimEnd('\')

$fullTarget = Resolve-UnresolvedFullPath -Path $InstallDir
$rootDrive = [System.IO.Path]::GetPathRoot($fullTarget)
if ([string]::IsNullOrWhiteSpace($rootDrive) -or
    $fullTarget.TrimEnd('\').Equals($rootDrive.TrimEnd('\'), [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Refusing to install directly to drive root: $fullTarget"
}
$resolvedTarget = $fullTarget.TrimEnd('\')
$fullShortcutDir = Resolve-UnresolvedFullPath -Path $ShortcutDir
$resolvedShortcutDir = if ($fullShortcutDir.EndsWith(":\")) { $fullShortcutDir } else { $fullShortcutDir.TrimEnd('\') }
$shortcutPath = Join-Path $resolvedShortcutDir "eta-bar.lnk"

# Validate path safety (reparse points, overlap, manifest payload, ownership) before creating/copying/deleting anything.
Assert-NoReparsePointAncestorsOrSelf -Path $resolvedSource -Label "SourceDir"
Assert-NoReparsePointAncestorsOrSelf -Path $resolvedTarget -Label "InstallDir"
Assert-NoReparsePointAncestorsOrSelf -Path $resolvedShortcutDir -Label "ShortcutDir"
$shortcutItem = Get-Item -LiteralPath $shortcutPath -Force -ErrorAction SilentlyContinue
if ($null -ne $shortcutItem -and (($shortcutItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0)) {
    throw "Refusing to overwrite reparse point shortcut: $shortcutPath"
}

if (-not (Test-Path -LiteralPath $resolvedSource -PathType Container)) {
    throw "Source directory does not exist: $resolvedSource"
}
Assert-NoReparsePointInTree -RootPath $resolvedSource -Label "SourceDir"

$manifestPath = Join-Path $resolvedSource $manifestName
$manifest = Read-PackageManifest -ManifestPath $manifestPath

foreach ($relFile in $manifest.Files) {
    $sourcePayload = Join-Path $resolvedSource $relFile
    $payloadItem = Get-Item -LiteralPath $sourcePayload -Force -ErrorAction SilentlyContinue
    if ($null -eq $payloadItem -or
        $payloadItem.PSIsContainer -or
        (($payloadItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0)) {
        throw "Required manifest payload file missing or invalid in source directory: $sourcePayload"
    }
}

$sameDirectory = [string]::Equals(
    $resolvedSource,
    $resolvedTarget,
    [System.StringComparison]::OrdinalIgnoreCase)

if (-not $sameDirectory) {
    $sourcePrefix = $resolvedSource + "\"
    $targetPrefix = $resolvedTarget + "\"
    if ($resolvedTarget.StartsWith($sourcePrefix, [System.StringComparison]::OrdinalIgnoreCase) -or
        $resolvedSource.StartsWith($targetPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing overlapping source and install directories: source='$resolvedSource', target='$resolvedTarget'"
    }
}

$targetExists = Test-Path -LiteralPath $resolvedTarget
if ($targetExists) {
    if (-not (Test-Path -LiteralPath $resolvedTarget -PathType Container)) {
        throw "Install target exists and is not a directory: $resolvedTarget"
    }
    Assert-NoReparsePointInTree -RootPath $resolvedTarget -Label "InstallDir"
}

if (-not $sameDirectory) {
    if ($targetExists) {
        $existingEntries = @(Get-ChildItem -LiteralPath $resolvedTarget -Force)
        if ($existingEntries.Count -gt 0) {
            $markerPath = Join-Path $resolvedTarget $markerName
            if (-not (Test-ManagedInstallMarker -Path $markerPath)) {
                throw "Refusing to overwrite non-empty unmanaged directory (invalid or missing $markerName): $resolvedTarget"
            }
            $existingManifest = Read-PackageManifest -ManifestPath (Join-Path $resolvedTarget $manifestName)
            Assert-SubtreeMatchesManifest `
                -RootPath $resolvedTarget `
                -Manifest $existingManifest `
                -ManifestName $manifestName `
                -MarkerName $markerName `
                -Context "upgrade into existing install directory"
        }
    }

    $parentDir = Split-Path -Parent $resolvedTarget
    if (-not [string]::IsNullOrWhiteSpace($parentDir)) {
        New-Item -ItemType Directory -Path $parentDir -Force | Out-Null
    }

    $suffix = [Guid]::NewGuid().ToString("N")
    $stagingDir = "$resolvedTarget.staging-$suffix"
    $backupDir = "$resolvedTarget.backup-$suffix"

    try {
        New-Item -ItemType Directory -Path $stagingDir -Force | Out-Null
        foreach ($relFile in $manifest.Files) {
            $srcFile = Join-Path $resolvedSource $relFile
            $dstFile = Join-Path $stagingDir $relFile
            $dstParent = Split-Path -Parent $dstFile
            if (-not [string]::IsNullOrWhiteSpace($dstParent)) {
                New-Item -ItemType Directory -Path $dstParent -Force | Out-Null
            }
            [System.IO.File]::Copy($srcFile, $dstFile, $true)
        }
        [System.IO.File]::Copy($manifestPath, (Join-Path $stagingDir $manifestName), $true)
        [System.IO.File]::WriteAllText((Join-Path $stagingDir $markerName), "eta-bar managed install`n", $utf8NoBom)

        $stagedExe = Join-Path $stagingDir "EtaBar.exe"
        $stagedCli = Join-Path $stagingDir "core\src\cli.mjs"
        if (-not (Test-Path -LiteralPath $stagedExe -PathType Leaf) -or
            -not (Test-Path -LiteralPath $stagedCli -PathType Leaf)) {
            throw "Staged installation verification failed inside $stagingDir"
        }

        # Stop running instances only after the staged package is verified intact.
        $running = Get-Process -Name "EtaBar" -ErrorAction SilentlyContinue
        if ($running) {
            $running | Stop-Process -Force -ErrorAction SilentlyContinue
            $running | Wait-Process -Timeout 5 -ErrorAction SilentlyContinue
        }

        $movedExisting = $false
        if (Test-Path -LiteralPath $resolvedTarget) {
            Move-Item -LiteralPath $resolvedTarget -Destination $backupDir
            $movedExisting = $true
        }

        try {
            Move-Item -LiteralPath $stagingDir -Destination $resolvedTarget
        }
        catch {
            if ($movedExisting -and (Test-Path -LiteralPath $backupDir) -and -not (Test-Path -LiteralPath $resolvedTarget)) {
                Move-Item -LiteralPath $backupDir -Destination $resolvedTarget -ErrorAction SilentlyContinue
            }
            throw
        }

        if ($movedExisting -and (Test-Path -LiteralPath $backupDir)) {
            Remove-Item -LiteralPath $backupDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
    finally {
        if (Test-Path -LiteralPath $stagingDir) {
            Remove-Item -LiteralPath $stagingDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}
else {
    $markerPath = Join-Path $resolvedTarget $markerName
    $existingMarker = Get-Item -LiteralPath $markerPath -Force -ErrorAction SilentlyContinue
    if ($null -ne $existingMarker -and -not (Test-ManagedInstallMarker -Path $markerPath)) {
        throw "Refusing in-place install: invalid install marker at $markerPath"
    }

    # Walk the entire directory subtree to ensure zero non-manifest files or subdirectories exist at any depth.
    Assert-SubtreeMatchesManifest `
        -RootPath $resolvedSource `
        -Manifest $manifest `
        -ManifestName $manifestName `
        -MarkerName $markerName `
        -Context "in-place install"

    [System.IO.File]::WriteAllText($markerPath, "eta-bar managed install`n", $utf8NoBom)
}

$installedExe = Join-Path $resolvedTarget "EtaBar.exe"
if (-not (Test-Path -LiteralPath $installedExe -PathType Leaf)) {
    throw "Installation verification failed: $installedExe not found."
}

New-Item -ItemType Directory -Path $resolvedShortcutDir -Force | Out-Null

$wsh = New-Object -ComObject WScript.Shell
try {
    $shortcut = $wsh.CreateShortcut($shortcutPath)
    $shortcut.TargetPath = $installedExe
    $shortcut.WorkingDirectory = $resolvedTarget
    $shortcut.IconLocation = "$installedExe,0"
    $shortcut.Description = "eta-bar - Progress bars and coarse ETAs for AI coding agents"
    $shortcut.Save()
}
finally {
    [void][System.Runtime.InteropServices.Marshal]::FinalReleaseComObject($wsh)
}

Write-Host "Installed eta-bar to $resolvedTarget"
Write-Host "Start Menu shortcut: $shortcutPath"

if ($Launch) {
    Start-Process -FilePath $installedExe -WorkingDirectory $resolvedTarget | Out-Null
}
