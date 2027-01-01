using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace AIMonitoring.Service;

/// <summary>Fixed local asset allowlist plus short-lived, read-only browser sessions.
/// The regular API never accepts these cookies. Refresh runs the fixed Antigravity quota query.</summary>
public sealed class WallpaperEndpoint(LocalApiAccess access, SnapshotPublisher publisher, WallpaperPairing pairing, WallpaperSessionStore sessions, WallpaperRuntimeUiState ui,
    AntigravityQuotaRefresh antigravity, HistoryEndpoint history, ILogger<WallpaperEndpoint>? logger = null)
{
    private static readonly string VersionMarker =
        $"/wallpaper/presence-{typeof(WallpaperEndpoint).Assembly.GetName().Version!.ToString(3)}.svg";
    private int _telemetrySeen;
    private int _versionSeen;
    private int _telemetryRejected;
    private const string Cookie = "StellarSession";
    private const string Origin = "http://127.0.0.1:18765";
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
            ["/wallpaper/stellar-events.js"] = ("stellar-events.js", "text/javascript; charset=utf-8"),
            ["/wallpaper/stellar-demo-data.js"] = ("stellar-demo-data.js", "text/javascript; charset=utf-8"),
            ["/wallpaper/stellar-data-panel.js"] = ("stellar-data-panel.js", "text/javascript; charset=utf-8"),
            ["/wallpaper/renderer.js"] = ("renderer.js", "text/javascript; charset=utf-8"),
            ["/wallpaper/connection.js"] = ("connection.js", "text/javascript; charset=utf-8"),
            ["/wallpaper/lively-adapter.js"] = ("lively-adapter.js", "text/javascript; charset=utf-8"),
            ["/wallpaper/setup.js"] = ("setup.js", "text/javascript; charset=utf-8"),
            ["/wallpaper/qoder-mark-transparent.png"] = ("qoder-mark-transparent.png", "image/png"),
        };

    public async Task InvokeAsync(HttpContext context)
    {
        var req = context.Request;
        var res = context.Response;
        res.Headers.CacheControl = "no-store";
        res.Headers["X-Content-Type-Options"] = "nosniff";
        res.Headers["Referrer-Policy"] = "no-referrer";
        res.Headers["Content-Security-Policy"] = "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
        var path = req.Path.Value ?? "";
        // The offline file wallpaper can load this fixed-size image without CORS or credentials.
        // It carries no telemetry, installation paths, configuration or account information.
        if ((path == "/wallpaper/presence.svg" || path == VersionMarker) && HttpMethods.IsGet(req.Method) &&
            req.Host.Host == "127.0.0.1" && req.Host.Port == 18765 && !req.QueryString.HasValue &&
            (!req.Headers.TryGetValue("Origin", out var imageOrigin) || imageOrigin.ToString() is "null" or Origin))
        {
            res.ContentType = "image/svg+xml";
            if (path == VersionMarker && Interlocked.Exchange(ref _versionSeen, 1) == 0)
                logger?.LogInformation("Matching wallpaper version marker requested.");
            await res.WriteAsync("<svg xmlns='http://www.w3.org/2000/svg' width='7' height='3'/>", context.RequestAborted);
            return;
        }
        // Imported Wallpaper Engine projects open these public pages from a file origin.
        var opensPublicPage = HttpMethods.IsGet(req.Method) &&
            path is ("/wallpaper/" or "/wallpaper/setup") &&
            !req.QueryString.HasValue &&
            !req.Headers.ContainsKey("Origin") &&
            req.Headers["Sec-Fetch-Mode"].ToString() == "navigate" &&
            req.Headers["Sec-Fetch-Dest"].ToString() == "document";
        if (req.Host.Host != "127.0.0.1" || req.Host.Port != 18765 ||
            (req.Headers.TryGetValue("Origin", out var origin) && (origin.Count != 1 || origin[0] != Origin)) ||
            (req.Headers.TryGetValue("Sec-Fetch-Site", out var site) &&
                (site.Count != 1 || site[0] is not ("same-origin" or "none") &&
                    !(site[0] == "cross-site" && opensPublicPage))))
        { res.StatusCode = 403; return; }
        if (HttpMethods.IsGet(req.Method) && Assets.TryGetValue(path, out var asset))
        {
            if (path == "/wallpaper/setup" && File.Exists(LocalStartup.LocalWallpaperOptIn))
            {
                res.Redirect("/wallpaper/");
                return;
            }
            await using var stream = typeof(WallpaperEndpoint).Assembly.GetManifestResourceStream("Stellar." + asset.Name);
            if (stream is null) { res.StatusCode = 404; return; }
            res.ContentType = asset.Type;
            if (asset.Name is ("index.html" or "setup.html"))
            {
                // The embedded Wallpaper Engine browser can crash on external stylesheets.
                var stylesheet = asset.Name == "index.html" ? "style.css" : "setup.css";
                await using var stylesheetStream = typeof(WallpaperEndpoint).Assembly.GetManifestResourceStream("Stellar." + stylesheet);
                if (stylesheetStream is null) { res.StatusCode = 404; return; }
                using var htmlReader = new StreamReader(stream);
                using var cssReader = new StreamReader(stylesheetStream);
                var html = await htmlReader.ReadToEndAsync(context.RequestAborted);
                var css = await cssReader.ReadToEndAsync(context.RequestAborted);
                await res.WriteAsync(html.Replace($"<link rel=\"stylesheet\" href=\"{stylesheet}\">",
                    $"<style>\n{css}\n</style>", StringComparison.Ordinal), context.RequestAborted);
                return;
            }
            await stream.CopyToAsync(res.Body, context.RequestAborted);
            return;
        }
        var historyProvider = path switch
        {
            "/wallpaper/consumption/recent/codex" => "codex",
            "/wallpaper/consumption/recent/claude" => "claude",
            "/wallpaper/consumption/recent/antigravity" => "antigravity",
            "/wallpaper/consumption/recent/qoder" => "qoder",
            _ => null
        };
        if (historyProvider is null && path is not ("/wallpaper/session" or "/wallpaper/pair" or "/wallpaper/disconnect" or "/wallpaper/telemetry" or "/wallpaper/ui-state" or "/wallpaper/antigravity-quota/refresh"))
        { res.StatusCode = 404; return; }
        if (req.QueryString.HasValue || req.Headers["X-Stellar-Client"].ToString() != "1")
        { res.StatusCode = 403; return; }
        if (historyProvider is not null && HttpMethods.IsGet(req.Method))
        {
            if (!File.Exists(LocalStartup.LocalWallpaperOptIn) && !sessions.IsValid(req.Cookies[Cookie]))
            { res.StatusCode = 401; return; }
            var result = await history.ReadRecentForWallpaperAsync(context, historyProvider);
            await result.ExecuteAsync(context);
            return;
        }
        if ((path is "/wallpaper/session" or "/wallpaper/pair") && HttpMethods.IsPost(req.Method))
        {
            if (req.Headers.Origin.ToString() != Origin) { res.StatusCode = 403; return; }
            if (path == "/wallpaper/session" ? !access.MatchesBearer(req.Headers.Authorization.ToString()) :
                !pairing.Redeem(req.Headers["X-Stellar-Pair"].ToString()))
            { logger?.LogDebug("Wallpaper authorization rejected."); res.StatusCode = 401; return; }
            var session = sessions.Create(req.Cookies[Cookie]);
            if (session is null) { res.StatusCode = 429; return; }
            res.Cookies.Append(Cookie, session, Options());
            logger?.LogInformation("Wallpaper authorization established.");
            res.StatusCode = 204;
            return;
        }
        if (path == "/wallpaper/disconnect" && HttpMethods.IsPost(req.Method))
        {
            if (req.Headers.Origin.ToString() != Origin) { res.StatusCode = 403; return; }
            sessions.Revoke(req.Cookies[Cookie]);
            logger?.LogInformation("Wallpaper authorization revoked.");
            res.Cookies.Delete(Cookie, Options());
            res.StatusCode = 204;
            return;
        }
        if (path == "/wallpaper/antigravity-quota/refresh" && HttpMethods.IsPost(req.Method))
        {
            if (req.Headers.Origin.ToString() != Origin) { res.StatusCode = 403; return; }
            if (!File.Exists(LocalStartup.LocalWallpaperOptIn) && !sessions.IsValid(req.Cookies[Cookie]))
            { res.StatusCode = 401; return; }

            var result = antigravity.BeginRefresh();
            res.StatusCode = result.Status == "pending" ? StatusCodes.Status202Accepted : StatusCodes.Status200OK;
            await res.WriteAsJsonAsync(result, cancellationToken: context.RequestAborted);
            return;
        }
        if (path == "/wallpaper/ui-state" && (HttpMethods.IsGet(req.Method) || HttpMethods.IsPost(req.Method)))
        {
            if (HttpMethods.IsPost(req.Method) && req.Headers.Origin.ToString() != Origin)
            { res.StatusCode = 403; return; }
            if (!File.Exists(LocalStartup.LocalWallpaperOptIn) && !sessions.IsValid(req.Cookies[Cookie]))
            { res.StatusCode = 401; return; }
            if (HttpMethods.IsPost(req.Method))
            {
                ui.HideSettingsPanel();
                res.StatusCode = 204;
                return;
            }
            await res.WriteAsJsonAsync(ui.SettingsPanelVisible, cancellationToken: context.RequestAborted);
            return;
        }
        if (path == "/wallpaper/telemetry" && HttpMethods.IsGet(req.Method))
        {
            if (!File.Exists(LocalStartup.LocalWallpaperOptIn) && !sessions.IsValid(req.Cookies[Cookie]))
            {
                if (Interlocked.Exchange(ref _telemetryRejected, 1) == 0)
                    logger?.LogDebug("Wallpaper telemetry awaiting valid authorization.");
                res.StatusCode = 401;
                return;
            }
            Interlocked.Exchange(ref _telemetryRejected, 0);
            var frame = publisher.Latest;
            if (frame is null) { res.StatusCode = 503; return; }
            await res.WriteAsJsonAsync(frame, cancellationToken: context.RequestAborted);
            if (Interlocked.Exchange(ref _telemetrySeen, 1) == 0)
                logger?.LogInformation("First authorized wallpaper telemetry response served.");
            return;
        }
        res.StatusCode = 405;
    }
    private static CookieOptions Options() => new()
    {
        HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/wallpaper",
        MaxAge = WallpaperSessionStore.Lifetime, IsEssential = true
        // HTTP loopback only; not a remote TLS deployment.
    };
}
