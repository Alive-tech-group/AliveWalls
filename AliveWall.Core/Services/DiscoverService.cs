using System.Drawing;
using System.Drawing.Imaging;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AliveWall.Core.Models;

namespace AliveWall.Core.Services;

public sealed class DiscoverWallpaperEntry
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Author { get; set; } = "Alive Tech Group";
    public string? AuthorUid { get; set; }
    public string? AuthorPhotoUrl { get; set; }
    public string? AuthorSocialLabel { get; set; }
    public string? AuthorSocialUrl { get; set; }
    public bool IsVerifiedCreator { get; set; }
    public string Description { get; set; } = "";
    public string Category { get; set; } = WallpaperCategories.AbstractFluid;
    public string TypeLabel { get; set; } = "WEB";
    public string? PreviewUrl { get; set; }
    public string DownloadUrl { get; set; } = "";
    public string? SizeLabel { get; set; }
    public long SizeBytes { get; set; }
    public string[] Tags { get; set; } = [];
    public bool IsCommunity { get; set; }
    public string? SourcePageUrl { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed record DiscoverCatalogResult(
    IReadOnlyList<DiscoverWallpaperEntry> Items,
    bool HasPublishedFeed,
    string StatusMessage,
    DateTime FetchedAtUtc);

public sealed class DiscoverUploadRequest
{
    public string Title { get; set; } = "";
    public string Author { get; set; } = "Anonymous";
    public string Category { get; set; } = WallpaperCategories.AbstractFluid;
    public string TypeLabel { get; set; } = "WEB";
    public string Description { get; set; } = "";
    public string? LocalWallpaperFilePath { get; set; }
    public string? LocalPreviewImagePath { get; set; }
    public string? DirectDownloadUrl { get; set; }
    public string? DirectPreviewUrl { get; set; }
    public string? MpvExecutablePath { get; set; }
    public bool PublishAnonymously { get; set; }
}

public sealed record DiscoverUploadProgress(double Percent, string Status);

/// <summary>
/// Powers AliveWall Discover:
/// 1. Live Firebase Cloud Firestore community catalog (alivewall-discover) with zero-account Anonymous Auth
/// 2. Direct in-app anonymous wallpaper upload (no login/account needed) with strict anti-executable checks
/// 3. Official curated packs from GitHub discover/wallpapers.json + optional GitHub issue fallback
/// </summary>
public sealed partial class DiscoverService
{
    public const string RepositoryUrl = "https://github.com/Alive-tech-group/AliveWalls";
    public const string CatalogUrl = "https://raw.githubusercontent.com/Alive-tech-group/AliveWalls/main/discover/wallpapers.json";
    public const string CommunityIssuesApiUrl = "https://api.github.com/repos/Alive-tech-group/AliveWalls/issues?labels=discover&state=open&per_page=50&sort=updated";
    public const string SubmitIssueBaseUrl = "https://github.com/Alive-tech-group/AliveWalls/issues/new";

    // Public Firebase Web client config for alivewall-discover (access controlled server-side by firestore.rules)
    public const string FirebaseProjectId = "alivewall-discover";
    public const string FirebaseWebApiKey = "AIzaSyAQSFrDz1RkrBRpv4tZLlGP_3Ew0Jg8Sg4";
    public const string FirestoreCollection = "discover_wallpapers";

    // Zero-account permanent HTTPS file host (200 MB limit per file)
    public const string AnonymousFileUploadEndpoint = "https://catbox.moe/user/api.php";

    public const long MaxUploadBytes = 200L * 1024 * 1024;
    public const long MaxPreviewBytes = 15L * 1024 * 1024;

    private static string FirebaseAnonymousSignUpUrl =>
        $"https://identitytoolkit.googleapis.com/v1/accounts:signUp?key={FirebaseWebApiKey}";

    private static string FirebaseTokenRefreshUrl =>
        $"https://securetoken.googleapis.com/v1/token?key={FirebaseWebApiKey}";

    private static string FirestoreRunQueryUrl =>
        $"https://firestore.googleapis.com/v1/projects/{FirebaseProjectId}/databases/(default)/documents:runQuery";

    private static string FirestoreCommitUrl =>
        $"https://firestore.googleapis.com/v1/projects/{FirebaseProjectId}/databases/(default)/documents:commit";

    private static readonly HashSet<string> AllowedPackageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".mp4", ".mkv", ".webm", ".mov", ".m4v", ".avi",
        ".gif", ".webp", ".png", ".jpg", ".jpeg", ".bmp", ".html", ".htm"
    };

    private static readonly HashSet<string> BlockedDangerousExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".msix", ".bat", ".cmd", ".ps1", ".vbs", ".js",
        ".jse", ".wsf", ".scr", ".com", ".pif", ".lnk", ".dll", ".sys", ".reg", ".hta"
    };

    // Inside a .zip web wallpaper, .js is legitimate, while native executables/scripts remain strictly blocked
    private static readonly HashSet<string> BlockedZipInnerExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".msix", ".bat", ".cmd", ".ps1", ".vbs",
        ".jse", ".wsf", ".scr", ".com", ".pif", ".lnk", ".dll", ".sys", ".reg", ".hta"
    };

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp"
    };

    private static readonly HashSet<string> AllowedTypeLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        "WEB", "VIDEO", "GIF", "PHOTO", "3D"
    };

    private static readonly HttpClient Http = CreateClient(TimeSpan.FromSeconds(16));
    private static readonly HttpClient UploadHttp = CreateClient(TimeSpan.FromMinutes(10));
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly string _sessionPath;
    private readonly string _previewCacheDir;
    private readonly SemaphoreSlim _authLock = new(1, 1);
    private FirebaseSession? _cachedSession;
    private DiscoverCatalogResult? _lastResult;

    public DiscoverCatalogResult? LastResult => _lastResult;

    public DiscoverService(string? appDataDirectory = null)
    {
        var baseDir = string.IsNullOrWhiteSpace(appDataDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AliveWall")
            : appDataDirectory;
        _sessionPath = Path.Combine(baseDir, "firebase-session.json");
        _previewCacheDir = Path.Combine(baseDir, "DiscoverCache");
    }

    private static HttpClient CreateClient(TimeSpan timeout)
    {
        var c = new HttpClient { Timeout = timeout };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("AliveWall/1.0 (+https://github.com/Alive-tech-group/AliveWalls)");
        c.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
        return c;
    }

    private sealed class FirebaseSession
    {
        public string Uid { get; set; } = "";
        public string IdToken { get; set; } = "";
        public string RefreshToken { get; set; } = "";
        public DateTime ExpiresAtUtc { get; set; }
    }

    public static bool IsSafeDownloadUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrEmpty(uri.UserInfo)) return false;

        string ext = Path.GetExtension(uri.AbsolutePath);
        if (!string.IsNullOrEmpty(ext) && BlockedDangerousExtensions.Contains(ext))
            return false;

        if (!string.IsNullOrEmpty(ext) && AllowedPackageExtensions.Contains(ext))
            return true;

        bool isGitHubAttachment =
            uri.Host.EndsWith("github.com", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith("githubusercontent.com", StringComparison.OrdinalIgnoreCase);
        return isGitHubAttachment && string.IsNullOrEmpty(ext);
    }

    public static void ValidateUploadFile(string filePath, bool isPreviewImage = false)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            throw new FileNotFoundException("Selected file does not exist.", filePath);

        var fi = new FileInfo(filePath);
        if (fi.Length <= 0)
            throw new InvalidOperationException("Selected file is empty.");

        long maxBytes = isPreviewImage ? MaxPreviewBytes : MaxUploadBytes;
        if (fi.Length > maxBytes)
            throw new InvalidOperationException(
                $"File is too large ({FormatSize(fi.Length)}). Maximum allowed is {FormatSize(maxBytes)}.");

        string ext = Path.GetExtension(filePath);
        if (string.IsNullOrEmpty(ext) || BlockedDangerousExtensions.Contains(ext))
            throw new InvalidOperationException($"Blocked unsafe file type '{ext}'. Executables and scripts are not allowed.");

        if (isPreviewImage)
        {
            if (!ImageExtensions.Contains(ext))
                throw new InvalidOperationException("Preview must be a PNG, JPG, WebP, GIF, or BMP image.");
            return;
        }

        if (!AllowedPackageExtensions.Contains(ext))
            throw new InvalidOperationException(
                $"Unsupported file type '{ext}'. Allowed formats: .zip, .mp4, .webm, .mkv, .mov, .gif, .webp, .png, .jpg, .html.");

        if (ext.Equals(".zip", StringComparison.OrdinalIgnoreCase))
            ValidateZipArchiveSafety(filePath);
    }

    public static void ValidateZipArchiveSafety(string zipPath)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        if (archive.Entries.Count == 0)
            throw new InvalidOperationException("ZIP archive is empty.");

        foreach (var entry in archive.Entries)
        {
            var normalized = entry.FullName.Replace('\\', '/');
            if (normalized.Contains("../", StringComparison.Ordinal) || normalized.StartsWith("/", StringComparison.Ordinal))
                throw new InvalidOperationException($"Blocked unsafe path inside ZIP archive: {entry.FullName}");

            var innerExt = Path.GetExtension(entry.Name);
            if (!string.IsNullOrEmpty(innerExt) && BlockedZipInnerExtensions.Contains(innerExt))
                throw new InvalidOperationException(
                    $"Blocked executable file '{entry.Name}' inside ZIP package. Executables are not allowed on Discover.");
        }
    }

    public static string InferTypeLabelFromFile(string pathOrUrl)
    {
        string ext = Path.GetExtension(pathOrUrl.Split('?')[0]).ToLowerInvariant();
        return ext switch
        {
            ".mp4" or ".mkv" or ".webm" or ".mov" or ".m4v" or ".avi" => "VIDEO",
            ".gif" or ".webp" => "GIF",
            ".png" or ".jpg" or ".jpeg" or ".bmp" => "PHOTO",
            _ => "WEB"
        };
    }

    public static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "";
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F0} KB";
        return $"{bytes / (1024.0 * 1024.0):F1} MB";
    }

    /// <summary>
    /// Packs an existing Library wallpaper folder into a safe temporary .zip archive ready for direct upload,
    /// and returns the best local preview thumbnail path if available.
    /// </summary>
    public static (string ZipPath, string? PreviewPath) PackageLibraryWallpaperForUpload(WallpaperItem item)
    {
        if (string.IsNullOrWhiteSpace(item.FolderPath) || !Directory.Exists(item.FolderPath))
            throw new DirectoryNotFoundException("Wallpaper folder was not found on disk.");

        if (item.Type == WallpaperType.Application)
            throw new InvalidOperationException("Executable application wallpapers cannot be uploaded to Discover.");

        var tempDir = Path.Combine(Path.GetTempPath(), "AliveWall-Upload");
        Directory.CreateDirectory(tempDir);
        var slug = string.Concat((item.Title ?? "wallpaper").Where(c => char.IsLetterOrDigit(c) || c is '-' or '_'));
        if (string.IsNullOrWhiteSpace(slug)) slug = "wallpaper";
        if (slug.Length > 36) slug = slug[..36];

        var zipPath = Path.Combine(tempDir, $"{slug}-{Guid.NewGuid():N}.zip");
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            foreach (var file in Directory.EnumerateFiles(item.FolderPath, "*", SearchOption.AllDirectories))
            {
                var ext = Path.GetExtension(file);
                if (!string.IsNullOrEmpty(ext) && BlockedZipInnerExtensions.Contains(ext))
                    continue;

                var rel = Path.GetRelativePath(item.FolderPath, file).Replace('\\', '/');
                archive.CreateEntryFromFile(file, rel, CompressionLevel.Optimal);
            }
        }

        ValidateUploadFile(zipPath, isPreviewImage: false);

        // Prefer animated preview.gif (<= 8 MB) so Discover cards animate naturally on hover just like the Library!
        string? preview = null;
        if (!string.IsNullOrWhiteSpace(item.PreviewPath) && File.Exists(item.PreviewPath) &&
            new FileInfo(item.PreviewPath).Length <= 8L * 1024 * 1024)
        {
            preview = item.PreviewPath;
        }
        else if (!string.IsNullOrWhiteSpace(item.ThumbnailPath) && File.Exists(item.ThumbnailPath))
        {
            preview = item.ThumbnailPath;
        }
        else
        {
            preview = FindBestPreviewFileInDirectory(item.FolderPath);
        }

        return (zipPath, preview);
    }

    private static string? FindBestPreviewFileInDirectory(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return null;

        string[] priorityNames = ["preview.gif", "thumbnail.png", "thumbnail.jpg", "thumbnail.jpeg", "thumbnail.webp", "preview.webp", "preview.png", "preview.jpg"];
        foreach (var name in priorityNames)
        {
            var candidate = Path.Combine(folderPath, name);
            if (File.Exists(candidate) && new FileInfo(candidate).Length <= MaxPreviewBytes)
                return candidate;
        }

        return Directory.EnumerateFiles(folderPath)
            .FirstOrDefault(f => ImageExtensions.Contains(Path.GetExtension(f)) && new FileInfo(f).Length <= 8L * 1024 * 1024);
    }

    /// <summary>
    /// Automatically extracts the best preview image/GIF embedded inside a wallpaper .zip package
    /// (prefers animated preview.gif <= 8 MB, then thumbnail.png/jpg, then LivelyInfo.json preview/thumbnail).
    /// </summary>
    public static string? TryExtractBestPreviewFromZip(string zipPath, string? outputDirectory = null, string? outputBaseName = null)
    {
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
            return null;

        try
        {
            using var archive = ZipFile.OpenRead(zipPath);
            ZipArchiveEntry? bestEntry = null;
            int bestScore = -1;

            // Optional hints from LivelyInfo.json inside the archive
            string? infoPreview = null;
            string? infoThumb = null;
            var infoEntry = archive.Entries.FirstOrDefault(e => e.Name.Equals("LivelyInfo.json", StringComparison.OrdinalIgnoreCase));
            if (infoEntry is not null && infoEntry.Length > 0 && infoEntry.Length < 128_000)
            {
                try
                {
                    using var sr = new StreamReader(infoEntry.Open());
                    var info = JsonSerializer.Deserialize<LivelyInfoModel>(sr.ReadToEnd(), JsonOptions);
                    infoPreview = info?.Preview;
                    infoThumb = info?.Thumbnail;
                }
                catch { }
            }

            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name) || entry.Length <= 0 || entry.Length > MaxPreviewBytes)
                    continue;

                var ext = Path.GetExtension(entry.Name);
                if (!ImageExtensions.Contains(ext))
                    continue;

                int score = 10;
                string nameLower = entry.Name.ToLowerInvariant();
                if (nameLower == "preview.gif" && entry.Length <= 8L * 1024 * 1024) score = 100;
                else if (!string.IsNullOrWhiteSpace(infoPreview) && entry.Name.Equals(Path.GetFileName(infoPreview), StringComparison.OrdinalIgnoreCase) && entry.Length <= 8L * 1024 * 1024) score = 95;
                else if (nameLower is "thumbnail.png" or "thumbnail.jpg" or "thumbnail.jpeg" or "thumbnail.webp") score = 85;
                else if (!string.IsNullOrWhiteSpace(infoThumb) && entry.Name.Equals(Path.GetFileName(infoThumb), StringComparison.OrdinalIgnoreCase)) score = 80;
                else if (nameLower.Contains("preview") && ext.Equals(".gif", StringComparison.OrdinalIgnoreCase) && entry.Length <= 8L * 1024 * 1024) score = 75;
                else if (nameLower.Contains("thumb") || nameLower.Contains("preview")) score = 60;
                else if (ext.Equals(".gif", StringComparison.OrdinalIgnoreCase) && entry.Length <= 6L * 1024 * 1024) score = 40;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestEntry = entry;
                }
            }

            if (bestEntry is null)
                return null;

            string dir = string.IsNullOrWhiteSpace(outputDirectory)
                ? Path.Combine(Path.GetTempPath(), "AliveWall-Upload")
                : outputDirectory;
            Directory.CreateDirectory(dir);

            string baseName = string.IsNullOrWhiteSpace(outputBaseName)
                ? $"zip-preview-{Guid.NewGuid():N}"
                : outputBaseName;
            string outPath = Path.Combine(dir, baseName + Path.GetExtension(bestEntry.Name).ToLowerInvariant());

            using var src = bestEntry.Open();
            using var dst = File.Create(outPath);
            src.CopyTo(dst);
            return outPath;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<string?> TryCaptureVideoPreviewAsync(string videoPath, string? mpvExePath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(mpvExePath) || !File.Exists(mpvExePath))
            return null;

        var tmpDir = Path.Combine(Path.GetTempPath(), "AliveWall-vidprev-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = mpvExePath,
                Arguments = $"--no-config --vo=image --vo-image-format=png --vo-image-outdir=\"{tmpDir}\" --frames=1 --start=15% --ao=null \"{videoPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var proc = System.Diagnostics.Process.Start(psi);
            if (proc is not null)
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));
                try { await proc.WaitForExitAsync(timeoutCts.Token); } catch { try { proc.Kill(); } catch { } }
            }

            var frame = Directory.EnumerateFiles(tmpDir, "*.png").FirstOrDefault();
            if (frame is null) return null;

            var uploadDir = Path.Combine(Path.GetTempPath(), "AliveWall-Upload");
            Directory.CreateDirectory(uploadDir);
            var outPath = Path.Combine(uploadDir, $"vid-preview-{Guid.NewGuid():N}.png");
            WallpaperImporterService.TryGenerateImageThumbnail(frame, outPath, 960, 540);
            return File.Exists(outPath) ? outPath : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            try { Directory.Delete(tmpDir, true); } catch { }
        }
    }

    /// <summary>
    /// Downloads and caches a natural local preview file (animated .gif or crisp .png/.jpg) for a Discover card.
    /// If the remote entry was uploaded without a PreviewUrl and is a small .zip pack (<= 10 MB),
    /// automatically extracts its embedded preview.gif/thumbnail.jpg so even legacy uploads look natural!
    /// </summary>
    public async Task<string?> GetOrDownloadPreviewFileAsync(DiscoverWallpaperEntry entry, CancellationToken ct = default)
    {
        try
        {
            Directory.CreateDirectory(_previewCacheDir);
            string cacheKey = string.Concat((entry.Id ?? "item").Where(c => char.IsLetterOrDigit(c) || c is '-' or '_'));
            if (string.IsNullOrWhiteSpace(cacheKey)) cacheKey = "item";

            // Return already-cached preview immediately
            foreach (var existing in Directory.EnumerateFiles(_previewCacheDir, $"{cacheKey}.*"))
            {
                if (new FileInfo(existing).Length > 0)
                    return existing;
            }

            // 1. Download declared PreviewUrl with proper User-Agent
            if (!string.IsNullOrWhiteSpace(entry.PreviewUrl) &&
                Uri.TryCreate(entry.PreviewUrl, UriKind.Absolute, out var pUri) &&
                pUri.Scheme == Uri.UriSchemeHttps)
            {
                using var resp = await Http.GetAsync(pUri, HttpCompletionOption.ResponseHeadersRead, ct);
                if (resp.IsSuccessStatusCode)
                {
                    string ext = Path.GetExtension(pUri.AbsolutePath).ToLowerInvariant();
                    if (string.IsNullOrWhiteSpace(ext) || !ImageExtensions.Contains(ext))
                    {
                        var mt = resp.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? "";
                        ext = mt switch
                        {
                            "image/gif" => ".gif",
                            "image/png" => ".png",
                            "image/webp" => ".webp",
                            _ => ".jpg"
                        };
                    }

                    var destPath = Path.Combine(_previewCacheDir, cacheKey + ext);
                    var tmpPath = destPath + ".part";
                    await using (var src = await resp.Content.ReadAsStreamAsync(ct))
                    await using (var dst = File.Create(tmpPath))
                    {
                        await src.CopyToAsync(dst, ct);
                    }
                    File.Move(tmpPath, destPath, overwrite: true);
                    return destPath;
                }
            }

            // 2. Fallback: extract embedded preview.gif / thumbnail from small .zip packages that have empty PreviewUrl
            if (string.IsNullOrWhiteSpace(entry.PreviewUrl) &&
                IsSafeDownloadUrl(entry.DownloadUrl) &&
                entry.DownloadUrl.Split('?')[0].EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                (entry.SizeBytes <= 0 || entry.SizeBytes <= 10L * 1024 * 1024))
            {
                using var resp = await Http.GetAsync(entry.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
                if (resp.IsSuccessStatusCode && (resp.Content.Headers.ContentLength ?? 0) <= 10L * 1024 * 1024)
                {
                    var tmpZip = Path.Combine(_previewCacheDir, $"{cacheKey}-{Guid.NewGuid():N}.tmpzip");
                    try
                    {
                        await using (var src = await resp.Content.ReadAsStreamAsync(ct))
                        await using (var dst = File.Create(tmpZip))
                        {
                            await src.CopyToAsync(dst, ct);
                        }
                        return TryExtractBestPreviewFromZip(tmpZip, _previewCacheDir, cacheKey);
                    }
                    finally
                    {
                        try { if (File.Exists(tmpZip)) File.Delete(tmpZip); } catch { }
                    }
                }
            }
        }
        catch
        {
            // Non-fatal: card keeps sleek fallback backdrop
        }

        return null;
    }

    private async Task<FirebaseSession> EnsureAnonymousSessionAsync(CancellationToken ct)
    {
        await _authLock.WaitAsync(ct);
        try
        {
            if (_cachedSession is null && File.Exists(_sessionPath))
            {
                try
                {
                    _cachedSession = JsonSerializer.Deserialize<FirebaseSession>(File.ReadAllText(_sessionPath), JsonOptions);
                }
                catch { _cachedSession = null; }
            }

            if (_cachedSession is not null &&
                !string.IsNullOrWhiteSpace(_cachedSession.IdToken) &&
                !string.IsNullOrWhiteSpace(_cachedSession.Uid) &&
                _cachedSession.ExpiresAtUtc > DateTime.UtcNow.AddMinutes(2))
            {
                return _cachedSession;
            }

            if (_cachedSession is not null && !string.IsNullOrWhiteSpace(_cachedSession.RefreshToken))
            {
                try
                {
                    var refreshed = await RefreshFirebaseTokenAsync(_cachedSession.RefreshToken, ct);
                    if (refreshed is not null)
                    {
                        _cachedSession = refreshed;
                        SaveSessionQuietly(refreshed);
                        return refreshed;
                    }
                }
                catch { /* Fall through to fresh anonymous sign-in */ }
            }

            using var content = new StringContent("{\"returnSecureToken\":true}", Encoding.UTF8, "application/json");
            using var resp = await Http.PostAsync(FirebaseAnonymousSignUpUrl, content, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                throw new InvalidOperationException($"Firebase anonymous sign-in failed (HTTP {(int)resp.StatusCode}).");

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            int expiresSec = 3600;
            if (root.TryGetProperty("expiresIn", out var expProp) &&
                int.TryParse(expProp.GetString(), out var parsedExp) && parsedExp > 60)
                expiresSec = parsedExp;

            var session = new FirebaseSession
            {
                Uid = root.GetProperty("localId").GetString() ?? "",
                IdToken = root.GetProperty("idToken").GetString() ?? "",
                RefreshToken = root.GetProperty("refreshToken").GetString() ?? "",
                ExpiresAtUtc = DateTime.UtcNow.AddSeconds(expiresSec)
            };

            _cachedSession = session;
            SaveSessionQuietly(session);
            return session;
        }
        finally
        {
            _authLock.Release();
        }
    }

    private static async Task<FirebaseSession?> RefreshFirebaseTokenAsync(string refreshToken, CancellationToken ct)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken
        });
        using var resp = await Http.PostAsync(FirebaseTokenRefreshUrl, form, ct);
        if (!resp.IsSuccessStatusCode) return null;

        var body = await resp.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        int expiresSec = 3600;
        if (root.TryGetProperty("expires_in", out var expProp) &&
            int.TryParse(expProp.GetString(), out var parsedExp) && parsedExp > 60)
            expiresSec = parsedExp;

        return new FirebaseSession
        {
            Uid = root.GetProperty("user_id").GetString() ?? "",
            IdToken = root.GetProperty("id_token").GetString() ?? "",
            RefreshToken = root.GetProperty("refresh_token").GetString() ?? refreshToken,
            ExpiresAtUtc = DateTime.UtcNow.AddSeconds(expiresSec)
        };
    }

    private void SaveSessionQuietly(FirebaseSession session)
    {
        try
        {
            var dir = Path.GetDirectoryName(_sessionPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(_sessionPath, JsonSerializer.Serialize(session));
        }
        catch { }
    }

    private static string? TryPrepareOptimizedPreview(string previewPath, out bool isTemp)
    {
        isTemp = false;
        if (string.IsNullOrWhiteSpace(previewPath) || !File.Exists(previewPath))
            return null;

        var ext = Path.GetExtension(previewPath).ToLowerInvariant();
        var fi = new FileInfo(previewPath);

        // Keep animated GIFs or already-compact images untouched
        if (ext == ".gif" || fi.Length <= 900 * 1024)
            return previewPath;

        try
        {
            using var src = Image.FromFile(previewPath);
            double scale = Math.Min(960.0 / src.Width, 540.0 / src.Height);
            if (scale > 1.0) scale = 1.0;

            int w = Math.Max(1, (int)Math.Round(src.Width * scale));
            int h = Math.Max(1, (int)Math.Round(src.Height * scale));

            using var bmp = new Bitmap(w, h);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(src, 0, 0, w, h);
            }

            var tmpDir = Path.Combine(Path.GetTempPath(), "AliveWall-Upload");
            Directory.CreateDirectory(tmpDir);
            var outPath = Path.Combine(tmpDir, $"preview-{Guid.NewGuid():N}.jpg");
            var jpegCodec = ImageCodecInfo.GetImageEncoders().FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);
            if (jpegCodec is not null)
            {
                using var ep = new EncoderParameters(1);
                ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 86L);
                bmp.Save(outPath, jpegCodec, ep);
            }
            else
            {
                bmp.Save(outPath, ImageFormat.Jpeg);
            }

            isTemp = true;
            return outPath;
        }
        catch
        {
            return previewPath;
        }
    }

    private static async Task<string> UploadFileAnonymouslyAsync(
        string filePath,
        IProgress<double>? progress,
        CancellationToken ct)
    {
        var fi = new FileInfo(filePath);
        string safeFileName = Path.GetFileName(filePath);
        if (string.IsNullOrWhiteSpace(safeFileName))
            safeFileName = "wallpaper" + Path.GetExtension(filePath);

        using var multipart = new MultipartFormDataContent();
        multipart.Add(new StringContent("fileupload"), "reqtype");

        await using var fileStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
        var progressContent = new ProgressStreamContent(fileStream, fi.Length, progress);
        progressContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        multipart.Add(progressContent, "fileToUpload", safeFileName);

        using var resp = await UploadHttp.PostAsync(AnonymousFileUploadEndpoint, multipart, ct);
        var responseText = (await resp.Content.ReadAsStringAsync(ct)).Trim();

        if (!resp.IsSuccessStatusCode || !responseText.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(responseText)
                    ? $"Upload host returned HTTP {(int)resp.StatusCode}."
                    : $"Upload host error: {responseText}");

        return responseText;
    }

    /// <summary>
    /// Uploads a local wallpaper file (plus optional preview image) directly without any user account,
    /// and publishes the entry live into Firebase Cloud Firestore so every AliveWall user sees it immediately.
    /// </summary>
    public async Task<DiscoverWallpaperEntry> UploadAndPublishAsync(
        DiscoverUploadRequest request,
        IProgress<DiscoverUploadProgress>? progress = null,
        CancellationToken ct = default)
    {
        string title = (request.Title ?? "").Trim();
        if (title.Length < 2)
            throw new InvalidOperationException("Please enter a wallpaper title (at least 2 characters).");
        if (title.Length > 80) title = title[..80];

        string author = string.IsNullOrWhiteSpace(request.Author) ? "Anonymous" : request.Author.Trim();
        if (author.Length > 50) author = author[..50];

        string category = string.IsNullOrWhiteSpace(request.Category)
            ? WallpaperCategories.AbstractFluid
            : request.Category.Trim();
        if (category.Length < 2) category = WallpaperCategories.AbstractFluid;
        if (category.Length > 40) category = category[..40];

        string description = (request.Description ?? "").Trim();
        if (description.Length > 280) description = description[..280];

        string typeLabel = (request.TypeLabel ?? "WEB").Trim().ToUpperInvariant();
        if (!AllowedTypeLabels.Contains(typeLabel)) typeLabel = "WEB";

        bool hasLocalFile = !string.IsNullOrWhiteSpace(request.LocalWallpaperFilePath);
        bool hasDirectUrl = !string.IsNullOrWhiteSpace(request.DirectDownloadUrl);
        if (!hasLocalFile && !hasDirectUrl)
            throw new InvalidOperationException("Please choose a wallpaper file or enter a direct HTTPS download link.");

        long sizeBytes = 0;
        if (hasLocalFile)
        {
            progress?.Report(new DiscoverUploadProgress(4, "Validating wallpaper package..."));
            ValidateUploadFile(request.LocalWallpaperFilePath!, isPreviewImage: false);
            sizeBytes = new FileInfo(request.LocalWallpaperFilePath!).Length;
            if (string.IsNullOrWhiteSpace(request.TypeLabel))
                typeLabel = InferTypeLabelFromFile(request.LocalWallpaperFilePath!);
        }
        else if (!IsSafeDownloadUrl(request.DirectDownloadUrl))
        {
            throw new InvalidOperationException("Download URL must be a valid HTTPS link ending in a safe wallpaper format (.zip, .mp4, .gif, .png, .jpg, .html).");
        }

        if (!string.IsNullOrWhiteSpace(request.LocalPreviewImagePath))
            ValidateUploadFile(request.LocalPreviewImagePath!, isPreviewImage: true);

        // 1. Prefer verified Google Creator session if signed in; otherwise fall back to silent Anonymous Auth
        var googleSession = await EnsureValidGoogleSessionAsync(ct);
        bool publishAnon = request.PublishAnonymously;
        bool isVerifiedCreator = googleSession is not null && !publishAnon;
        string authUid;
        string authIdToken;
        string authorPhotoUrl = "";
        string authorSocialLabel = "";
        string authorSocialUrl = "";

        if (googleSession is not null)
        {
            progress?.Report(new DiscoverUploadProgress(10, publishAnon
                ? "Connecting to Discover (anonymous publish)..."
                : $"Publishing as {googleSession.Profile?.DisplayName ?? googleSession.DisplayName}..."));
            authUid = googleSession.Uid;
            authIdToken = googleSession.IdToken;
            if (publishAnon)
            {
                author = "Anonymous";
            }
            else
            {
                if (string.IsNullOrWhiteSpace(request.Author))
                    author = !string.IsNullOrWhiteSpace(googleSession.Profile?.DisplayName)
                        ? googleSession.Profile.DisplayName
                        : googleSession.DisplayName;
                if (string.IsNullOrWhiteSpace(author)) author = "Creator";
                if (author.Length > 50) author = author[..50];

                authorPhotoUrl = googleSession.Profile?.PhotoUrl ?? googleSession.PhotoUrl ?? "";
                authorSocialLabel = googleSession.Profile?.SocialLabel ?? "";
                authorSocialUrl = googleSession.Profile?.SocialUrl ?? "";
            }
        }
        else
        {
            progress?.Report(new DiscoverUploadProgress(10, "Connecting to Discover..."));
            var anonSession = await EnsureAnonymousSessionAsync(ct);
            authUid = anonSession.Uid;
            authIdToken = anonSession.IdToken;
            if (publishAnon)
                author = "Anonymous";
        }

        // 2. Auto-extract or capture preview thumbnail if user didn't pick one manually
        string? effectivePreviewPath = request.LocalPreviewImagePath;
        bool isAutoExtractedPreview = false;
        if (string.IsNullOrWhiteSpace(effectivePreviewPath) && hasLocalFile)
        {
            var mainExt = Path.GetExtension(request.LocalWallpaperFilePath!).ToLowerInvariant();
            if (mainExt == ".zip")
            {
                progress?.Report(new DiscoverUploadProgress(12, "Extracting preview from package..."));
                effectivePreviewPath = TryExtractBestPreviewFromZip(request.LocalWallpaperFilePath!);
                isAutoExtractedPreview = !string.IsNullOrWhiteSpace(effectivePreviewPath);
            }
            else if (mainExt is ".mp4" or ".mkv" or ".webm" or ".mov" or ".m4v" or ".avi")
            {
                progress?.Report(new DiscoverUploadProgress(12, "Capturing video preview frame..."));
                effectivePreviewPath = await TryCaptureVideoPreviewAsync(request.LocalWallpaperFilePath!, request.MpvExecutablePath, ct);
                isAutoExtractedPreview = !string.IsNullOrWhiteSpace(effectivePreviewPath);
            }
        }

        // Upload optional/auto-extracted preview thumbnail
        string previewUrl = (request.DirectPreviewUrl ?? "").Trim();
        if (!string.IsNullOrWhiteSpace(effectivePreviewPath))
        {
            progress?.Report(new DiscoverUploadProgress(15, "Uploading preview thumbnail..."));
            var prepared = TryPrepareOptimizedPreview(effectivePreviewPath!, out bool isTempPreview);
            try
            {
                if (!string.IsNullOrWhiteSpace(prepared))
                {
                    var prevProgress = new Progress<double>(p =>
                        progress?.Report(new DiscoverUploadProgress(15 + p * 0.15, $"Uploading preview ({p:F0}%)...")));
                    previewUrl = await UploadFileAnonymouslyAsync(prepared, prevProgress, ct);
                }
            }
            finally
            {
                if (isTempPreview && !string.IsNullOrWhiteSpace(prepared))
                {
                    try { File.Delete(prepared); } catch { }
                }
                if (isAutoExtractedPreview)
                {
                    try { File.Delete(effectivePreviewPath); } catch { }
                }
            }
        }

        // 3. Upload wallpaper package/video/image
        string downloadUrl = (request.DirectDownloadUrl ?? "").Trim();
        if (hasLocalFile)
        {
            var mainProgress = new Progress<double>(p =>
                progress?.Report(new DiscoverUploadProgress(32 + p * 0.56, $"Uploading wallpaper ({p:F0}%)...")));
            progress?.Report(new DiscoverUploadProgress(32, "Uploading wallpaper file..."));
            downloadUrl = await UploadFileAnonymouslyAsync(request.LocalWallpaperFilePath!, mainProgress, ct);

            // If user uploaded a photo/GIF without separate preview, reuse it as preview automatically
            if (string.IsNullOrWhiteSpace(previewUrl) && IsImageUrl(downloadUrl))
                previewUrl = downloadUrl;
        }

        if (!IsSafeDownloadUrl(downloadUrl))
            throw new InvalidOperationException("Uploaded file URL did not pass safety validation.");

        if (!string.IsNullOrWhiteSpace(previewUrl) &&
            (!Uri.TryCreate(previewUrl, UriKind.Absolute, out var pUri) || pUri.Scheme != Uri.UriSchemeHttps))
        {
            previewUrl = "";
        }

        // 4. Publish document to Cloud Firestore (server timestamp enforced by firestore.rules)
        progress?.Report(new DiscoverUploadProgress(92, "Publishing to Discover catalog..."));
        string docId = $"wp_{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}_{Guid.NewGuid().ToString("N")[..10]}";
        string docPath = $"projects/{FirebaseProjectId}/databases/(default)/documents/{FirestoreCollection}/{docId}";

        var fieldsDict = new Dictionary<string, object>
        {
            ["title"] = new { stringValue = title },
            ["author"] = new { stringValue = author },
            ["category"] = new { stringValue = category },
            ["typeLabel"] = new { stringValue = typeLabel },
            ["description"] = new { stringValue = description },
            ["downloadUrl"] = new { stringValue = downloadUrl },
            ["previewUrl"] = new { stringValue = previewUrl },
            ["sizeBytes"] = new { integerValue = sizeBytes.ToString() },
            ["uid"] = new { stringValue = authUid },
            ["hidden"] = new { booleanValue = false },
            ["authorPhotoUrl"] = new { stringValue = authorPhotoUrl },
            ["authorSocialLabel"] = new { stringValue = authorSocialLabel },
            ["authorSocialUrl"] = new { stringValue = authorSocialUrl },
            ["isVerifiedCreator"] = new { booleanValue = isVerifiedCreator }
        };

        var payload = new
        {
            writes = new[]
            {
                new
                {
                    update = new
                    {
                        name = docPath,
                        fields = fieldsDict
                    },
                    currentDocument = new { exists = false },
                    updateTransforms = new[]
                    {
                        new { fieldPath = "createdAt", setToServerValue = "REQUEST_TIME" }
                    }
                }
            }
        };

        using var commitReq = new HttpRequestMessage(HttpMethod.Post, FirestoreCommitUrl)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        commitReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", authIdToken);

        using var commitResp = await Http.SendAsync(commitReq, ct);
        var commitBody = await commitResp.Content.ReadAsStringAsync(ct);
        if (!commitResp.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"Discover server rejected submission (HTTP {(int)commitResp.StatusCode}). Please check fields and try again.");

        progress?.Report(new DiscoverUploadProgress(100, "Published live to Discover!"));

        return new DiscoverWallpaperEntry
        {
            Id = docId,
            Title = title,
            Author = author,
            AuthorUid = authUid,
            AuthorPhotoUrl = string.IsNullOrWhiteSpace(authorPhotoUrl) ? null : authorPhotoUrl,
            AuthorSocialLabel = string.IsNullOrWhiteSpace(authorSocialLabel) ? null : authorSocialLabel,
            AuthorSocialUrl = string.IsNullOrWhiteSpace(authorSocialUrl) ? null : authorSocialUrl,
            IsVerifiedCreator = isVerifiedCreator,
            Category = category,
            TypeLabel = typeLabel,
            Description = description,
            DownloadUrl = downloadUrl,
            PreviewUrl = string.IsNullOrWhiteSpace(previewUrl) ? null : previewUrl,
            SizeBytes = sizeBytes,
            SizeLabel = FormatSize(sizeBytes),
            IsCommunity = true,
            UpdatedAtUtc = DateTime.UtcNow
        };
    }

    public static string BuildSubmissionUrl(
        string? title,
        string? author,
        string? category,
        string? typeLabel,
        string? description,
        string? downloadUrl,
        string? previewUrl)
    {
        string cleanTitle = string.IsNullOrWhiteSpace(title) ? "My Live Wallpaper" : title.Trim();
        string cleanAuthor = string.IsNullOrWhiteSpace(author) ? "" : author.Trim();
        string cleanCategory = string.IsNullOrWhiteSpace(category) ? WallpaperCategories.AbstractFluid : category.Trim();
        string cleanType = string.IsNullOrWhiteSpace(typeLabel) ? "WEB" : typeLabel.Trim().ToUpperInvariant();
        string cleanDesc = string.IsNullOrWhiteSpace(description) ? "Describe your wallpaper here." : description.Trim();
        string cleanDl = string.IsNullOrWhiteSpace(downloadUrl)
            ? "(Drag and drop your .zip / .mp4 / .gif / image file here, or paste a direct HTTPS link)"
            : downloadUrl.Trim();
        string cleanPrev = string.IsNullOrWhiteSpace(previewUrl)
            ? "(Optional: drag and drop a 16:9 screenshot preview here, or paste an image URL)"
            : previewUrl.Trim();

        var body = new StringBuilder();
        body.AppendLine("### Wallpaper Title");
        body.AppendLine(cleanTitle);
        body.AppendLine();
        if (!string.IsNullOrEmpty(cleanAuthor))
        {
            body.AppendLine("### Author");
            body.AppendLine(cleanAuthor);
            body.AppendLine();
        }
        body.AppendLine("### Category");
        body.AppendLine(cleanCategory);
        body.AppendLine();
        body.AppendLine("### Format");
        body.AppendLine(cleanType);
        body.AppendLine();
        body.AppendLine("### Description");
        body.AppendLine(cleanDesc);
        body.AppendLine();
        body.AppendLine("### Download URL or Attachment (.zip, .mp4, .gif, .png, .jpg)");
        body.AppendLine(cleanDl);
        body.AppendLine();
        body.AppendLine("### Preview Image (optional)");
        body.AppendLine(cleanPrev);

        return $"{SubmitIssueBaseUrl}?labels=discover&title={Uri.EscapeDataString("[Wallpaper] " + cleanTitle)}&body={Uri.EscapeDataString(body.ToString())}";
    }

    public async Task<DiscoverCatalogResult> FetchCatalogAsync(CancellationToken ct = default)
    {
        var firebaseTask = FetchFirebaseCommunityAsync(ct);
        var officialTask = FetchOfficialManifestAsync(ct);
        var githubTask = FetchCommunityIssuesAsync(ct);

        await Task.WhenAll(firebaseTask, officialTask, githubTask);

        var (firebaseItems, firebaseOk, firebaseError) = firebaseTask.Result;
        var (officialItems, officialFound, officialError) = officialTask.Result;
        var (githubItems, githubFound, _) = githubTask.Result;

        var combined = new List<DiscoverWallpaperEntry>(officialItems.Count + firebaseItems.Count + githubItems.Count);
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in officialItems)
        {
            if (seenUrls.Add(item.DownloadUrl))
                combined.Add(item);
        }

        // Firebase live uploads appear newest first right after official featured packs
        foreach (var item in firebaseItems.OrderByDescending(x => x.UpdatedAtUtc))
        {
            if (seenUrls.Add(item.DownloadUrl))
                combined.Add(item);
        }

        foreach (var item in githubItems)
        {
            if (seenUrls.Add(item.DownloadUrl))
                combined.Add(item);
        }

        int communityTotal = combined.Count(x => x.IsCommunity);
        bool hasFeed = firebaseOk || officialFound || githubFound;
        string statusMsg;
        if (combined.Count > 0)
        {
            statusMsg = $"Loaded {combined.Count} pack{(combined.Count == 1 ? "" : "s")} ({officialItems.Count} official, {communityTotal} community).";
        }
        else if (hasFeed)
        {
            statusMsg = "No community wallpapers published yet — click \"Upload Wallpaper\" to share the very first one in 1 click (no account needed)!";
        }
        else
        {
            statusMsg = $"Could not reach Discover server ({firebaseError ?? officialError ?? "network unavailable"}).";
        }

        var result = new DiscoverCatalogResult(combined, hasFeed, statusMsg, DateTime.UtcNow);
        _lastResult = result;
        return result;
    }

    private async Task<(List<DiscoverWallpaperEntry> Items, bool Ok, string? Error)> FetchFirebaseCommunityAsync(CancellationToken ct)
    {
        try
        {
            var session = await EnsureAnonymousSessionAsync(ct);

            const string orderedQuery =
                """{"structuredQuery":{"from":[{"collectionId":"discover_wallpapers"}],"where":{"fieldFilter":{"field":{"fieldPath":"hidden"},"op":"EQUAL","value":{"booleanValue":false}}},"orderBy":[{"field":{"fieldPath":"createdAt"},"direction":"DESCENDING"}],"limit":100}}""";
            const string fallbackQuery =
                """{"structuredQuery":{"from":[{"collectionId":"discover_wallpapers"}],"where":{"fieldFilter":{"field":{"fieldPath":"hidden"},"op":"EQUAL","value":{"booleanValue":false}}},"limit":100}}""";

            using var req = new HttpRequestMessage(HttpMethod.Post, FirestoreRunQueryUrl)
            {
                Content = new StringContent(orderedQuery, Encoding.UTF8, "application/json")
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.IdToken);

            using var resp = await Http.SendAsync(req, ct);
            if (resp.StatusCode == HttpStatusCode.BadRequest)
            {
                // Composite index still building — seamlessly fall back to unsorted query & sort in C#
                using var fbReq = new HttpRequestMessage(HttpMethod.Post, FirestoreRunQueryUrl)
                {
                    Content = new StringContent(fallbackQuery, Encoding.UTF8, "application/json")
                };
                fbReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.IdToken);
                using var fbResp = await Http.SendAsync(fbReq, ct);
                if (!fbResp.IsSuccessStatusCode)
                    return ([], false, $"HTTP {(int)fbResp.StatusCode}");

                var fbJson = await fbResp.Content.ReadAsStringAsync(ct);
                return (ParseFirestoreRunQueryJson(fbJson), true, null);
            }

            if (!resp.IsSuccessStatusCode)
                return ([], false, $"HTTP {(int)resp.StatusCode}");

            var json = await resp.Content.ReadAsStringAsync(ct);
            return (ParseFirestoreRunQueryJson(json), true, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ([], false, ex.Message);
        }
    }

    public static List<DiscoverWallpaperEntry> ParseFirestoreRunQueryJson(string json)
    {
        var results = new List<DiscoverWallpaperEntry>();
        if (string.IsNullOrWhiteSpace(json)) return results;

        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            return results;

        foreach (var row in doc.RootElement.EnumerateArray())
        {
            if (!row.TryGetProperty("document", out var document) || document.ValueKind != JsonValueKind.Object)
                continue;

            string fullName = document.TryGetProperty("name", out var nProp) ? nProp.GetString() ?? "" : "";
            string id = fullName.Split('/').LastOrDefault() ?? Guid.NewGuid().ToString("N")[..10];

            if (!document.TryGetProperty("fields", out var fields) || fields.ValueKind != JsonValueKind.Object)
                continue;

            if (ReadFsBool(fields, "hidden"))
                continue;

            string title = ReadFsString(fields, "title");
            string downloadUrl = ReadFsString(fields, "downloadUrl");
            if (string.IsNullOrWhiteSpace(title) || !IsSafeDownloadUrl(downloadUrl))
                continue;

            string author = ReadFsString(fields, "author");
            if (string.IsNullOrWhiteSpace(author)) author = "Anonymous";

            string category = ReadFsString(fields, "category");
            string description = ReadFsString(fields, "description");
            string typeLabel = ReadFsString(fields, "typeLabel");
            string previewUrl = ReadFsString(fields, "previewUrl");
            string authorUid = ReadFsString(fields, "uid");
            string authorPhotoUrl = ReadFsString(fields, "authorPhotoUrl");
            string authorSocialLabel = ReadFsString(fields, "authorSocialLabel");
            string authorSocialUrl = ReadFsString(fields, "authorSocialUrl");
            bool isVerifiedCreator = ReadFsBool(fields, "isVerifiedCreator");
            long sizeBytes = ReadFsInt64(fields, "sizeBytes");
            DateTime createdAt = ReadFsTimestamp(fields, "createdAt");

            if (string.IsNullOrWhiteSpace(typeLabel))
                typeLabel = InferTypeLabelFromFile(downloadUrl);
            if (string.IsNullOrWhiteSpace(category))
                category = WallpaperCategories.InferDefaultCategory(id, title, description, WallpaperType.Web);

            results.Add(new DiscoverWallpaperEntry
            {
                Id = id,
                Title = title,
                Author = author,
                AuthorUid = string.IsNullOrWhiteSpace(authorUid) ? null : authorUid,
                AuthorPhotoUrl = string.IsNullOrWhiteSpace(authorPhotoUrl) ? null : authorPhotoUrl,
                AuthorSocialLabel = string.IsNullOrWhiteSpace(authorSocialLabel) ? null : authorSocialLabel,
                AuthorSocialUrl = string.IsNullOrWhiteSpace(authorSocialUrl) ? null : authorSocialUrl,
                IsVerifiedCreator = isVerifiedCreator,
                Category = category,
                TypeLabel = typeLabel.ToUpperInvariant(),
                Description = description,
                DownloadUrl = downloadUrl,
                PreviewUrl = string.IsNullOrWhiteSpace(previewUrl) ? (IsImageUrl(downloadUrl) ? downloadUrl : null) : previewUrl,
                SizeBytes = sizeBytes,
                SizeLabel = FormatSize(sizeBytes),
                IsCommunity = true,
                UpdatedAtUtc = createdAt
            });
        }

        return results;
    }

    private static string ReadFsString(JsonElement fields, string key) =>
        fields.TryGetProperty(key, out var f) && f.TryGetProperty("stringValue", out var v)
            ? (v.GetString() ?? "").Trim()
            : "";

    private static bool ReadFsBool(JsonElement fields, string key) =>
        fields.TryGetProperty(key, out var f) && f.TryGetProperty("booleanValue", out var v) && v.GetBoolean();

    private static long ReadFsInt64(JsonElement fields, string key)
    {
        if (!fields.TryGetProperty(key, out var f)) return 0;
        if (f.TryGetProperty("integerValue", out var v))
        {
            if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), out var parsed))
                return parsed;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var num))
                return num;
        }
        return 0;
    }

    private static DateTime ReadFsTimestamp(JsonElement fields, string key)
    {
        if (fields.TryGetProperty(key, out var f) &&
            f.TryGetProperty("timestampValue", out var v) &&
            DateTime.TryParse(v.GetString(), out var dt))
            return dt.ToUniversalTime();
        return DateTime.UtcNow;
    }

    private static async Task<(List<DiscoverWallpaperEntry> Items, bool Found, string? Error)> FetchOfficialManifestAsync(CancellationToken ct)
    {
        try
        {
            var bustUrl = CatalogUrl + "?t=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            using var resp = await Http.GetAsync(bustUrl, ct);
            if (resp.StatusCode == HttpStatusCode.NotFound)
                return ([], false, null);

            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadAsStringAsync(ct);
            var raw = JsonSerializer.Deserialize<List<DiscoverWallpaperEntry>>(json, JsonOptions) ?? [];

            var clean = new List<DiscoverWallpaperEntry>();
            foreach (var item in raw)
            {
                if (string.IsNullOrWhiteSpace(item.Title) || !IsSafeDownloadUrl(item.DownloadUrl))
                    continue;

                if (string.IsNullOrWhiteSpace(item.Category))
                    item.Category = WallpaperCategories.InferDefaultCategory(item.Id, item.Title, item.Description, WallpaperType.Web);
                item.IsCommunity = false;
                item.SourcePageUrl ??= RepositoryUrl;
                clean.Add(item);
            }

            return (clean, true, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ([], false, ex.Message);
        }
    }

    private static async Task<(List<DiscoverWallpaperEntry> Items, bool Found, string? Error)> FetchCommunityIssuesAsync(CancellationToken ct)
    {
        try
        {
            var bustUrl = CommunityIssuesApiUrl + "&t=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            using var resp = await Http.GetAsync(bustUrl, ct);
            if (resp.StatusCode == HttpStatusCode.NotFound)
                return ([], false, null);

            if (!resp.IsSuccessStatusCode)
                return ([], false, $"HTTP {(int)resp.StatusCode}");

            var json = await resp.Content.ReadAsStringAsync(ct);
            var parsed = ParseCommunityIssuesJson(json);
            return (parsed, true, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ([], false, ex.Message);
        }
    }

    public static List<DiscoverWallpaperEntry> ParseCommunityIssuesJson(string json)
    {
        var results = new List<DiscoverWallpaperEntry>();
        if (string.IsNullOrWhiteSpace(json)) return results;

        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            return results;

        foreach (var issue in doc.RootElement.EnumerateArray())
        {
            if (issue.TryGetProperty("pull_request", out _))
                continue;

            int number = issue.TryGetProperty("number", out var numProp) ? numProp.GetInt32() : 0;
            string issueTitle = issue.TryGetProperty("title", out var tProp) ? tProp.GetString() ?? "" : "";
            string body = issue.TryGetProperty("body", out var bProp) ? bProp.GetString() ?? "" : "";
            string htmlUrl = issue.TryGetProperty("html_url", out var uProp) ? uProp.GetString() ?? RepositoryUrl : RepositoryUrl;
            string login = "Community";
            if (issue.TryGetProperty("user", out var userProp) &&
                userProp.ValueKind == JsonValueKind.Object &&
                userProp.TryGetProperty("login", out var lProp))
            {
                login = lProp.GetString() ?? "Community";
            }

            DateTime updatedAt = DateTime.UtcNow;
            if (issue.TryGetProperty("updated_at", out var updProp) &&
                DateTime.TryParse(updProp.GetString(), out var parsedDate))
            {
                updatedAt = parsedDate.ToUniversalTime();
            }

            var entry = ParseCommunitySubmission(number, issueTitle, body, login, htmlUrl, updatedAt);
            if (entry is not null)
                results.Add(entry);
        }

        return results;
    }

    public static DiscoverWallpaperEntry? ParseCommunitySubmission(
        int issueNumber,
        string issueTitle,
        string body,
        string githubLogin,
        string issueHtmlUrl,
        DateTime updatedAtUtc)
    {
        var sections = ParseMarkdownSections(body);

        string title = GetSection(sections, "Wallpaper Title", "Title");
        if (string.IsNullOrWhiteSpace(title))
            title = PrefixStripRegex().Replace(issueTitle ?? "", "").Trim();
        if (string.IsNullOrWhiteSpace(title))
            return null;

        string author = GetSection(sections, "Author", "Creator");
        if (string.IsNullOrWhiteSpace(author))
            author = "@" + githubLogin;

        string category = GetSection(sections, "Category", "Collection");
        string format = GetSection(sections, "Format", "Type");
        string description = GetSection(sections, "Description", "Notes");
        string dlSection = GetSection(sections, "Download URL or Attachment (.zip, .mp4, .gif, .png, .jpg)", "Download URL", "Download", "File", "Link");
        string prevSection = GetSection(sections, "Preview Image (optional)", "Preview Image", "Preview", "Thumbnail");

        string? downloadUrl = ExtractFirstSafeDownloadUrl(dlSection) ?? ExtractFirstSafeDownloadUrl(body);
        if (string.IsNullOrWhiteSpace(downloadUrl) || !IsSafeDownloadUrl(downloadUrl))
            return null;

        string? previewUrl = ExtractFirstImageUrl(prevSection);
        if (string.IsNullOrWhiteSpace(previewUrl))
        {
            var candidateImg = ExtractFirstImageUrl(body);
            if (!string.IsNullOrWhiteSpace(candidateImg))
                previewUrl = candidateImg;
            else if (IsImageUrl(downloadUrl))
                previewUrl = downloadUrl;
        }

        if (string.IsNullOrWhiteSpace(format))
            format = InferTypeLabelFromFile(downloadUrl);
        else
            format = format.ToUpperInvariant();

        if (string.IsNullOrWhiteSpace(category))
            category = WallpaperCategories.InferDefaultCategory($"community-{issueNumber}", title, description, WallpaperType.Web);

        return new DiscoverWallpaperEntry
        {
            Id = $"community-{issueNumber}",
            Title = title,
            Author = author,
            Description = description,
            Category = category,
            TypeLabel = format,
            PreviewUrl = previewUrl,
            DownloadUrl = downloadUrl,
            IsCommunity = true,
            SourcePageUrl = issueHtmlUrl,
            UpdatedAtUtc = updatedAtUtc
        };
    }

    private static Dictionary<string, string> ParseMarkdownSections(string body)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(body)) return map;

        string? currentHeading = null;
        var currentText = new StringBuilder();

        using var reader = new StringReader(body);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("### ", StringComparison.Ordinal))
            {
                if (currentHeading is not null)
                    map[currentHeading] = CleanSectionText(currentText.ToString());
                currentHeading = trimmed[4..].Trim();
                currentText.Clear();
            }
            else if (currentHeading is not null)
            {
                currentText.AppendLine(line);
            }
            else
            {
                var kv = KeyValueLineRegex().Match(trimmed);
                if (kv.Success)
                {
                    var key = kv.Groups["k"].Value.Trim();
                    var val = kv.Groups["v"].Value.Trim();
                    if (!string.IsNullOrEmpty(val) && !map.ContainsKey(key))
                        map[key] = val;
                }
            }
        }

        if (currentHeading is not null)
            map[currentHeading] = CleanSectionText(currentText.ToString());

        return map;
    }

    private static string CleanSectionText(string raw)
    {
        var s = raw.Trim();
        return s.Equals("_No response_", StringComparison.OrdinalIgnoreCase) ? "" : s;
    }

    private static string GetSection(Dictionary<string, string> sections, params string[] keys)
    {
        foreach (var k in keys)
        {
            if (sections.TryGetValue(k, out var val) && !string.IsNullOrWhiteSpace(val))
                return val.Trim();
        }
        return "";
    }

    private static string? ExtractFirstSafeDownloadUrl(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        foreach (Match m in HttpsUrlRegex().Matches(text))
        {
            var url = TrimUrlPunctuation(m.Value);
            if (!IsSafeDownloadUrl(url)) continue;

            string ext = Path.GetExtension(new Uri(url).AbsolutePath);
            if (ext.Equals(".zip", StringComparison.OrdinalIgnoreCase) ||
                ext.Equals(".mp4", StringComparison.OrdinalIgnoreCase) ||
                ext.Equals(".webm", StringComparison.OrdinalIgnoreCase) ||
                ext.Equals(".mkv", StringComparison.OrdinalIgnoreCase) ||
                ext.Equals(".gif", StringComparison.OrdinalIgnoreCase) ||
                url.Contains("/files/", StringComparison.OrdinalIgnoreCase))
            {
                return url;
            }
        }

        foreach (Match m in HttpsUrlRegex().Matches(text))
        {
            var url = TrimUrlPunctuation(m.Value);
            if (IsSafeDownloadUrl(url))
                return url;
        }

        return null;
    }

    private static string? ExtractFirstImageUrl(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        var mdImg = MarkdownImageRegex().Match(text);
        if (mdImg.Success)
        {
            var u = TrimUrlPunctuation(mdImg.Groups["url"].Value);
            if (Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
                return u;
        }

        var htmlImg = HtmlImgSrcRegex().Match(text);
        if (htmlImg.Success)
        {
            var u = TrimUrlPunctuation(htmlImg.Groups["url"].Value);
            if (Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
                return u;
        }

        foreach (Match m in HttpsUrlRegex().Matches(text))
        {
            var u = TrimUrlPunctuation(m.Value);
            if (IsImageUrl(u) || u.Contains("github.com/user-attachments/assets/", StringComparison.OrdinalIgnoreCase))
                return u;
        }

        return null;
    }

    private static bool IsImageUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        string ext = Path.GetExtension(uri.AbsolutePath);
        return !string.IsNullOrEmpty(ext) && ImageExtensions.Contains(ext);
    }

    private static string TrimUrlPunctuation(string url) =>
        url.Trim().TrimEnd(')', ']', '>', ',', '.', ';', '"', '\'');

    public async Task<string> DownloadPackageAsync(string downloadUrl, string? fileNameHint = null, CancellationToken ct = default)
    {
        if (!IsSafeDownloadUrl(downloadUrl))
            throw new InvalidOperationException("Blocked download: only verified HTTPS wallpaper packages (.zip, video, GIF, image, HTML) are allowed.");

        var uri = new Uri(downloadUrl.Trim(), UriKind.Absolute);
        var ext = Path.GetExtension(uri.AbsolutePath);

        using var resp = await UploadHttp.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        if (string.IsNullOrWhiteSpace(ext))
        {
            var dispName = resp.Content.Headers.ContentDisposition?.FileNameStar
                        ?? resp.Content.Headers.ContentDisposition?.FileName?.Trim('"');
            if (!string.IsNullOrWhiteSpace(dispName))
                ext = Path.GetExtension(dispName);
        }
        if (string.IsNullOrWhiteSpace(ext))
        {
            var ctMedia = resp.Content.Headers.ContentType?.MediaType ?? "";
            ext = ctMedia.ToLowerInvariant() switch
            {
                "video/mp4" => ".mp4",
                "video/webm" => ".webm",
                "image/gif" => ".gif",
                "image/png" => ".png",
                "image/jpeg" => ".jpg",
                "image/webp" => ".webp",
                "text/html" => ".html",
                _ => ".zip"
            };
        }

        if (BlockedDangerousExtensions.Contains(ext) || !AllowedPackageExtensions.Contains(ext))
            throw new InvalidOperationException($"Blocked unsafe file type '{ext}' from Discover download.");

        var tempDir = Path.Combine(Path.GetTempPath(), "AliveWall-Discover");
        Directory.CreateDirectory(tempDir);
        var cleanBase = string.Concat((fileNameHint ?? "wallpaper").Where(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_'));
        if (string.IsNullOrWhiteSpace(cleanBase)) cleanBase = "wallpaper";
        var destPath = Path.Combine(tempDir, $"{cleanBase}-{Guid.NewGuid():N}{ext}");

        await using var src = await resp.Content.ReadAsStreamAsync(ct);
        await using var dst = File.Create(destPath);
        await src.CopyToAsync(dst, ct);
        return destPath;
    }

    private sealed class ProgressStreamContent : HttpContent
    {
        private readonly Stream _source;
        private readonly long _length;
        private readonly IProgress<double>? _progress;

        public ProgressStreamContent(Stream source, long length, IProgress<double>? progress)
        {
            _source = source;
            _length = length;
            _progress = progress;
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            var buffer = new byte[65536];
            long uploaded = 0;
            int read;
            while ((read = await _source.ReadAsync(buffer, 0, buffer.Length)) > 0)
            {
                await stream.WriteAsync(buffer, 0, read);
                uploaded += read;
                if (_length > 0)
                    _progress?.Report(Math.Clamp((double)uploaded / _length * 100.0, 0, 100));
            }
            _progress?.Report(100);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _length;
            return true;
        }
    }

    [GeneratedRegex(@"^\[(?:wallpaper|pack|discover)\]\s*", RegexOptions.IgnoreCase)]
    private static partial Regex PrefixStripRegex();

    [GeneratedRegex(@"^(?<k>[A-Za-z ]{2,28}):\s*(?<v>.+)$")]
    private static partial Regex KeyValueLineRegex();

    [GeneratedRegex(@"https://[^\s""'<>)\]]+", RegexOptions.IgnoreCase)]
    private static partial Regex HttpsUrlRegex();

    [GeneratedRegex(@"!\[[^\]]*\]\((?<url>https://[^)\s]+)\)", RegexOptions.IgnoreCase)]
    private static partial Regex MarkdownImageRegex();

    [GeneratedRegex(@"<img[^>]+src=[""'](?<url>https://[^""']+)[""']", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlImgSrcRegex();
}
