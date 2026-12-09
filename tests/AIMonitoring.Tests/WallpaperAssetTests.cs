using System.Text;
using AIMonitoring.Core;
using AIMonitoring.Service;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class WallpaperAssetTests
{
    private static WallpaperEndpoint CreateEndpoint()
    {
        var key = new string('A', 64);
        var sessions = new WallpaperSessionStore(key, null);
        return new WallpaperEndpoint(new LocalApiAccess(key, null), null!, new WallpaperPairing(),
            sessions, new WallpaperRuntimeUiState(), null!, null!);
    }

    private static DefaultHttpContext Request(string path)
    {
        var context = new DefaultHttpContext();
        context.Request.Host = new HostString("127.0.0.1", 18765);
        context.Request.Path = path;
        context.Request.Method = HttpMethods.Get;
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static async Task<string> ReadBody(DefaultHttpContext context)
    {
        context.Response.Body.Position = 0;
        return await new StreamReader(context.Response.Body, Encoding.UTF8).ReadToEndAsync();
    }

    [Fact]
    public async Task HostServesLivelyAdapterSoCustomiseWorksAfterRedirect()
    {
        var endpoint = CreateEndpoint();
        var context = Request("/wallpaper/lively-adapter.js");
        await endpoint.InvokeAsync(context);
        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal("text/javascript; charset=utf-8", context.Response.ContentType);
        var body = await ReadBody(context);
        Assert.Contains("livelyPropertyListener", body, StringComparison.Ordinal);
        Assert.Contains(".localhost", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HostedWallpaperPageLoadsTheLivelyAdapter()
    {
        var endpoint = CreateEndpoint();
        var context = Request("/wallpaper/");
        await endpoint.InvokeAsync(context);
        Assert.Equal(200, context.Response.StatusCode);
        var body = await ReadBody(context);
        Assert.Contains("lively-adapter.js", body, StringComparison.Ordinal);
        Assert.Contains("stellar-events.js", body, StringComparison.Ordinal);
        Assert.Contains("stellar-demo-data.js", body, StringComparison.Ordinal);
        Assert.Contains("stellar-data-panel.js", body, StringComparison.Ordinal);
        Assert.DoesNotContain("diagnostics.js", body, StringComparison.Ordinal);
    }
}
