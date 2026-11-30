using System.Globalization;

namespace WorkoutTracker.Api;

internal sealed record WorkoutSummaryInputExercise(Guid ExerciseId, string? LoggedWeight);

internal sealed record WorkoutSummaryResult(
    int ExerciseCount,
    int? CompletedSets,
    int? TotalReps,
    decimal? TotalWeightMoved,
    string WeightStatus);

internal static class WorkoutSummaryCalculator
{
    private const int RepsPerSet = 10;
    internal const decimal MaximumSupportedWeight = 99_999_999_999_999_999_999.99999999m;

    internal static WorkoutSummaryResult Calculate(
        int? sets,
        IEnumerable<WorkoutSummaryInputExercise> exercises)
    {
        var groupedExercises = exercises
            .GroupBy(exercise => exercise.ExerciseId)
            .Select(group => group.Select(exercise => exercise.LoggedWeight).ToArray())
            .ToArray();
        var exerciseCount = groupedExercises.Length;
        int? completedSets = sets is null ? null : exerciseCount * sets.Value;
        int? totalReps = completedSets is null ? null : completedSets.Value * RepsPerSet;

        if (sets is null || exerciseCount == 0)
        {
            return new WorkoutSummaryResult(exerciseCount, completedSets, totalReps, null, "unavailable");
        }

        decimal totalWeight = 0;
        var usableWeightCount = 0;
        var hasIncompleteWeight = false;

        foreach (var weights in groupedExercises)
        {
            var parsedWeights = new List<decimal>();
            foreach (var weight in weights)
            {
                if (TryParseWeight(weight, out var parsed))
                {
                    parsedWeights.Add(parsed);
                }
                else
                {
                    hasIncompleteWeight = true;
                }
            }

            if (parsedWeights.Count == 0)
            {
                hasIncompleteWeight = true;
                continue;
            }

            decimal contribution;
            try
            {
                contribution = parsedWeights.Max() * sets.Value * RepsPerSet;
            }
            catch (OverflowException)
            {
                return new WorkoutSummaryResult(exerciseCount, completedSets, totalReps, null, "unavailable");
            }

            if (contribution > MaximumSupportedWeight - totalWeight ||
                contribution < -MaximumSupportedWeight - totalWeight)
            {
                return new WorkoutSummaryResult(exerciseCount, completedSets, totalReps, null, "unavailable");
            }

            totalWeight += contribution;
            usableWeightCount++;
        }

        if (usableWeightCount == 0)
        {
            return new WorkoutSummaryResult(exerciseCount, completedSets, totalReps, null, "unavailable");
        }

        return new WorkoutSummaryResult(
            exerciseCount,
            completedSets,
            totalReps,
            totalWeight,
            hasIncompleteWeight ? "partial" : "complete");
    }

    internal static bool TryParseWeight(string? value, out decimal weight)
    {
        if (!decimal.TryParse(
            StripKilogramSuffix(value),
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
            CultureInfo.InvariantCulture,
            out weight) ||
            !IsSupportedWeight(weight))
        {
            weight = default;
            return false;
        }

        return true;
    }

    internal static bool HasNumericWeightSyntax(string? value)
    {
        var numericText = StripKilogramSuffix(value);
        const NumberStyles numericStyles =
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent |
            NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite;
        return decimal.TryParse(numericText, numericStyles, CultureInfo.InvariantCulture, out _) ||
            double.TryParse(numericText, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
    }

    internal static bool IsSupportedWeight(decimal weight) =>
        weight <= MaximumSupportedWeight &&
        weight >= -MaximumSupportedWeight &&
        decimal.Round(weight, 8) == weight;

    private static string? StripKilogramSuffix(string? value)
    {
        var trimmed = value?.Trim();
        return trimmed is not null && trimmed.EndsWith("kg", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^2].TrimEnd()
            : trimmed;
    }
}
