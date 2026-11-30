namespace WorkoutTracker.Infrastructure.Data.Models;

public class ExerciseRecordProjection
{
    public Guid WorkoutSessionId { get; set; }

    public Guid ExerciseId { get; set; }

    public decimal? CurrentMaximumWeight { get; set; }

    public decimal? RecordWeight { get; set; }

    public bool HasMalformedWeight { get; set; }

    public decimal? PriorMaximumWeight { get; set; }

    public int PriorMalformedCount { get; set; }

    public string RecordStatus { get; set; } = "unavailable";
}
