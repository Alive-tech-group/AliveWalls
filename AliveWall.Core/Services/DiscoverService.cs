using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace AliveWall.Core.Services;

public sealed class DiscoverWallpaperEntry
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Author { get; set; } = "Alive Tech Group";
    public string Description { get; set; } = "";
    public string TypeLabel { get; set; } = "WEB";
    public string? PreviewUrl { get; set; }
    public string DownloadUrl { get; set; } = "";
    public string? SizeLabel { get; set; }
    public string[] Tags { get; set; } = [];
}

public sealed record DiscoverCatalogResult(
    IReadOnlyList<DiscoverWallpaperEntry> Items,
    bool HasPublishedFeed,
    string StatusMessage);

/// <summary>
/// Connects cleanly to https://github.com/Alive-tech-group/AliveWalls to discover
/// and download official &amp; community wallpaper packs on demand.
/// </summary>
public sealed class DiscoverService
{
    public const string RepositoryUrl = "https://github.com/Alive-tech-group/AliveWalls";
    public const string CatalogUrl = "https://raw.githubusercontent.com/Alive-tech-group/AliveWalls/main/discover/wallpapers.json";

    private static readonly HttpClient Http = CreateClient();
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("AliveWall/1.0 (+https://github.com/Alive-tech-group/AliveWalls)");
        return c;
    }

    public async Task<DiscoverCatalogResult> FetchCatalogAsync(CancellationToken ct = default)
    {
        try
        {
            using var resp = await Http.GetAsync(CatalogUrl, ct);
            if (resp.StatusCode == HttpStatusCode.NotFound)
            {
                return new DiscoverCatalogResult(
                    [],
                    HasPublishedFeed: false,
                    "No packs published yet on Alive-tech-group/AliveWalls. Once discover/wallpapers.json is added, packs will show up right here.");
            }

            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadAsStringAsync(ct);
            var items = JsonSerializer.Deserialize<List<DiscoverWallpaperEntry>>(json, JsonOptions) ?? [];

            return new DiscoverCatalogResult(
                items.Where(i => !string.IsNullOrWhiteSpace(i.DownloadUrl) && !string.IsNullOrWhiteSpace(i.Title)).ToList(),
                HasPublishedFeed: true,
                items.Count > 0 ? $"Loaded {items.Count} pack(s) from AliveWalls." : "Catalog is empty.");
        }
        catch (OperationCanceledException)
        {
            return new DiscoverCatalogResult([], false, "Request timed out.");
        }
        catch (Exception ex)
        {
            return new DiscoverCatalogResult([], false, $"Could not reach GitHub ({ex.Message}).");
        }
    }

    public async Task<string> DownloadPackageAsync(string downloadUrl, string? fileNameHint = null, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new InvalidOperationException("Unsupported download URL.");
        }

        var ext = Path.GetExtension(uri.AbsolutePath);
        if (string.IsNullOrWhiteSpace(ext))
            ext = Path.GetExtension(fileNameHint ?? "") is { Length: > 0 } e ? e : ".zip";

        var tempDir = Path.Combine(Path.GetTempPath(), "AliveWall-Discover");
        Directory.CreateDirectory(tempDir);
        var cleanBase = string.Concat((fileNameHint ?? "wallpaper").Where(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_'));
        if (string.IsNullOrWhiteSpace(cleanBase)) cleanBase = "wallpaper";
        var destPath = Path.Combine(tempDir, $"{cleanBase}-{Guid.NewGuid():N}{ext}");

        using var resp = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        await using var src = await resp.Content.ReadAsStreamAsync(ct);
        await using var dst = File.Create(destPath);
        await src.CopyToAsync(dst, ct);
        return destPath;
    }
}
