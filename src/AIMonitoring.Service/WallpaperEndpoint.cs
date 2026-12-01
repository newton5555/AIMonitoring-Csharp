using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace AIMonitoring.Service;

/// <summary>Fixed local asset allowlist plus short-lived, read-only browser sessions.
/// The regular API never accepts these cookies. No filesystem paths or launch commands are exposed.</summary>
public sealed class WallpaperEndpoint(LocalApiAccess access, SnapshotPublisher publisher)
{
    private const string Cookie = "StellarSession";
    private const string Origin = "http://127.0.0.1:18765";
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);
    private readonly object _gate = new();
    private readonly Dictionary<string, DateTimeOffset> _sessions = new(StringComparer.Ordinal);
    private static readonly IReadOnlyDictionary<string, (string Name, string Type)> Assets =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["/wallpaper/"] = ("index.html", "text/html; charset=utf-8"),
            ["/wallpaper/index.html"] = ("index.html", "text/html; charset=utf-8"),
            ["/wallpaper/setup"] = ("setup.html", "text/html; charset=utf-8"),
            ["/wallpaper/style.css"] = ("style.css", "text/css; charset=utf-8"),
            ["/wallpaper/setup.css"] = ("setup.css", "text/css; charset=utf-8"),
            ["/wallpaper/wallpaper-config.js"] = ("wallpaper-config.js", "text/javascript; charset=utf-8"),
            ["/wallpaper/telemetry-adapter.js"] = ("telemetry-adapter.js", "text/javascript; charset=utf-8"),
            ["/wallpaper/renderer.js"] = ("renderer.js", "text/javascript; charset=utf-8"),
            ["/wallpaper/connection.js"] = ("connection.js", "text/javascript; charset=utf-8"),
            ["/wallpaper/setup.js"] = ("setup.js", "text/javascript; charset=utf-8"),
        };

    public async Task InvokeAsync(HttpContext context)
    {
        var req = context.Request;
        var res = context.Response;
        res.Headers.CacheControl = "no-store";
        res.Headers["X-Content-Type-Options"] = "nosniff";
        res.Headers["Referrer-Policy"] = "no-referrer";
        res.Headers["Content-Security-Policy"] = "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
        if (req.Host.Host != "127.0.0.1" || req.Host.Port != 18765 ||
            (req.Headers.TryGetValue("Origin", out var origin) && (origin.Count != 1 || origin[0] != Origin)) ||
            (req.Headers.TryGetValue("Sec-Fetch-Site", out var site) && (site.Count != 1 || site[0] is not ("same-origin" or "none"))))
        { res.StatusCode = 403; return; }
        var path = req.Path.Value ?? "";
        if (HttpMethods.IsGet(req.Method) && Assets.TryGetValue(path, out var asset))
        {
            await using var stream = typeof(WallpaperEndpoint).Assembly.GetManifestResourceStream("Stellar." + asset.Name);
            if (stream is null) { res.StatusCode = 404; return; }
            res.ContentType = asset.Type;
            await stream.CopyToAsync(res.Body, context.RequestAborted);
            return;
        }
        if (path is not ("/wallpaper/session" or "/wallpaper/disconnect" or "/wallpaper/telemetry"))
        { res.StatusCode = 404; return; }
        if (req.QueryString.HasValue || req.Headers["X-Stellar-Client"].ToString() != "1")
        { res.StatusCode = 403; return; }
        if (path == "/wallpaper/session" && HttpMethods.IsPost(req.Method))
        {
            if (req.Headers.Origin.ToString() != Origin) { res.StatusCode = 403; return; }
            if (!access.MatchesBearer(req.Headers.Authorization.ToString())) { res.StatusCode = 401; return; }
            var session = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            lock (_gate)
            {
                var now = DateTimeOffset.UtcNow;
                foreach (var expired in _sessions.Where(x => x.Value <= now).Select(x => x.Key).ToArray())
                    _sessions.Remove(expired);
                Revoke(req.Cookies[Cookie]);
                if (_sessions.Count >= 16) { res.StatusCode = 429; return; }
                _sessions[Hash(session)] = now + Lifetime;
            }
            res.Cookies.Append(Cookie, session, Options());
            res.StatusCode = 204;
            return;
        }
        if (path == "/wallpaper/disconnect" && HttpMethods.IsPost(req.Method))
        {
            if (req.Headers.Origin.ToString() != Origin) { res.StatusCode = 403; return; }
            lock (_gate) Revoke(req.Cookies[Cookie]);
            res.Cookies.Delete(Cookie, Options());
            res.StatusCode = 204;
            return;
        }
        if (path == "/wallpaper/telemetry" && HttpMethods.IsGet(req.Method))
        {
            var session = req.Cookies[Cookie];
            lock (_gate)
            {
                if (session is not { Length: 64 } || !_sessions.TryGetValue(Hash(session), out var until) || until <= DateTimeOffset.UtcNow)
                { res.StatusCode = 401; return; }
            }
            var frame = publisher.Latest;
            if (frame is null) { res.StatusCode = 503; return; }
            await res.WriteAsJsonAsync(frame, cancellationToken: context.RequestAborted);
            return;
        }
        res.StatusCode = 405;
    }
    private static CookieOptions Options() => new()
    {
        HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/wallpaper",
        MaxAge = Lifetime, IsEssential = true
        // HTTP loopback only; not a remote TLS deployment.
    };
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private void Revoke(string? session)
    {
        if (session is { Length: 64 }) _sessions.Remove(Hash(session));
    }
}
