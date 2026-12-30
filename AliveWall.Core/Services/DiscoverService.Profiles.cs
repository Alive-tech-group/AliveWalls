using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AliveWall.Core.Services;

public sealed class CreatorProfile
{
    public string Uid { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Handle { get; set; } = "";
    public string Bio { get; set; } = "";
    public string PhotoUrl { get; set; } = "";
    public string SocialLabel { get; set; } = "";
    public string SocialUrl { get; set; } = "";
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public static IReadOnlyList<string> SupportedSocialPlatforms { get; } =
    [
        "Telegram",
        "GitHub",
        "YouTube",
        "X / Twitter",
        "Instagram",
        "TikTok",
        "Discord",
        "Website"
    ];
}

public sealed record CreatorAuthState(
    bool IsSignedInWithGoogle,
    string Uid,
    string DisplayName,
    string PhotoUrl,
    CreatorProfile? Profile)
{
    public static CreatorAuthState Guest { get; } = new(false, "", "", "", null);
}

public sealed partial class DiscoverService
{
    public const string GoogleAuthBridgeUrl = "https://alivewall-discover.web.app/auth.html";
    public const string CreatorProfilesCollection = "creator_profiles";

    private static readonly HashSet<string> AllowedSocialLabels = new(StringComparer.Ordinal)
    {
        "", "Telegram", "GitHub", "YouTube", "X / Twitter", "Instagram", "TikTok", "Discord", "Website"
    };

    private readonly SemaphoreSlim _googleAuthLock = new(1, 1);
    private GoogleCreatorSession? _googleSession;

    public bool IsAdminModerator => _googleSession is { IsValid: true } s && IsAdminJwt(s.IdToken);

