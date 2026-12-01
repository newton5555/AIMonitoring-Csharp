using AIMonitoring.Sdk;
using AIMonitoring.Service;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class LocalApiAccessTests : IDisposable
{
    private const string Token = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private const string Origin = "http://127.0.0.1:5173";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aimonitoring-init-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData("*")]
    [InlineData("null")]
    [InlineData("https://example.com")]
    [InlineData("http://localhost:5173/")]
    [InlineData("http://localhost:5173/path")]
    [InlineData("http://localhost:5173;http://localhost:5173")]
    public void RejectsBroadOrNonCanonicalOrigins(string origins) =>
        Assert.Throws<ArgumentException>(() => new LocalApiAccess(Token, origins));

    [Fact]
    public async Task ExactHostOriginAndBearerAreIndependent()
    {
        var policy = new LocalApiAccess(Token, Origin);
        async Task<DefaultHttpContext> Send(string host, string? origin, string? auth)
        {
            var ctx = new DefaultHttpContext();
            ctx.Request.Host = new HostString(host);
            if (origin is not null) ctx.Request.Headers.Origin = origin;
            if (auth is not null) ctx.Request.Headers.Authorization = auth;
            await policy.InvokeAsync(ctx, c => { c.Response.StatusCode = 200; return Task.CompletedTask; });
            return ctx;
        }
        Assert.Equal(403, (await Send("example.com:18765", null, "Bearer " + Token)).Response.StatusCode);
        Assert.Equal(403, (await Send("127.0.0.1:18765", "https://example.com", "Bearer " + Token)).Response.StatusCode);
        Assert.Equal(403, (await Send("127.0.0.1:18765", "null", "Bearer " + Token)).Response.StatusCode);
        Assert.Equal(401, (await Send("127.0.0.1:18765", Origin, null)).Response.StatusCode);
        Assert.Equal(401, (await Send("127.0.0.1:18765", null, "Bearer wrong")).Response.StatusCode);
        var allowed = await Send("127.0.0.1:18765", Origin, "Bearer " + Token);
        Assert.Equal(200, allowed.Response.StatusCode);
        Assert.Equal(Origin, allowed.Response.Headers["Access-Control-Allow-Origin"].ToString());
        Assert.Equal("no-store", allowed.Response.Headers.CacheControl.ToString());
        Assert.Equal(200, (await Send("127.0.0.1:18765", null, "Bearer " + Token)).Response.StatusCode);
    }

    [Fact]
    public async Task PreflightReturnsNoDataAndAllowsOnlyReadAndAuthorization()
    {
        var policy = new LocalApiAccess(Token, Origin);
        async Task<DefaultHttpContext> Send(string path, string method, string headers)
        {
            var ctx = new DefaultHttpContext();
            ctx.Request.Host = new HostString("127.0.0.1", 18765);
            ctx.Request.Method = "OPTIONS";
            ctx.Request.Path = path;
            ctx.Request.Headers.Origin = Origin;
            ctx.Request.Headers["Access-Control-Request-Method"] = method;
            ctx.Request.Headers["Access-Control-Request-Headers"] = headers;
            await policy.InvokeAsync(ctx, _ => throw new InvalidOperationException("Preflight must not call endpoint."));
            return ctx;
        }
        var allowed = await Send("/api/v1/stream", "GET", "authorization");
        Assert.Equal(204, allowed.Response.StatusCode);
        Assert.Equal("GET", allowed.Response.Headers["Access-Control-Allow-Methods"].ToString());
        Assert.Equal("Authorization", allowed.Response.Headers["Access-Control-Allow-Headers"].ToString());
        Assert.Equal(403, (await Send("/api/v1/snapshot", "POST", "authorization")).Response.StatusCode);
        Assert.Equal(403, (await Send("/api/v1/snapshot", "GET", "authorization,x-extra")).Response.StatusCode);
        Assert.Equal(403, (await Send("/other", "GET", "authorization")).Response.StatusCode);
    }

    [Fact]
    public void InitializeNeverOverwritesOrEnablesSubscriptions()
    {
        Directory.CreateDirectory(_dir);
        var home = Path.Combine(_dir, "codex");
        Directory.CreateDirectory(home);
        var path = Path.Combine(_dir, "monitoring.local.json");
        LocalConfigInitializer.Write(path, home, null, "UTC");
        var original = File.ReadAllText(path);
        var config = LocalMonitoringOptions.Load(path);
        Assert.Equal(home, config.Agents.CodexHome);
        Assert.Null(config.Agents.ClaudeHome);
        Assert.Null(config.CodexAccounts);
        Assert.Null(config.ClaudeStatuslinePath);
        Assert.False(File.Exists(config.Agents.DatabasePath));
        Assert.Throws<IOException>(() => LocalConfigInitializer.Write(path, home, null, "UTC"));
        Assert.Equal(original, File.ReadAllText(path));
        Assert.Single(Directory.EnumerateFiles(_dir));
    }

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }
}
