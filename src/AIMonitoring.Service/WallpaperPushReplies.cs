using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace AIMonitoring.Service;

// No telemetry on HTTP. Only complete an outstanding challenge or encrypted delivery receipt.
// The ephemeral public key is never placed in a URL. The private key stays in the renderer.
internal sealed class WallpaperPushReplies
{
    private readonly ConcurrentDictionary<string, TaskCompletionSource<string>> _pending = new();
    internal static bool Allowed()
    {
        try { return (File.GetAttributes(LocalStartup.LocalWallpaperOptIn) &
            (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    internal async Task<string> ExchangeAsync(Func<string, Task> send, CancellationToken token)
    {
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var reply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_pending.TryAdd(id, reply)) throw new InvalidOperationException();
        try
        {
            await send(id);
            return await reply.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
        }
        finally { _pending.TryRemove(id, out _); }
    }

    public async Task RespondAsync(HttpContext context)
    {
        var r = context.Request;
        var res = context.Response;
        res.Headers.CacheControl = "no-store";
        res.StatusCode = 403;
        if (!HttpMethods.IsPost(r.Method) || r.Host.Host != "127.0.0.1" || r.Host.Port != 18765 ||
            r.QueryString.HasValue || r.ContentLength is not (>= 50 and <= 520) ||
            r.Headers.ContainsKey("Authorization") || r.Headers.ContainsKey("Cookie") ||
            r.Headers.Origin.ToString() is not ("" or "null") ||
            r.Headers["Sec-Fetch-Mode"].ToString() != "no-cors" ||
            r.ContentType?.Split(';')[0] != "text/plain" || _pending.IsEmpty || !Allowed()) return;
        var bytes = new byte[(int)r.ContentLength.Value];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        try { await r.Body.ReadExactlyAsync(bytes, timeout.Token); }
        catch (Exception ex) when (ex is IOException or OperationCanceledException) { return; }
        if (bytes[48] != '.' || !_pending.TryRemove(Encoding.ASCII.GetString(bytes, 0, 48), out var pending)) return;
        pending.TrySetResult(Encoding.ASCII.GetString(bytes, 49, bytes.Length - 49));
        res.StatusCode = 204;
    }

    internal static RSA Import(string encoded)
    {
        var key = RSA.Create();
        try
        {
            var bytes = Convert.FromBase64String(encoded);
            key.ImportSubjectPublicKeyInfo(bytes, out var read);
            if (read != bytes.Length || key.KeySize != 2048) throw new CryptographicException();
            return key;
        }
        catch { key.Dispose(); throw; }
    }

    internal static string Seal(RSA recipient, string data, DateTimeOffset generated, string receipt)
    {
        var plain = Encoding.UTF8.GetBytes(receipt + "\n" + generated.ToUnixTimeMilliseconds() + "\n" + data);
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            var wrapped = recipient.Encrypt(key, RSAEncryptionPadding.OaepSHA256);
            var iv = RandomNumberGenerator.GetBytes(12);
            var cipher = new byte[plain.Length];
            var tag = new byte[16];
            using var aes = new AesGcm(key, 16);
            aes.Encrypt(iv, plain, cipher, tag);
            return "F1." + Convert.ToBase64String([.. wrapped, .. iv, .. cipher, .. tag]);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plain);
        }
    }
}
