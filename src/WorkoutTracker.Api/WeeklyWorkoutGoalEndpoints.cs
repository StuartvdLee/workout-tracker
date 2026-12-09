using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WorkoutTracker.Infrastructure.Data;
using WorkoutTracker.Infrastructure.Data.Models;

namespace WorkoutTracker.Api;

internal static class WeeklyWorkoutGoalEndpoints
{
    private const int PageSize = 512;
    private const int WeekLimit = 52;
    private const int JobLimit = 20;
    private static readonly SemaphoreSlim SummaryAdmission = new(JobLimit, JobLimit);

    internal static void MapWeeklyWorkoutGoals(this WebApplication app)
    {
        app.MapGet("/api/workout-goals/weekly", GetAsync);
        app.MapPut("/api/workout-goals/weekly", PutAsync);
    }

    private static async Task<IResult> PutAsync(HttpContext context, WorkoutTrackerDbContext db)
    {
        const long maxRequestBytes = 4096;
        if (context.Request.ContentLength > maxRequestBytes)
            return Results.Json(new { error = "Goal request is too large." }, statusCode: 413);
        var sizeFeature = context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
        if (sizeFeature is { IsReadOnly: false }) sizeFeature.MaxRequestBodySize = maxRequestBytes;
        GoalRequest? request;
        try
        {
            var buffer = new byte[maxRequestBytes + 1];
            var length = 0;
            int read;
            while (length < buffer.Length &&
                   (read = await context.Request.Body.ReadAsync(buffer.AsMemory(length), context.RequestAborted)) > 0)
                length += read;
            if (length > maxRequestBytes)
                return Results.Json(new { error = "Goal request is too large." }, statusCode: 413);
            request = JsonSerializer.Deserialize<GoalRequest>(buffer.AsSpan(0, length), JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return Results.BadRequest(new { error = "A whole-number goal and valid time zone are required." });
        }
        catch (BadHttpRequestException ex)
        {
            if (ex.StatusCode == 413)
                return Results.Json(new { error = "Goal request is too large." }, statusCode: 413);
            return Results.BadRequest(new { error = "A whole-number goal and valid time zone are required." });
        }

        if (request?.Goal is not > 0 ||
            !WeeklyWorkoutGoalCalculator.TryGetZone(request.TimeZone, out var zone))
            return Results.BadRequest(new { error = "A whole-number goal and valid time zone are required." });

        var operationId = Guid.NewGuid();
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            var cancellationToken = context.RequestAborted;
            await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
            var revision = await LockRevisionAsync(db, cancellationToken);
            var committed = await db.WeeklyWorkoutGoalChanges
                .SingleOrDefaultAsync(item => item.OperationId == operationId, cancellationToken);
            if (committed is not null)
            {
                await tx.CommitAsync(cancellationToken);
                return Results.Ok(new
                {
                    weekStart = WeeklyWorkoutGoalCalculator.WeekStart(committed.ChangedAt, zone!),
                    goal = committed.Goal,
                });
            }
            var now = await DatabaseNowAsync(db, cancellationToken);
            revision.Revision++;
            db.WeeklyWorkoutGoalChanges.Add(new WeeklyWorkoutGoalChange
            {
                Revision = revision.Revision,
                OperationId = operationId,
                ChangedAt = now,
                Goal = request.Goal.Value,
            });
            await db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return Results.Ok(new { weekStart = WeeklyWorkoutGoalCalculator.WeekStart(now, zone!), goal = request.Goal });
        });
    }

    private static async Task<IResult> GetAsync(HttpRequest request, WorkoutTrackerDbContext db)
    {
        var timeZone = request.Query["timeZone"].ToString();
        if (!WeeklyWorkoutGoalCalculator.TryGetZone(timeZone, out var zone))
            return Results.BadRequest(new { error = "A valid IANA time zone is required." });
        var continuation = request.Query["continuation"].ToString();
        if (request.Query.ContainsKey("continuation") && !Guid.TryParseExact(continuation, "N", out _))
            return Results.BadRequest(new { error = "The continuation token is invalid." });

        var cancellationToken = request.HttpContext.RequestAborted;
        if (!await SummaryAdmission.WaitAsync(0, cancellationToken))
            return Results.Json(new { error = "Too many calculations are active. Try again." }, statusCode: 429);
        try
        {
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
            var admitted = await db.Database.SqlQuery<int>($"""
                SELECT slot AS "Value" FROM generate_series(1, {JobLimit}) AS slot
                WHERE pg_try_advisory_xact_lock(hashtext('workout-tracker-weekly-summary'), slot)
                LIMIT 1
                """).SingleOrDefaultAsync(cancellationToken);
            if (admitted == 0)
                return Results.Json(new { error = "Too many calculations are active. Try again." }, statusCode: 429);
            var revision = await LockRevisionAsync(db, cancellationToken);
            var now = await DatabaseNowAsync(db, cancellationToken);
            var currentWeek = WeeklyWorkoutGoalCalculator.WeekStart(now, zone!);

            var stale = await db.WeeklySummaryContinuations
                .Where(item => item.ExpiresAt <= now ||
                               (continuation.Length == 0 && item.Revision != revision.Revision))
                .OrderByDescending(item => item.ExpiresAt > now && item.Revision != revision.Revision)
                .ThenBy(item => item.ExpiresAt)
                .ThenBy(item => item.Token)
                .Take(JobLimit).ToListAsync(cancellationToken);
            db.WeeklySummaryContinuations.RemoveRange(stale);
            await db.SaveChangesAsync(cancellationToken);

            WeeklySummaryContinuation state;
            if (continuation.Length > 0)
            {
                var token = Guid.ParseExact(continuation, "N");
                var existing = await db.WeeklySummaryContinuations.SingleOrDefaultAsync(item => item.Token == token, cancellationToken);
                if (existing is null || existing.ExpiresAt <= now)
                {
                    if (existing is not null) db.WeeklySummaryContinuations.Remove(existing);
                    await db.SaveChangesAsync(cancellationToken);
                    await tx.CommitAsync(cancellationToken);
                    return Results.Json(new { error = "This calculation expired. Start again." }, statusCode: 410);
                }
                db.WeeklySummaryContinuations.Remove(existing);
                if (existing.Revision != revision.Revision || existing.TimeZone != timeZone ||
                    existing.CurrentWeek != currentWeek)
                {
                    await db.SaveChangesAsync(cancellationToken);
                    await tx.CommitAsync(cancellationToken);
                    return Results.Conflict(new { error = "This calculation is stale. Start again." });
                }
                state = existing;
            }
            else
            {
                if (await db.WeeklySummaryContinuations.CountAsync(item => item.ExpiresAt > now, cancellationToken) >= JobLimit)
                {
                    await tx.CommitAsync(cancellationToken);
                    return Results.Json(new { error = "Too many calculations are active. Try again." }, statusCode: 429);
                }
                var goal = await db.WeeklyWorkoutGoalChanges
                    .OrderByDescending(item => item.ChangedAt).ThenByDescending(item => item.Revision)
                    .Select(item => (int?)item.Goal).FirstOrDefaultAsync(cancellationToken) ?? 3;
                state = new WeeklySummaryContinuation
                {
                    TimeZone = timeZone,
                    SnapshotAt = now,
                    ExpiresAt = now.AddMinutes(5),
                    Revision = revision.Revision,
                    CurrentWeek = currentWeek,
                    CurrentGoal = goal,
                    ProcessingWeek = currentWeek,
                    CurrentStreakOpen = true,
                };
            }

            var finished = await ProcessBatchAsync(db, state, zone!, cancellationToken);
            if (!finished)
            {
                // A new entity prevents a consumed key from being reused by EF's change tracker.
                var next = new WeeklySummaryContinuation
                {
                    Token = Guid.NewGuid(), TimeZone = state.TimeZone, ExpiresAt = now.AddMinutes(5),
                    SnapshotAt = state.SnapshotAt, Revision = state.Revision, CurrentWeek = state.CurrentWeek,
                    CurrentGoal = state.CurrentGoal, CurrentCount = state.CurrentCount,
                    ProcessingWeek = state.ProcessingWeek, ProcessingCount = state.ProcessingCount,
                    Streak = state.Streak, CursorAt = state.CursorAt, CursorId = state.CursorId,
                    RunLength = state.RunLength, LongestStreak = state.LongestStreak,
                    CurrentStreakOpen = state.CurrentStreakOpen,
                };
                await db.SaveChangesAsync(cancellationToken);
                db.WeeklySummaryContinuations.Add(next);
                await db.SaveChangesAsync(cancellationToken);
                await tx.CommitAsync(cancellationToken);
                return Results.Json(new { status = "pending", continuation = next.Token.ToString("N") }, statusCode: 202);
            }
            await db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return Results.Ok(new
            {
                status = "complete",
                currentWeek = new
                {
                    weekStart = state.CurrentWeek,
                    completedSessions = state.CurrentCount,
                    goal = state.CurrentGoal,
                    goalMet = state.CurrentCount >= state.CurrentGoal,
                },
                completedWeekStreak = state.Streak,
                longestCompletedWeekStreak = state.LongestStreak,
            });
        });
        }
        finally
        {
            SummaryAdmission.Release();
        }
    }

    private static async Task<bool> ProcessBatchAsync(
        WorkoutTrackerDbContext db, WeeklySummaryContinuation state, TimeZoneInfo zone, CancellationToken cancellationToken)
    {
        var firstCompletedWeek = state.ProcessingWeek == state.CurrentWeek
            ? state.CurrentWeek.AddDays(-7) : state.ProcessingWeek;
        var oldestWeek = DateOnly.FromDayNumber(Math.Max(0, firstCompletedWeek.DayNumber - 7 * (WeekLimit - 1)));
        var lower = WeeklyWorkoutGoalCalculator.WeekBoundary(oldestWeek, zone);
        var upper = WeeklyWorkoutGoalCalculator.WeekBoundary(state.CurrentWeek.AddDays(7), zone);
        var query = db.WorkoutSessions.AsNoTracking()
            .Where(item => EF.Property<DateTime>(item, "CompletedAt") >= lower &&
                           EF.Property<DateTime>(item, "CompletedAt") < upper);
        if (state.CursorAt is { } cursorAt && state.CursorId is { } cursorId)
            query = query.Where(item => EF.Functions.LessThan(
                ValueTuple.Create(EF.Property<DateTime>(item, "CompletedAt"), item.WorkoutSessionId),
                ValueTuple.Create(cursorAt, cursorId)));
        var page = await query.OrderByDescending(item => EF.Property<DateTime>(item, "CompletedAt"))
            .ThenByDescending(item => item.WorkoutSessionId).Take(PageSize)
            .Select(item => new SessionCursor(item.WorkoutSessionId, EF.Property<DateTime>(item, "CompletedAt")))
            .ToListAsync(cancellationToken);

        foreach (var item in page)
        {
            var week = WeeklyWorkoutGoalCalculator.WeekStart(item.CompletedAt, zone);
            if (week != state.ProcessingWeek)
            {
                await FinishWeekAsync(db, state, zone, cancellationToken);
                if (week.DayNumber != state.ProcessingWeek.DayNumber - 7)
                {
                    state.RunLength = 0;
                    state.CurrentStreakOpen = false;
                }
                state.ProcessingWeek = week;
                state.ProcessingCount = 0;
            }
            state.ProcessingCount++;
            if (week == state.CurrentWeek) state.CurrentCount++;
            state.CursorAt = item.CompletedAt;
            state.CursorId = item.Id;
        }
        if (page.Count == PageSize) return false;
        await FinishWeekAsync(db, state, zone, cancellationToken);
        var next = await db.WorkoutSessions.AsNoTracking()
            .Where(item => EF.Property<DateTime>(item, "CompletedAt") < lower)
            .OrderByDescending(item => EF.Property<DateTime>(item, "CompletedAt"))
            .ThenByDescending(item => item.WorkoutSessionId)
            .Select(item => (DateTime?)EF.Property<DateTime>(item, "CompletedAt"))
            .FirstOrDefaultAsync(cancellationToken);
        if (next is null) return true;
        var nextWeek = WeeklyWorkoutGoalCalculator.WeekStart(next.Value, zone);
        if (nextWeek.DayNumber != state.ProcessingWeek.DayNumber - 7)
        {
            state.RunLength = 0;
            state.CurrentStreakOpen = false;
        }
        state.ProcessingWeek = nextWeek;
        state.ProcessingCount = 0;
        return false;
    }

    private static async Task FinishWeekAsync(
        WorkoutTrackerDbContext db, WeeklySummaryContinuation state, TimeZoneInfo zone, CancellationToken cancellationToken)
    {
        if (state.ProcessingWeek == state.CurrentWeek) return;
        var end = WeeklyWorkoutGoalCalculator.WeekBoundary(state.ProcessingWeek.AddDays(7), zone);
        var goal = await db.WeeklyWorkoutGoalChanges.Where(item => item.ChangedAt < end)
            .OrderByDescending(item => item.ChangedAt).ThenByDescending(item => item.Revision)
            .Select(item => (int?)item.Goal).FirstOrDefaultAsync(cancellationToken) ?? 3;
        if (state.ProcessingCount < goal)
        {
            state.RunLength = 0;
            state.CurrentStreakOpen = false;
            return;
        }
        state.RunLength++;
        state.LongestStreak = Math.Max(state.LongestStreak, state.RunLength);
        if (state.CurrentStreakOpen) state.Streak++;
    }

    private static Task<WeeklySummaryRevision> LockRevisionAsync(WorkoutTrackerDbContext db, CancellationToken cancellationToken) =>
        db.WeeklySummaryRevisions.FromSqlRaw(
            "SELECT * FROM workout_tracker.weekly_summary_revisions WHERE id = 1 FOR UPDATE").SingleAsync(cancellationToken);

    private static Task<DateTime> DatabaseNowAsync(WorkoutTrackerDbContext db, CancellationToken cancellationToken) =>
        db.Database.SqlQuery<DateTime>($"SELECT clock_timestamp() AS \"Value\"").SingleAsync(cancellationToken);

    private sealed record GoalRequest(int? Goal, string? TimeZone);
    private sealed record SessionCursor(Guid Id, DateTime CompletedAt);
}
