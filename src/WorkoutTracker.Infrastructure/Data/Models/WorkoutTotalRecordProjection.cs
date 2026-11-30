namespace WorkoutTracker.Infrastructure.Data.Models;

public class WorkoutTotalRecordProjection
{
    public Guid WorkoutSessionId { get; set; }

    public Guid? PlannedWorkoutId { get; set; }

    public decimal? CurrentTotalWeight { get; set; }

    public decimal? RecordTotalWeight { get; set; }

    public bool IsComplete { get; set; }

    public decimal? PriorMaximumTotalWeight { get; set; }

    public int PriorIncompleteCount { get; set; }

    public string RecordStatus { get; set; } = "unavailable";
}
