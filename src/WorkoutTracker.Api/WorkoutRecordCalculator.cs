using System.Globalization;

namespace WorkoutTracker.Api;

internal sealed record WorkoutRecordResult(string Status, decimal? Weight);

internal static class WorkoutRecordCalculator
{
    internal static WorkoutRecordResult CalculateExerciseRecord(
        string? currentWeight,
        decimal? priorMaximum,
        int priorMalformedCount)
    {
        if (!WorkoutSummaryCalculator.TryParseWeight(currentWeight, out var parsed))
        {
            return new WorkoutRecordResult("unavailable", null);
        }

        return CalculateExerciseRecord(parsed, false, priorMaximum, priorMalformedCount);
    }

    internal static WorkoutRecordResult CalculateExerciseRecord(
        decimal? currentMaximum,
        bool hasMalformedWeight,
        decimal? priorMaximum,
        int priorMalformedCount)
    {
        if (currentMaximum is null || hasMalformedWeight || priorMalformedCount > 0)
        {
            return new WorkoutRecordResult("unavailable", currentMaximum);
        }

        return new WorkoutRecordResult(
            priorMaximum is null || currentMaximum > priorMaximum
                ? "record"
                : "not-record",
            currentMaximum);
    }

    internal static WorkoutRecordResult CalculateWorkoutTotal(
        decimal? currentTotal,
        bool currentComplete,
        decimal? priorMaximum,
        int priorIncompleteCount)
    {
        if (!currentComplete || currentTotal is null || priorIncompleteCount > 0)
        {
            return new WorkoutRecordResult("unavailable", currentTotal);
        }

        return new WorkoutRecordResult(
            priorMaximum is null || currentTotal > priorMaximum
                ? "record"
                : "not-record",
            currentTotal);
    }

    internal static bool TryParseWeight(string? value, out decimal weight) =>
        WorkoutSummaryCalculator.TryParseWeight(value, out weight);
}
