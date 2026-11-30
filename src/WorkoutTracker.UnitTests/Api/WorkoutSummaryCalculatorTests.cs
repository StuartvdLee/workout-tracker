using System.Globalization;
using WorkoutTracker.Api;
using Xunit;

namespace WorkoutTracker.UnitTests.Api;

public class WorkoutSummaryCalculatorTests
{
    [Theory]
    [InlineData(3, 6, 60, 900)]
    [InlineData(5, 10, 100, 1500)]
    public void Calculate_UsesSessionSetCountAndTenRepsPerSet(
        int sets, int expectedCompletedSets, int expectedReps, int expectedWeight)
    {
        var result = WorkoutSummaryCalculator.Calculate(sets,
        [
            new WorkoutSummaryInputExercise(Guid.NewGuid(), "10"),
            new WorkoutSummaryInputExercise(Guid.NewGuid(), "20"),
        ]);

        Assert.Equal(2, result.ExerciseCount);
        Assert.Equal(expectedCompletedSets, result.CompletedSets);
        Assert.Equal(expectedReps, result.TotalReps);
        Assert.Equal((decimal)expectedWeight, result.TotalWeightMoved);
        Assert.Equal("complete", result.WeightStatus);
    }

    [Fact]
    public void Calculate_PreservesDecimalPrecisionAndCountsDistinctExercises()
    {
        var exerciseId = Guid.NewGuid();

        var result = WorkoutSummaryCalculator.Calculate(3,
        [
            new WorkoutSummaryInputExercise(exerciseId, "12.35"),
            new WorkoutSummaryInputExercise(exerciseId, "12.35"),
        ]);

        Assert.Equal(1, result.ExerciseCount);
        Assert.Equal(3, result.CompletedSets);
        Assert.Equal(30, result.TotalReps);
        Assert.Equal(370.5m, result.TotalWeightMoved);
    }

    [Fact]
    public void Calculate_MarksPartialWhenSomeWeightsAreMissingOrMalformed()
    {
        var result = WorkoutSummaryCalculator.Calculate(5,
        [
            new WorkoutSummaryInputExercise(Guid.NewGuid(), "12.5"),
            new WorkoutSummaryInputExercise(Guid.NewGuid(), null),
            new WorkoutSummaryInputExercise(Guid.NewGuid(), "unknown"),
        ]);

        Assert.Equal(625m, result.TotalWeightMoved);
        Assert.Equal("partial", result.WeightStatus);
    }

    [Theory]
    [InlineData(null, "10")]
    [InlineData(3, null)]
    [InlineData(3, "not-a-weight")]
    public void Calculate_DoesNotRepresentUnavailableWeightsAsZero(int? sets, string? weight)
    {
        var result = WorkoutSummaryCalculator.Calculate(sets,
        [
            new WorkoutSummaryInputExercise(Guid.NewGuid(), weight),
        ]);

        Assert.Null(result.TotalWeightMoved);
        Assert.Equal("unavailable", result.WeightStatus);
        if (sets is null)
        {
            Assert.Null(result.CompletedSets);
            Assert.Null(result.TotalReps);
        }
    }

    [Fact]
    public void Calculate_ZeroExercisesHasKnownCountsButUnavailableWeight()
    {
        var result = WorkoutSummaryCalculator.Calculate(3, []);

        Assert.Equal(0, result.ExerciseCount);
        Assert.Equal(0, result.CompletedSets);
        Assert.Equal(0, result.TotalReps);
        Assert.Null(result.TotalWeightMoved);
        Assert.Equal("unavailable", result.WeightStatus);
    }

    [Fact]
    public void TryParseWeight_EnforcesNumeric28Scale8RangeAndPrecision()
    {
        Assert.True(WorkoutSummaryCalculator.TryParseWeight(
            "99999999999999999999.99999999",
            out var maximum));
        Assert.Equal(WorkoutSummaryCalculator.MaximumSupportedWeight, maximum);
        Assert.True(WorkoutSummaryCalculator.TryParseWeight("0.00000001", out var precisionBoundary));
        Assert.Equal(0.00000001m, precisionBoundary);
        Assert.True(WorkoutSummaryCalculator.TryParseWeight("80 KG", out var valueWithUnit));
        Assert.Equal(80m, valueWithUnit);
        Assert.False(WorkoutSummaryCalculator.TryParseWeight("0.000000009", out _));
        Assert.False(WorkoutSummaryCalculator.TryParseWeight("1.000000004", out _));
        Assert.False(WorkoutSummaryCalculator.TryParseWeight("100000000000000000000", out _));
        Assert.False(WorkoutSummaryCalculator.TryParseWeight(
            decimal.MaxValue.ToString(CultureInfo.InvariantCulture),
            out _));
        Assert.True(WorkoutSummaryCalculator.HasNumericWeightSyntax("1e1000"));
        Assert.False(WorkoutSummaryCalculator.HasNumericWeightSyntax("not-a-weight"));
    }

    [Fact]
    public void Calculate_UnrepresentableWeightsAndDerivedTotalsAreUnavailable()
    {
        var oversizedWeight = WorkoutSummaryCalculator.Calculate(3,
        [
            new WorkoutSummaryInputExercise(Guid.NewGuid(), "100000000000000000000"),
        ]);
        var decimalMaximum = WorkoutSummaryCalculator.Calculate(3,
        [
            new WorkoutSummaryInputExercise(Guid.NewGuid(), decimal.MaxValue.ToString(CultureInfo.InvariantCulture)),
        ]);
        var oversizedTotal = WorkoutSummaryCalculator.Calculate(3,
        [
            new WorkoutSummaryInputExercise(
                Guid.NewGuid(),
                WorkoutSummaryCalculator.MaximumSupportedWeight.ToString(CultureInfo.InvariantCulture)),
        ]);

        Assert.Null(oversizedWeight.TotalWeightMoved);
        Assert.Equal("unavailable", oversizedWeight.WeightStatus);
        Assert.Null(decimalMaximum.TotalWeightMoved);
        Assert.Equal("unavailable", decimalMaximum.WeightStatus);
        Assert.Null(oversizedTotal.TotalWeightMoved);
        Assert.Equal("unavailable", oversizedTotal.WeightStatus);
    }

    [Fact]
    public void Calculate_CombinedTotalOutsidePersistedRangeIsUnavailable()
    {
        var result = WorkoutSummaryCalculator.Calculate(3,
        [
            new WorkoutSummaryInputExercise(Guid.NewGuid(), "2000000000000000000"),
            new WorkoutSummaryInputExercise(Guid.NewGuid(), "2000000000000000000"),
        ]);

        Assert.Null(result.TotalWeightMoved);
        Assert.Equal("unavailable", result.WeightStatus);
    }
}
