using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using System.Globalization;
using AIMonitoring.Agents;
using AIMonitoring.Agents.Codex;
using AIMonitoring.Agents.Claude;
using AIMonitoring.Storage;
using AIMonitoring.Subscriptions.Codex;
using AIMonitoring.Subscriptions.Claude;
using AIMonitoring.Subscriptions;
using AIMonitoring.Core;
using AIMonitoring.Host;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var jsonOptions = new JsonSerializerOptions { WriteIndented = true };
if (args.Length is 5 or 6 && args[0] is "codex-report" or "claude-report")
{
    // Explicit UTC calendar dates, inclusive/exclusive; never reinterpret local time.
    if (!DateOnly.TryParseExact(args[2], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from) ||
        !DateOnly.TryParseExact(args[3], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var to) ||
        from >= to || !TryGroup(args[4], out var group) ||
        (args.Length == 6 && (args[0] == "claude-report" || !group.HasFlag(ConsumptionGroup.Model))))
    {
        Console.Error.WriteLine("Invalid report dates/grouping; pricing requires model grouping.");
        Environment.ExitCode = 2;
        return;
    }
    if (!File.Exists(args[1]))
    {
        Console.Error.WriteLine("Consumption database does not exist.");
        Environment.ExitCode = 2;
        return;
    }
    try
    {
        var store = new SqliteConsumptionStore(args[1]);
        var query = new ConsumptionQuery(new(MonitoringDomain.Agent, args[0] == "claude-report" ? "claude" : "codex", Environment.MachineName),
            new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            new DateTimeOffset(to.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero), group);
        var report = store.Query(query);
        var estimate = args.Length == 6
            ? ConsumptionPricing.Estimate(report, JsonSerializer.Deserialize<ModelPriceTable>(
                File.ReadAllText(args[5]), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? throw new InvalidDataException("Invalid price table."))
            : null;
        Console.WriteLine(JsonSerializer.Serialize(new { Report = report, ApiEquivalentEstimate = estimate }, jsonOptions));
    }
    catch (Exception error)
    {
        Console.Error.WriteLine("Report failed: " + error.GetType().Name);
        Environment.ExitCode = 2;
    }
    return;
}
if (args is ["codex-scan", var codexHome, var databasePath])
{
    using var cancellation = new CancellationTokenSource();
    ConsoleCancelEventHandler handler = (_, e) => { e.Cancel = true; cancellation.Cancel(); };
    Console.CancelKeyPress += handler;
    try
    {
        var scanner = new CodexConsumptionScanner(new SqliteConsumptionStore(databasePath));
        var result = scanner.Scan(codexHome, new(MonitoringDomain.Agent, "codex", Environment.MachineName),
            cancellationToken: cancellation.Token);
        Console.WriteLine(JsonSerializer.Serialize(result, jsonOptions));
        if (result.FailedFiles > 0 || result.DeferredFiles > 0) Environment.ExitCode = 2;
    }
    catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { Environment.ExitCode = 130; }
    finally { Console.CancelKeyPress -= handler; }
    return;
}
if (args is ["claude-scan", var claudeHome, var claudeDatabase])
{
    using var cancellation = new CancellationTokenSource();
    ConsoleCancelEventHandler handler = (_, e) => { e.Cancel = true; cancellation.Cancel(); };
    Console.CancelKeyPress += handler;
    try
    {
        var scanner = new ClaudeConsumptionScanner(new SqliteConsumptionStore(claudeDatabase));
        var result = scanner.Scan(claudeHome, new(MonitoringDomain.Agent, "claude", Environment.MachineName),
            cancellationToken: cancellation.Token);
        Console.WriteLine(JsonSerializer.Serialize(result, jsonOptions));
        if (result.FailedFiles > 0 || result.DeferredFiles > 0) Environment.ExitCode = 2;
    }
    catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { Environment.ExitCode = 130; }
    finally { Console.CancelKeyPress -= handler; }
    return;
}
if (args is ["claude-quota-preview"] || args is ["claude-statusline-capture", _])
{
    // Opt-in status-line stdin; do not persist the raw payload or claim a verified account.
    try
    {
        const int limit = 1024 * 1024;
        var buffer = new char[4096];
        var text = new System.Text.StringBuilder();
        while (true)
        {
            var count = await Console.In.ReadAsync(buffer.AsMemory());
            if (count == 0) break;
            if (text.Length + count > limit) throw new InvalidDataException("Status-line payload too large.");
            text.Append(buffer, 0, count);
        }
        using var doc = JsonDocument.Parse(text.ToString());
        if (args[0] == "claude-statusline-capture")
        {
            var capture = ClaudeStatuslineCapture.Write(args[1], doc.RootElement, DateTimeOffset.UtcNow);
            // Suitable for an opt-in status-line command: never echo the input payload.
            Console.WriteLine(capture is null ? "Claude quota unavailable" : string.Join(" | ",
                capture.Quotas.Select(q => q.UsedPercent is { } percent
                    ? $"{q.Name}: {percent:0.0}% used" : $"{q.Name}: unknown")));
        }
        else
        {
            var observation = ClaudeStatuslineQuotaParser.Parse(doc.RootElement, DateTimeOffset.UtcNow);
            Console.WriteLine(JsonSerializer.Serialize(new { AccountVerified = false, Observation = observation }, jsonOptions));
        }
    }
    catch (Exception error)
    {
        Console.Error.WriteLine("Claude quota preview failed: " + error.GetType().Name);
        Environment.ExitCode = 2;
    }
    return;
}
if (args is ["codex-quota", var executable, var quotaHome])
{
    try
    {
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, e) => { e.Cancel = true; cancellation.Cancel(); };
        Console.CancelKeyPress += handler;
        try
        {
            var client = new CodexAppServerQuotaClient(executable, quotaHome);
            var reading = await client.ReadAsync(cancellation.Token);
            Console.WriteLine(JsonSerializer.Serialize(reading, jsonOptions));
        }
        finally { Console.CancelKeyPress -= handler; }
    }
    catch (Exception error)
    {
        Console.Error.WriteLine("Quota read failed: " + error.GetType().Name);
        Environment.ExitCode = 2;
    }
    return;
}
if (args is ["quota-history", var historyPath, var accountKey, var historyFrom, var historyTo])
{
    try
    {
        if (!File.Exists(historyPath) || accountKey.Length != 64 || !accountKey.All(Uri.IsHexDigit) ||
            !DateOnly.TryParseExact(historyFrom, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from) ||
            !DateOnly.TryParseExact(historyTo, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var to) ||
            from >= to) throw new ArgumentException("Invalid history query.");
        var store = new SqliteSubscriptionHistoryStore(historyPath);
        var query = new SubscriptionHistoryQuery(new(MonitoringDomain.Subscription, "codex", accountKey.ToUpperInvariant()),
            new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            new DateTimeOffset(to.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero));
        // Stream pages as NDJSON so long histories do not accumulate in memory.
        while (true)
        {
            var page = store.Read(query);
            foreach (var observation in page.Observations)
                Console.WriteLine(JsonSerializer.Serialize(observation));
            if (page.NextAfter is null) break;
            query = query with { After = page.NextAfter };
        }
    }
    catch (Exception error)
    {
        Console.Error.WriteLine("History query failed: " + error.GetType().Name);
        Environment.ExitCode = 2;
    }
    return;
}
var claudeQuotaWatch = args.Length == 2 && args[0] == "watch-claude-quota";
var configuredWatch = args.Length == 3 && args[0] == "watch-accounts";
var quotaWatch = args.Length == 4 && args[0] == "watch-quota";
var wireWatch = args.Length == 4 && args[0] == "watch-agents-jsonl";
var dualWatch = args.Length == 4 && (args[0] == "watch-agents" || wireWatch);
var claudeWatch = args.Length == 3 && args[0] == "watch-claude";
var codexWatch = args.Length == 3 && args[0] == "watch-codex";
if (!claudeQuotaWatch && !dualWatch && !claudeWatch && !configuredWatch && !quotaWatch && !codexWatch && (args.Length != 1 || args[0] != "watch"))
{
    Console.WriteLine("Usage: AIMonitoring.Cli watch | codex-scan <codex-home> <database-path> | watch-codex <codex-home> <database-path> | codex-report <db> <from-utc-date> <to-utc-date> <total|day|model|session|day-model|session-model> [prices.json] | codex-quota <codex-exe> <codex-home> | watch-quota <codex-exe> <codex-home> <account-key> | watch-accounts <config.json> <quota-db> | quota-history <quota-db> <account-key> <from-utc-date> <to-utc-date> | claude-scan <claude-home> <db> | watch-claude <claude-home> <db> | claude-report <db> <from-utc-date> <to-utc-date> <group> | watch-agents <codex-home> <claude-home> <usage-db> | claude-quota-preview (stdin) | watch-agents-jsonl <codex-home> <claude-home> <usage-db> | claude-statusline-capture <local-file> (stdin) | watch-claude-quota <local-file>");
    return;
}
var builder = Host.CreateApplicationBuilder();
if (wireWatch) builder.Logging.ClearProviders();
builder.Services.AddAIMonitoring();
if (configuredWatch)
{
    try
    {
        var config = CodexAccountsConfiguration.Load(args[1]);
        var history = new SqliteSubscriptionHistoryStore(args[2]);
        foreach (var account in config.Accounts.Where(a => a.Enabled))
        {
            var source = new CodexQuotaSource(account.AccountKey,
                new CodexAppServerQuotaClient(account.Executable, account.CodexHome),
                TimeSpan.FromSeconds(account.IntervalSeconds));
            builder.Services.AddSingleton<IMonitoringSource>(new RecordedSubscriptionSource(source, history));
        }
    }
    catch (Exception error)
    {
        Console.Error.WriteLine("Account configuration failed: " + error.GetType().Name);
        Environment.ExitCode = 2;
        return;
    }
}
else if (claudeQuotaWatch)
{
    builder.Services.AddSingleton<IMonitoringSource>(new ClaudeStatuslineQuotaSource(args[1]));
}
else if (quotaWatch)
{
    builder.Services.AddSingleton<IMonitoringSource>(new CodexQuotaSource(args[3],
        new CodexAppServerQuotaClient(args[1], args[2])));
}
else if (dualWatch)
{
    var subject = Environment.MachineName;
    var store = new SqliteConsumptionStore(args[3]);
    builder.Services.AddSingleton<IMonitoringSource>(new CodexSessionSource(args[1], subject));
    builder.Services.AddSingleton<IMonitoringSource>(new CodexConsumptionSource(args[1], new(MonitoringDomain.Agent, "codex", subject), store));
    builder.Services.AddSingleton<IMonitoringSource>(new ClaudeSessionSource(args[2], subject));
    builder.Services.AddSingleton<IMonitoringSource>(new ClaudeConsumptionSource(args[2], new(MonitoringDomain.Agent, "claude", subject), store));
}
else if (claudeWatch)
{
    builder.Services.AddSingleton<IMonitoringSource>(new ClaudeSessionSource(args[1], Environment.MachineName));
    builder.Services.AddSingleton<IMonitoringSource>(new ClaudeConsumptionSource(args[1],
        new(MonitoringDomain.Agent, "claude", Environment.MachineName), new SqliteConsumptionStore(args[2])));
}
else if (codexWatch)
{
    var subject = Environment.MachineName;
    builder.Services.AddSingleton<IMonitoringSource>(new CodexSessionSource(args[1], subject));
    builder.Services.AddSingleton<IMonitoringSource>(new CodexConsumptionSource(args[1],
        new(MonitoringDomain.Agent, "codex", subject), new SqliteConsumptionStore(args[2])));
}
else builder.Services.AddSingleton<IMonitoringSource>(new LocalProcessSource("codex", "codex"));
using var host = builder.Build();
await host.StartAsync();
var stop = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
var reader = host.Services.GetRequiredService<IMonitoringReader>();
try
{
    if (wireWatch)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        var changes = host.Services.GetRequiredService<IMonitoringChanges>();
        await foreach (var sources in changes.WatchAsync(stop))
        {
            Console.WriteLine(JsonSerializer.Serialize(new { ProtocolVersion = 1, GeneratedAt = DateTimeOffset.UtcNow, Sources = sources }, options));
        }
        return;
    }
    while (!stop.IsCancellationRequested)
    {
        Console.WriteLine(JsonSerializer.Serialize(reader.Read(), jsonOptions));
        await Task.Delay(TimeSpan.FromSeconds(5), stop);
    }
}
catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
finally { await host.StopAsync(); }

static bool TryGroup(string text, out ConsumptionGroup group)
{
    group = text switch
    {
        "total" => ConsumptionGroup.None,
        "day" => ConsumptionGroup.UtcDay,
        "model" => ConsumptionGroup.Model,
        "session" => ConsumptionGroup.Session,
        "day-model" => ConsumptionGroup.UtcDay | ConsumptionGroup.Model,
        "session-model" => ConsumptionGroup.Session | ConsumptionGroup.Model,
        _ => (ConsumptionGroup)(-1)
    };
    return (int)group >= 0;
}
