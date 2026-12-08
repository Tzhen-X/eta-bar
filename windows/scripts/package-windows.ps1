param(
    [string]$Version = "",
    [string]$Runtime = "win-x64",
    [string]$OutputDir = "",
    [bool]$SelfContained = $true
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$windowsDir = Split-Path -Parent $scriptDir
$repoRoot = Split-Path -Parent $windowsDir
$csprojPath = Join-Path $windowsDir "src\EtaBar.App\EtaBar.App.csproj"
$coreDir = Join-Path $repoRoot "core"

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$csproj = Get-Content -LiteralPath $csprojPath -Raw
    $propVersion = ($csproj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -First 1)
    $Version = if ([string]::IsNullOrWhiteSpace($propVersion)) { "0.2.0" } else { $propVersion.Trim() }
}

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $windowsDir "dist"
}

New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
$resolvedOutputDir = (Resolve-Path -LiteralPath $OutputDir).Path

$packageBaseName = "eta-bar-$Version-$Runtime"
$stageRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("eta-bar-stage-" + [Guid]::NewGuid().ToString("N"))
$stageDir = Join-Path $stageRoot $packageBaseName

try {
    New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

    $publishArgs = @(
        "publish", $csprojPath,
        "-c", "Release",
        "-r", $Runtime,
        "--self-contained:$($SelfContained.ToString().ToLowerInvariant())",
        "-p:PublishSingleFile=false",
        "-p:DebugType=None",
        "-p:DebugSymbols=false",
        "-p:ContinuousIntegrationBuild=true",
        "-p:Deterministic=true",
        "-p:PathMap=$repoRoot=/src/eta-bar",
        "-o", $stageDir
    )
    & dotnet @publishArgs
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE"
    }

    $exePath = Join-Path $stageDir "EtaBar.exe"
    if (-not (Test-Path -LiteralPath $exePath)) {
        throw "Published EtaBar.exe missing at $exePath"
    }

    # Bundle zero-dependency core/ snapshot & MCP server allowlist next to EtaBar.exe so it runs standalone.
    $stageCoreDir = Join-Path $stageDir "core"
    $stageCoreSrcDir = Join-Path $stageCoreDir "src"
    New-Item -ItemType Directory -Path $stageCoreSrcDir -Force | Out-Null

    $corePackageJson = Join-Path $coreDir "package.json"
    if (-not (Test-Path -LiteralPath $corePackageJson -PathType Leaf)) {
        throw "Required core package.json missing at $corePackageJson"
    }
    Copy-Item -LiteralPath $corePackageJson -Destination (Join-Path $stageCoreDir "package.json") -Force

    $allowedCoreModules = @(
        "cli.mjs",
        "eta-engine.mjs",
        "mcp-server.mjs",
        "snapshot.mjs",
        "store.mjs",
        "t3-adapter.mjs"
    )
    foreach ($moduleName in $allowedCoreModules) {
        $moduleSource = Join-Path $coreDir "src\$moduleName"
        if (-not (Test-Path -LiteralPath $moduleSource -PathType Leaf)) {
            throw "Required core module missing: $moduleSource"
        }
        Copy-Item -LiteralPath $moduleSource -Destination (Join-Path $stageCoreSrcDir $moduleName) -Force
    }

    $actualCoreSrcEntries = @(Get-ChildItem -LiteralPath $stageCoreSrcDir -Force | Select-Object -ExpandProperty Name | Sort-Object)
    $expectedCoreSrcEntries = @($allowedCoreModules | Sort-Object)
    if ($actualCoreSrcEntries.Count -ne $expectedCoreSrcEntries.Count) {
        throw "Unexpected file count in staged core\src: $($actualCoreSrcEntries -join ', ')"
    }
    for ($i = 0; $i -lt $expectedCoreSrcEntries.Count; $i++) {
        if (-not [string]::Equals($actualCoreSrcEntries[$i], $expectedCoreSrcEntries[$i], [System.StringComparison]::OrdinalIgnoreCase)) {
            throw "Unexpected entry in staged core\src: $($actualCoreSrcEntries[$i])"
        }
    }

    $licensePath = Join-Path $repoRoot "LICENSE"
    if (Test-Path -LiteralPath $licensePath) {
        Copy-Item -LiteralPath $licensePath -Destination (Join-Path $stageDir "LICENSE.txt") -Force
    }
    Copy-Item -LiteralPath (Join-Path $scriptDir "Install-EtaBar.ps1") -Destination (Join-Path $stageDir "Install-EtaBar.ps1") -Force
    Copy-Item -LiteralPath (Join-Path $scriptDir "Uninstall-EtaBar.ps1") -Destination (Join-Path $stageDir "Uninstall-EtaBar.ps1") -Force

    # Reject any reparse points and collect all regular files across the full staging tree before packaging.
    $stageFiles = [System.Collections.Generic.List[System.IO.FileInfo]]::new()
    $walkQueue = [System.Collections.Generic.Queue[string]]::new()
    $rootStageItem = Get-Item -LiteralPath $stageDir -Force
    if (($rootStageItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw "Refusing reparse point at staging root: $stageDir"
    }
    $walkQueue.Enqueue($stageDir)
    while ($walkQueue.Count -gt 0) {
        $dirPath = $walkQueue.Dequeue()
        foreach ($entry in @(Get-ChildItem -LiteralPath $dirPath -Force)) {
            if (($entry.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Refusing reparse point inside staging tree: $($entry.FullName)"
            }
            if ($entry.PSIsContainer) {
                $walkQueue.Enqueue($entry.FullName)
            }
            else {
                $stageFiles.Add([System.IO.FileInfo]$entry)
            }
        }
    }

    $homePathRegex = '(?i)(/Users/[^/\r\n"''<>|]+/|/home/[^/\r\n"''<>|]+/|[A-Z]:\\Users\\[^\\\r\n"''<>|]+\\|[A-Z]:/Users/[^/\r\n"''<>|]+/)'
    $literalTargets = [System.Collections.Generic.List[string]]::new()
    foreach ($rawCandidate in @($repoRoot, $env:USERPROFILE)) {
        if ([string]::IsNullOrWhiteSpace($rawCandidate)) {
            continue
        }
        $trimmedLit = $rawCandidate.Trim().TrimEnd('\', '/')
        if ($trimmedLit.Length -lt 4) {
            continue
        }
        $backForm = $trimmedLit.Replace('/', '\')
        $slashForm = $trimmedLit.Replace('\', '/')
        if (-not $literalTargets.Contains($backForm)) { $literalTargets.Add($backForm) }
        if (-not $literalTargets.Contains($slashForm)) { $literalTargets.Add($slashForm) }
    }

    foreach ($fileEntry in $stageFiles) {
        $relFilePath = $fileEntry.FullName.Substring($stageDir.TrimEnd('\', '/').Length + 1).Replace('/', '\')
        $bytes = [System.IO.File]::ReadAllBytes($fileEntry.FullName)
        foreach ($decodedText in @([System.Text.Encoding]::UTF8.GetString($bytes), [System.Text.Encoding]::Unicode.GetString($bytes))) {
            $rxMatch = [regex]::Match($decodedText, $homePathRegex)
            if ($rxMatch.Success) {
                throw "Personal path pattern leaked into packaged file '$relFilePath': $($rxMatch.Value)"
            }
            foreach ($lit in $literalTargets) {
                if ($decodedText.IndexOf($lit, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
                    throw "Personal or workspace path leaked into packaged file '$relFilePath'"
                }
            }
        }
    }

    $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
    $manifestName = "eta-bar-manifest.txt"
    $manifestPath = Join-Path $stageDir $manifestName
    $manifestFiles = @(
        $stageFiles |
            ForEach-Object { $_.FullName.Substring($stageDir.TrimEnd('\', '/').Length + 1).Replace('/', '\') } |
            Where-Object { -not [string]::Equals($_, $manifestName, [System.StringComparison]::OrdinalIgnoreCase) } |
            Sort-Object -Unique
    )
    if ($manifestFiles.Count -eq 0) {
        throw "Refusing to create empty package manifest."
    }
    [System.IO.File]::WriteAllLines($manifestPath, $manifestFiles, $utf8NoBom)

    $zipName = "$packageBaseName.zip"
    $zipPath = Join-Path $resolvedOutputDir $zipName
    $shaPath = "$zipPath.sha256"
    if (Test-Path -LiteralPath $zipPath) {
        Remove-Item -LiteralPath $zipPath -Force
    }
    if (Test-Path -LiteralPath $shaPath) {
        Remove-Item -LiteralPath $shaPath -Force
    }

    Compress-Archive -Path (Join-Path $stageDir "*") -DestinationPath $zipPath -CompressionLevel Optimal -Force

    $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $zipPath).Hash.ToLowerInvariant()
    [System.IO.File]::WriteAllText($shaPath, "$hash  $zipName`n", $utf8NoBom)

    Write-Host "Packaged ZIP: $zipPath"
    Write-Host "Checksum:     $shaPath"
}
finally {
    if (Test-Path -LiteralPath $stageRoot) {
        Remove-Item -LiteralPath $stageRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
