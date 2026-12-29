using System.Text.Json.Serialization;

namespace AliveWall.Core.Models;

public static class WallpaperCategories
{
    public const string SpaceSciFi = "Space & Sci-Fi";
    public const string NatureAmbient = "Nature & Ambient";
    public const string AbstractFluid = "Abstract & Fluid";
    public const string Interactive3D = "3D & Interactive";
    public const string AudioHud = "Audio & HUD";
    public const string CyberRetro = "Cyber & Retro";

    public static IReadOnlyList<string> StandardCategories { get; } =
    [
        SpaceSciFi,
        NatureAmbient,
        AbstractFluid,
        Interactive3D,
        AudioHud,
        CyberRetro
    ];

    // Explicit curated classification of all 58 built-in wallpapers
    private static readonly Dictionary<string, string> BuiltInSlugMap = new(StringComparer.OrdinalIgnoreCase)
    {
        // Space & Sci-Fi (8)
        ["lively-galaxy-atlas"] = SpaceSciFi,
        ["lively-gargantua"] = SpaceSciFi,
        ["lively-solar-system"] = SpaceSciFi,
        ["lively-warp-stream"] = SpaceSciFi,
        ["lively-frame-tunnel"] = SpaceSciFi,
        ["lively-polygon-run"] = SpaceSciFi,
        ["lively-holo-insects"] = SpaceSciFi,
        ["lively-periodic-table"] = SpaceSciFi,

        // Nature & Ambient (12)
        ["aurora-flow"] = NatureAmbient,
        ["lively-aurora-borealis"] = NatureAmbient,
        ["lively-rain"] = NatureAmbient,
        ["lively-rainy-window"] = NatureAmbient,
        ["lively-steam-glass"] = NatureAmbient,
        ["lively-four-seasons-tree"] = NatureAmbient,
        ["lively-night-garden"] = NatureAmbient,
        ["lively-glowwood"] = NatureAmbient,
        ["lively-lantern-sky"] = NatureAmbient,
        ["lively-candle-light"] = NatureAmbient,
        ["lively-the-hill"] = NatureAmbient,
        ["lively-medusae"] = NatureAmbient,

        // Abstract & Fluid (13)
        ["interactive-fluid"] = AbstractFluid,
        ["lively-fluids"] = AbstractFluid,
        ["lively-aura"] = AbstractFluid,
        ["lively-bubble-drift"] = AbstractFluid,
        ["lively-thermal-flow"] = AbstractFluid,
        ["lively-reeded-glass"] = AbstractFluid,
        ["lively-kaleidoscope"] = AbstractFluid,
        ["lively-echo-rings"] = AbstractFluid,
        ["lively-particle-field"] = AbstractFluid,
        ["lively-light-painting"] = AbstractFluid,
        ["lively-light-tubes"] = AbstractFluid,
        ["lively-triangles-light"] = AbstractFluid,
        ["lively-wisps"] = AbstractFluid,

        // 3D & Interactive (9)
        ["parallax-horizon"] = Interactive3D,
        ["lively-ferrofluid"] = Interactive3D,
        ["lively-glass-prism"] = Interactive3D,
        ["lively-glossy-spheres"] = Interactive3D,
        ["lively-material-burst"] = Interactive3D,
        ["lively-rubik-s-cube"] = Interactive3D,
        ["lively-water-sphere"] = Interactive3D,
        ["lively-wire-spider"] = Interactive3D,
        ["lively-parallax-js"] = Interactive3D,

        // Audio & HUD (8)
        ["alive-hud"] = AudioHud,
        ["neon-pulse"] = AudioHud,
        ["lively-field-tracker"] = AudioHud,
        ["lively-simple-system"] = AudioHud,
        ["lively-living-room"] = AudioHud,
        ["lively-music-tunnel"] = AudioHud,
        ["lively-music-tv-lq"] = AudioHud,
        ["lively-turntable"] = AudioHud,

        // Cyber & Retro (8)
        ["matrix-rain"] = CyberRetro,
        ["lively-matrix-rain-customizable"] = CyberRetro,
        ["lively-ascii-bloom"] = CyberRetro,
        ["lively-digital-forest"] = CyberRetro,
        ["lively-dither-drift"] = CyberRetro,
        ["lively-dot-matrix"] = CyberRetro,
        ["lively-laser-kitty"] = CyberRetro,
        ["lively-neon-skyline"] = CyberRetro
    };

