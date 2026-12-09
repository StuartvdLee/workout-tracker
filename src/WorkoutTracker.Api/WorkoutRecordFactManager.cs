using Microsoft.EntityFrameworkCore;
using WorkoutTracker.Infrastructure.Data;
using WorkoutTracker.Infrastructure.Data.Models;

namespace WorkoutTracker.Api;

internal sealed record ExerciseRecordContribution(Guid ExerciseId, decimal? MaximumWeight, bool HasMalformedWeight);

internal static class WorkoutRecordFactManager
{
    private sealed record ReclassificationPageItem(ExerciseRecordProjection Projection, DateTime CompletedAt);

    internal const int ReclassificationBatchSize = 250;

    internal static async Task AcquireSessionLocksAsync(
        WorkoutTrackerDbContext db,
        WorkoutSession session,
        CancellationToken cancellationToken = default)
    {
        var existingExerciseIds = await db.ExerciseRecordProjections
            .Where(projection => projection.WorkoutSessionId == session.WorkoutSessionId)
            .Select(projection => projection.ExerciseId)
            .ToListAsync(cancellationToken);
        var existingWorkoutId = await db.WorkoutTotalRecordProjections
            .Where(projection => projection.WorkoutSessionId == session.WorkoutSessionId)
            .Select(projection => projection.PlannedWorkoutId)
            .FirstOrDefaultAsync(cancellationToken);

        var keys = existingExerciseIds
            .Concat(session.LoggedExercises.Select(exercise => exercise.ExerciseId))
            .Distinct()
            .Select(id => $"exercise:{id:N}")
            .ToList();
        if (existingWorkoutId is not null)
        {
            keys.Add($"workout:{existingWorkoutId.Value:N}");
        }
        else if (session.PlannedWorkoutId is not null)
        {
            keys.Add($"workout:{session.PlannedWorkoutId.Value:N}");
        }

        await AcquireLocksAsync(db, keys, cancellationToken);
    }

