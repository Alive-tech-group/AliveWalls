param(
    [string]$Version = "",
    [string]$Notes = "Initial Stable Release",
    [string]$DownloadUrl = "https://github.com/Alive-tech-group/AliveWalls/releases/download/Stable/AliveWall-Setup.exe",
    [string]$AppZipDownloadUrl = "https://github.com/Alive-tech-group/AliveWalls/releases/download/Stable/AliveWall-App.zip",
    [string]$DeltaDownloadUrl = "https://github.com/Alive-tech-group/AliveWalls/releases/download/Stable/AliveWall-Update.zip"
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$winRoot        = Split-Path -Parent $MyInvocation.MyCommand.Path
$appProj        = Join-Path $winRoot 'AliveWall.App\AliveWall.App.csproj'
$installerProj  = Join-Path $winRoot 'AliveWall.Installer\AliveWall.Installer.csproj'
$webSetupProj   = Join-Path $winRoot 'AliveWall.WebSetup\AliveWall.WebSetup.csproj'
$releaseDir     = Join-Path $winRoot 'Release'
$appPublishDir  = Join-Path $winRoot 'obj\publish-app-x64'
$uninstPubDir   = Join-Path $winRoot 'obj\publish-uninst-x64'
$manifest       = Join-Path $winRoot 'releases.txt'
$fileManifest   = Join-Path $winRoot 'release-file-manifest.json'
$baseManifest   = Join-Path $winRoot 'base-runtime-manifest.json'

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$csproj = Get-Content $appProj
    $Version = ($csproj.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
    if ([string]::IsNullOrWhiteSpace($Version)) { $Version = '1.0.0' }
}

Write-Host "=== AliveWall Tiny Fluent Web Installer & Smart Delta Builder (v$Version) ===" -ForegroundColor Cyan

# 1. Publish AliveWall.App (self-contained win-x64 directory, cleanly named AliveWall.exe)
Write-Host "[1/7] Publishing AliveWall.exe application files (win-x64 self-contained)..."
if (Test-Path $appPublishDir) { Remove-Item $appPublishDir -Recurse -Force }

& 'C:\Program Files\dotnet\dotnet.exe' publish $appProj `
    --no-restore `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=false `
    -p:UseFriendlyAppName=true `
    -p:ExcludeBundledMpv=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -p:Version=$Version `
    -m:1 `
    -p:UseSharedCompilation=false `
    -o $appPublishDir `
    -v:minimal
if ($LASTEXITCODE -ne 0) { throw "AliveWall.App publish failed with exit code $LASTEXITCODE" }

$installedAppExe = Join-Path $appPublishDir 'AliveWall.exe'
if (-not (Test-Path $installedAppExe)) { throw "AliveWall.exe not found in $appPublishDir" }

$appExeSha256 = (Get-FileHash -Path $installedAppExe -Algorithm SHA256).Hash.ToUpperInvariant()
Write-Host "      AliveWall.exe SHA-256: $appExeSha256"

# 2. Build self-contained shared-runtime Fluent Uninstall.exe (zero system .NET dependency!)
Write-Host "[2/7] Building Fluent Uninstall.exe companion (self-contained shared runtime)..."
if (Test-Path $uninstPubDir) { Remove-Item $uninstPubDir -Recurse -Force }

& 'C:\Program Files\dotnet\dotnet.exe' publish $installerProj `
    --no-restore `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=false `
    -p:AssemblyName=Uninstall `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -p:Version=$Version `
    -m:1 `
    -p:UseSharedCompilation=false `
    -o $uninstPubDir `
    -v:minimal
if ($LASTEXITCODE -ne 0) { throw "Uninstall.exe build failed with exit code $LASTEXITCODE" }

foreach ($uf in @('Uninstall.exe', 'Uninstall.dll', 'Uninstall.deps.json', 'Uninstall.runtimeconfig.json')) {
    $src = Join-Path $uninstPubDir $uf
    if (Test-Path $src) { Copy-Item $src (Join-Path $appPublishDir $uf) -Force }
}

# 3. Build Cumulative Smart Delta Update Package (AliveWall-Update.zip — diffed against immutable base-runtime-manifest.json so skipping ANY number of versions is 100% safe!)
Write-Host "[3/7] Building Cumulative Smart Delta Update package (AliveWall-Update.zip)..."
New-Item -ItemType Directory -Path $releaseDir -Force | Out-Null

$baseHashes = @{}
$minBaseVersion = $Version
$diffSourcePath = if (Test-Path $baseManifest) { $baseManifest } elseif (Test-Path $fileManifest) { $fileManifest } else { $null }
if ($diffSourcePath) {
    try {
        $baseObj = Get-Content $diffSourcePath -Raw | ConvertFrom-Json
        if (-not [string]::IsNullOrWhiteSpace([string]$baseObj.version)) {
            $minBaseVersion = [string]$baseObj.version
        }
        if ($baseObj.files) {
            foreach ($prop in $baseObj.files.PSObject.Properties) {
                $baseHashes[$prop.Name] = [string]$prop.Value
            }
        }
    } catch { }
}

$currentHashes = [ordered]@{}
$deltaRelPaths = New-Object System.Collections.Generic.List[string]
$publishedFiles = Get-ChildItem $appPublishDir -Recurse -File | Sort-Object FullName

foreach ($pf in $publishedFiles) {
    $rel = $pf.FullName.Substring($appPublishDir.Length).TrimStart('\').Replace('\', '/')
    $hash = (Get-FileHash -Path $pf.FullName -Algorithm SHA256).Hash.ToUpperInvariant()
    $currentHashes[$rel] = $hash

    $isCoreAppFile = (
        $rel -like 'AliveWall*' -or
        $rel -like 'Uninstall*' -or
        $rel -eq 'Assets/AliveWall.ico' -or
        $rel -like 'Assets/Templates/*'
    )

    if ($baseHashes.Count -gt 0) {
        if ($isCoreAppFile -or (-not $baseHashes.ContainsKey($rel)) -or ($baseHashes[$rel] -ne $hash)) {
            $deltaRelPaths.Add($rel)
        }
    } else {
        if ($isCoreAppFile) {
            $deltaRelPaths.Add($rel)
        }
    }
}

$removedFiles = New-Object System.Collections.Generic.List[string]
if ($baseHashes.Count -gt 0) {
    foreach ($oldRel in $baseHashes.Keys) {
        if (-not $currentHashes.Contains($oldRel)) {
            $removedFiles.Add($oldRel)
        }
    }
}

$deltaZipPath = Join-Path $releaseDir 'AliveWall-Update.zip'
if (Test-Path $deltaZipPath) { Remove-Item $deltaZipPath -Force }

$deltaArchive = [System.IO.Compression.ZipFile]::Open($deltaZipPath, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($rel in $deltaRelPaths) {
        $srcPath = Join-Path $appPublishDir ($rel.Replace('/', '\'))
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($deltaArchive, $srcPath, $rel, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }

    $deltaMetaObj = [ordered]@{
        version        = $Version
        minBaseVersion = $minBaseVersion
        cumulative     = $true
        changedCount   = $deltaRelPaths.Count
        removedCount   = $removedFiles.Count
        removedFiles   = @($removedFiles)
    }
    $metaJson = $deltaMetaObj | ConvertTo-Json -Depth 4
    $metaEntry = $deltaArchive.CreateEntry('delta-manifest.json', [System.IO.Compression.CompressionLevel]::Optimal)
    $sw = New-Object System.IO.StreamWriter($metaEntry.Open(), [System.Text.UTF8Encoding]::new($false))
    try { $sw.Write($metaJson) } finally { $sw.Dispose() }
}
finally {
    $deltaArchive.Dispose()
}

$deltaMb = [math]::Round((Get-Item $deltaZipPath).Length / 1MB, 2)
$deltaSha256 = (Get-FileHash -Path $deltaZipPath -Algorithm SHA256).Hash.ToUpperInvariant()
Write-Host "      AliveWall-Update.zip ($deltaMb MB, $($deltaRelPaths.Count) files, $($removedFiles.Count) removals, cumulative from v$minBaseVersion)" -ForegroundColor Green
Write-Host "      Delta SHA-256: $deltaSha256" -ForegroundColor Green

$manifestSaveObj = [ordered]@{
    version = $Version
    files   = $currentHashes
}
[System.IO.File]::WriteAllText($fileManifest, ($manifestSaveObj | ConvertTo-Json -Depth 4), [System.Text.UTF8Encoding]::new($false))
if (-not (Test-Path $baseManifest)) {
    [System.IO.File]::WriteAllText($baseManifest, ($manifestSaveObj | ConvertTo-Json -Depth 4), [System.Text.UTF8Encoding]::new($false))
}

# 4. Compress complete application package (AliveWall-App.zip — downloaded & SHA-256 verified by the tiny Web Installer)
Write-Host "[4/7] Packaging AliveWall-App.zip (downloaded by the tiny Web Installer)..."
$appZipPath = Join-Path $releaseDir 'AliveWall-App.zip'
if (Test-Path $appZipPath) { Remove-Item $appZipPath -Force }
[System.IO.Compression.ZipFile]::CreateFromDirectory($appPublishDir, $appZipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)
$appZipMb = [math]::Round((Get-Item $appZipPath).Length / 1MB, 2)
$appZipSha256 = (Get-FileHash -Path $appZipPath -Algorithm SHA256).Hash.ToUpperInvariant()
Write-Host "      AliveWall-App.zip ($appZipMb MB)" -ForegroundColor Green
Write-Host "      App ZIP SHA-256: $appZipSha256" -ForegroundColor Green

# 5. Build ultra-tiny Windows 11 Fluent Web Installer (AliveWall-Setup.exe ~80 KB!)
Write-Host "[5/7] Building tiny Windows 11 Fluent Web Installer (AliveWall-Setup.exe)..."
& 'C:\Program Files\dotnet\dotnet.exe' build $webSetupProj `
    --no-restore `
    -c Release `
    -p:Version=$Version `
    -m:1 `
    -p:UseSharedCompilation=false `
    -v:minimal
if ($LASTEXITCODE -ne 0) { throw "AliveWall.WebSetup build failed with exit code $LASTEXITCODE" }

$builtWebSetup = Join-Path $winRoot 'AliveWall.WebSetup\bin\Release\net48\AliveWall-Setup.exe'
if (-not (Test-Path $builtWebSetup)) { throw "AliveWall-Setup.exe not found at $builtWebSetup" }

$legacyStandalone = Join-Path $releaseDir 'AliveWall.exe'
if (Test-Path $legacyStandalone) { Remove-Item $legacyStandalone -Force }

$finalSetup = Join-Path $releaseDir 'AliveWall-Setup.exe'
Copy-Item $builtWebSetup $finalSetup -Force
$setupKb = [math]::Round((Get-Item $finalSetup).Length / 1KB, 1)
$setupSha256 = (Get-FileHash -Path $finalSetup -Algorithm SHA256).Hash.ToUpperInvariant()
Write-Host "      AliveWall-Setup.exe ($setupKb KB)" -ForegroundColor Green
Write-Host "      Setup SHA-256: $setupSha256" -ForegroundColor Green

# 6. Update releases.txt with Smart Delta (.zip), Tiny Web Setup (.exe), Full App Package (.zip), and Installed App Binary SHA-256 hashes
Write-Host "[6/7] Recording v$Version SHA-256 hashes in releases.txt..."
$header = @(
    "# AliveWall Windows Official Releases Registry (Alive Tech Group • Mas_7er — https://t.me/mas_7er)",
    "# Repository: https://github.com/Alive-tech-group/AliveWalls/releases/tag/Stable",
    "# Format: version | sha256 | filename | download_url | notes",
    "# AliveWall strictly verifies installed AliveWall.exe, Smart Delta AliveWall-Update.zip, AliveWall-App.zip, and AliveWall-Setup.exe against this file.",
    ""
)

$existingEntries = New-Object System.Collections.Generic.List[string]
if (Test-Path $manifest) {
    foreach ($line in (Get-Content $manifest)) {
        $t = $line.Trim()
        if ([string]::IsNullOrWhiteSpace($t) -or $t.StartsWith('#')) { continue }
        $verCol = ($t -split '\|')[0].Trim().TrimStart('v','V')
        if ($verCol -ne $Version.TrimStart('v','V')) {
            $existingEntries.Add($t)
        }
    }
}
$existingEntries.Add("$Version | $deltaSha256 | AliveWall-Update.zip | $DeltaDownloadUrl | $Notes (Smart Delta Update — $deltaMb MB) [minBase=$minBaseVersion]")
$existingEntries.Add("$Version | $setupSha256 | AliveWall-Setup.exe | $DownloadUrl | $Notes (Tiny Fluent Web Installer — $setupKb KB)")
$existingEntries.Add("$Version | $appZipSha256 | AliveWall-App.zip | $AppZipDownloadUrl | $Notes (Complete App Package — $appZipMb MB)")
$existingEntries.Add("$Version | $appExeSha256 | AliveWall.exe | $DownloadUrl | $Notes (Installed App Binary)")

$outLines = @($header) + @($existingEntries)
[System.IO.File]::WriteAllLines($manifest, $outLines, [System.Text.UTF8Encoding]::new($false))
Copy-Item $manifest (Join-Path $releaseDir 'releases.txt') -Force

# 7. Create clean Source Code ZIP
Write-Host "[7/7] Creating clean source code ZIP archive..."
$sourceZip = Join-Path $releaseDir "AliveWall-v$Version-Source.zip"
if (Test-Path $sourceZip) { Remove-Item $sourceZip -Force }

$stageSrc = Join-Path $env:TEMP ("AliveWall-SrcStage-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stageSrc -Force | Out-Null
try {
    $excludeDirNames = @('bin', 'obj', 'Release', 'Payload', '.vs', '.git')
    $allFiles = Get-ChildItem $winRoot -Recurse -File | Where-Object {
        $rel = $_.FullName.Substring($winRoot.Length).TrimStart('\')
        $segments = $rel -split '\\'
        $inExcludedDir = $false
        foreach ($seg in $segments[0..([Math]::Max(0, $segments.Length - 2))]) {
            if ($excludeDirNames -contains $seg) { $inExcludedDir = $true; break }
        }
        if ($inExcludedDir) { return $false }
        if ($_.Name -eq 'AliveWallAssets.bundle') { return $false }
        if ($rel -like 'AliveWall.App\Assets\Plugins\mpv\*') { return $false }
        return $true
    }

    foreach ($f in $allFiles) {
        $rel = $f.FullName.Substring($winRoot.Length).TrimStart('\')
        $dst = Join-Path $stageSrc $rel
        $dstDir = Split-Path -Parent $dst
        if (-not (Test-Path $dstDir)) { New-Item -ItemType Directory -Path $dstDir -Force | Out-Null }
        Copy-Item $f.FullName $dst -Force
    }

    [System.IO.Compression.ZipFile]::CreateFromDirectory($stageSrc, $sourceZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
    $zipMb = [math]::Round((Get-Item $sourceZip).Length / 1MB, 2)
    Write-Host "      Created $sourceZip ($zipMb MB)"
}
finally {
    if (Test-Path $stageSrc) { Remove-Item $stageSrc -Recurse -Force }
}

Write-Host ""
Write-Host "=== TINY FLUENT WEB INSTALLER + SMART DELTA RELEASE READY ===" -ForegroundColor Green
Write-Host "  Tiny Web Setup: $finalSetup ($setupKb KB)"
Write-Host "  Setup SHA-256:  $setupSha256"
Write-Host "  Full App ZIP:   $appZipPath ($appZipMb MB)"
Write-Host "  App ZIP SHA256: $appZipSha256"
Write-Host "  Smart Delta:    $deltaZipPath ($deltaMb MB — $($deltaRelPaths.Count) files)"
Write-Host "  Delta SHA-256:  $deltaSha256"
Write-Host "  App SHA-256:    $appExeSha256"
Write-Host "  Source ZIP:     $sourceZip ($zipMb MB)"
Write-Host "  Manifest:       $(Join-Path $releaseDir 'releases.txt')"