    public static bool TryGetBuiltInCategory(string? idOrSlug, out string category)
    {
        category = "";
        if (string.IsNullOrWhiteSpace(idOrSlug)) return false;

        var key = idOrSlug.Trim();
        if (BuiltInSlugMap.TryGetValue(key, out var found))
        {
            category = found;
            return true;
        }

        if (key.StartsWith("builtin-", StringComparison.OrdinalIgnoreCase) &&
            BuiltInSlugMap.TryGetValue(key["builtin-".Length..], out found))
        {
            category = found;
            return true;
        }

        return false;
    }

    public static string InferDefaultCategory(
        string? idOrSlug,
        string? title,
        string? desc,
        WallpaperType type,
        string? arguments = null)
    {
        if (TryGetBuiltInCategory(idOrSlug, out var builtInCat))
            return builtInCat;

        if (type == WallpaperType.DepthPhoto)
            return Interactive3D;

        string text = $"{title} {desc}".ToLowerInvariant();

        if (ContainsAny(text, "galaxy", "space", "planet", "solar", "nebula", "starfield", "black hole", "cosmos", "orbit", "hyperspace", "sci-fi"))
            return SpaceSciFi;

        if (ContainsAny(text, "aurora", "rain", "forest", "tree", "nature", "garden", "ocean", "water", "sea", "sky", "mountain", "cloud", "candle", "weather", "sunset"))
            return NatureAmbient;

        if (ContainsAny(text, "matrix", "cyber", "neon", "retro", "ascii", "pixel", "glitch", "dither", "synth", "tokyo"))
            return CyberRetro;

        if (ContainsAny(text, "clock", "hud", "dashboard", "music", "audio", "visualizer", "spectrum", "turntable", "system"))
            return AudioHud;

        if (ContainsAny(text, "3d", "cube", "sphere", "prism", "parallax", "ferrofluid", "depth"))
            return Interactive3D;

        if (arguments?.Contains("--system-information", StringComparison.OrdinalIgnoreCase) == true)
            return AudioHud;

        return AbstractFluid;
    }

    private static bool ContainsAny(string haystack, params string[] needles)
    {
        foreach (var n in needles)
        {
            if (haystack.Contains(n, StringComparison.Ordinal))
                return true;
        }
        return false;
    }
}

/// <summary>
/// Compatible with Lively Wallpaper's LivelyInfo.json format.
/// </summary>
public class LivelyInfoModel
{
    public string AppVersion { get; set; } = "1.0.0";
    public string Title { get; set; } = "Untitled Wallpaper";
    public string? Thumbnail { get; set; }
    public string? Preview { get; set; }
    public string? Desc { get; set; }
    public string? Author { get; set; }
    public string? License { get; set; }
    public string? Contact { get; set; }
    public int Type { get; set; } = 1;
    public string FileName { get; set; } = "index.html";
    public string? Arguments { get; set; }
    public bool IsAbsolutePath { get; set; }
    public string? Id { get; set; }
    public string? Category { get; set; }
    public List<string>? Tags { get; set; }
    public string? AccentHex { get; set; }
    public int Version { get; set; } = 1;
}

public class WallpaperItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "Untitled Wallpaper";
    public string Author { get; set; } = "Local";
    public string Description { get; set; } = "";
    public string Category { get; set; } = WallpaperCategories.AbstractFluid;
    public WallpaperType Type { get; set; } = WallpaperType.Web;
    public string FolderPath { get; set; } = "";
    public string SourcePath { get; set; } = "";
    public string? ThumbnailPath { get; set; }
    public string? PreviewPath { get; set; }
    public string? PropertiesPath { get; set; }
    public string? Arguments { get; set; }
    public bool IsBuiltIn { get; set; }
    public string AccentHex { get; set; } = "#5C76FF";
    public double DepthStrength { get; set; } = 0.035;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [JsonIgnore]
    public bool HasAnimatedPreview =>
        !string.IsNullOrEmpty(PreviewPath) && File.Exists(PreviewPath);

    [JsonIgnore]
    public bool HasProperties =>
        !string.IsNullOrEmpty(PropertiesPath) && File.Exists(PropertiesPath);

    [JsonIgnore]
    public bool UsesAudio =>
        Arguments?.Contains("--audio", StringComparison.OrdinalIgnoreCase) == true;

    [JsonIgnore]
    public bool UsesSystemInfo =>
        Arguments?.Contains("--system-information", StringComparison.OrdinalIgnoreCase) == true;

    [JsonIgnore]
    public bool UsesNowPlaying =>
        Arguments?.Contains("--system-nowplaying", StringComparison.OrdinalIgnoreCase) == true;

    [JsonIgnore]
    public bool IsVideo => Type.IsVideoLike();

    [JsonIgnore]
    public string TypeBadge => Type.ToShortBadge();
}