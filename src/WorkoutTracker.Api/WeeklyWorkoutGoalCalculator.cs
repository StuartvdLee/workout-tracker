namespace WorkoutTracker.Api;

internal static class WeeklyWorkoutGoalCalculator
{
    internal static DateOnly WeekStart(DateTime instant, TimeZoneInfo zone)
    {
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(instant, zone));
        return date.AddDays(-((int)date.DayOfWeek + 6) % 7);
    }

    internal static DateTime WeekBoundary(DateOnly monday, TimeZoneInfo zone)
    {
        var local = monday.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(local))
            local = local.AddMinutes(1);
        if (zone.IsAmbiguousTime(local))
            return new DateTimeOffset(local, zone.GetAmbiguousTimeOffsets(local).Max()).UtcDateTime;
        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }

    internal static bool TryGetZone(string? id, out TimeZoneInfo? zone)
    {
        zone = null;
        if (string.IsNullOrWhiteSpace(id) || id.Length > 100 ||
            (!string.Equals(id, "UTC", StringComparison.Ordinal) &&
             !TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out _)))
            return false;
        return TimeZoneInfo.TryFindSystemTimeZoneById(id, out zone);
    }
}
