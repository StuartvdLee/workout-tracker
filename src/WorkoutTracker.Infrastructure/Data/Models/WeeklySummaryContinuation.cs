namespace WorkoutTracker.Infrastructure.Data.Models;

public class WeeklySummaryContinuation
{
    public Guid Token { get; set; }
    public string TimeZone { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
    public DateTime SnapshotAt { get; set; }
    public long Revision { get; set; }
    public DateOnly CurrentWeek { get; set; }
    public int CurrentGoal { get; set; }
    public long CurrentCount { get; set; }
    public DateOnly ProcessingWeek { get; set; }
    public long ProcessingCount { get; set; }
    public long Streak { get; set; }
    public long RunLength { get; set; }
    public long LongestStreak { get; set; }
    public bool CurrentStreakOpen { get; set; }
    public DateTime? CursorAt { get; set; }
    public Guid? CursorId { get; set; }
}
