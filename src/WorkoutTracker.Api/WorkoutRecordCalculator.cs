using System.Globalization;

namespace WorkoutTracker.Api;

internal sealed record WorkoutRecordResult(string Status, decimal? Weight);
internal sealed record ExerciseRecordHistoryState(decimal? MaximumWeight, int MalformedCount);
internal sealed record ExerciseRecordHistoryStep(WorkoutRecordResult Result, ExerciseRecordHistoryState NextState);

internal static class WorkoutRecordCalculator
{
    internal static ExerciseRecordHistoryStep ClassifyNextExerciseRecord(
        decimal? currentMaximum,
        bool hasMalformedWeight,
        ExerciseRecordHistoryState priorState)
    {
        var result = CalculateExerciseRecord(
            currentMaximum,
            hasMalformedWeight,
            priorState.MaximumWeight,
            priorState.MalformedCount);
        var nextMaximum = currentMaximum is null
            ? priorState.MaximumWeight
            : priorState.MaximumWeight is null
                ? currentMaximum
                : Math.Max(priorState.MaximumWeight.Value, currentMaximum.Value);
        return new ExerciseRecordHistoryStep(
            result,
            new ExerciseRecordHistoryState(
                nextMaximum,
                priorState.MalformedCount + (hasMalformedWeight ? 1 : 0)));
    }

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
        if (currentMaximum is null ||
            !WorkoutSummaryCalculator.IsSupportedWeight(currentMaximum.Value))
        {
            return new WorkoutRecordResult("unavailable", null);
        }

        if (hasMalformedWeight || priorMalformedCount > 0)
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
        if (currentTotal is null ||
            !WorkoutSummaryCalculator.IsSupportedWeight(currentTotal.Value))
        {
            return new WorkoutRecordResult("unavailable", null);
        }

        if (!currentComplete || priorIncompleteCount > 0)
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