    private static bool IsAdminJwt(string? idToken)
    {
        if (string.IsNullOrWhiteSpace(idToken)) return false;
        try
        {
            var parts = idToken.Split('.');
            if (parts.Length < 2) return false;
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(payload));
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            bool verified = root.TryGetProperty("email_verified", out var v) && v.ValueKind == JsonValueKind.True;
            string email = root.TryGetProperty("email", out var e) ? (e.GetString() ?? "") : "";
            return verified && string.Equals(email, "eng.anas.rabie@gmail.com", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public CreatorAuthState CurrentCreator => _googleSession is { IsValid: true } s
        ? new CreatorAuthState(
            true,
            s.Uid,
            !string.IsNullOrWhiteSpace(s.Profile?.DisplayName) ? s.Profile.DisplayName : s.DisplayName,
            !string.IsNullOrWhiteSpace(s.Profile?.PhotoUrl) ? s.Profile.PhotoUrl : s.PhotoUrl,
            s.Profile)
        : CreatorAuthState.Guest;

    public event Action<CreatorAuthState>? CreatorAuthChanged;

    private string GoogleSessionPath => Path.Combine(Path.GetDirectoryName(_sessionPath)!, "creator-google-session.json");

    private static string FirestoreCreatorProfileDocUrl(string uid) =>
        $"https://firestore.googleapis.com/v1/projects/{FirebaseProjectId}/databases/(default)/documents/{CreatorProfilesCollection}/{Uri.EscapeDataString(uid)}";

    private static string FirestoreWallpaperDocUrl(string wallpaperId) =>
        $"https://firestore.googleapis.com/v1/projects/{FirebaseProjectId}/databases/(default)/documents/{FirestoreCollection}/{Uri.EscapeDataString(wallpaperId)}";

    private sealed class GoogleCreatorSession
    {
        public string Uid { get; set; } = "";
        public string IdToken { get; set; } = "";
        public string RefreshToken { get; set; } = "";
        public DateTime ExpiresAtUtc { get; set; }
        public string DisplayName { get; set; } = "";
        public string PhotoUrl { get; set; } = "";
        public CreatorProfile? Profile { get; set; }

        public bool IsValid => !string.IsNullOrWhiteSpace(Uid) && !string.IsNullOrWhiteSpace(RefreshToken);
    }

    /// <summary>
    /// Converts user-friendly social handles (e.g. "@mas_7er" for Telegram or "user" for GitHub)
    /// into strict HTTPS profile URLs validated by Firestore security rules.
    /// </summary>
    public static string NormalizeSocialUrl(string? socialLabel, string? rawInput)
    {
        var input = (rawInput ?? "").Trim();
        if (string.IsNullOrWhiteSpace(input)) return "";

        if (input.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return input;
        if (input.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            return "https://" + input[7..];

        string cleanHandle = input.TrimStart('@').Trim('/');
        if (input.Contains('.') && !input.Contains(' '))
            return "https://" + input.TrimStart('/');

        return (socialLabel ?? "").Trim() switch
        {
            "Telegram" => $"https://t.me/{cleanHandle}",
            "GitHub" => $"https://github.com/{cleanHandle}",
            "YouTube" => $"https://youtube.com/@{cleanHandle}",
            "X / Twitter" => $"https://x.com/{cleanHandle}",
            "Instagram" => $"https://instagram.com/{cleanHandle}",
            "TikTok" => $"https://tiktok.com/@{cleanHandle}",
            "Discord" => $"https://discord.gg/{cleanHandle}",
            _ => "https://" + cleanHandle
        };
    }

    public static string NormalizeHandle(string? rawHandle)
    {
        var s = (rawHandle ?? "").Trim();
        if (string.IsNullOrWhiteSpace(s)) return "";
        if (!s.StartsWith('@')) s = "@" + s;
        return s.Length > 32 ? s[..32] : s;
    }

    public async Task<CreatorAuthState> TryRestoreGoogleSessionAsync(CancellationToken ct = default)
    {
        await _googleAuthLock.WaitAsync(ct);
        try
        {
            if (_googleSession is null && File.Exists(GoogleSessionPath))
            {
                try
                {
                    _googleSession = JsonSerializer.Deserialize<GoogleCreatorSession>(
                        File.ReadAllText(GoogleSessionPath), JsonOptions);
                }
                catch { _googleSession = null; }
            }

            if (_googleSession is null || !_googleSession.IsValid)
                return CreatorAuthState.Guest;

            if (_googleSession.ExpiresAtUtc <= DateTime.UtcNow.AddMinutes(2))
            {
                var refreshed = await RefreshFirebaseTokenAsync(_googleSession.RefreshToken, ct);
                if (refreshed is null)
                {
                    _googleSession = null;
                    DeleteGoogleSessionQuietly();
                    CreatorAuthChanged?.Invoke(CreatorAuthState.Guest);
                    return CreatorAuthState.Guest;
                }

                _googleSession.IdToken = refreshed.IdToken;
                _googleSession.RefreshToken = refreshed.RefreshToken;
                _googleSession.ExpiresAtUtc = refreshed.ExpiresAtUtc;
                SaveGoogleSessionQuietly(_googleSession);
            }

            // Refresh latest profile from Firestore in background-safe manner
            var remoteProfile = await FetchCreatorProfileWithTokenAsync(_googleSession.Uid, _googleSession.IdToken, ct);
            if (remoteProfile is not null)
            {
                _googleSession.Profile = remoteProfile;
                SaveGoogleSessionQuietly(_googleSession);
            }

            var state = CurrentCreator;
            CreatorAuthChanged?.Invoke(state);
            return state;
        }
        catch
        {
            return CurrentCreator;
        }
        finally
        {
            _googleAuthLock.Release();
        }
    }

    /// <summary>
    /// Opens the user's real browser to the official AliveWall Google Sign-In bridge on Firebase Hosting,
    /// waits for the secure localhost loopback POST callback, persists the session, and loads/initializes
    /// the creator's Firestore profile.
    /// </summary>
    public async Task<CreatorAuthState> SignInWithGoogleAsync(CancellationToken ct = default)
    {
        int port = AllocateFreeLoopbackPort();
        string stateToken = Guid.NewGuid().ToString("N");

        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://localhost:{port}/");
        listener.Start();

        string authUrl = $"{GoogleAuthBridgeUrl}?port={port}&state={Uri.EscapeDataString(stateToken)}";
        Process.Start(new ProcessStartInfo(authUrl) { UseShellExecute = true });

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromMinutes(3));

        HttpListenerContext ctx;
        try
        {
            while (true)
            {
                var getCtxTask = listener.GetContextAsync();
                ctx = await getCtxTask.WaitAsync(timeoutCts.Token);

                if (ctx.Request.HttpMethod.Equals("POST", StringComparison.OrdinalIgnoreCase) &&
                    (ctx.Request.Url?.AbsolutePath.Equals("/callback", StringComparison.OrdinalIgnoreCase) ?? false))
                {
                    break;
                }

                // Ignore favicon/preflight requests while waiting for the real POST callback
                ctx.Response.StatusCode = 204;
                ctx.Response.Close();
            }
        }
        catch (OperationCanceledException)
        {
            throw new OperationCanceledException("Google Sign-In timed out or was cancelled.");
        }

        string formBody;
        using (var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding ?? Encoding.UTF8))
            formBody = await reader.ReadToEndAsync(ct);

        var form = ParseFormUrlEncoded(formBody);
        form.TryGetValue("state", out var returnedState);
        form.TryGetValue("uid", out var uid);
        form.TryGetValue("idToken", out var idToken);
        form.TryGetValue("refreshToken", out var refreshToken);
        form.TryGetValue("displayName", out var displayName);
        form.TryGetValue("photoURL", out var photoUrl);

        if (!string.Equals(returnedState, stateToken, StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(uid) ||
            string.IsNullOrWhiteSpace(idToken) ||
            string.IsNullOrWhiteSpace(refreshToken))
        {
            WriteLoopbackHtmlResponse(ctx.Response, 400, "Sign-In Failed", "Invalid sign-in response. Please try again from AliveWall.");
            throw new InvalidOperationException("Google Sign-In returned an invalid or incomplete response.");
        }

        string safeName = string.IsNullOrWhiteSpace(displayName) ? "AliveWall Creator" : displayName.Trim();
        WriteLoopbackHtmlResponse(
            ctx.Response,
            200,
            "Signed in to AliveWall!",
            $"Welcome, {WebUtility.HtmlEncode(safeName)}! You can close this tab and return to AliveWall.");

        var session = new GoogleCreatorSession
        {
            Uid = uid.Trim(),
            IdToken = idToken.Trim(),
            RefreshToken = refreshToken.Trim(),
            ExpiresAtUtc = DateTime.UtcNow.AddMinutes(55),
            DisplayName = safeName,
            PhotoUrl = (photoUrl ?? "").Trim()
        };

        await _googleAuthLock.WaitAsync(ct);
        try
        {
            var existingProfile = await FetchCreatorProfileWithTokenAsync(session.Uid, session.IdToken, ct);
            session.Profile = existingProfile ?? new CreatorProfile
            {
                Uid = session.Uid,
                DisplayName = safeName.Length > 50 ? safeName[..50] : safeName,
                PhotoUrl = session.PhotoUrl
            };

            _googleSession = session;
            SaveGoogleSessionQuietly(session);

            // Auto-create initial Firestore creator profile on first Google Sign-In so their profile is immediately discoverable
            if (existingProfile is null)
            {
                try
                {
                    await CommitCreatorProfileCoreAsync(session, session.Profile, ct);
                }
                catch { /* User can still edit & save profile in the Profile dialog */ }
            }

            var authState = CurrentCreator;
            CreatorAuthChanged?.Invoke(authState);
            return authState;
        }
        finally
        {
            _googleAuthLock.Release();
        }
    }

    public void SignOutGoogle()
    {
        _googleSession = null;
        DeleteGoogleSessionQuietly();
        CreatorAuthChanged?.Invoke(CreatorAuthState.Guest);
    }

    public async Task<CreatorProfile> SaveCreatorProfileAsync(CreatorProfile profile, CancellationToken ct = default)
    {
        var session = await EnsureValidGoogleSessionAsync(ct)
            ?? throw new InvalidOperationException("Please sign in with Google first to save your Creator Profile.");

        string displayName = (profile.DisplayName ?? "").Trim();
        if (displayName.Length < 2)
            throw new InvalidOperationException("Display name must be at least 2 characters.");
        if (displayName.Length > 50) displayName = displayName[..50];

        string handle = NormalizeHandle(profile.Handle);
        if (!string.IsNullOrEmpty(handle) && !CreatorHandleRegex().IsMatch(handle))
            throw new InvalidOperationException("Handle may only contain letters, numbers, dots, underscores, or hyphens (2–31 chars).");

        string bio = (profile.Bio ?? "").Trim();
        if (bio.Length > 180) bio = bio[..180];

        string photoUrl = (profile.PhotoUrl ?? "").Trim();
        if (string.IsNullOrEmpty(photoUrl)) photoUrl = session.PhotoUrl;
        if (!string.IsNullOrEmpty(photoUrl) &&
            (!Uri.TryCreate(photoUrl, UriKind.Absolute, out var pu) || pu.Scheme != Uri.UriSchemeHttps || photoUrl.Length > 500))
        {
            photoUrl = "";
        }

        string socialLabel = (profile.SocialLabel ?? "").Trim();
        if (!AllowedSocialLabels.Contains(socialLabel)) socialLabel = "";

        string socialUrl = NormalizeSocialUrl(socialLabel, profile.SocialUrl);
        if (string.IsNullOrEmpty(socialUrl))
        {
            socialLabel = "";
        }
        else
        {
            if (string.IsNullOrEmpty(socialLabel)) socialLabel = "Website";
            if (!Uri.TryCreate(socialUrl, UriKind.Absolute, out var su) ||
                su.Scheme != Uri.UriSchemeHttps ||
                !string.IsNullOrEmpty(su.UserInfo) ||
                socialUrl.Length > 300)
            {
                throw new InvalidOperationException("Social media link must be a valid HTTPS URL (e.g. https://t.me/username).");
            }
        }

        var normalized = new CreatorProfile
        {
            Uid = session.Uid,
            DisplayName = displayName,
            Handle = handle,
            Bio = bio,
            PhotoUrl = photoUrl,
            SocialLabel = socialLabel,
            SocialUrl = socialUrl,
            UpdatedAtUtc = DateTime.UtcNow
        };

        await CommitCreatorProfileCoreAsync(session, normalized, ct);

        session.Profile = normalized;
        session.DisplayName = displayName;
        if (!string.IsNullOrEmpty(photoUrl)) session.PhotoUrl = photoUrl;
        SaveGoogleSessionQuietly(session);

        CreatorAuthChanged?.Invoke(CurrentCreator);
        return normalized;
    }

    public async Task<CreatorProfile?> GetCreatorProfileAsync(string uid, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(uid)) return null;
        var token = await GetBestReadTokenAsync(ct);
        return await FetchCreatorProfileWithTokenAsync(uid.Trim(), token, ct);
    }

    public async Task DeleteMyWallpaperAsync(string wallpaperId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(wallpaperId))
            throw new ArgumentException("Wallpaper ID is required.", nameof(wallpaperId));

        var session = await EnsureValidGoogleSessionAsync(ct)
            ?? throw new InvalidOperationException("Sign in with Google to delete your published wallpapers.");

        using var req = new HttpRequestMessage(HttpMethod.Delete, FirestoreWallpaperDocUrl(wallpaperId.Trim()));
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.IdToken);

        using var resp = await Http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Could not delete wallpaper (HTTP {(int)resp.StatusCode}). You can only delete wallpapers you published with this Google account or as an admin.");
    }

