using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AIMonitoring.Subscriptions.Codex;

/// <summary>Caller-managed authorized Codex homes. No credentials or login switching.
/// Configuration is loaded at host startup; changes require rebuilding the host.</summary>
public sealed record CodexAccountConfiguration(string AccountKey, string Executable, string CodexHome,
    bool Enabled = true, int IntervalSeconds = 300);
public sealed record CodexAccountsConfiguration(ImmutableArray<CodexAccountConfiguration> Accounts)
{
    public static CodexAccountsConfiguration Load(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > 1024 * 1024) throw new InvalidDataException("Account configuration too large.");
        var config = JsonSerializer.Deserialize<CodexAccountsConfiguration>(stream, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        }) ?? throw new InvalidDataException("Invalid account configuration.");
        return config.Validate();
    }

    public CodexAccountsConfiguration Validate()
    {
        if (Accounts.IsDefault || Accounts.Length > 128)
            throw new ArgumentException("Invalid account list.");
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var homes = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var result = ImmutableArray.CreateBuilder<CodexAccountConfiguration>();
        foreach (var account in Accounts)
        {
            if (account is null || account.AccountKey is not { Length: 64 } ||
                !account.AccountKey.All(Uri.IsHexDigit) || !ids.Add(account.AccountKey) ||
                string.IsNullOrWhiteSpace(account.Executable) || !Path.IsPathFullyQualified(account.Executable) ||
                string.IsNullOrWhiteSpace(account.CodexHome) || !Path.IsPathFullyQualified(account.CodexHome) ||
                account.IntervalSeconds is < 60 or > 86400)
                throw new ArgumentException("Invalid or duplicate account configuration.");
            var home = Path.TrimEndingDirectorySeparator(Path.GetFullPath(account.CodexHome));
            if (!homes.Add(home)) throw new ArgumentException("Accounts must have distinct Codex homes.");
            result.Add(account with { AccountKey = account.AccountKey.ToUpperInvariant(),
                Executable = Path.GetFullPath(account.Executable), CodexHome = home });
        }
        return new(result.ToImmutable());
    }
}
