namespace AliveWall.Core.Models;

public enum WallpaperType
{
    Video = 0,
    Gif = 1,
    Web = 2,
    WebUrl = 3,
    Image = 4,
    DepthPhoto = 5,
    Application = 6,
    VideoStream = 7
}

public static class WallpaperTypeExtensions
{
    public static string ToDisplayLabel(this WallpaperType type) => type switch
    {
        WallpaperType.Video => "Video",
        WallpaperType.Gif => "GIF",
        WallpaperType.Web => "Interactive Web",
        WallpaperType.WebUrl => "Web URL",
        WallpaperType.Image => "Photo",
        WallpaperType.DepthPhoto => "3D Depth Photo",
        WallpaperType.Application => "Application",
        WallpaperType.VideoStream => "Video Stream",
        _ => "Unknown"
    };

    public static string ToShortBadge(this WallpaperType type) => type switch
    {
        WallpaperType.Video => "VIDEO",
        WallpaperType.Gif => "GIF",
        WallpaperType.Web => "WEB",
        WallpaperType.WebUrl => "URL",
        WallpaperType.Image => "PHOTO",
        WallpaperType.DepthPhoto => "3D DEPTH",
        WallpaperType.Application => "APP",
        WallpaperType.VideoStream => "STREAM",
        _ => "MEDIA"
    };

    /// <summary>
    /// Maps Lively's numeric LivelyInfo.json Type enum:
    /// 0=app, 1=web, 2=webaudio, 3=url, 4=bizhawk, 5=unity, 6=godot,
    /// 7=video, 8=gif, 9=unityaudio, 10=videostream, 11=picture
    /// </summary>
    public static WallpaperType FromLivelyType(int livelyType) => livelyType switch
    {
        0 or 4 or 5 or 6 or 9 => WallpaperType.Application,
        1 or 2 => WallpaperType.Web,
        3 => WallpaperType.WebUrl,
        7 => WallpaperType.Video,
        8 => WallpaperType.Gif,
        10 => WallpaperType.VideoStream,
        11 => WallpaperType.Image,
        _ => WallpaperType.Web
    };

    public static int ToLivelyType(this WallpaperType type) => type switch
    {
        WallpaperType.Application => 0,
        WallpaperType.Web => 1,
        WallpaperType.WebUrl => 3,
        WallpaperType.Video => 7,
        WallpaperType.Gif => 8,
        WallpaperType.VideoStream => 10,
        WallpaperType.Image or WallpaperType.DepthPhoto => 11,
        _ => 1
    };

    public static WallpaperType FromString(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return WallpaperType.Web;
        return raw.Trim().ToLowerInvariant() switch
        {
            "video" or "mp4" or "mkv" or "webm" => WallpaperType.Video,
            "gif" or "webp" or "apng" => WallpaperType.Gif,
            "web" or "webaudio" or "html" => WallpaperType.Web,
            "url" or "weburl" => WallpaperType.WebUrl,
            "image" or "picture" or "photo" => WallpaperType.Image,
            "depth" or "depthphoto" => WallpaperType.DepthPhoto,
            "app" or "application" or "exe" or "unity" or "godot" => WallpaperType.Application,
            "videostream" or "stream" => WallpaperType.VideoStream,
            _ => WallpaperType.Web
        };
    }

    public static bool IsVideoLike(this WallpaperType type) =>
        type is WallpaperType.Video or WallpaperType.VideoStream;

    public static bool IsWebLike(this WallpaperType type) =>
        type is WallpaperType.Web or WallpaperType.WebUrl or WallpaperType.DepthPhoto or WallpaperType.Gif or WallpaperType.Image;
}
