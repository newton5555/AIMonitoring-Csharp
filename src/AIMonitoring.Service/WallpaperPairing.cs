using System.Security.Cryptography;
using System.Text;

namespace AIMonitoring.Service;

/// <summary>Single-use, short-lived native launch handoff. Browser fragment is not an API key.</summary>
public sealed class WallpaperPairing
{
    private readonly object _gate = new();
    private byte[]? _digest;
    private DateTimeOffset _expires;
    public string Issue()
    {
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        lock (_gate) { _digest = SHA256.HashData(Encoding.UTF8.GetBytes(code)); _expires = DateTimeOffset.UtcNow.AddMinutes(2); }
        return code;
    }
    public bool Redeem(string code)
    {
        if (code.Length != 64 || !code.All(Uri.IsHexDigit)) return false;
        lock (_gate)
        {
            if (_digest is null || _expires <= DateTimeOffset.UtcNow ||
                !CryptographicOperations.FixedTimeEquals(_digest, SHA256.HashData(Encoding.UTF8.GetBytes(code)))) return false;
            _digest = null;
            return true;
        }
    }
}
