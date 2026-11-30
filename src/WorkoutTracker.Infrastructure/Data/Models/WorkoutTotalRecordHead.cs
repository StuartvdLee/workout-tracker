namespace WorkoutTracker.Infrastructure.Data.Models;

public class WorkoutTotalRecordHead
{
    public Guid PlannedWorkoutId { get; set; }

    public decimal? MaximumTotalWeight { get; set; }

    public int IncompleteCount { get; set; }
}
