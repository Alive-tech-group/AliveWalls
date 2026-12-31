using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AliveWall.Core.Services;

/// <summary>
/// Intelligent semantic / numeric version parser that understands tags such as
/// "1.0.0", "v1.2.10", "1.2", "2.0.0-beta.2", "2026.12.29", or "AliveWall-v1.3.4.exe".
/// </summary>
public sealed partial class SmartVersion : IComparable<SmartVersion>, IEquatable<SmartVersion>
{
    public string Raw { get; }
    public int[] Numbers { get; }
    public string PreReleaseLabel { get; }
    public int PreReleaseNumber { get; }
    public bool IsPreRelease => !string.IsNullOrEmpty(PreReleaseLabel);

    private SmartVersion(string raw, int[] numbers, string preLabel, int preNumber)
    {
        Raw = raw;
        Numbers = numbers;
        PreReleaseLabel = preLabel;
        PreReleaseNumber = preNumber;
    }

    public static bool TryParse(string? input, out SmartVersion version)
    {
        version = new SmartVersion("0.0.0", [0, 0, 0], "", 0);
        if (string.IsNullOrWhiteSpace(input)) return false;

        var m = VersionExtractRegex().Match(input.Trim());
        if (!m.Success) return false;

        var numStr = m.Groups["nums"].Value;
        var numParts = numStr.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (numParts.Length == 0) return false;

        var nums = new int[numParts.Length];
        for (int i = 0; i < numParts.Length; i++)
        {
            if (!int.TryParse(numParts[i], out nums[i]) || nums[i] < 0)
                return false;
        }

        string preLabel = m.Groups["pre"].Success ? m.Groups["pre"].Value.ToLowerInvariant() : "";
        int preNum = m.Groups["prenum"].Success && int.TryParse(m.Groups["prenum"].Value, out var pn) ? pn : 0;

        string canonical = string.Join('.', nums) +
            (string.IsNullOrEmpty(preLabel) ? "" : $"-{preLabel}" + (preNum > 0 ? $".{preNum}" : ""));

        version = new SmartVersion(canonical, nums, preLabel, preNum);
        return true;
    }

    public static SmartVersion ParseOrZero(string? input) =>
        TryParse(input, out var v) ? v : new SmartVersion("0.0.0", [0, 0, 0], "", 0);

    public int CompareTo(SmartVersion? other)
    {
        if (other is null) return 1;

        int maxLen = Math.Max(Numbers.Length, other.Numbers.Length);
        for (int i = 0; i < maxLen; i++)
        {
            int a = i < Numbers.Length ? Numbers[i] : 0;
            int b = i < other.Numbers.Length ? other.Numbers[i] : 0;
            if (a != b) return a.CompareTo(b);
        }

        // Stable release is always newer than a pre-release with the same numeric version
        if (!IsPreRelease && other.IsPreRelease) return 1;
        if (IsPreRelease && !other.IsPreRelease) return -1;
        if (!IsPreRelease && !other.IsPreRelease) return 0;

        int rankA = GetPreReleaseRank(PreReleaseLabel);
        int rankB = GetPreReleaseRank(other.PreReleaseLabel);
        if (rankA != rankB) return rankA.CompareTo(rankB);

        int labelCmp = string.Compare(PreReleaseLabel, other.PreReleaseLabel, StringComparison.OrdinalIgnoreCase);
        if (labelCmp != 0) return labelCmp;

        return PreReleaseNumber.CompareTo(other.PreReleaseNumber);
    }

    private static int GetPreReleaseRank(string label) => label switch
    {
        "dev" or "nightly" or "canary" => 1,
        "alpha" or "a" => 2,
        "beta" or "b" => 3,
        "preview" or "pre" => 4,
        "rc" => 5,
        _ => 3
    };

    public bool Equals(SmartVersion? other) => other is not null && CompareTo(other) == 0;
    public override bool Equals(object? obj) => obj is SmartVersion sv && Equals(sv);
    public override int GetHashCode()
    {
        int len = Numbers.Length;
        while (len > 1 && Numbers[len - 1] == 0) len--;
        var hc = new HashCode();
        for (int i = 0; i < len; i++) hc.Add(Numbers[i]);
        hc.Add(PreReleaseLabel, StringComparer.OrdinalIgnoreCase);
        hc.Add(PreReleaseNumber);
        return hc.ToHashCode();
    }

