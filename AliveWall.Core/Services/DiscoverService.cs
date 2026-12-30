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
    public string Description { get; set; } = "";
    public string Category { get; set; } = WallpaperCategories.AbstractFluid;
    public string TypeLabel { get; set; } = "WEB";
    public string? PreviewUrl { get; set; }
    public string DownloadUrl { get; set; } = "";
    public string? SizeLabel { get; set; }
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

/// <summary>
/// Connects to https://github.com/Alive-tech-group/AliveWalls to discover &amp; install both:
/// 1. Official curated packs from discover/wallpapers.json (main branch)
/// 2. Open Community submissions from GitHub Issues labeled "discover"
/// Strictly filters out executable file extensions so community submissions stay safe.
/// </summary>
public sealed partial class DiscoverService
{
    public const string RepositoryUrl = "https://github.com/Alive-tech-group/AliveWalls";
    public const string CatalogUrl = "https://raw.githubusercontent.com/Alive-tech-group/AliveWalls/main/discover/wallpapers.json";
    public const string CommunityIssuesApiUrl = "https://api.github.com/repos/Alive-tech-group/AliveWalls/issues?labels=discover&state=open&per_page=50&sort=updated";
    public const string SubmitIssueBaseUrl = "https://github.com/Alive-tech-group/AliveWalls/issues/new";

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

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp"
    };

    private static readonly HttpClient Http = CreateClient();
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private DiscoverCatalogResult? _lastResult;

    public DiscoverCatalogResult? LastResult => _lastResult;

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(14) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("AliveWall/1.0 (+https://github.com/Alive-tech-group/AliveWalls)");
        c.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
        return c;
    }

    public static bool IsSafeDownloadUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;

        string ext = Path.GetExtension(uri.AbsolutePath);
        if (!string.IsNullOrEmpty(ext) && BlockedDangerousExtensions.Contains(ext))
            return false;

        // Allow known wallpaper extensions OR GitHub user-attachments CDN URLs (extensionless signed blob links)
        if (!string.IsNullOrEmpty(ext) && AllowedPackageExtensions.Contains(ext))
            return true;

        bool isGitHubAttachment =
            uri.Host.EndsWith("github.com", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith("githubusercontent.com", StringComparison.OrdinalIgnoreCase);
        return isGitHubAttachment && string.IsNullOrEmpty(ext);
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
        var officialTask = FetchOfficialManifestAsync(ct);
        var communityTask = FetchCommunityIssuesAsync(ct);

        await Task.WhenAll(officialTask, communityTask);

        var (officialItems, officialFound, officialError) = officialTask.Result;
        var (communityItems, communityFound, communityError) = communityTask.Result;

        var combined = new List<DiscoverWallpaperEntry>(officialItems.Count + communityItems.Count);
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in officialItems)
        {
            if (seenUrls.Add(item.DownloadUrl))
                combined.Add(item);
        }

        foreach (var item in communityItems)
        {
            if (seenUrls.Add(item.DownloadUrl))
                combined.Add(item);
        }

        bool hasFeed = officialFound || communityFound;
        string statusMsg;
        if (combined.Count > 0)
        {
            statusMsg = $"Loaded {combined.Count} pack{(combined.Count == 1 ? "" : "s")} ({officialItems.Count} official, {communityItems.Count} community).";
        }
        else if (hasFeed)
        {
            statusMsg = "No community or official packs published yet — click \"Submit Wallpaper\" to share the very first one!";
        }
        else
        {
            statusMsg = $"Could not reach GitHub ({officialError ?? communityError ?? "network unavailable"}).";
        }

        var result = new DiscoverCatalogResult(combined, hasFeed, statusMsg, DateTime.UtcNow);
        _lastResult = result;
        return result;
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
            // Skip pull requests returned by GitHub's issues endpoint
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
            // Fall back to any image URL in the issue body that isn't identical to a .zip download link
            var candidateImg = ExtractFirstImageUrl(body);
            if (!string.IsNullOrWhiteSpace(candidateImg))
                previewUrl = candidateImg;
            else if (IsImageUrl(downloadUrl))
                previewUrl = downloadUrl;
        }

        if (string.IsNullOrWhiteSpace(format))
        {
            string ext = Path.GetExtension(new Uri(downloadUrl).AbsolutePath).ToLowerInvariant();
            format = ext switch
            {
                ".mp4" or ".mkv" or ".webm" or ".mov" or ".m4v" => "VIDEO",
                ".gif" or ".webp" => "GIF",
                ".png" or ".jpg" or ".jpeg" or ".bmp" => "PHOTO",
                _ => "WEB"
            };
        }
        else
        {
            format = format.ToUpperInvariant();
        }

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
                // Support simple "Key: Value" fallback lines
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
        if (s.Equals("_No response_", StringComparison.OrdinalIgnoreCase))
            return "";
        return s;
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

        // Prioritize explicit markdown links [file.zip](https://...) or direct https URLs
        foreach (Match m in HttpsUrlRegex().Matches(text))
        {
            var url = TrimUrlPunctuation(m.Value);
            if (!IsSafeDownloadUrl(url)) continue;

            // Prefer non-image archives/videos first when scanning the full body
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

        // Check Markdown image syntax ![alt](url) or <img src="url"> first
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

        using var resp = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        // Infer extension from Content-Disposition or Content-Type for GitHub user-attachments links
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