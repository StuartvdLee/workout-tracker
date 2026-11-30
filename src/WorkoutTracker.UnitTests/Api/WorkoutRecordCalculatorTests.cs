using WorkoutTracker.Api;
using Xunit;

namespace WorkoutTracker.UnitTests.Api;

public class WorkoutRecordCalculatorTests
{
    [Fact]
    public void CalculateExerciseRecord_FirstAndImprovedWeightsAreRecords()
    {
        Assert.Equal("record", WorkoutRecordCalculator.CalculateExerciseRecord("50", null, 0).Status);
        Assert.Equal("record", WorkoutRecordCalculator.CalculateExerciseRecord("55", 50m, 0).Status);
    }

    [Fact]
    public void CalculateExerciseRecord_TiesAndLowerWeightsAreNotRecords()
    {
        Assert.Equal("not-record", WorkoutRecordCalculator.CalculateExerciseRecord("50", 50m, 0).Status);
        Assert.Equal("not-record", WorkoutRecordCalculator.CalculateExerciseRecord("45", 50m, 0).Status);
    }

    [Fact]
    public void CalculateExerciseRecord_UnrelatedOrMalformedHistoryDoesNotCreateUnsupportedRecord()
    {
        Assert.Equal("unavailable", WorkoutRecordCalculator.CalculateExerciseRecord(null, null, 0).Status);
        Assert.Equal("unavailable", WorkoutRecordCalculator.CalculateExerciseRecord("55", 50m, 1).Status);
        Assert.Equal("unavailable", WorkoutRecordCalculator.CalculateExerciseRecord("bad", null, 0).Status);
    }

    [Fact]
    public void CalculateWorkoutTotalRecord_UsesOnlyCompleteComparableTotals()
    {
        Assert.Equal("record", WorkoutRecordCalculator.CalculateWorkoutTotal(200m, true, null, 0).Status);
        Assert.Equal("record", WorkoutRecordCalculator.CalculateWorkoutTotal(250m, true, 200m, 0).Status);
        Assert.Equal("not-record", WorkoutRecordCalculator.CalculateWorkoutTotal(200m, true, 200m, 0).Status);
        Assert.Equal("unavailable", WorkoutRecordCalculator.CalculateWorkoutTotal(null, false, 100m, 0).Status);
        Assert.Equal("unavailable", WorkoutRecordCalculator.CalculateWorkoutTotal(200m, true, 100m, 1).Status);
    }
}
