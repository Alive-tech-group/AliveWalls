param(
    [string]$Version = "",
    [string]$Notes = "Initial Stable Release",
    [string]$DownloadUrl = "https://github.com/Alive-tech-group/AliveWalls/releases/download/Stable/AliveWall-Setup.exe",
    [string]$DeltaDownloadUrl = "https://github.com/Alive-tech-group/AliveWalls/releases/download/Stable/AliveWall-Update.zip"
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$winRoot        = Split-Path -Parent $MyInvocation.MyCommand.Path
$appProj        = Join-Path $winRoot 'AliveWall.App\AliveWall.App.csproj'
$installerProj  = Join-Path $winRoot 'AliveWall.Installer\AliveWall.Installer.csproj'
$payloadDir     = Join-Path $winRoot 'AliveWall.Installer\Payload'
$payloadZip     = Join-Path $payloadDir 'AliveWallPayload.zip'
$releaseDir     = Join-Path $winRoot 'Release'
$appPublishDir  = Join-Path $winRoot 'obj\publish-app-x64'
$uninstPubDir   = Join-Path $winRoot 'obj\publish-uninst-x64'
$setupPubDir    = Join-Path $winRoot 'obj\publish-setup-x64'
$manifest       = Join-Path $winRoot 'releases.txt'
$fileManifest   = Join-Path $winRoot 'release-file-manifest.json'

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$csproj = Get-Content $appProj
    $Version = ($csproj.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
    if ([string]::IsNullOrWhiteSpace($Version)) { $Version = '1.0.0' }
}

Write-Host "=== AliveWall Fluent Installer & Smart Delta Builder (v$Version) ===" -ForegroundColor Cyan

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

# 2. Build lightweight Fluent Uninstall.exe (self-contained apphost/runtimeconfig sharing the installed .NET 8 + WPF-UI runtime, zero payload duplication & zero system .NET dependency!)
Write-Host "[2/7] Building Fluent Uninstall.exe companion (self-contained shared runtime)..."
if (Test-Path $payloadZip) { Remove-Item $payloadZip -Force }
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

# 3. Build Smart Delta Update Package (AliveWall-Update.zip — ONLY changed/new files!)
Write-Host "[3/7] Building Smart Delta Update package (AliveWall-Update.zip)..."
New-Item -ItemType Directory -Path $releaseDir -Force | Out-Null

$prevHashes = @{}
$prevVersion = ""
if (Test-Path $fileManifest) {
    try {
        $prevObj = Get-Content $fileManifest -Raw | ConvertFrom-Json
        $prevVersion = [string]$prevObj.version
        if ($prevObj.files) {
            foreach ($prop in $prevObj.files.PSObject.Properties) {
                $prevHashes[$prop.Name] = [string]$prop.Value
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

    if ($prevHashes.Count -gt 0) {
        if ($isCoreAppFile -or (-not $prevHashes.ContainsKey($rel)) -or ($prevHashes[$rel] -ne $hash)) {
            $deltaRelPaths.Add($rel)
        }
    } else {
        # First manifest baseline: include only AliveWall's own app binaries & templates (~1-2 MB)
        if ($isCoreAppFile) {
            $deltaRelPaths.Add($rel)
        }
    }
}

$removedFiles = New-Object System.Collections.Generic.List[string]
if ($prevHashes.Count -gt 0) {
    foreach ($oldRel in $prevHashes.Keys) {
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
        version      = $Version
        baseVersion  = $prevVersion
        changedCount = $deltaRelPaths.Count
        removedFiles = @($removedFiles)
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
Write-Host "      AliveWall-Update.zip ($deltaMb MB, $($deltaRelPaths.Count) files)" -ForegroundColor Green
Write-Host "      Delta SHA-256: $deltaSha256" -ForegroundColor Green

# Persist full file hash manifest for future delta diffs
$manifestSaveObj = [ordered]@{
    version = $Version
    files   = $currentHashes
}
[System.IO.File]::WriteAllText($fileManifest, ($manifestSaveObj | ConvertTo-Json -Depth 4), [System.Text.UTF8Encoding]::new($false))

# 4. Compress complete app folder into embedded AliveWallPayload.zip (for full new-user Fluent Installer)
Write-Host "[4/7] Compressing complete application payload into AliveWallPayload.zip..."
New-Item -ItemType Directory -Path $payloadDir -Force | Out-Null
if (Test-Path $payloadZip) { Remove-Item $payloadZip -Force }
[System.IO.Compression.ZipFile]::CreateFromDirectory($appPublishDir, $payloadZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
$payloadMb = [math]::Round((Get-Item $payloadZip).Length / 1MB, 2)
Write-Host "      AliveWallPayload.zip ($payloadMb MB)"

# 5. Publish standalone single-file Fluent Installer (AliveWall-Setup.exe)
Write-Host "[5/7] Publishing standalone Windows 11 Fluent installer (AliveWall-Setup.exe)..."
if (Test-Path $setupPubDir) { Remove-Item $setupPubDir -Recurse -Force }

try {
    & 'C:\Program Files\dotnet\dotnet.exe' publish $installerProj `
        --no-restore `
        -c Release `
        -r win-x64 `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true `
        -p:AssemblyName=AliveWall-Setup `
        -p:DebugType=None `
        -p:DebugSymbols=false `
        -p:Version=$Version `
        -m:1 `
        -p:UseSharedCompilation=false `
        -o $setupPubDir `
        -v:minimal
    if ($LASTEXITCODE -ne 0) { throw "AliveWall-Setup publish failed with exit code $LASTEXITCODE" }
}
finally {
    if (Test-Path $payloadDir) { Remove-Item $payloadDir -Recurse -Force }
}

$publishedSetup = Join-Path $setupPubDir 'AliveWall-Setup.exe'
if (-not (Test-Path $publishedSetup)) { throw "AliveWall-Setup.exe not found in $setupPubDir" }

$legacyStandalone = Join-Path $releaseDir 'AliveWall.exe'
if (Test-Path $legacyStandalone) { Remove-Item $legacyStandalone -Force }

$finalSetup = Join-Path $releaseDir 'AliveWall-Setup.exe'
Copy-Item $publishedSetup $finalSetup -Force
$setupMb = [math]::Round((Get-Item $finalSetup).Length / 1MB, 2)
$setupSha256 = (Get-FileHash -Path $finalSetup -Algorithm SHA256).Hash.ToUpperInvariant()
Write-Host "      AliveWall-Setup.exe ($setupMb MB)"
Write-Host "      Setup SHA-256: $setupSha256" -ForegroundColor Green

# 6. Update releases.txt with Smart Delta (.zip), Full Setup (.exe), AND Installed App Binary SHA-256 hashes
Write-Host "[6/7] Recording v$Version SHA-256 hashes in releases.txt..."
$header = @(
    "# AliveWall Windows Official Releases Registry (Alive Tech Group • Mas_7er — https://t.me/mas_7er)",
    "# Repository: https://github.com/Alive-tech-group/AliveWalls/releases/tag/Stable",
    "# Format: version | sha256 | filename | download_url | notes",
    "# AliveWall strictly verifies installed AliveWall.exe, Smart Delta AliveWall-Update.zip, and AliveWall-Setup.exe against this file.",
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
$existingEntries.Add("$Version | $deltaSha256 | AliveWall-Update.zip | $DeltaDownloadUrl | $Notes (Smart Delta Update — $deltaMb MB)")
$existingEntries.Add("$Version | $setupSha256 | AliveWall-Setup.exe | $DownloadUrl | $Notes (Full Fluent Installer)")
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
Write-Host "=== SMART DELTA + FLUENT INSTALLER RELEASE READY ===" -ForegroundColor Green
Write-Host "  Smart Delta:    $deltaZipPath ($deltaMb MB — $($deltaRelPaths.Count) files)"
Write-Host "  Delta SHA-256:  $deltaSha256"
Write-Host "  Full Installer: $finalSetup ($setupMb MB)"
Write-Host "  Setup SHA-256:  $setupSha256"
Write-Host "  App SHA-256:    $appExeSha256"
Write-Host "  Source ZIP:     $sourceZip ($zipMb MB)"
Write-Host "  Manifest:       $(Join-Path $releaseDir 'releases.txt')"
