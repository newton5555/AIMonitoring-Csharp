using System.Security.Cryptography;
using System.Text;

namespace AIMonitoring.Service;

/// <summary>Local-only exact Host, explicit trusted loopback browser origins and header-only bearer authentication.
/// No wildcard origins, opaque file origins, credentials cookies or URL tokens. Preflight carries no secret or data.</summary>
public sealed class LocalApiAccess
{
    private readonly byte[] _secret;
    private readonly HashSet<string> _origins;

    public LocalApiAccess(string? token, string? origins = null)
    {
        if (token is not { Length: >= 32 and <= 256 } || token.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_'))
            throw new ArgumentException("Set AIMONITORING_API_TOKEN to a random base64url or hex secret (32–256 characters).");
        _secret = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        if (origins?.Length > 4096) throw new ArgumentException("Browser origin list too large.");
        _origins = new(StringComparer.Ordinal);
        foreach (var origin in (origins ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (_origins.Count >= 8 || !Uri.TryCreate(origin, UriKind.Absolute, out var uri) ||
                uri.Scheme is not ("http" or "https") || uri.Host is not ("localhost" or "127.0.0.1") ||
                uri.UserInfo.Length != 0 || origin != uri.GetLeftPart(UriPartial.Authority) ||
                !_origins.Add(origin))
                throw new ArgumentException("Use distinct exact loopback HTTP(S) origins, without paths or trailing slashes.");
        }
    }

    public bool MatchesBearer(string auth) =>
        auth.StartsWith("Bearer ", StringComparison.Ordinal) && auth.Length <= 263 &&
        CryptographicOperations.FixedTimeEquals(_secret, SHA256.HashData(Encoding.UTF8.GetBytes(auth[7..])));

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        if (context.Request.Host.Host != "127.0.0.1" || context.Request.Host.Port != 18765)
        {
            context.Response.StatusCode = 403;
            return;
        }
        if (context.Request.Headers.TryGetValue("Origin", out var origin))
        {
            if (origin.Count != 1 || !_origins.Contains(origin.ToString()))
            {
                context.Response.StatusCode = 403;
                return;
            }
            context.Response.Headers["Access-Control-Allow-Origin"] = origin.ToString();
            context.Response.Headers.Vary = "Origin";
            if (HttpMethods.IsOptions(context.Request.Method))
            {
                var headers = context.Request.Headers["Access-Control-Request-Headers"].ToString()
                    .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                if (context.Request.Path.Value is not ("/api/v1/snapshot" or "/api/v1/stream" or
                    "/api/v1/consumption/codex/days" or "/api/v1/consumption/claude/days" or "/api/v1/quotas/history") ||
                    context.Request.Headers["Access-Control-Request-Method"].ToString() != "GET" ||
                    headers.Any(h => !h.Equals("authorization", StringComparison.OrdinalIgnoreCase)))
                {
                    context.Response.StatusCode = 403;
                    return;
                }
                context.Response.Headers["Access-Control-Allow-Methods"] = "GET";
                context.Response.Headers["Access-Control-Allow-Headers"] = "Authorization";
                context.Response.StatusCode = 204;
                return;
            }
        }
        var auth = context.Request.Headers.Authorization.ToString();
        if (!MatchesBearer(auth))
        {
            context.Response.StatusCode = 401;
            return;
        }
        await next(context);
    }
}
