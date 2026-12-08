param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA "Programs\eta-bar"),
    [string]$ShortcutDir = (Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs"),
    [string]$SettingsDir = (Join-Path $env:LOCALAPPDATA "eta-bar"),
    [switch]$PurgeSettings
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($InstallDir)) {
    throw "InstallDir cannot be empty."
}
if ([string]::IsNullOrWhiteSpace($ShortcutDir)) {
    throw "ShortcutDir cannot be empty."
}
if ($PurgeSettings -and [string]::IsNullOrWhiteSpace($SettingsDir)) {
    throw "SettingsDir cannot be empty."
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

function Test-JsonSettingElementMatchesType {
    param(
        [Parameter(Mandatory = $true)][string]$KeyLower,
        [Parameter(Mandatory = $true)][System.Text.Json.JsonElement]$Element
    )
    switch ($KeyLower) {
        { $_ -in @("presentationmode", "idlebehavior", "applanguage", "opentargetpreference") } {
            return ($Element.ValueKind -eq [System.Text.Json.JsonValueKind]::String)
        }
        { $_ -in @("pinontop", "showintaskbar") } {
            return ($Element.ValueKind -eq [System.Text.Json.JsonValueKind]::True -or
                $Element.ValueKind -eq [System.Text.Json.JsonValueKind]::False)
        }
        "stallthresholdminutes" {
            if ($Element.ValueKind -ne [System.Text.Json.JsonValueKind]::Number) {
                return $false
            }
            $tmpInt = 0
            return $Element.TryGetInt32([ref]$tmpInt)
        }
        "standalonenoticeseconds" {
            if ($Element.ValueKind -ne [System.Text.Json.JsonValueKind]::Number) {
                return $false
            }
            $tmpDouble = 0.0
            return ($Element.TryGetDouble([ref]$tmpDouble) -and
                -not [double]::IsNaN($tmpDouble) -and
                -not [double]::IsInfinity($tmpDouble))
        }
        "lastfloatingdisplayid" {
            return ($Element.ValueKind -eq [System.Text.Json.JsonValueKind]::String -or
                $Element.ValueKind -eq [System.Text.Json.JsonValueKind]::Null)
        }
        "displayanchors" {
            if ($Element.ValueKind -eq [System.Text.Json.JsonValueKind]::Null) {
                return $true
            }
            if ($Element.ValueKind -ne [System.Text.Json.JsonValueKind]::Object) {
                return $false
            }
            foreach ($anchorProp in $Element.EnumerateObject()) {
                if ($anchorProp.Value.ValueKind -ne [System.Text.Json.JsonValueKind]::Object) {
                    return $false
                }
            }
            return $true
        }
        default {
            return $false
        }
    }
}

function Test-PsSettingValueMatchesType {
    param(
        [Parameter(Mandatory = $true)][string]$KeyLower,
        [AllowNull()]$Value
    )
    switch ($KeyLower) {
        { $_ -in @("presentationmode", "idlebehavior", "applanguage", "opentargetpreference") } {
            return ($null -ne $Value -and $Value -is [string])
        }
        { $_ -in @("pinontop", "showintaskbar") } {
            return ($null -ne $Value -and $Value -is [bool])
        }
        "stallthresholdminutes" {
            if ($Value -is [bool]) { return $false }
            if ($Value -is [int]) { return $true }
            if ($Value -is [long]) {
                return ($Value -ge [int]::MinValue -and $Value -le [int]::MaxValue)
            }
            return $false
        }
        "standalonenoticeseconds" {
            if ($Value -is [bool]) { return $false }
            if (-not ($Value -is [int] -or $Value -is [long] -or $Value -is [double] -or $Value -is [decimal])) {
                return $false
            }
            $d = [double]$Value
            return (-not [double]::IsNaN($d) -and -not [double]::IsInfinity($d))
        }
        "lastfloatingdisplayid" {
            return ($null -eq $Value -or $Value -is [string])
        }
        "displayanchors" {
            if ($null -eq $Value) {
                return $true
            }
            if (-not ($Value -is [System.Management.Automation.PSCustomObject])) {
                return $false
            }
            foreach ($anchorProp in $Value.PSObject.Properties) {
                if ($null -eq $anchorProp.Value -or -not ($anchorProp.Value -is [System.Management.Automation.PSCustomObject])) {
                    return $false
                }
            }
            return $true
        }
        default {
            return $false
        }
    }
}

function Test-EtaBarSettingsFile {
    param([Parameter(Mandatory = $true)][string]$Path)
    $item = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if ($null -eq $item) {
        return $false
    }
    if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw "Refusing reparse point settings file: $Path"
    }
    if ($item.PSIsContainer -or $item.Length -gt 1048576) {
        return $false
    }

    $allowedKeys = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($k in @(
        "presentationMode", "idleBehavior", "pinOnTop", "showInTaskbar",
        "appLanguage", "stallThresholdMinutes", "standaloneNoticeSeconds",
        "openTargetPreference", "lastFloatingDisplayId", "displayAnchors"
    )) {
        [void]$allowedKeys.Add($k)
    }

    $signatureKeys = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($k in @(
        "presentationMode", "idleBehavior", "stallThresholdMinutes",
        "standaloneNoticeSeconds", "openTargetPreference", "displayAnchors"
    )) {
        [void]$signatureKeys.Add($k)
    }

    $seenKeys = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    $seenSignatureKeys = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)

    $doc = $null
    try {
        $raw = [System.IO.File]::ReadAllText($Path, [System.Text.Encoding]::UTF8)
        if ($null -ne ("System.Text.Json.JsonDocument" -as [type])) {
            $doc = [System.Text.Json.JsonDocument]::Parse($raw)
            if ($doc.RootElement.ValueKind -ne [System.Text.Json.JsonValueKind]::Object) {
                return $false
            }

            foreach ($prop in $doc.RootElement.EnumerateObject()) {
                if (-not $seenKeys.Add($prop.Name)) {
                    return $false
                }
                if (-not $allowedKeys.Contains($prop.Name)) {
                    return $false
                }
                if (-not (Test-JsonSettingElementMatchesType -KeyLower $prop.Name.ToLowerInvariant() -Element $prop.Value)) {
                    return $false
                }
                if ($signatureKeys.Contains($prop.Name)) {
                    [void]$seenSignatureKeys.Add($prop.Name)
                }
            }
            return ($seenSignatureKeys.Count -ge 2)
        }

        if (-not $raw.TrimStart().StartsWith("{")) {
            return $false
        }
        $parsed = ConvertFrom-Json -InputObject $raw
        if ($null -eq $parsed -or -not ($parsed -is [System.Management.Automation.PSCustomObject])) {
            return $false
        }

        foreach ($prop in $parsed.PSObject.Properties) {
            if (-not $seenKeys.Add($prop.Name)) {
                return $false
            }
            if (-not $allowedKeys.Contains($prop.Name)) {
                return $false
            }
            if (-not (Test-PsSettingValueMatchesType -KeyLower $prop.Name.ToLowerInvariant() -Value $prop.Value)) {
                return $false
            }
            if ($signatureKeys.Contains($prop.Name)) {
                [void]$seenSignatureKeys.Add($prop.Name)
            }
        }
        return ($seenSignatureKeys.Count -ge 2)
    }
    catch {
        return $false
    }
    finally {
        if ($null -ne $doc) {
            $doc.Dispose()
        }
    }
}

