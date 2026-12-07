namespace WorkoutTracker.Infrastructure.Data.Models;

public class ExerciseRecordReconciliationState
{
    public short Id { get; set; }

    public bool IsInitialScanComplete { get; set; }

    public Guid? LastExerciseId { get; set; }
}
