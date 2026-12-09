using Microsoft.EntityFrameworkCore;
using WorkoutTracker.Infrastructure.Data.Models;

namespace WorkoutTracker.Infrastructure.Data;

public class WorkoutTrackerDbContext(DbContextOptions<WorkoutTrackerDbContext> options)
    : DbContext(options)
{
    public DbSet<WorkoutType> WorkoutTypes => Set<WorkoutType>();
    public DbSet<Workout> Workouts => Set<Workout>();
    public DbSet<Exercise> Exercises => Set<Exercise>();
    public DbSet<WorkoutExercise> WorkoutExercises => Set<WorkoutExercise>();
    public DbSet<Muscle> Muscles => Set<Muscle>();
    public DbSet<ExerciseMuscle> ExerciseMuscles => Set<ExerciseMuscle>();
    public DbSet<PlannedWorkout> PlannedWorkouts => Set<PlannedWorkout>();
    public DbSet<PlannedWorkoutExercise> PlannedWorkoutExercises => Set<PlannedWorkoutExercise>();
    public DbSet<WorkoutSession> WorkoutSessions => Set<WorkoutSession>();
    public DbSet<LoggedExercise> LoggedExercises => Set<LoggedExercise>();
    public DbSet<WorkoutCompletionReceipt> WorkoutCompletionReceipts => Set<WorkoutCompletionReceipt>();
    public DbSet<WorkoutCompletionRejection> WorkoutCompletionRejections => Set<WorkoutCompletionRejection>();
    public DbSet<ExerciseRecordProjection> ExerciseRecordProjections => Set<ExerciseRecordProjection>();
    public DbSet<WorkoutTotalRecordProjection> WorkoutTotalRecordProjections => Set<WorkoutTotalRecordProjection>();
    public DbSet<ExerciseRecordHead> ExerciseRecordHeads => Set<ExerciseRecordHead>();
    public DbSet<ExerciseRecordReclassificationJob> ExerciseRecordReclassificationJobs => Set<ExerciseRecordReclassificationJob>();
    public DbSet<ExerciseRecordReconciliationState> ExerciseRecordReconciliationStates => Set<ExerciseRecordReconciliationState>();
    public DbSet<WorkoutTotalRecordHead> WorkoutTotalRecordHeads => Set<WorkoutTotalRecordHead>();
    public DbSet<RecordFactBackfillState> RecordFactBackfillStates => Set<RecordFactBackfillState>();
    public DbSet<WeeklyWorkoutGoalChange> WeeklyWorkoutGoalChanges => Set<WeeklyWorkoutGoalChange>();
    public DbSet<WeeklySummaryRevision> WeeklySummaryRevisions => Set<WeeklySummaryRevision>();
    public DbSet<WeeklySummaryContinuation> WeeklySummaryContinuations => Set<WeeklySummaryContinuation>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("workout_tracker");

        modelBuilder.Entity<WeeklyWorkoutGoalChange>(entity =>
        {
            entity.HasKey(e => e.Revision);
            entity.Property(e => e.Revision).ValueGeneratedNever();
            entity.HasIndex(e => e.OperationId).IsUnique();
            entity.HasIndex(e => new { e.ChangedAt, e.Revision });
            entity.ToTable(t => t.HasCheckConstraint("ck_weekly_goal_positive", "goal > 0"));
        });

        modelBuilder.Entity<WeeklySummaryRevision>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.HasData(new WeeklySummaryRevision { Id = 1, Revision = 0 });
        });

        modelBuilder.Entity<WeeklySummaryContinuation>(entity =>
        {
            entity.HasKey(e => e.Token);
            entity.Property(e => e.Token).ValueGeneratedNever();
            entity.Property(e => e.TimeZone).HasMaxLength(100).IsRequired();
            entity.HasIndex(e => e.ExpiresAt);
        });

        modelBuilder.Entity<WorkoutCompletionReceipt>(entity =>
        {
            entity.HasKey(e => e.OperationId);
            entity.Property(e => e.RequestFingerprint).IsRequired().HasMaxLength(67);
        });

        modelBuilder.Entity<WorkoutCompletionRejection>(entity =>
        {
            entity.HasKey(e => new { e.OperationId, e.RequestFingerprint });
            entity.Property(e => e.RequestFingerprint).HasMaxLength(67);
            entity.Property(e => e.Error).IsRequired().HasMaxLength(200);
        });

        modelBuilder.Entity<ExerciseRecordProjection>(entity =>
        {
            entity.HasKey(e => new { e.WorkoutSessionId, e.ExerciseId });
            entity.Property(e => e.CurrentMaximumWeight).HasPrecision(28, 8);
            entity.Property(e => e.RecordWeight).HasPrecision(28, 8);
            entity.Property(e => e.PriorMaximumWeight).HasPrecision(28, 8);
            entity.Property(e => e.RecordStatus).IsRequired().HasMaxLength(20);
            entity.HasOne<WorkoutSession>()
                .WithMany()
                .HasForeignKey(e => e.WorkoutSessionId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Exercise>()
                .WithMany()
                .HasForeignKey(e => e.ExerciseId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(e => new { e.ExerciseId, e.CurrentMaximumWeight });
            entity.HasIndex(e => new { e.ExerciseId, e.HasMalformedWeight });
        });

        modelBuilder.Entity<WorkoutTotalRecordProjection>(entity =>
        {
            entity.HasKey(e => e.WorkoutSessionId);
            entity.Property(e => e.CurrentTotalWeight).HasPrecision(28, 8);
            entity.Property(e => e.RecordTotalWeight).HasPrecision(28, 8);
            entity.Property(e => e.PriorMaximumTotalWeight).HasPrecision(28, 8);
            entity.Property(e => e.RecordStatus).IsRequired().HasMaxLength(20);
            entity.HasOne<WorkoutSession>()
                .WithMany()
                .HasForeignKey(e => e.WorkoutSessionId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(e => new { e.PlannedWorkoutId, e.CurrentTotalWeight });
            entity.HasIndex(e => new { e.PlannedWorkoutId, e.IsComplete });
        });

        modelBuilder.Entity<ExerciseRecordHead>(entity =>
        {
            entity.HasKey(e => e.ExerciseId);
            entity.Property(e => e.MaximumWeight).HasPrecision(28, 8);
            entity.HasOne<Exercise>()
                .WithMany()
                .HasForeignKey(e => e.ExerciseId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ExerciseRecordReclassificationJob>(entity =>
        {
            entity.HasKey(e => e.ExerciseId);
            entity.Property(e => e.PriorMaximumWeight).HasPrecision(28, 8);
            entity.HasOne<Exercise>()
                .WithMany()
                .HasForeignKey(e => e.ExerciseId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ExerciseRecordReconciliationState>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.HasData(new ExerciseRecordReconciliationState
            {
                Id = 1,
                IsInitialScanComplete = false,
            });
        });

        modelBuilder.Entity<WorkoutTotalRecordHead>(entity =>
        {
            entity.HasKey(e => e.PlannedWorkoutId);
            entity.Property(e => e.MaximumTotalWeight).HasPrecision(28, 8);
        });

        modelBuilder.Entity<RecordFactBackfillState>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedNever();
        });

        modelBuilder.Entity<WorkoutType>(entity =>
        {
            entity.HasKey(e => e.WorkoutTypeId);
            entity.Property(e => e.Name).IsRequired();
        });

        modelBuilder.Entity<Workout>(entity =>
        {
            entity.HasKey(e => e.WorkoutId);
            entity.Property(e => e.WorkoutDate).IsRequired();

            entity.HasOne(e => e.WorkoutType)
                .WithMany(wt => wt.Workouts)
                .HasForeignKey(e => e.WorkoutTypeId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Exercise>(entity =>
        {
            entity.HasKey(e => e.ExerciseId);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(150);
            entity.HasIndex(e => e.Name)
                .IsUnique();
            entity.ToTable(t => t.HasCheckConstraint("ck_exercises_name_length", "length(name) <= 150"));
        });

        modelBuilder.Entity<Muscle>(entity =>
        {
            entity.HasKey(e => e.MuscleId);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(100);
            entity.ToTable(t => t.HasCheckConstraint("ck_muscles_name_length", "length(name) <= 100"));

            entity.HasData(
                new Muscle { MuscleId = Guid.Parse("a1000000-0000-0000-0000-00000000000c"), Name = "Adductors" },
                new Muscle { MuscleId = Guid.Parse("a1000000-0000-0000-0000-000000000001"), Name = "Back" },
                new Muscle { MuscleId = Guid.Parse("a1000000-0000-0000-0000-000000000002"), Name = "Biceps" },
                new Muscle { MuscleId = Guid.Parse("a1000000-0000-0000-0000-000000000003"), Name = "Calves" },
                new Muscle { MuscleId = Guid.Parse("a1000000-0000-0000-0000-000000000004"), Name = "Chest" },
                new Muscle { MuscleId = Guid.Parse("a1000000-0000-0000-0000-000000000005"), Name = "Core" },
                new Muscle { MuscleId = Guid.Parse("a1000000-0000-0000-0000-000000000006"), Name = "Forearms" },
                new Muscle { MuscleId = Guid.Parse("a1000000-0000-0000-0000-000000000007"), Name = "Glutes" },
                new Muscle { MuscleId = Guid.Parse("a1000000-0000-0000-0000-000000000008"), Name = "Hamstrings" },
                new Muscle { MuscleId = Guid.Parse("a1000000-0000-0000-0000-000000000009"), Name = "Quads" },
                new Muscle { MuscleId = Guid.Parse("a1000000-0000-0000-0000-00000000000a"), Name = "Shoulders" },
                new Muscle { MuscleId = Guid.Parse("a1000000-0000-0000-0000-00000000000b"), Name = "Triceps" }
            );
        });

        modelBuilder.Entity<ExerciseMuscle>(entity =>
        {
            entity.HasKey(e => e.ExerciseMuscleId);

            entity.HasOne(e => e.Exercise)
                .WithMany(ex => ex.ExerciseMuscles)
                .HasForeignKey(e => e.ExerciseId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Muscle)
                .WithMany(m => m.ExerciseMuscles)
                .HasForeignKey(e => e.MuscleId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => new { e.ExerciseId, e.MuscleId })
                .IsUnique();
        });

        modelBuilder.Entity<WorkoutExercise>(entity =>
        {
            entity.HasKey(e => e.WorkoutExerciseId);

            entity.HasOne(e => e.Workout)
                .WithMany(w => w.WorkoutExercises)
                .HasForeignKey(e => e.WorkoutId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Exercise)
                .WithMany(ex => ex.WorkoutExercises)
                .HasForeignKey(e => e.ExerciseId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PlannedWorkout>(entity =>
        {
            entity.HasKey(e => e.PlannedWorkoutId);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(150);
            entity.HasIndex(e => e.Name).IsUnique();
            entity.ToTable(t => t.HasCheckConstraint("ck_planned_workouts_name_length", "length(name) <= 150"));
            entity.Property<DateTime>("CreatedAt").HasDefaultValueSql("now()");
            entity.Property<DateTime>("UpdatedAt").HasDefaultValueSql("now()");
        });

        modelBuilder.Entity<PlannedWorkoutExercise>(entity =>
        {
            entity.HasKey(e => e.PlannedWorkoutExerciseId);

            entity.HasOne(e => e.PlannedWorkout)
                .WithMany(pw => pw.Exercises)
                .HasForeignKey(e => e.PlannedWorkoutId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Exercise)
                .WithMany(ex => ex.PlannedWorkoutExercises)
                .HasForeignKey(e => e.ExerciseId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => new { e.PlannedWorkoutId, e.ExerciseId }).IsUnique();
        });

        modelBuilder.Entity<WorkoutSession>(entity =>
        {
            entity.HasKey(e => e.WorkoutSessionId);

            entity.Property(e => e.WorkoutName).HasMaxLength(150);

            entity.HasOne(e => e.PlannedWorkout)
                .WithMany(pw => pw.Sessions)
                .HasForeignKey(e => e.PlannedWorkoutId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.Property<DateTime>("CompletedAt").HasDefaultValueSql("now()");
            entity.HasIndex("CompletedAt", nameof(WorkoutSession.WorkoutSessionId));

            entity.ToTable(t =>
            {
                t.HasCheckConstraint(
                    "ck_workout_session_overall_effort_range",
                    "overall_effort IS NULL OR (overall_effort >= 1 AND overall_effort <= 10)");
                t.HasCheckConstraint(
                    "ck_workout_session_sets_allowed",
                    "sets IS NULL OR sets IN (3, 5)");
            });
        });

        modelBuilder.Entity<LoggedExercise>(entity =>
        {
            entity.HasKey(e => e.LoggedExerciseId);

            entity.HasOne(e => e.WorkoutSession)
                .WithMany(ws => ws.LoggedExercises)
                .HasForeignKey(e => e.WorkoutSessionId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Exercise)
                .WithMany(ex => ex.LoggedExercises)
                .HasForeignKey(e => e.ExerciseId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable(t => t.HasCheckConstraint(
                "ck_logged_exercise_effort_range",
                "effort IS NULL OR (effort >= 1 AND effort <= 10)"));
        });
    }
}
