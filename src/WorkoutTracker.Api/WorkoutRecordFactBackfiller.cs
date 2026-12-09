using Microsoft.EntityFrameworkCore;
using WorkoutTracker.Infrastructure.Data;
using WorkoutTracker.Infrastructure.Data.Models;

namespace WorkoutTracker.Api;

internal static class WorkoutRecordFactBackfiller
{
    private const int BatchSize = 100;
    private const string BackfillLockKey = "workout-record-fact-backfill";

    internal static async Task EnsureCompleteAsync(
        WorkoutTrackerDbContext db,
        CancellationToken cancellationToken = default)
    {
        var executionStrategy = db.Database.CreateExecutionStrategy();
        while (true)
        {
            var hasMore = await executionStrategy.ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
                await WorkoutRecordFactManager.AcquireLocksAsync(db, [BackfillLockKey], cancellationToken);

                var state = await db.RecordFactBackfillStates
                    .FirstOrDefaultAsync(candidate => candidate.Id == 1, cancellationToken)
                    ?? throw new InvalidOperationException("The workout record fact backfill state is missing.");

                if (state.IsComplete)
                {
                    await transaction.CommitAsync(cancellationToken);
                    return false;
                }

                if (state.LastCompletedAt is null && state.LastSessionId is null)
                {
                    await db.ExerciseRecordProjections.ExecuteDeleteAsync(cancellationToken);
                    await db.WorkoutTotalRecordProjections.ExecuteDeleteAsync(cancellationToken);
                    await db.ExerciseRecordHeads.ExecuteDeleteAsync(cancellationToken);
                    await db.WorkoutTotalRecordHeads.ExecuteDeleteAsync(cancellationToken);
                    await db.ExerciseRecordReclassificationJobs.ExecuteDeleteAsync(cancellationToken);
                    var reconciliationState = await db.ExerciseRecordReconciliationStates
                        .FirstOrDefaultAsync(candidate => candidate.Id == 1, cancellationToken)
                        ?? throw new InvalidOperationException("The exercise record reconciliation state is missing.");
                    reconciliationState.IsInitialScanComplete = false;
                    reconciliationState.LastExerciseId = null;
                }

                var lastCompletedAt = state.LastCompletedAt;
                var lastSessionId = state.LastSessionId;
                var cursorCompletedAt = lastCompletedAt ?? DateTime.UnixEpoch;
                var cursorSessionId = lastSessionId ?? Guid.Empty;
                var page = await db.WorkoutSessions
                    .AsNoTracking()
                    .Where(session =>
                        lastCompletedAt == null ||
                        EF.Property<DateTime>(session, "CompletedAt") > cursorCompletedAt ||
                        (EF.Property<DateTime>(session, "CompletedAt") == cursorCompletedAt &&
                         session.WorkoutSessionId.CompareTo(cursorSessionId) > 0))
                    .OrderBy(session => EF.Property<DateTime>(session, "CompletedAt"))
                    .ThenBy(session => session.WorkoutSessionId)
                    .Select(session => new
                    {
                        session.WorkoutSessionId,
                        CompletedAt = EF.Property<DateTime>(session, "CompletedAt"),
                    })
                    .Take(BatchSize)
                    .ToListAsync(cancellationToken);

                if (page.Count == 0)
                {
                    state.IsComplete = true;
                    await db.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    return false;
                }

                var sessionIds = page.Select(item => item.WorkoutSessionId).ToArray();
                var sessions = await db.WorkoutSessions
                    .AsNoTracking()
                    .Include(session => session.LoggedExercises)
                    .Where(session => sessionIds.Contains(session.WorkoutSessionId))
                    .ToDictionaryAsync(session => session.WorkoutSessionId, cancellationToken);
                var exerciseHeadCache = new Dictionary<Guid, ExerciseRecordHead>();
                var workoutHeadCache = new Dictionary<Guid, WorkoutTotalRecordHead>();

                foreach (var item in page)
                {
                    var session = sessions[item.WorkoutSessionId];
                    await WorkoutRecordFactManager.BuildSessionFactsAsync(
                        db,
                        session,
                        exerciseHeadCache,
                        workoutHeadCache,
                        cancellationToken);
                    state.LastCompletedAt = item.CompletedAt;
                    state.LastSessionId = item.WorkoutSessionId;
                }

                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return true;
            });

            if (!hasMore)
            {
                break;
            }
        }

        await EnsureExerciseRecordReconciliationQueuedAsync(db, cancellationToken);
    }

    internal static async Task EnsureExerciseRecordReconciliationQueuedAsync(
        WorkoutTrackerDbContext db,
        CancellationToken cancellationToken = default)
    {
        var executionStrategy = db.Database.CreateExecutionStrategy();
        while (true)
        {
            var hasMore = await executionStrategy.ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
                await WorkoutRecordFactManager.AcquireLocksAsync(
                    db,
                    ["exercise-record-initial-reconciliation"],
                    cancellationToken);

                var state = await db.ExerciseRecordReconciliationStates
                    .FirstOrDefaultAsync(candidate => candidate.Id == 1, cancellationToken)
                    ?? throw new InvalidOperationException("The exercise record reconciliation state is missing.");
                if (state.IsInitialScanComplete)
                {
                    await transaction.CommitAsync(cancellationToken);
                    return false;
                }

                var lastExerciseId = state.LastExerciseId;
                var hasCursor = lastExerciseId is not null;
                var cursorExerciseId = lastExerciseId.GetValueOrDefault();
                var page = await db.ExerciseRecordProjections
                    .AsNoTracking()
                    .Where(projection =>
                        !hasCursor ||
                        projection.ExerciseId.CompareTo(cursorExerciseId) > 0)
                    .Select(projection => projection.ExerciseId)
                    .Distinct()
                    .OrderBy(exerciseId => exerciseId)
                    .Take(BatchSize)
                    .ToListAsync(cancellationToken);

                if (page.Count == 0)
                {
                    state.IsInitialScanComplete = true;
                    await db.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    return false;
                }

                foreach (var exerciseId in page)
                {
                    if (!await db.ExerciseRecordReclassificationJobs
                            .AnyAsync(job => job.ExerciseId == exerciseId, cancellationToken))
                    {
                        db.ExerciseRecordReclassificationJobs.Add(new ExerciseRecordReclassificationJob
                        {
                            ExerciseId = exerciseId,
                            Generation = 1,
                        });
                    }
                }

                state.LastExerciseId = page[^1];
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return true;
            });

            if (!hasMore)
            {
                return;
            }
        }
    }
}