    public override string ToString() => Raw;

    [GeneratedRegex(@"(?:^|[^0-9])v?(?<nums>\d+(?:\.\d+){1,3})(?:[-_.]?(?<pre>alpha|beta|rc|preview|pre|dev|nightly|canary|a|b)\.?(?<prenum>\d+)?)?", RegexOptions.IgnoreCase)]
    private static partial Regex VersionExtractRegex();
}

public sealed record ReleaseManifestEntry(
    SmartVersion Version,
    string RawVersion,
    string Sha256,
    string FileName,
    string? DownloadUrl,
    string Notes);

public enum BuildIntegrityStatus
{
    NotChecked = 0,
    Verified = 1,
    Mismatch = 2,
    Unpublished = 3,
    Offline = 4
}

public sealed record UpdateCheckResult(
    SmartVersion CurrentVersion,
    string LocalSha256,
    BuildIntegrityStatus IntegrityStatus,
    string IntegrityMessage,
    ReleaseManifestEntry? LatestRelease,
    string? ExpectedCurrentSha256,
    bool IsUpdateAvailable,
    string? ResolvedDownloadUrl,
    string? GitHubAssetDigestSha256,
    string? ManifestSource,
    string? ErrorMessage);

public sealed record UpdateDownloadResult(
    bool Success,
    bool VerificationFailed,
    string? StagedFilePath,
    string? ActualSha256,
    string? ExpectedSha256,
    string Message);

/// <summary>
/// Strict GitHub release verifier and updater for AliveWall.
/// Fetches releases.txt from Alive-tech-group/AliveWalls (main branch / Stable release),
/// verifies the running executable's SHA-256 strictly against GitHub, detects newer versions
/// intelligently with SmartVersion, and refuses to install any update whose SHA-256 does not match.
/// </summary>
public sealed partial class UpdateService
{
    public const string DeveloperName = "Mas_7er";
    public const string DeveloperTelegramUrl = "https://t.me/mas_7er";
    public const string RepositoryUrl = "https://github.com/Alive-tech-group/AliveWalls";
    public const string StableReleasePageUrl = "https://github.com/Alive-tech-group/AliveWalls/releases/tag/Stable";
    public const string StableReleaseApiUrl = "https://api.github.com/repos/Alive-tech-group/AliveWalls/releases/tags/Stable";
    public const string ReleasesManifestRawUrl = "https://raw.githubusercontent.com/Alive-tech-group/AliveWalls/main/releases.txt";
    public const string ReleasesManifestAssetUrl = "https://github.com/Alive-tech-group/AliveWalls/releases/download/Stable/releases.txt";
    public const string DefaultStableExeUrl = "https://github.com/Alive-tech-group/AliveWalls/releases/download/Stable/AliveWall-Setup.exe";

    private static readonly HttpClient Http = CreateClient();

    private readonly SettingsService _settings;

    public UpdateCheckResult? LastCheckResult { get; private set; }
    public event Action<UpdateCheckResult>? CheckCompleted;

