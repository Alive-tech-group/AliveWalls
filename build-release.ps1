param(
    [string]$Version = "",
    [string]$Notes = "Initial Stable Release",
    [string]$DownloadUrl = "https://github.com/Alive-tech-group/AliveWalls/releases/download/Stable/AliveWall-Setup.exe"
)

$ErrorActionPreference = 'Stop'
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

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$csproj = Get-Content $appProj
    $Version = ($csproj.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
    if ([string]::IsNullOrWhiteSpace($Version)) { $Version = '1.0.0' }
}

Write-Host "=== AliveWall Fluent Installer & Release Builder (v$Version) ===" -ForegroundColor Cyan

# 1. Publish AliveWall.App (self-contained win-x64 directory, cleanly named AliveWall.exe)
Write-Host "[1/6] Publishing AliveWall.exe application files (win-x64 self-contained)..."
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

# 2. Build lightweight Fluent Uninstall.exe (shares installed .NET 8 + WPF-UI runtime, zero payload duplication!)
Write-Host "[2/6] Building Fluent Uninstall.exe companion..."
if (Test-Path $payloadZip) { Remove-Item $payloadZip -Force }
if (Test-Path $uninstPubDir) { Remove-Item $uninstPubDir -Recurse -Force }

& 'C:\Program Files\dotnet\dotnet.exe' publish $installerProj `
    --no-restore `
    -c Release `
    -r win-x64 `
    --self-contained false `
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

# 3. Compress complete app folder into embedded AliveWallPayload.zip
Write-Host "[3/6] Compressing application payload into AliveWallPayload.zip..."
New-Item -ItemType Directory -Path $payloadDir -Force | Out-Null
if (Test-Path $payloadZip) { Remove-Item $payloadZip -Force }
[System.IO.Compression.ZipFile]::CreateFromDirectory($appPublishDir, $payloadZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
$payloadMb = [math]::Round((Get-Item $payloadZip).Length / 1MB, 2)
Write-Host "      AliveWallPayload.zip ($payloadMb MB)"

# 4. Publish standalone single-file Fluent Installer (AliveWall-Setup.exe)
Write-Host "[4/6] Publishing standalone Windows 11 Fluent installer (AliveWall-Setup.exe)..."
if (Test-Path $setupPubDir) { Remove-Item $setupPubDir -Recurse -Force }
New-Item -ItemType Directory -Path $releaseDir -Force | Out-Null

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

# Clean old standalone AliveWall.exe from Release folder so Release/ is crystal clear
$legacyStandalone = Join-Path $releaseDir 'AliveWall.exe'
if (Test-Path $legacyStandalone) { Remove-Item $legacyStandalone -Force }

$finalSetup = Join-Path $releaseDir 'AliveWall-Setup.exe'
Copy-Item $publishedSetup $finalSetup -Force
$setupMb = [math]::Round((Get-Item $finalSetup).Length / 1MB, 2)
$setupSha256 = (Get-FileHash -Path $finalSetup -Algorithm SHA256).Hash.ToUpperInvariant()
Write-Host "      AliveWall-Setup.exe ($setupMb MB)"
Write-Host "      Setup SHA-256: $setupSha256" -ForegroundColor Green

# 5. Update releases.txt with BOTH AliveWall-Setup.exe AND AliveWall.exe SHA-256 hashes
Write-Host "[5/6] Recording v$Version SHA-256 hashes in releases.txt..."
$header = @(
    "# AliveWall Windows Official Releases Registry (Alive Tech Group • Mas_7er — https://t.me/mas_7er)",
    "# Repository: https://github.com/Alive-tech-group/AliveWalls/releases/tag/Stable",
    "# Format: version | sha256 | filename | download_url | notes",
    "# AliveWall strictly verifies BOTH installed AliveWall.exe AND downloaded AliveWall-Setup.exe against this file.",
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
$existingEntries.Add("$Version | $setupSha256 | AliveWall-Setup.exe | $DownloadUrl | $Notes (Fluent Installer)")
$existingEntries.Add("$Version | $appExeSha256 | AliveWall.exe | $DownloadUrl | $Notes (Installed App Binary)")

$outLines = @($header) + @($existingEntries)
[System.IO.File]::WriteAllLines($manifest, $outLines, [System.Text.UTF8Encoding]::new($false))
Copy-Item $manifest (Join-Path $releaseDir 'releases.txt') -Force

# 6. Create clean Source Code ZIP (including AliveWall.Installer!)
Write-Host "[6/6] Creating clean source code ZIP archive..."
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
Write-Host "=== FLUENT INSTALLER RELEASE READY ===" -ForegroundColor Green
Write-Host "  Installer:      $finalSetup ($setupMb MB)"
Write-Host "  Setup SHA-256:  $setupSha256"
Write-Host "  App SHA-256:    $appExeSha256"
Write-Host "  Source ZIP:     $sourceZip ($zipMb MB)"
Write-Host "  Manifest:       $(Join-Path $releaseDir 'releases.txt')"
