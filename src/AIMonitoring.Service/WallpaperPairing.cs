using System.Security.Cryptography;
using System.Text;

namespace AIMonitoring.Service;

/// <summary>Single-use, short-lived native launch handoff. Browser fragment is not an API key.</summary>
public sealed class WallpaperPairing
{
    private readonly object _gate = new();
    private byte[]? _digest;
    private DateTimeOffset _expires;
    private byte[]? _manualDigest;
    private DateTimeOffset _manualExpires;
    private int _manualAttempts;

    public string IssueManualCode()
    {
        var code = RandomNumberGenerator.GetInt32(100_000_000).ToString("D8", System.Globalization.CultureInfo.InvariantCulture);
        lock (_gate)
        {
            _manualDigest = SHA256.HashData(Encoding.UTF8.GetBytes(code));
            _manualExpires = DateTimeOffset.UtcNow.AddMinutes(2);
            _manualAttempts = 5;
        }
        return code;
    }
    public string Issue()
    {
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        lock (_gate) { _digest = SHA256.HashData(Encoding.UTF8.GetBytes(code)); _expires = DateTimeOffset.UtcNow.AddMinutes(2); }
        return code;
    }
    public bool Redeem(string code)
    {
        if (code.Length == 8 && code.All(char.IsAsciiDigit))
        {
            lock (_gate)
            {
                if (_manualDigest is null || _manualExpires <= DateTimeOffset.UtcNow || _manualAttempts == 0)
                    return false;
                _manualAttempts--;
                if (!CryptographicOperations.FixedTimeEquals(_manualDigest, SHA256.HashData(Encoding.UTF8.GetBytes(code))))
                    return false;
                _manualDigest = null;
                return true;
            }
        }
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
