namespace WorkoutTracker.Infrastructure.Data.Models;

public class ExerciseRecordHead
{
    public Guid ExerciseId { get; set; }

    public decimal? MaximumWeight { get; set; }

    public int MalformedCount { get; set; }
}
