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
}