    internal static async Task AcquireLocksAsync(
        WorkoutTrackerDbContext db,
        IEnumerable<string> keys,
        CancellationToken cancellationToken = default)
    {
        foreach (var key in keys.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))",
                cancellationToken);
        }
    }

    internal static async Task BuildSessionFactsAsync(
        WorkoutTrackerDbContext db,
        WorkoutSession session,
        IDictionary<Guid, ExerciseRecordHead>? exerciseHeadCache = null,
        IDictionary<Guid, WorkoutTotalRecordHead>? workoutHeadCache = null,
        CancellationToken cancellationToken = default)
    {
        var summary = WorkoutSummaryCalculator.Calculate(
            session.Sets,
            session.LoggedExercises.Select(exercise =>
                new WorkoutSummaryInputExercise(exercise.ExerciseId, exercise.LoggedWeight)));
        var contributions = GetExerciseContributions(session);

        foreach (var contribution in contributions)
        {
            var head = await GetExerciseHeadAsync(db, contribution.ExerciseId, exerciseHeadCache, cancellationToken);
            var outcome = WorkoutRecordCalculator.CalculateExerciseRecord(
                contribution.MaximumWeight,
                contribution.HasMalformedWeight,
                head.MaximumWeight,
                head.MalformedCount);

            db.ExerciseRecordProjections.Add(new ExerciseRecordProjection
            {
                WorkoutSessionId = session.WorkoutSessionId,
                ExerciseId = contribution.ExerciseId,
                CurrentMaximumWeight = contribution.MaximumWeight,
                RecordWeight = contribution.MaximumWeight,
                HasMalformedWeight = contribution.HasMalformedWeight,
                PriorMaximumWeight = head.MaximumWeight,
                PriorMalformedCount = head.MalformedCount,
                RecordStatus = outcome.Status,
            });

            if (contribution.MaximumWeight is not null)
            {
                head.MaximumWeight = head.MaximumWeight is null
                    ? contribution.MaximumWeight
                    : Math.Max(head.MaximumWeight.Value, contribution.MaximumWeight.Value);
            }
            if (contribution.HasMalformedWeight)
            {
                head.MalformedCount++;
            }
        }

        var totalProjection = new WorkoutTotalRecordProjection
        {
            WorkoutSessionId = session.WorkoutSessionId,
            PlannedWorkoutId = session.PlannedWorkoutId,
            CurrentTotalWeight = summary.TotalWeightMoved,
            RecordTotalWeight = summary.TotalWeightMoved,
            IsComplete = summary.WeightStatus == "complete",
            RecordStatus = "unavailable",
        };

        if (session.PlannedWorkoutId is { } plannedWorkoutId)
        {
            var head = await GetWorkoutHeadAsync(db, plannedWorkoutId, workoutHeadCache, cancellationToken);
            var outcome = WorkoutRecordCalculator.CalculateWorkoutTotal(
                summary.TotalWeightMoved,
                summary.WeightStatus == "complete",
                head.MaximumTotalWeight,
                head.IncompleteCount);
            totalProjection.PriorMaximumTotalWeight = head.MaximumTotalWeight;
            totalProjection.PriorIncompleteCount = head.IncompleteCount;
            totalProjection.RecordStatus = outcome.Status;

            if (totalProjection.IsComplete && totalProjection.CurrentTotalWeight is not null)
            {
                head.MaximumTotalWeight = head.MaximumTotalWeight is null
                    ? totalProjection.CurrentTotalWeight
                    : Math.Max(head.MaximumTotalWeight.Value, totalProjection.CurrentTotalWeight.Value);
            }
            else
            {
                head.IncompleteCount++;
            }
        }

        db.WorkoutTotalRecordProjections.Add(totalProjection);
    }

    internal static async Task<(Guid[] ExerciseIds, Guid? PlannedWorkoutId)> RefreshSessionContributionsAsync(
        WorkoutTrackerDbContext db,
        WorkoutSession session,
        CancellationToken cancellationToken = default)
    {
        var existingExerciseRows = await db.ExerciseRecordProjections
            .Where(projection => projection.WorkoutSessionId == session.WorkoutSessionId)
            .ToListAsync(cancellationToken);
        var existingByExerciseId = existingExerciseRows.ToDictionary(row => row.ExerciseId);
        var oldContributions = existingExerciseRows.ToDictionary(
            row => row.ExerciseId,
            row => (row.CurrentMaximumWeight, row.HasMalformedWeight));
        var currentContributions = GetExerciseContributions(session).ToDictionary(item => item.ExerciseId);
        var exerciseIds = new HashSet<Guid>(existingByExerciseId.Keys);

        foreach (var contribution in currentContributions.Values)
        {
            exerciseIds.Add(contribution.ExerciseId);
            if (!existingByExerciseId.TryGetValue(contribution.ExerciseId, out var projection))
            {
                projection = new ExerciseRecordProjection
                {
                    WorkoutSessionId = session.WorkoutSessionId,
                    ExerciseId = contribution.ExerciseId,
                    RecordWeight = null,
                    RecordStatus = "unavailable",
                };
                db.ExerciseRecordProjections.Add(projection);
            }

            projection.CurrentMaximumWeight = contribution.MaximumWeight;
            projection.HasMalformedWeight = contribution.HasMalformedWeight;
        }

        var currentExerciseIds = session.LoggedExercises.Select(exercise => exercise.ExerciseId).ToHashSet();
        foreach (var projection in existingExerciseRows.Where(row => !currentExerciseIds.Contains(row.ExerciseId)))
        {
            db.ExerciseRecordProjections.Remove(projection);
        }

        var changedExerciseIds = new List<Guid>();
        foreach (var exerciseId in exerciseIds)
        {
            var hadOldContribution = oldContributions.TryGetValue(exerciseId, out var old);
            var hasCurrentContribution = currentContributions.TryGetValue(exerciseId, out var current);
            var currentMaximumWeight = current?.MaximumWeight;
            var currentHasMalformedWeight = current?.HasMalformedWeight ?? false;
            var contributionChanged =
                old.CurrentMaximumWeight != currentMaximumWeight ||
                old.HasMalformedWeight != currentHasMalformedWeight;

            if (contributionChanged)
            {
                await ApplyExerciseHeadChangeAsync(
                    db,
                    session.WorkoutSessionId,
                    exerciseId,
                    old.CurrentMaximumWeight,
                    old.HasMalformedWeight,
                    currentMaximumWeight,
                    currentHasMalformedWeight,
                    cancellationToken);
            }

            if (contributionChanged ||
                (!hadOldContribution && hasCurrentContribution))
            {
                changedExerciseIds.Add(exerciseId);
            }
        }

        var summary = WorkoutSummaryCalculator.Calculate(
            session.Sets,
            session.LoggedExercises.Select(exercise =>
                new WorkoutSummaryInputExercise(exercise.ExerciseId, exercise.LoggedWeight)));
        var totalProjection = await db.WorkoutTotalRecordProjections
            .FirstOrDefaultAsync(projection => projection.WorkoutSessionId == session.WorkoutSessionId, cancellationToken);
        if (totalProjection is null)
        {
            totalProjection = new WorkoutTotalRecordProjection
            {
                WorkoutSessionId = session.WorkoutSessionId,
                PlannedWorkoutId = session.PlannedWorkoutId,
                RecordStatus = "unavailable",
            };
            db.WorkoutTotalRecordProjections.Add(totalProjection);
        }
        else if (totalProjection.PlannedWorkoutId is null)
        {
            totalProjection.PlannedWorkoutId = session.PlannedWorkoutId;
        }

        totalProjection.CurrentTotalWeight = summary.TotalWeightMoved;
        totalProjection.IsComplete = summary.WeightStatus == "complete";
        return (changedExerciseIds.ToArray(), totalProjection.PlannedWorkoutId);
    }

    internal static async Task<(Guid[] ExerciseIds, Guid? PlannedWorkoutId)> RemoveSessionContributionsAsync(
        WorkoutTrackerDbContext db,
        WorkoutSession session,
        CancellationToken cancellationToken = default)
    {
        var exerciseRows = await db.ExerciseRecordProjections
            .Where(projection => projection.WorkoutSessionId == session.WorkoutSessionId)
            .ToListAsync(cancellationToken);
        var totalProjection = await db.WorkoutTotalRecordProjections
            .FirstOrDefaultAsync(projection => projection.WorkoutSessionId == session.WorkoutSessionId, cancellationToken);
        var exerciseIds = exerciseRows.Select(row => row.ExerciseId).ToArray();
        var plannedWorkoutId = totalProjection?.PlannedWorkoutId;

        foreach (var projection in exerciseRows)
        {
            await ApplyExerciseHeadChangeAsync(
                db,
                session.WorkoutSessionId,
                projection.ExerciseId,
                projection.CurrentMaximumWeight,
                projection.HasMalformedWeight,
                null,
                false,
                cancellationToken);
        }

        db.ExerciseRecordProjections.RemoveRange(exerciseRows);
        if (totalProjection is not null)
        {
            db.WorkoutTotalRecordProjections.Remove(totalProjection);
        }

        return (exerciseIds, plannedWorkoutId);
    }

    internal static async Task EnqueueReclassificationAsync(
        WorkoutTrackerDbContext db,
        IEnumerable<Guid> exerciseIds,
        CancellationToken cancellationToken = default)
    {
        foreach (var exerciseId in exerciseIds.Distinct())
        {
            var job = await db.ExerciseRecordReclassificationJobs
                .FirstOrDefaultAsync(candidate => candidate.ExerciseId == exerciseId, cancellationToken);
            if (job is null)
            {
                db.ExerciseRecordReclassificationJobs.Add(new ExerciseRecordReclassificationJob
                {
                    ExerciseId = exerciseId,
                    Generation = 1,
                });
                continue;
            }

            job.Generation++;
            job.LastCompletedAt = null;
            job.LastSessionId = null;
            job.PriorMaximumWeight = null;
            job.PriorMalformedCount = 0;
        }
    }

    internal static async Task EnqueuePendingReclassificationAsync(
        WorkoutTrackerDbContext db,
        IEnumerable<Guid> exerciseIds,
        CancellationToken cancellationToken = default)
    {
        var ids = exerciseIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return;
        }

        var initialScanComplete = await db.ExerciseRecordReconciliationStates
            .Where(state => state.Id == 1)
            .Select(state => (bool?)state.IsInitialScanComplete)
            .SingleOrDefaultAsync(cancellationToken) ?? false;
        var idsToEnqueue = initialScanComplete
            ? await db.ExerciseRecordReclassificationJobs
                .Where(job => ids.Contains(job.ExerciseId))
                .Select(job => job.ExerciseId)
                .ToArrayAsync(cancellationToken)
            : ids;

        await EnqueueReclassificationAsync(db, idsToEnqueue, cancellationToken);
    }

    internal static async Task<bool> ProcessNextReclassificationBatchAsync(
        WorkoutTrackerDbContext db,
        CancellationToken cancellationToken = default)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var reconciliationReady = await db.ExerciseRecordReconciliationStates
                .Where(state => state.Id == 1)
                .Select(state => (bool?)state.IsInitialScanComplete)
                .SingleOrDefaultAsync(cancellationToken);
            if (reconciliationReady != true)
            {
                await transaction.CommitAsync(cancellationToken);
                return false;
            }

            var exerciseId = await db.ExerciseRecordReclassificationJobs
                .OrderBy(job => job.ExerciseId)
                .Select(job => (Guid?)job.ExerciseId)
                .FirstOrDefaultAsync(cancellationToken);
            if (exerciseId is null)
            {
                await transaction.CommitAsync(cancellationToken);
                return false;
            }

            await AcquireLocksAsync(db, [$"exercise:{exerciseId.Value:N}"], cancellationToken);
            var job = await db.ExerciseRecordReclassificationJobs
                .FirstOrDefaultAsync(candidate => candidate.ExerciseId == exerciseId.Value, cancellationToken);
            if (job is null)
            {
                await transaction.CommitAsync(cancellationToken);
                return true;
            }

            var hasCursor = job.LastCompletedAt is not null && job.LastSessionId is not null;
            var cursorCompletedAt = job.LastCompletedAt.GetValueOrDefault();
            var cursorSessionId = job.LastSessionId.GetValueOrDefault();
            var orderedHistory =
                from session in db.WorkoutSessions
                join projection in db.ExerciseRecordProjections
                    on session.WorkoutSessionId equals projection.WorkoutSessionId
                where projection.ExerciseId == job.ExerciseId
                select new
                {
                    Projection = projection,
                    SessionId = session.WorkoutSessionId,
                    CompletedAt = EF.Property<DateTime>(session, "CompletedAt"),
                };
            List<ReclassificationPageItem> page;
            if (!hasCursor)
            {
                page = await orderedHistory
                    .OrderBy(item => item.CompletedAt)
                    .ThenBy(item => item.SessionId)
                    .Take(ReclassificationBatchSize)
                    .Select(item => new ReclassificationPageItem(item.Projection, item.CompletedAt))
                    .ToListAsync(cancellationToken);
            }
            else
            {
                // Bound both sides of the join so a merge join can seek past the cursor too.
                page = await orderedHistory
                    .Where(item =>
                        item.CompletedAt == cursorCompletedAt &&
                        EF.Functions.GreaterThan(
                            ValueTuple.Create(item.CompletedAt, item.SessionId),
                            ValueTuple.Create(cursorCompletedAt, cursorSessionId)) &&
                        item.Projection.WorkoutSessionId.CompareTo(cursorSessionId) > 0)
                    .OrderBy(item => item.SessionId)
                    .Take(ReclassificationBatchSize)
                    .Select(item => new ReclassificationPageItem(item.Projection, item.CompletedAt))
                    .ToListAsync(cancellationToken);

                if (page.Count < ReclassificationBatchSize)
                {
                    var remainingCount = ReclassificationBatchSize - page.Count;
                    var laterPage = await orderedHistory
                        .Where(item => item.CompletedAt > cursorCompletedAt)
                        .OrderBy(item => item.CompletedAt)
                        .ThenBy(item => item.SessionId)
                        .Take(remainingCount)
                        .Select(item => new ReclassificationPageItem(item.Projection, item.CompletedAt))
                        .ToListAsync(cancellationToken);
                    page.AddRange(laterPage);
                }
            }

            foreach (var item in page)
            {
                var projection = item.Projection;
                var priorState = new ExerciseRecordHistoryState(
                    job.PriorMaximumWeight,
                    job.PriorMalformedCount);
                var step = WorkoutRecordCalculator.ClassifyNextExerciseRecord(
                    projection.CurrentMaximumWeight,
                    projection.HasMalformedWeight,
                    priorState);
                projection.PriorMaximumWeight = job.PriorMaximumWeight;
                projection.PriorMalformedCount = job.PriorMalformedCount;
                projection.RecordWeight = step.Result.Weight;
                projection.RecordStatus = step.Result.Status;
                job.PriorMaximumWeight = step.NextState.MaximumWeight;
                job.PriorMalformedCount = step.NextState.MalformedCount;
            }

            if (page.Count == 0 || page.Count < ReclassificationBatchSize)
            {
                db.ExerciseRecordReclassificationJobs.Remove(job);
            }
            else
            {
                job.LastCompletedAt = page[^1].CompletedAt;
                job.LastSessionId = page[^1].Projection.WorkoutSessionId;
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        });
    }

    internal static async Task ProcessAllReclassificationBatchesAsync(
        WorkoutTrackerDbContext db,
        CancellationToken cancellationToken = default)
    {
        while (await ProcessNextReclassificationBatchAsync(db, cancellationToken))
        {
        }
    }

    internal static async Task RebuildHeadsAsync(
        WorkoutTrackerDbContext db,
        IEnumerable<Guid> exerciseIds,
        IEnumerable<Guid?> plannedWorkoutIds,
        CancellationToken cancellationToken = default)
    {
        foreach (var exerciseId in exerciseIds.Distinct())
        {
            var maximumWeight = await db.ExerciseRecordProjections
                .Where(projection => projection.ExerciseId == exerciseId && projection.CurrentMaximumWeight != null)
                .OrderByDescending(projection => projection.CurrentMaximumWeight)
                .Select(projection => projection.CurrentMaximumWeight)
                .FirstOrDefaultAsync(cancellationToken);
            var malformedCount = await db.ExerciseRecordProjections
                .CountAsync(projection => projection.ExerciseId == exerciseId && projection.HasMalformedWeight, cancellationToken);
            var head = await db.ExerciseRecordHeads
                .FirstOrDefaultAsync(recordHead => recordHead.ExerciseId == exerciseId, cancellationToken);

            if (maximumWeight is null && malformedCount == 0)
            {
                if (head is not null)
                {
                    db.ExerciseRecordHeads.Remove(head);
                }
                continue;
            }

            if (head is null)
            {
                head = new ExerciseRecordHead { ExerciseId = exerciseId };
                db.ExerciseRecordHeads.Add(head);
            }
            head.MaximumWeight = maximumWeight;
            head.MalformedCount = malformedCount;
        }

        foreach (var plannedWorkoutId in plannedWorkoutIds.Where(id => id is not null).Select(id => id!.Value).Distinct())
        {
            var maximumTotalWeight = await db.WorkoutTotalRecordProjections
                .Where(projection =>
                    projection.PlannedWorkoutId == plannedWorkoutId &&
                    projection.IsComplete &&
                    projection.CurrentTotalWeight != null)
                .OrderByDescending(projection => projection.CurrentTotalWeight)
                .Select(projection => projection.CurrentTotalWeight)
                .FirstOrDefaultAsync(cancellationToken);
            var incompleteCount = await db.WorkoutTotalRecordProjections
                .CountAsync(projection =>
                    projection.PlannedWorkoutId == plannedWorkoutId &&
                    !projection.IsComplete,
                    cancellationToken);
            var head = await db.WorkoutTotalRecordHeads
                .FirstOrDefaultAsync(recordHead => recordHead.PlannedWorkoutId == plannedWorkoutId, cancellationToken);

            if (maximumTotalWeight is null && incompleteCount == 0)
            {
                if (head is not null)
                {
                    db.WorkoutTotalRecordHeads.Remove(head);
                }
                continue;
            }

            if (head is null)
            {
                head = new WorkoutTotalRecordHead { PlannedWorkoutId = plannedWorkoutId };
                db.WorkoutTotalRecordHeads.Add(head);
            }
            head.MaximumTotalWeight = maximumTotalWeight;
            head.IncompleteCount = incompleteCount;
        }
    }

    internal static List<ExerciseRecordContribution> GetExerciseContributions(WorkoutSession session) =>
        session.LoggedExercises
            .GroupBy(exercise => exercise.ExerciseId)
            .Select(group =>
            {
                var weights = group.Select(exercise => exercise.LoggedWeight).ToArray();
                var numericWeights = weights
                    .Select(weight => (IsNumeric: WorkoutSummaryCalculator.TryParseWeight(weight, out var parsed), Weight: parsed))
                    .Where(result => result.IsNumeric)
                    .Select(result => result.Weight)
                    .ToArray();
                var hasMalformedWeight = weights.Any(weight =>
                    !string.IsNullOrWhiteSpace(weight) && !WorkoutSummaryCalculator.TryParseWeight(weight, out _));
                return new ExerciseRecordContribution(
                    group.Key,
                    numericWeights.Length == 0 ? null : numericWeights.Max(),
                    hasMalformedWeight);
            })
            .ToList();

    private static async Task ApplyExerciseHeadChangeAsync(
        WorkoutTrackerDbContext db,
        Guid workoutSessionId,
        Guid exerciseId,
        decimal? oldMaximumWeight,
        bool oldHasMalformedWeight,
        decimal? newMaximumWeight,
        bool newHasMalformedWeight,
        CancellationToken cancellationToken)
    {
        if (oldMaximumWeight == newMaximumWeight && oldHasMalformedWeight == newHasMalformedWeight)
        {
            return;
        }

        var head = await db.ExerciseRecordHeads
            .FirstOrDefaultAsync(candidate => candidate.ExerciseId == exerciseId, cancellationToken);
        if (head is null)
        {
            if (newMaximumWeight is null && !newHasMalformedWeight)
            {
                return;
            }

            head = new ExerciseRecordHead { ExerciseId = exerciseId };
            db.ExerciseRecordHeads.Add(head);
        }

        head.MalformedCount += (newHasMalformedWeight ? 1 : 0) - (oldHasMalformedWeight ? 1 : 0);
        if (head.MalformedCount < 0)
        {
            throw new InvalidOperationException($"Exercise record head for {exerciseId} has an invalid malformed-weight count.");
        }

        if (newMaximumWeight is { } newMaximum &&
            (head.MaximumWeight is null || newMaximum > head.MaximumWeight))
        {
            head.MaximumWeight = newMaximum;
        }
        else if (oldMaximumWeight is { } oldMaximum &&
                 head.MaximumWeight == oldMaximum &&
                 (newMaximumWeight is null || newMaximumWeight < oldMaximum))
        {
            head.MaximumWeight = await db.ExerciseRecordProjections
                .Where(projection =>
                    projection.ExerciseId == exerciseId &&
                    projection.WorkoutSessionId != workoutSessionId &&
                    projection.CurrentMaximumWeight != null)
                .OrderByDescending(projection => projection.CurrentMaximumWeight)
                .Select(projection => projection.CurrentMaximumWeight)
                .FirstOrDefaultAsync(cancellationToken);
        }

        if (head.MaximumWeight is null && head.MalformedCount == 0)
        {
            db.ExerciseRecordHeads.Remove(head);
        }
    }

    private static async Task<ExerciseRecordHead> GetExerciseHeadAsync(
        WorkoutTrackerDbContext db,
        Guid exerciseId,
        IDictionary<Guid, ExerciseRecordHead>? cache,
        CancellationToken cancellationToken)
    {
        if (cache is not null && cache.TryGetValue(exerciseId, out var cachedHead))
        {
            return cachedHead;
        }

        var head = await db.ExerciseRecordHeads
            .FirstOrDefaultAsync(recordHead => recordHead.ExerciseId == exerciseId, cancellationToken)
            ?? new ExerciseRecordHead { ExerciseId = exerciseId };
        if (db.Entry(head).State == EntityState.Detached)
        {
            db.ExerciseRecordHeads.Add(head);
        }
        cache?.Add(exerciseId, head);
        return head;
    }

    private static async Task<WorkoutTotalRecordHead> GetWorkoutHeadAsync(
        WorkoutTrackerDbContext db,
        Guid plannedWorkoutId,
        IDictionary<Guid, WorkoutTotalRecordHead>? cache,
        CancellationToken cancellationToken)
    {
        if (cache is not null && cache.TryGetValue(plannedWorkoutId, out var cachedHead))
        {
            return cachedHead;
        }

        var head = await db.WorkoutTotalRecordHeads
            .FirstOrDefaultAsync(recordHead => recordHead.PlannedWorkoutId == plannedWorkoutId, cancellationToken)
            ?? new WorkoutTotalRecordHead { PlannedWorkoutId = plannedWorkoutId };
        if (db.Entry(head).State == EntityState.Detached)
        {
            db.WorkoutTotalRecordHeads.Add(head);
        }
        cache?.Add(plannedWorkoutId, head);
        return head;
    }
}