    public UpdateService(SettingsService settings)
    {
        _settings = settings;
    }

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("AliveWall/1.0 (+https://github.com/Alive-tech-group/AliveWalls)");
        c.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
        return c;
    }

    public static SmartVersion GetCurrentAppVersion()
    {
        var asm = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        var infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVer))
        {
            var clean = infoVer.Split('+')[0];
            if (SmartVersion.TryParse(clean, out var parsed))
                return parsed;
        }

        var v = asm.GetName().Version;
        if (v is not null)
            return SmartVersion.ParseOrZero($"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}");

        return SmartVersion.ParseOrZero("1.0.0");
    }

    public static string ComputeFileSha256(string filePath)
    {
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536);
        using var sha = SHA256.Create();
        var hash = sha.ComputeHash(fs);
        return Convert.ToHexString(hash).ToUpperInvariant();
    }

    public static IReadOnlyList<ReleaseManifestEntry> ParseReleasesManifest(string content)
    {
        var entries = new List<ReleaseManifestEntry>();
        if (string.IsNullOrWhiteSpace(content))
            return entries;

        using var reader = new StringReader(content);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) ||
                trimmed.StartsWith('#') ||
                trimmed.StartsWith("//", StringComparison.Ordinal))
                continue;

            string rawVer;
            string rawHash;
            string fileName = "AliveWall.exe";
            string? url = null;
            string notes = "";

            if (trimmed.Contains('|'))
            {
                var parts = trimmed.Split('|').Select(p => p.Trim()).ToArray();
                if (parts.Length < 2) continue;
                rawVer = parts[0];
                rawHash = NormalizeSha256(parts[1]);
                if (parts.Length >= 3 && !string.IsNullOrWhiteSpace(parts[2])) fileName = parts[2];
                if (parts.Length >= 4 && Uri.TryCreate(parts[3], UriKind.Absolute, out _)) url = parts[3];
                if (parts.Length >= 5) notes = parts[4];
            }
            else
            {
                // Fallback support for "1.0.0=SHA256" or "1.0.0 SHA256 [filename]"
                var parts = trimmed.Split(['=', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) continue;
                rawVer = parts[0].Trim();
                rawHash = NormalizeSha256(parts[1].Trim());
                if (parts.Length >= 3 && !string.IsNullOrWhiteSpace(parts[2])) fileName = parts[2].Trim();
            }

            if (!IsValidSha256(rawHash)) continue;
            if (!SmartVersion.TryParse(rawVer, out var parsedVer)) continue;

            entries.Add(new ReleaseManifestEntry(parsedVer, parsedVer.Raw, rawHash, fileName, url, notes));
        }

        // Deduplicate by (Version, FileName) so releases.txt can list BOTH AliveWall-Setup.exe and AliveWall.exe per version
        return entries
            .GroupBy(e => (e.Version, File: e.FileName.ToLowerInvariant()))
            .Select(g => g.Last())
            .OrderByDescending(e => e.Version)
            .ThenByDescending(e => IsInstallerFileName(e.FileName))
            .ToList();
    }

    public static bool IsInstallerFileName(string? fileName) =>
        !string.IsNullOrWhiteSpace(fileName) &&
        (fileName.Contains("setup", StringComparison.OrdinalIgnoreCase) ||
         fileName.Contains("installer", StringComparison.OrdinalIgnoreCase));

    public static bool IsDeltaPackageFileName(string? fileName) =>
        !string.IsNullOrWhiteSpace(fileName) &&
        fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
        (fileName.Contains("update", StringComparison.OrdinalIgnoreCase) ||
         fileName.Contains("delta", StringComparison.OrdinalIgnoreCase) ||
         fileName.Contains("patch", StringComparison.OrdinalIgnoreCase));

    private static readonly string[] RequiredDeltaRuntimeFiles =
    [
        "coreclr.dll",
        "hostfxr.dll",
        "wpfgfx_cor3.dll",
        "WebView2Loader.dll",
        "Wpf.Ui.dll",
        "NAudio.Core.dll",
        "AliveWall.dll"
    ];

    public static SmartVersion? ExtractMinBaseVersion(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes)) return null;
        var m = MinBaseTagRegex().Match(notes);
        if (m.Success && SmartVersion.TryParse(m.Groups["ver"].Value, out var parsed))
            return parsed;
        return null;
    }

    public static bool CanApplyDeltaUpdate(
        string? currentExePath,
        SmartVersion? currentVersion = null,
        ReleaseManifestEntry? deltaEntry = null)
    {
        if (string.IsNullOrWhiteSpace(currentExePath) || !File.Exists(currentExePath))
            return false;
        var dir = Path.GetDirectoryName(currentExePath);
        if (string.IsNullOrWhiteSpace(dir)) return false;

        // 1. Every core runtime & third-party base DLL must already exist intact on disk
        foreach (var reqFile in RequiredDeltaRuntimeFiles)
        {
            if (!File.Exists(Path.Combine(dir, reqFile)))
                return false;
        }

        // 2. Enforce [minBase=X.Y.Z] so jumping from an incompatible older baseline
        //    (e.g. v1.0.2 -> v1.0.10 or across a major runtime bump) automatically falls back to full Web Setup!
        if (deltaEntry is not null && currentVersion is not null)
        {
            var minBase = ExtractMinBaseVersion(deltaEntry.Notes);
            if (minBase is not null && currentVersion.CompareTo(minBase) < 0)
                return false;
        }

        return true;
    }

    public static string NormalizeSha256(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "";
        var s = input.Trim();
        if (s.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            s = s["sha256:".Length..].Trim();
        return s.ToUpperInvariant();
    }

    public static bool IsValidSha256(string? hex) =>
        !string.IsNullOrWhiteSpace(hex) && Sha256HexRegex().IsMatch(hex.Trim());

    public async Task<UpdateCheckResult> CheckForUpdatesAndVerifyAsync(
        string? currentExePath = null,
        string? currentVersionOverride = null,
        CancellationToken ct = default)
    {
        var currentVersion = string.IsNullOrWhiteSpace(currentVersionOverride)
            ? GetCurrentAppVersion()
            : SmartVersion.ParseOrZero(currentVersionOverride);

        string exePath = currentExePath ?? Environment.ProcessPath ?? "";
        string localSha = !string.IsNullOrEmpty(exePath) && File.Exists(exePath)
            ? await Task.Run(() => ComputeFileSha256(exePath), ct)
            : "";

        string? manifestText = null;
        string? manifestSource = null;
        bool sawNotFound = false;
        string? networkError = null;

        // 1. Fetch releases.txt from Stable release asset FIRST (always atomically in sync with uploaded binaries,
        //    zero 5-minute Fastly raw.githubusercontent.com CDN lag!), with raw main branch as fallback.
        foreach (var candidateUrl in new[] { ReleasesManifestAssetUrl, ReleasesManifestRawUrl })
        {
            try
            {
                var bustUrl = candidateUrl + "?t=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                using var resp = await Http.GetAsync(bustUrl, ct);
                if (resp.IsSuccessStatusCode)
                {
                    manifestText = await resp.Content.ReadAsStringAsync(ct);
                    manifestSource = candidateUrl;
                    break;
                }
                if ((int)resp.StatusCode == 404)
                    sawNotFound = true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                networkError = ex.Message;
            }
        }

        // 2. Optionally inspect GitHub Stable release metadata for asset URL & native digest
        var (apiAssetUrl, apiAssetDigest) = await TryFetchStableReleaseAssetInfoAsync(ct);

        UpdateCheckResult result;

        if (string.IsNullOrWhiteSpace(manifestText))
        {
            bool unpublished = sawNotFound && networkError is null;
            result = new UpdateCheckResult(
                CurrentVersion: currentVersion,
                LocalSha256: localSha,
                IntegrityStatus: unpublished ? BuildIntegrityStatus.Unpublished : BuildIntegrityStatus.Offline,
                IntegrityMessage: unpublished
                    ? "releases.txt is not published on GitHub yet. Upload releases.txt to Alive-tech-group/AliveWalls to activate strict online verification."
                    : $"Unable to reach GitHub right now ({networkError ?? "network unavailable"}).",
                LatestRelease: null,
                ExpectedCurrentSha256: null,
                IsUpdateAvailable: false,
                ResolvedDownloadUrl: apiAssetUrl ?? DefaultStableExeUrl,
                GitHubAssetDigestSha256: apiAssetDigest,
                ManifestSource: null,
                ErrorMessage: unpublished ? null : networkError);

            LastCheckResult = result;
            CheckCompleted?.Invoke(result);
            return result;
        }

        var entries = ParseReleasesManifest(manifestText);
        if (entries.Count == 0)
        {
            result = new UpdateCheckResult(
                CurrentVersion: currentVersion,
                LocalSha256: localSha,
                IntegrityStatus: BuildIntegrityStatus.Mismatch,
                IntegrityMessage: "WARNING: GitHub releases.txt exists but contains no valid SHA-256 release entries.",
                LatestRelease: null,
                ExpectedCurrentSha256: null,
                IsUpdateAvailable: false,
                ResolvedDownloadUrl: apiAssetUrl ?? DefaultStableExeUrl,
                GitHubAssetDigestSha256: apiAssetDigest,
                ManifestSource: manifestSource,
                ErrorMessage: "Invalid releases.txt format on GitHub.");

            LastCheckResult = result;
            CheckCompleted?.Invoke(result);
            return result;
        }

        // Pick preferred downloadable entry:
        // Prefer cumulative Smart Delta patch (AliveWall-Update.zip, ~0.5 MB) ONLY when the installed base runtime
        // is intact AND currentVersion >= [minBase=...]; otherwise automatically fall back to the tiny Web Installer
        // (AliveWall-Setup.exe -> full SHA-256-verified AliveWall-App.zip) so version jumps NEVER miss any files!
        var highestVer = entries[0].Version;
        var highestEntries = entries.Where(e => e.Version.Equals(highestVer)).ToList();
        var deltaCandidate = highestEntries.FirstOrDefault(e => IsDeltaPackageFileName(e.FileName));
        bool deltaEligible = deltaCandidate is not null &&
                             CanApplyDeltaUpdate(exePath, currentVersion, deltaCandidate);
        var latest = (deltaEligible ? deltaCandidate : null)
            ?? highestEntries.OrderByDescending(e => IsInstallerFileName(e.FileName)).First();

        var currentEntries = entries.Where(e => e.Version.Equals(currentVersion)).ToList();
        var currentFileName = string.IsNullOrWhiteSpace(exePath) ? "" : Path.GetFileName(exePath);
        var currentPrimaryEntry = currentEntries.FirstOrDefault(e =>
            string.Equals(e.FileName, currentFileName, StringComparison.OrdinalIgnoreCase))
            ?? currentEntries.FirstOrDefault(e => !IsInstallerFileName(e.FileName))
            ?? currentEntries.FirstOrDefault();

        BuildIntegrityStatus integrityStatus;
        string integrityMessage;
        string? expectedCurrentSha = currentPrimaryEntry?.Sha256;

        if (string.IsNullOrEmpty(localSha))
        {
            integrityStatus = BuildIntegrityStatus.Mismatch;
            integrityMessage = "WARNING: Could not read local executable to compute SHA-256 checksum.";
        }
        else if (currentEntries.Count > 0)
        {
            if (currentEntries.Any(e => string.Equals(localSha, e.Sha256, StringComparison.OrdinalIgnoreCase)))
            {
                integrityStatus = BuildIntegrityStatus.Verified;
                integrityMessage = $"Verified official AliveWall v{currentVersion} build (SHA-256 matched GitHub releases.txt).";
            }
            else
            {
                integrityStatus = BuildIntegrityStatus.Mismatch;
                integrityMessage = $"SECURITY WARNING: This executable's SHA-256 does NOT match the official GitHub hash for v{currentVersion}! It may be modified, corrupted, or an unofficial build.";
            }
        }
        else if (entries.Any(e => string.Equals(e.Sha256, localSha, StringComparison.OrdinalIgnoreCase)))
        {
            integrityStatus = BuildIntegrityStatus.Verified;
            integrityMessage = "Verified official AliveWall build (SHA-256 matched GitHub releases.txt).";
        }
        else
        {
            integrityStatus = BuildIntegrityStatus.Mismatch;
            integrityMessage = $"SECURITY WARNING: Local v{currentVersion} SHA-256 does NOT exist in GitHub's official releases.txt! Only trust verified downloads from Alive-tech-group/AliveWalls.";
        }

        bool isUpdateAvailable = latest.Version.CompareTo(currentVersion) > 0;
        string resolvedUrl = !string.IsNullOrWhiteSpace(latest.DownloadUrl)
            ? latest.DownloadUrl
            : (!string.IsNullOrWhiteSpace(apiAssetUrl) ? apiAssetUrl : DefaultStableExeUrl);

        result = new UpdateCheckResult(
            CurrentVersion: currentVersion,
            LocalSha256: localSha,
            IntegrityStatus: integrityStatus,
            IntegrityMessage: integrityMessage,
            LatestRelease: latest,
            ExpectedCurrentSha256: expectedCurrentSha,
            IsUpdateAvailable: isUpdateAvailable,
            ResolvedDownloadUrl: resolvedUrl,
            GitHubAssetDigestSha256: apiAssetDigest,
            ManifestSource: manifestSource,
            ErrorMessage: null);

        LastCheckResult = result;
        CheckCompleted?.Invoke(result);
        return result;
    }

    private static async Task<(string? ExeUrl, string? DigestSha256)> TryFetchStableReleaseAssetInfoAsync(CancellationToken ct)
    {
        try
        {
            var bustUrl = StableReleaseApiUrl + "?t=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            using var resp = await Http.GetAsync(bustUrl, ct);
            if (!resp.IsSuccessStatusCode) return (null, null);

            var json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
                return (null, null);

            string? fallbackUrl = null;
            string? fallbackDigest = null;

            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var nProp) ? nProp.GetString() ?? "" : "";
                if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    continue;

                var dlUrl = asset.TryGetProperty("browser_download_url", out var uProp) ? uProp.GetString() : null;
                string? digest = null;
                if (asset.TryGetProperty("digest", out var dProp) && dProp.ValueKind == JsonValueKind.String)
                {
                    var norm = NormalizeSha256(dProp.GetString());
                    if (IsValidSha256(norm)) digest = norm;
                }

                if (IsInstallerFileName(name))
                    return (dlUrl, digest);

                fallbackUrl ??= dlUrl;
                fallbackDigest ??= digest;
            }

            if (fallbackUrl is not null)
                return (fallbackUrl, fallbackDigest);
        }
        catch
        {
            // Non-fatal; releases.txt remains the strict source of truth
        }
        return (null, null);
    }

    public static string FormatDownloadProgress(long receivedBytes, long totalBytes, double percent)
    {
        if (totalBytes > 0 && totalBytes < 1048576)
        {
            double recKb = receivedBytes / 1024.0;
            double totKb = totalBytes / 1024.0;
            return string.Format(
                CultureInfo.InvariantCulture,
                "Downloading... {0:0} / {1:0} KB ({2:0}%)",
                recKb,
                totKb,
                percent);
        }

        double recMb = receivedBytes / 1048576.0;
        if (totalBytes > 0)
        {
            double totMb = totalBytes / 1048576.0;
            return string.Format(
                CultureInfo.InvariantCulture,
                "Downloading... {0:0.0} / {1:0.0} MB ({2:0}%)",
                recMb,
                totMb,
                percent);
        }

        return string.Format(
            CultureInfo.InvariantCulture,
            "Downloading... {0:0.0} MB",
            recMb);
    }

    public async Task<UpdateDownloadResult> DownloadVerifyAndStageUpdateAsync(
        UpdateCheckResult check,
        IProgress<(double Percent, string Status)>? progress = null,
        CancellationToken ct = default)
    {
        if (check.LatestRelease is null || !IsValidSha256(check.LatestRelease.Sha256))
        {
            return new UpdateDownloadResult(
                false,
                true,
                null,
                null,
                null,
                "SECURITY BLOCKED: No valid GitHub SHA-256 checksum was found in releases.txt for this update.");
        }

        string baseDownloadUrl = !string.IsNullOrWhiteSpace(check.ResolvedDownloadUrl)
            ? check.ResolvedDownloadUrl
            : DefaultStableExeUrl;
        string downloadUrl = baseDownloadUrl.Contains('?')
            ? $"{baseDownloadUrl}&t={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}"
            : $"{baseDownloadUrl}?t={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";

        string updatesDir = Path.Combine(_settings.AppDataDirectory, "Updates");
        Directory.CreateDirectory(updatesDir);
        string outName = IsDeltaPackageFileName(check.LatestRelease.FileName)
            ? $"AliveWall-Update-v{check.LatestRelease.RawVersion}.zip"
            : (IsInstallerFileName(check.LatestRelease.FileName)
                ? $"AliveWall-Setup-v{check.LatestRelease.RawVersion}.exe"
                : $"AliveWall-v{check.LatestRelease.RawVersion}.exe");
        string stagedPath = Path.Combine(updatesDir, outName);
        string tmpPath = stagedPath + ".download";

        try
        {
            progress?.Report((0, $"Downloading AliveWall v{check.LatestRelease.RawVersion}..."));

            using var dlClient = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            dlClient.DefaultRequestHeaders.UserAgent.ParseAdd("AliveWall/1.0 (+https://github.com/Alive-tech-group/AliveWalls)");
            dlClient.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };

            using var resp = await dlClient.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return new UpdateDownloadResult(
                    false,
                    false,
                    null,
                    null,
                    check.LatestRelease.Sha256,
                    $"Download failed (HTTP {(int)resp.StatusCode}) from {baseDownloadUrl}.");
            }

            long totalBytes = resp.Content.Headers.ContentLength ?? -1;
            await using (var src = await resp.Content.ReadAsStreamAsync(ct))
            await using (var dst = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true))
            {
                byte[] buffer = new byte[65536];
                long received = 0;
                int read;
                while ((read = await src.ReadAsync(buffer, ct)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, read), ct);
                    received += read;
                    if (totalBytes > 0)
                    {
                        double pct = Math.Clamp(received * 100.0 / totalBytes, 0, 100);
                        progress?.Report((pct, FormatDownloadProgress(received, totalBytes, pct)));
                    }
                    else
                    {
                        progress?.Report((50, FormatDownloadProgress(received, -1, 50)));
                    }
                }
            }

            progress?.Report((100, "Verifying SHA-256 checksum against GitHub releases.txt..."));
            string actualSha = await Task.Run(() => ComputeFileSha256(tmpPath), ct);
            string expectedSha = check.LatestRelease.Sha256;

            // Strict verification against the authoritative releases.txt SHA-256 on GitHub
            // (never fail a valid releases.txt match due to a stale pre-upload GitHub API digest cache)
            bool matchesManifest = string.Equals(actualSha, expectedSha, StringComparison.OrdinalIgnoreCase);

            if (!matchesManifest)
            {
                try { File.Delete(tmpPath); } catch { }
                return new UpdateDownloadResult(
                    Success: false,
                    VerificationFailed: true,
                    StagedFilePath: null,
                    ActualSha256: actualSha,
                    ExpectedSha256: expectedSha,
                    Message: $"SECURITY WARNING: SHA-256 verification FAILED! Installation was blocked and the file was deleted.\nExpected: {expectedSha}\nActual:   {actualSha}");
            }

            File.Move(tmpPath, stagedPath, overwrite: true);
            return new UpdateDownloadResult(
                Success: true,
                VerificationFailed: false,
                StagedFilePath: stagedPath,
                ActualSha256: actualSha,
                ExpectedSha256: expectedSha,
                Message: $"SHA-256 verified! AliveWall v{check.LatestRelease.RawVersion} is ready to install.");
        }
        catch (Exception ex)
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            return new UpdateDownloadResult(
                false,
                false,
                null,
                null,
                check.LatestRelease.Sha256,
                $"Update download failed: {ex.Message}");
        }
    }

    public static bool LaunchSelfReplaceUpdater(string stagedPackagePath, string? newVersion = null)
    {
        var currentExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(currentExe) || !File.Exists(stagedPackagePath))
            return false;

        var installDir = Path.GetDirectoryName(currentExe) ?? "";

        // 1. Smart Delta Update (.zip containing only changed/new files)
        if (IsDeltaPackageFileName(Path.GetFileName(stagedPackagePath)))
        {
            string psPath = Path.Combine(Path.GetTempPath(), $"AliveWall-DeltaUpdate-{Guid.NewGuid():N}.ps1");
            string safeVer = (newVersion ?? "").Replace("'", "");
            string safeZip = stagedPackagePath.Replace("'", "''");
            string safeDir = installDir.Replace("'", "''");
            string safeExe = currentExe.Replace("'", "''");
            string safePs = psPath.Replace("'", "''");

            string psScript = $$"""
                $ErrorActionPreference = 'SilentlyContinue'
                Add-Type -AssemblyName System.IO.Compression.FileSystem
                $targetPid = {{Environment.ProcessId}}
                for ($i = 0; $i -lt 45; $i++) {
                    if (-not (Get-Process -Id $targetPid -ErrorAction SilentlyContinue)) { break }
                    Start-Sleep -Milliseconds 400
                }
                Start-Sleep -Milliseconds 350

                $zipPath = '{{safeZip}}'
                $installDir = '{{safeDir}}'
                $removed = @()

                try {
                    $archive = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
                    try {
                        foreach ($entry in $archive.Entries) {
                            if ([string]::IsNullOrEmpty($entry.Name)) { continue }
                            if ($entry.FullName -eq 'delta-manifest.json') {
                                $sr = New-Object System.IO.StreamReader($entry.Open())
                                try {
                                    $m = $sr.ReadToEnd() | ConvertFrom-Json
                                    if ($m.removedFiles) { $removed = @($m.removedFiles) }
                                } finally { $sr.Dispose() }
                                continue
                            }

                            $rel = $entry.FullName.Replace('/', '\')
                            if ($rel.Contains('..')) { continue }
                            $dest = Join-Path $installDir $rel
                            $destParent = Split-Path -Parent $dest
                            if (-not (Test-Path $destParent)) { New-Item -ItemType Directory -Path $destParent -Force | Out-Null }

                            for ($retry = 0; $retry -lt 8; $retry++) {
                                try {
                                    [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $dest, $true)
                                    break
                                } catch {
                                    Start-Sleep -Milliseconds 300
                                }
                            }
                        }
                    } finally {
                        $archive.Dispose()
                    }

                    foreach ($rem in $removed) {
                        if (-not [string]::IsNullOrWhiteSpace($rem) -and -not $rem.Contains('..')) {
                            $remPath = Join-Path $installDir ($rem.Replace('/', '\'))
                            if (Test-Path $remPath) { Remove-Item $remPath -Force -ErrorAction SilentlyContinue }
                        }
                    }

                    # Clean up empty folders left behind after removing retired assets
                    $builtInsDir = Join-Path $installDir 'Assets\BuiltInWallpapers'
                    if (Test-Path $builtInsDir) {
                        Get-ChildItem $builtInsDir -Directory -Recurse | Sort-Object FullName -Descending | ForEach-Object {
                            if ((Get-ChildItem $_.FullName -Force -ErrorAction SilentlyContinue | Measure-Object).Count -eq 0) {
                                Remove-Item $_.FullName -Force -ErrorAction SilentlyContinue
                            }
                        }
                    }

                    if ('{{safeVer}}' -ne '') {
                        $regKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\AliveWall'
                        if (Test-Path $regKey) {
                            Set-ItemProperty -Path $regKey -Name 'DisplayVersion' -Value '{{safeVer}}' -ErrorAction SilentlyContinue
                        }
                    }
                } finally {
                    Remove-Item $zipPath -Force -ErrorAction SilentlyContinue
                    Start-Process -FilePath '{{safeExe}}'
                    Remove-Item '{{safePs}}' -Force -ErrorAction SilentlyContinue
                }
                """;

            File.WriteAllText(psPath, psScript, new UTF8Encoding(false));
            Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{psPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
            return true;
        }

        // 2. Full Fluent Installer update (AliveWall-Setup.exe)
        if (IsInstallerFileName(Path.GetFileName(stagedPackagePath)))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = stagedPackagePath,
                Arguments = $"--silent-update --wait-pid {Environment.ProcessId} --install-dir \"{installDir}\"",
                UseShellExecute = true
            });
            return true;
        }

        int pid = Environment.ProcessId;
        string scriptPath = Path.Combine(Path.GetTempPath(), $"AliveWall-Updater-{Guid.NewGuid():N}.cmd");
        string backupExe = currentExe + ".bak";

        string script = $"""
            @echo off
            setlocal
            set "PID={pid}"
            set "SRC={stagedPackagePath}"
            set "DST={currentExe}"
            set "BAK={backupExe}"

            for /L %%i in (1,1,40) do (
                tasklist /FI "PID eq %PID%" 2>NUL | find "%PID%" >NUL
                if errorlevel 1 goto replace
                timeout /t 1 /nobreak >NUL
            )

            :replace
            if exist "%BAK%" del /f /q "%BAK%" >NUL 2>&1
            move /y "%DST%" "%BAK%" >NUL 2>&1
            copy /y "%SRC%" "%DST%" >NUL 2>&1
            if errorlevel 1 (
                if exist "%BAK%" move /y "%BAK%" "%DST%" >NUL 2>&1
                goto cleanup
            )
            del /f /q "%SRC%" >NUL 2>&1
            del /f /q "%BAK%" >NUL 2>&1
            start "" "%DST%"

            :cleanup
            del /f /q "%~f0" >NUL 2>&1
            """;

        File.WriteAllText(scriptPath, script, Encoding.ASCII);

        Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c \"\"{scriptPath}\"\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        });

        return true;
    }

    [GeneratedRegex("^[0-9A-Fa-f]{64}$")]
    private static partial Regex Sha256HexRegex();

    [GeneratedRegex(@"\[minBase=(?<ver>[0-9A-Za-z._-]+)\]", RegexOptions.IgnoreCase)]
    private static partial Regex MinBaseTagRegex();
}