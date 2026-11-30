using AIMonitoring.Core;

namespace AIMonitoring.Runtime;

internal static class RefreshSchedule
{
    internal static DateTimeOffset Next(DateTimeOffset now, TimeSpan interval,
        int consecutiveFailures, Observation? observation, MonitoringRuntimeOptions options)
    {
        if (consecutiveFailures > 0)
        {
            // Never shorten an ordinary interval on failure; cap exponential growth.
            var ceiling = Math.Max(interval.Ticks, options.MaxRetryDelay.Ticks);
            var ticks = Math.Min(ceiling, interval.Ticks * Math.Pow(2, Math.Min(consecutiveFailures, 30)));
            return AddClamped(now, TimeSpan.FromTicks((long)ticks));
        }

        var next = AddClamped(now, interval);
        if (observation is SubscriptionObservation account && !account.Quotas.IsDefault)
        {
            foreach (var quota in account.Quotas)
            {
                // Ignore expired/reset timestamps from stale upstream responses.
                if (quota.ResetsAt is not { } reset || reset <= now) continue;
                var due = AddClamped(reset, options.ResetGracePeriod);
                if (due < next) next = due;
            }
        }
        return next;
    }

    private static DateTimeOffset AddClamped(DateTimeOffset value, TimeSpan duration)
    {
        var utc = value.ToUniversalTime();
        return duration.Ticks > (DateTimeOffset.MaxValue - utc).Ticks
            ? DateTimeOffset.MaxValue : utc + duration;
    }
}
