namespace WorkoutTracker.Infrastructure.Data.Models;

public class ExerciseRecordReclassificationJob
{
    public Guid ExerciseId { get; set; }

    public long Generation { get; set; }

    public DateTime? LastCompletedAt { get; set; }

    public Guid? LastSessionId { get; set; }

    public decimal? PriorMaximumWeight { get; set; }

    public int PriorMalformedCount { get; set; }
}
