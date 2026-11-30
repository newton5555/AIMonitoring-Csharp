namespace AIMonitoring.Runtime;

public sealed record MonitoringRuntimeOptions
{
    public int MaxConcurrentCollections { get; init; } = 4;
    public TimeSpan MaxRetryDelay { get; init; } = TimeSpan.FromMinutes(15);
    public TimeSpan ResetGracePeriod { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan CollectionTimeout { get; init; } = TimeSpan.FromSeconds(30);
}
