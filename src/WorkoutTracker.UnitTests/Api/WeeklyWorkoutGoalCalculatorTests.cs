using System.Reflection;
using Xunit;

namespace WorkoutTracker.UnitTests.Api;

public class WeeklyWorkoutGoalCalculatorTests
{
    private static T Calculate<T>(string method, params object[] arguments)
    {
        var type = typeof(Program).Assembly.GetType("WorkoutTracker.Api.WeeklyWorkoutGoalCalculator", throwOnError: true)!;
        var target = type.GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic)!;
        return Assert.IsType<T>(target.Invoke(null, arguments));
    }

    [Fact]
    public void WeekStartUsesLocalMondayAcrossYearAndDst()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam");
        Assert.Equal(new DateOnly(2024, 12, 30), Calculate<DateOnly>("WeekStart",
            new DateTime(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc), zone));
        Assert.Equal(new DateOnly(2026, 3, 23), Calculate<DateOnly>("WeekStart",
            new DateTime(2026, 3, 29, 21, 59, 0, DateTimeKind.Utc), zone));
        Assert.Equal(new DateOnly(2026, 3, 30), Calculate<DateOnly>("WeekStart",
            new DateTime(2026, 3, 29, 22, 0, 0, DateTimeKind.Utc), zone));
    }

    [Fact]
    public void WeekBoundaryUsesFirstValidInstantForSkippedMidnight()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Africa/Casablanca");
        Assert.Equal(new DateTime(2009, 6, 1, 0, 0, 0, DateTimeKind.Utc),
            Calculate<DateTime>("WeekBoundary", new DateOnly(2009, 6, 1), zone));
    }

    [Fact]
    public void WeekBoundaryUsesEarlierInstantForAmbiguousMidnight()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Antarctica/Vostok");
        Assert.Equal(new DateTime(2023, 12, 17, 17, 0, 0, DateTimeKind.Utc),
            Calculate<DateTime>("WeekBoundary", new DateOnly(2023, 12, 18), zone));
    }
}