$markerName = ".eta-bar-install"
$manifestName = "eta-bar-manifest.txt"

$fullTarget = Resolve-UnresolvedFullPath -Path $InstallDir
$rootDrive = [System.IO.Path]::GetPathRoot($fullTarget)
if ([string]::IsNullOrWhiteSpace($rootDrive) -or
    $fullTarget.TrimEnd('\').Equals($rootDrive.TrimEnd('\'), [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Refusing to remove drive root: $fullTarget"
}
$resolvedTarget = $fullTarget.TrimEnd('\')
$fullShortcutDir = Resolve-UnresolvedFullPath -Path $ShortcutDir
$resolvedShortcutDir = if ($fullShortcutDir.EndsWith(":\")) { $fullShortcutDir } else { $fullShortcutDir.TrimEnd('\') }
$shortcutPath = Join-Path $resolvedShortcutDir "eta-bar.lnk"

# Perform ALL path, reparse-point, marker, manifest, and settings ownership checks BEFORE stopping processes or deleting anything.
Assert-NoReparsePointAncestorsOrSelf -Path $resolvedTarget -Label "InstallDir"
$targetExists = Test-Path -LiteralPath $resolvedTarget
$targetManifest = $null
if ($targetExists) {
    if (-not (Test-Path -LiteralPath $resolvedTarget -PathType Container)) {
        throw "Refusing to remove non-directory install target: $resolvedTarget"
    }
    $markerPath = Join-Path $resolvedTarget $markerName
    if (-not (Test-ManagedInstallMarker -Path $markerPath)) {
        throw "Refusing to remove unmanaged directory (invalid or missing $markerName): $resolvedTarget"
    }
    Assert-NoReparsePointInTree -RootPath $resolvedTarget -Label "InstallDir"
    $targetManifest = Read-PackageManifest -ManifestPath (Join-Path $resolvedTarget $manifestName)
}

Assert-NoReparsePointAncestorsOrSelf -Path $resolvedShortcutDir -Label "ShortcutDir"
$shortcutItem = Get-Item -LiteralPath $shortcutPath -Force -ErrorAction SilentlyContinue
if ($null -ne $shortcutItem -and (($shortcutItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0)) {
    throw "Refusing to remove reparse point shortcut: $shortcutPath"
}

$resolvedSettings = ""
$settingsExists = $false
$settingsFile = ""
$settingsFileExists = $false
if ($PurgeSettings) {
    $fullSettings = Resolve-UnresolvedFullPath -Path $SettingsDir
    $settingsRoot = [System.IO.Path]::GetPathRoot($fullSettings)
    if ([string]::IsNullOrWhiteSpace($settingsRoot) -or
        $fullSettings.TrimEnd('\').Equals($settingsRoot.TrimEnd('\'), [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to purge drive root: $fullSettings"
    }
    $resolvedSettings = $fullSettings.TrimEnd('\')
    Assert-NoReparsePointAncestorsOrSelf -Path $resolvedSettings -Label "SettingsDir"
    $settingsExists = Test-Path -LiteralPath $resolvedSettings
    if ($settingsExists) {
        if (-not (Test-Path -LiteralPath $resolvedSettings -PathType Container)) {
            throw "Refusing to purge non-directory settings path: $resolvedSettings"
        }
        $settingsFile = Join-Path $resolvedSettings "settings.json"
        $settingsFileItem = Get-Item -LiteralPath $settingsFile -Force -ErrorAction SilentlyContinue
        if ($null -ne $settingsFileItem) {
            if (($settingsFileItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Refusing to remove reparse point settings file: $settingsFile"
            }
            if ($settingsFileItem.PSIsContainer) {
                throw "Refusing to remove non-file settings.json: $settingsFile"
            }
            if (-not (Test-EtaBarSettingsFile -Path $settingsFile)) {
                throw "Refusing to remove unrecognized settings file (ownership check failed): $settingsFile"
            }
            $settingsFileExists = $true
        }
    }
}

$running = Get-Process -Name "EtaBar" -ErrorAction SilentlyContinue
if ($running) {
    $running | Stop-Process -Force -ErrorAction SilentlyContinue
    $running | Wait-Process -Timeout 5 -ErrorAction SilentlyContinue
}

if ($null -ne $shortcutItem) {
    Remove-Item -LiteralPath $shortcutPath -Force
    Write-Host "Removed Start Menu shortcut: $shortcutPath"
}

$runKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
if (Test-Path -LiteralPath $runKey) {
    $existing = Get-ItemProperty -LiteralPath $runKey -Name "eta-bar" -ErrorAction SilentlyContinue
    if ($null -ne $existing) {
        Remove-ItemProperty -LiteralPath $runKey -Name "eta-bar" -Force
        Write-Host "Removed Launch at Sign-in registry entry."
    }
}

if ($targetExists -and $null -ne $targetManifest) {
    foreach ($relFile in $targetManifest.Files) {
        $filePath = Join-Path $resolvedTarget $relFile
        $item = Get-Item -LiteralPath $filePath -Force -ErrorAction SilentlyContinue
        if ($null -ne $item -and
            -not $item.PSIsContainer -and
            (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -eq 0)) {
            Remove-Item -LiteralPath $filePath -Force
        }
    }

    foreach ($metaName in @($manifestName, $markerName)) {
        $metaPath = Join-Path $resolvedTarget $metaName
        $metaItem = Get-Item -LiteralPath $metaPath -Force -ErrorAction SilentlyContinue
        if ($null -ne $metaItem -and
            -not $metaItem.PSIsContainer -and
            (($metaItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -eq 0)) {
            Remove-Item -LiteralPath $metaPath -Force
        }
    }

    foreach ($relDir in @($targetManifest.Dirs | Sort-Object { $_.Length } -Descending)) {
        $dirPath = Join-Path $resolvedTarget $relDir
        $dirItem = Get-Item -LiteralPath $dirPath -Force -ErrorAction SilentlyContinue
        if ($null -ne $dirItem -and
            $dirItem.PSIsContainer -and
            (($dirItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -eq 0) -and
            @(Get-ChildItem -LiteralPath $dirPath -Force).Count -eq 0) {
            Remove-Item -LiteralPath $dirPath -Force
        }
    }

    if (@(Get-ChildItem -LiteralPath $resolvedTarget -Force).Count -eq 0) {
        Remove-Item -LiteralPath $resolvedTarget -Force
        Write-Host "Removed managed program directory: $resolvedTarget"
    }
    else {
        Write-Host "Preserved non-empty directory containing user/unmanaged files: $resolvedTarget"
    }
}

if ($PurgeSettings -and $settingsExists) {
    $removedSettingsFile = $false
    if ($settingsFileExists) {
        Remove-Item -LiteralPath $settingsFile -Force
        $removedSettingsFile = $true
        Write-Host "Removed settings file: $settingsFile"
    }

    $defaultSettingsDir = (Resolve-UnresolvedFullPath -Path (Join-Path $env:LOCALAPPDATA "eta-bar")).TrimEnd('\')
    $isDefaultSettingsDir = [string]::Equals($resolvedSettings, $defaultSettingsDir, [System.StringComparison]::OrdinalIgnoreCase)
    $remainingSettings = @(Get-ChildItem -LiteralPath $resolvedSettings -Force)
    if ($remainingSettings.Count -eq 0 -and ($removedSettingsFile -or $isDefaultSettingsDir)) {
        Remove-Item -LiteralPath $resolvedSettings -Force
        Write-Host "Removed empty settings directory: $resolvedSettings"
    }
    elseif ($remainingSettings.Count -gt 0) {
        Write-Host "Preserved non-empty settings directory: $resolvedSettings"
    }
    else {
        Write-Host "Preserved unrelated empty custom directory: $resolvedSettings"
    }
}