    private async Task<GoogleCreatorSession?> EnsureValidGoogleSessionAsync(CancellationToken ct)
    {
        await _googleAuthLock.WaitAsync(ct);
        try
        {
            if (_googleSession is null && File.Exists(GoogleSessionPath))
            {
                try
                {
                    _googleSession = JsonSerializer.Deserialize<GoogleCreatorSession>(
                        File.ReadAllText(GoogleSessionPath), JsonOptions);
                }
                catch { _googleSession = null; }
            }

            if (_googleSession is null || !_googleSession.IsValid)
                return null;

            if (_googleSession.ExpiresAtUtc <= DateTime.UtcNow.AddMinutes(2))
            {
                var refreshed = await RefreshFirebaseTokenAsync(_googleSession.RefreshToken, ct);
                if (refreshed is null)
                {
                    _googleSession = null;
                    DeleteGoogleSessionQuietly();
                    CreatorAuthChanged?.Invoke(CreatorAuthState.Guest);
                    return null;
                }

                _googleSession.IdToken = refreshed.IdToken;
                _googleSession.RefreshToken = refreshed.RefreshToken;
                _googleSession.ExpiresAtUtc = refreshed.ExpiresAtUtc;
                SaveGoogleSessionQuietly(_googleSession);
            }

            return _googleSession;
        }
        finally
        {
            _googleAuthLock.Release();
        }
    }

