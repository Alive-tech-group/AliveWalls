param(
    [string]$Version = "1.0.0",
    [string]$Notes = "Android Stable Release",
    [string]$DownloadUrl = "https://github.com/Alive-tech-group/AliveWalls/releases/download/Stable/AliveWall-Android.apk"
)

$ErrorActionPreference = 'Stop'
$androidRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot    = Join-Path $androidRoot 'windows'
$releaseDir  = Join-Path $repoRoot 'Release'
$manifest    = Join-Path $repoRoot 'releases-android.txt'
$builtApk    = Join-Path $androidRoot 'app\build\outputs\apk\release\app-release.apk'
$finalApk    = Join-Path $releaseDir 'AliveWall-Android.apk'

Write-Host "=== AliveWall Android Release Builder (v$Version) ===" -ForegroundColor Cyan

# Clean PATH avoids Gradle 9 JUnit quoting issue with apostrophes in Windows user paths
$env:PATH = "C:\Program Files\Eclipse Adoptium\jdk-21.0.13.10002-hotspot\bin;C:\Windows\System32;C:\Windows"
Push-Location $androidRoot
try {
    & .\gradlew.bat testDebugUnitTest assembleRelease --no-daemon
    if ($LASTEXITCODE -ne 0) { throw "Gradle build failed with exit code $LASTEXITCODE" }
} finally {
    Pop-Location
}

if (-not (Test-Path $builtApk)) { throw "Built APK not found at $builtApk" }
New-Item -ItemType Directory -Path $releaseDir -Force | Out-Null
Copy-Item $builtApk $finalApk -Force

$sha256 = (Get-FileHash -Path $finalApk -Algorithm SHA256).Hash.ToUpperInvariant()
$mb = [math]::Round((Get-Item $finalApk).Length / 1MB, 2)

$header = @(
    "# AliveWall Android Official Releases Registry (Alive Tech Group • Mas_7er — https://t.me/mas_7er)",
    "# Repository: https://github.com/Alive-tech-group/AliveWalls/releases/tag/Stable",
    "# Format: version | sha256 | filename | download_url | notes",
    "# AliveWall strictly verifies BOTH the installed APK AND downloaded APK updates against this file.",
    ""
)

$existing = New-Object System.Collections.Generic.List[string]
if (Test-Path $manifest) {
    foreach ($line in (Get-Content $manifest)) {
        $t = $line.Trim()
        if ([string]::IsNullOrWhiteSpace($t) -or $t.StartsWith('#')) { continue }
        $verCol = ($t -split '\|')[0].Trim().TrimStart('v', 'V')
        if ($verCol -ne $Version.TrimStart('v', 'V')) {
            $existing.Add($t)
        }
    }
}
$existing.Add("$Version | $sha256 | AliveWall-Android.apk | $DownloadUrl | $Notes")
[System.IO.File]::WriteAllLines($manifest, @($header) + @($existing), [System.Text.UTF8Encoding]::new($false))
Copy-Item $manifest (Join-Path $releaseDir 'releases-android.txt') -Force

Write-Host ""
Write-Host "=== ANDROID RELEASE READY ===" -ForegroundColor Green
Write-Host "  APK:      $finalApk ($mb MB)"
Write-Host "  SHA-256:  $sha256"
Write-Host "  Manifest: $manifest"
