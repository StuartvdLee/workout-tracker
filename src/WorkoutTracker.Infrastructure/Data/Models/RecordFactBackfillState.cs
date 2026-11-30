namespace WorkoutTracker.Infrastructure.Data.Models;

public class RecordFactBackfillState
{
    public short Id { get; set; }

    public bool IsComplete { get; set; }

    public DateTime? LastCompletedAt { get; set; }

    public Guid? LastSessionId { get; set; }
}
