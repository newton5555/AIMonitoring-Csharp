namespace AIMonitoring.Core;

public static class LocalCalendar
{
    /// <summary>Earliest valid local time on or after midnight. For an overlap, use the earlier UTC instant.
    /// A skipped local date shares the following day's boundary. Supports ordinary time-zone transition gaps.</summary>
    public static DateTimeOffset StartOfDay(DateOnly date, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local))
        {
            // Find the first valid instant after a midnight gap, then refine to tick precision.
            var invalid = local;
            var valid = local;
            do
            {
                if (valid - local >= TimeSpan.FromDays(2)) throw new InvalidOperationException("Unresolvable local date.");
                invalid = valid;
                valid = valid.AddMinutes(1);
            } while (zone.IsInvalidTime(valid));
            while (valid.Ticks - invalid.Ticks > 1)
            {
                var mid = new DateTime(invalid.Ticks + (valid.Ticks - invalid.Ticks) / 2, DateTimeKind.Unspecified);
                if (zone.IsInvalidTime(mid)) invalid = mid; else valid = mid;
            }
            local = valid;
        }
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }
}
