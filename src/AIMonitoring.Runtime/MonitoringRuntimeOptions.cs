namespace AIMonitoring.Runtime;

public sealed record MonitoringRuntimeOptions
{
    public int MaxConcurrentCollections { get; init; } = 4;
    public TimeSpan CollectionTimeout { get; init; } = TimeSpan.FromSeconds(30);
}
