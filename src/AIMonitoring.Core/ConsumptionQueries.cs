using System.Collections.Immutable;

namespace AIMonitoring.Core;

[Flags]
public enum ConsumptionGroup { None = 0, UtcDay = 1, Model = 2, Session = 4 }

public sealed record ConsumptionQuery(SourceKey Source, DateTimeOffset FromInclusive, DateTimeOffset ToExclusive,
    ConsumptionGroup GroupBy = ConsumptionGroup.None, string? Model = null, string? SessionId = null,
    int MaxGroups = 1000);

/// <summary>Null dimensions mean unknown or not grouped; GroupBy disambiguates them.
/// Known-cache rows are tracked separately so missing metadata cannot become a zero-cost assumption.</summary>
public sealed record ConsumptionBucket(DateOnly? UtcDay, string? Model, string? SessionId,
    ConsumptionTotals Totals, long KnownCacheEvents, long KnownCacheInputTokens, long KnownCacheReadTokens)
{
    public long KnownCacheCreationEvents { get; init; }
    public long KnownCacheLifetimeEvents { get; init; }
}

public sealed record ConsumptionReport(ConsumptionQuery Query, ImmutableArray<ConsumptionBucket> Buckets);

public interface IConsumptionQueryReader
{
    /// <summary>Returns a complete grouped result or fails if MaxGroups is exceeded; never silently truncates totals.</summary>
    ConsumptionReport Query(ConsumptionQuery query, CancellationToken cancellationToken = default);
}

/// <summary>Exact model name and caller-supplied API-equivalent rates per million tokens.
/// Rates apply to the entire queried time range, not historical billing schedules.</summary>
public sealed record ModelTokenPrice(string Model, decimal InputPerMillion, decimal CachedInputPerMillion,
    decimal OutputPerMillion)
{
    public decimal? CacheCreationFiveMinutePerMillion { get; init; }
    public decimal? CacheCreationOneHourPerMillion { get; init; }
}

public sealed record ModelPriceTable(string Currency, ImmutableArray<ModelTokenPrice> Models);

public sealed record ConsumptionCostEstimate(string Currency, decimal KnownEstimatedCost,
    decimal? EstimatedCost, long PricedEvents, long UnpricedEvents,
    ImmutableArray<string> MissingModels, long UnknownModelEvents, long UnknownCacheEvents)
{
    public ImmutableArray<string> MissingCachePriceModels { get; init; } = [];
    public long UnknownCacheCreationEvents { get; init; }
    public long UnknownCacheLifetimeEvents { get; init; }
}

public static class ConsumptionPricing
{
    /// <summary>Estimates hypothetical API costs. Never represents subscription charges.
    /// Missing model/rate/cache information remains unpriced; no fallback model or rate.</summary>
    public static ConsumptionCostEstimate Estimate(ConsumptionReport report, ModelPriceTable table)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(table);
        var claude = string.Equals(report.Query.Source.Provider, "claude", StringComparison.OrdinalIgnoreCase);
        if (!report.Query.GroupBy.HasFlag(ConsumptionGroup.Model))
            throw new ArgumentException("Price estimation requires grouping by model.", nameof(report));
        if (table.Currency is not { Length: 3 } || !table.Currency.All(c => c is >= 'A' and <= 'Z') ||
            table.Models.IsDefault)
            throw new ArgumentException("Invalid price table.", nameof(table));
        var prices = new Dictionary<string, ModelTokenPrice>(StringComparer.Ordinal);
        foreach (var price in table.Models)
        {
            if (price is null || string.IsNullOrWhiteSpace(price.Model) || price.InputPerMillion < 0 ||
                price.CachedInputPerMillion < 0 || price.OutputPerMillion < 0 ||
                price.CacheCreationFiveMinutePerMillion < 0 || price.CacheCreationOneHourPerMillion < 0 ||
                !prices.TryAdd(price.Model, price))
                throw new ArgumentException("Invalid or duplicate model price.", nameof(table));
        }
        decimal knownCost = 0;
        long priced = 0, unpriced = 0, unknownModel = 0, unknownCache = 0;
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        var missingCacheRates = new SortedSet<string>(StringComparer.Ordinal);
        long unknownCreation = 0, unknownLifetime = 0;
        foreach (var bucket in report.Buckets)
        {
            var totals = bucket.Totals;
            if (bucket.Model is null)
            {
                unknownModel = checked(unknownModel + totals.EventCount);
                unpriced = checked(unpriced + totals.EventCount);
                continue;
            }
            if (!prices.TryGetValue(bucket.Model, out var price))
            {
                missing.Add(bucket.Model);
                unpriced = checked(unpriced + totals.EventCount);
                continue;
            }
            // Unknown cached input matters only when the two input prices differ.
            if (price.InputPerMillion != price.CachedInputPerMillion &&
                bucket.KnownCacheEvents != totals.EventCount)
            {
                // A mixed bucket lacks the output split for known/unknown rows.
                // Conservatively leave the entire bucket unpriced.
                unknownCache = checked(unknownCache + totals.EventCount - bucket.KnownCacheEvents);
                unpriced = checked(unpriced + totals.EventCount);
                continue;
            }
            var cached = totals.CachedInputTokens ?? 0;
            long creation = 0;
            decimal writeCost = 0;
            if (claude)
            {
                if (totals.CacheCreationTokens is not { } amount)
                {
                    unknownCreation = checked(unknownCreation + totals.EventCount - bucket.KnownCacheCreationEvents);
                    unpriced = checked(unpriced + totals.EventCount);
                    continue;
                }
                creation = amount;
                if (creation > 0)
                {
                    var five = price.CacheCreationFiveMinutePerMillion;
                    var hour = price.CacheCreationOneHourPerMillion;
                    // Identical explicit rates do not require the lifetime split.
                    if (five.HasValue && hour.HasValue && five.Value == hour.Value)
                        writeCost = creation * five.Value;
                    else if (totals.CacheCreationOneHourTokens is not { } hourTokens)
                    {
                        unknownLifetime = checked(unknownLifetime + totals.EventCount - bucket.KnownCacheLifetimeEvents);
                        if (five is null || hour is null) missingCacheRates.Add(bucket.Model);
                        unpriced = checked(unpriced + totals.EventCount);
                        continue;
                    }
                    else
                    {
                        var fiveTokens = creation - hourTokens;
                        if ((fiveTokens > 0 && five is null) || (hourTokens > 0 && hour is null))
                        {
                            missingCacheRates.Add(bucket.Model);
                            unpriced = checked(unpriced + totals.EventCount);
                            continue;
                        }
                        writeCost = fiveTokens * (five ?? 0) + hourTokens * (hour ?? 0);
                    }
                }
            }
            knownCost += ((totals.InputTokens - cached - creation) * price.InputPerMillion +
                cached * price.CachedInputPerMillion + writeCost + totals.OutputTokens * price.OutputPerMillion) / 1_000_000m;
            priced = checked(priced + totals.EventCount);
        }
        return new(table.Currency, knownCost, unpriced == 0 ? knownCost : null,
            priced, unpriced, missing.ToImmutableArray(), unknownModel, unknownCache)
        {
            MissingCachePriceModels = missingCacheRates.ToImmutableArray(),
            UnknownCacheCreationEvents = unknownCreation,
            UnknownCacheLifetimeEvents = unknownLifetime
        };
    }
}