    private async Task<string> GetBestReadTokenAsync(CancellationToken ct)
    {
        var google = await EnsureValidGoogleSessionAsync(ct);
        if (google is not null && !string.IsNullOrWhiteSpace(google.IdToken))
            return google.IdToken;
        var anon = await EnsureAnonymousSessionAsync(ct);
        return anon.IdToken;
    }

    private static async Task CommitCreatorProfileCoreAsync(
        GoogleCreatorSession session,
        CreatorProfile profile,
        CancellationToken ct)
    {
        string docPath = $"projects/{FirebaseProjectId}/databases/(default)/documents/{CreatorProfilesCollection}/{session.Uid}";
        var payload = new
        {
            writes = new[]
            {
                new
                {
                    update = new
                    {
                        name = docPath,
                        fields = new Dictionary<string, object>
                        {
                            ["uid"] = new { stringValue = session.Uid },
                            ["displayName"] = new { stringValue = profile.DisplayName },
                            ["handle"] = new { stringValue = profile.Handle },
                            ["bio"] = new { stringValue = profile.Bio },
                            ["photoUrl"] = new { stringValue = profile.PhotoUrl },
                            ["socialLabel"] = new { stringValue = profile.SocialLabel },
                            ["socialUrl"] = new { stringValue = profile.SocialUrl }
                        }
                    },
                    updateTransforms = new[]
                    {
                        new { fieldPath = "updatedAt", setToServerValue = "REQUEST_TIME" }
                    }
                }
            }
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, FirestoreCommitUrl)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.IdToken);

