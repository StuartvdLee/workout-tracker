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

            totalWeight += parsedWeights.Max() * sets.Value * RepsPerSet;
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

    internal static bool TryParseWeight(string? value, out decimal weight) =>
        decimal.TryParse(
            value,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
            CultureInfo.InvariantCulture,
            out weight);
}
