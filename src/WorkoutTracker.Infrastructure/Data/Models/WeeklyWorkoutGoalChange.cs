namespace WorkoutTracker.Infrastructure.Data.Models;

public class WeeklyWorkoutGoalChange
{
    public long Revision { get; set; }
    public Guid OperationId { get; set; } = Guid.NewGuid();
    public DateTime ChangedAt { get; set; }
    public int Goal { get; set; }
}