        using var resp = await Http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Could not save Creator Profile (HTTP {(int)resp.StatusCode}).");
    }

    private static async Task<CreatorProfile?> FetchCreatorProfileWithTokenAsync(string uid, string idToken, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, FirestoreCreatorProfileDocUrl(uid));
            if (!string.IsNullOrWhiteSpace(idToken))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", idToken);

            using var resp = await Http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return null;

            var json = await resp.Content.ReadAsStringAsync(ct);
            return ParseCreatorProfileDocumentJson(json);
        }
        catch
        {
            return null;
        }
    }

    public static CreatorProfile? ParseCreatorProfileDocumentJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("fields", out var fields) || fields.ValueKind != JsonValueKind.Object)
            return null;

        string uid = ReadFsString(fields, "uid");
        string displayName = ReadFsString(fields, "displayName");
        if (string.IsNullOrWhiteSpace(uid) || string.IsNullOrWhiteSpace(displayName))
            return null;

        return new CreatorProfile
        {
            Uid = uid,
            DisplayName = displayName,
            Handle = ReadFsString(fields, "handle"),
            Bio = ReadFsString(fields, "bio"),
            PhotoUrl = ReadFsString(fields, "photoUrl"),
            SocialLabel = ReadFsString(fields, "socialLabel"),
            SocialUrl = ReadFsString(fields, "socialUrl"),
            UpdatedAtUtc = ReadFsTimestamp(fields, "updatedAt")
        };
    }

    private void SaveGoogleSessionQuietly(GoogleCreatorSession session)
    {
        try
        {
            var dir = Path.GetDirectoryName(GoogleSessionPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(GoogleSessionPath, JsonSerializer.Serialize(session));
        }
        catch { }
    }

    private void DeleteGoogleSessionQuietly()
    {
        try
        {
            if (File.Exists(GoogleSessionPath)) File.Delete(GoogleSessionPath);
        }
        catch { }
    }

    private static int AllocateFreeLoopbackPort()
    {
        using var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        return ((IPEndPoint)tcp.LocalEndpoint).Port;
    }

    private static Dictionary<string, string> ParseFormUrlEncoded(string body)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(body)) return map;
        foreach (var pair in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=');
            if (eq <= 0) continue;
            var k = Uri.UnescapeDataString(pair[..eq].Replace('+', ' '));
            var v = Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' '));
            map[k] = v;
        }
        return map;
    }

    private static void WriteLoopbackHtmlResponse(HttpListenerResponse response, int statusCode, string heading, string message)
    {
        try
        {
            string html = $$"""
                <!DOCTYPE html>
                <html>
                <head>
                  <meta charset="utf-8" />
                  <title>{{heading}}</title>
                  <style>
                    body { min-height:100vh; margin:0; display:grid; place-items:center; background:#0b0a18; color:#f3f4f8; font-family:"Segoe UI",system-ui,sans-serif; }
                    .box { background:#18162e; border:1px solid rgba(255,255,255,.12); border-radius:16px; padding:32px 36px; text-align:center; max-width:420px; box-shadow:0 20px 50px rgba(0,0,0,.5); }
                    h1 { margin:0 0 10px; font-size:21px; }
                    p { margin:0; color:#b6bad3; font-size:14px; line-height:1.5; }
                  </style>
                </head>
                <body>
                  <div class="box">
                    <h1>{{heading}}</h1>
                    <p>{{message}}</p>
                  </div>
                </body>
                </html>
                """;
            var bytes = Encoding.UTF8.GetBytes(html);
            response.StatusCode = statusCode;
            response.ContentType = "text/html; charset=utf-8";
            response.ContentLength64 = bytes.Length;
            response.OutputStream.Write(bytes, 0, bytes.Length);
            response.OutputStream.Close();
        }
        catch { }
    }

    [GeneratedRegex(@"^@?[a-zA-Z0-9._-]{2,31}$")]
    private static partial Regex CreatorHandleRegex();
}
