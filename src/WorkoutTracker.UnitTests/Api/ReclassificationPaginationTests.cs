using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using WorkoutTracker.Api;
using WorkoutTracker.Infrastructure.Data;
using WorkoutTracker.Infrastructure.Data.Models;
using WorkoutTracker.UnitTests.Infrastructure;
using Xunit;

namespace WorkoutTracker.UnitTests.Api;

[Collection("Api")]
public class ReclassificationPaginationTests(ApiFixture fixture, ITestOutputHelper output) : IAsyncLifetime
{
    public async ValueTask InitializeAsync() => await fixture.ResetDataAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Reclassification_ResumesAcrossTimestampTiesAndLaterSessions()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var setup = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
        var exerciseId = Guid.NewGuid();
        setup.Exercises.Add(new Exercise { ExerciseId = exerciseId, Name = "Pagination exercise" });

        const int tiedCount = 510;
        const int totalCount = 517;
        var timestamp = DateTime.UnixEpoch.AddDays(1);
        var ids = Enumerable.Range(1, totalCount)
            .Select(i => Guid.Parse($"00000000-0000-0000-0000-{i:x12}"))
            .ToArray();
        for (var i = 0; i < totalCount; i++)
        {
            var session = new WorkoutSession { WorkoutSessionId = ids[i], WorkoutName = "Pagination" };
            setup.WorkoutSessions.Add(session);
            setup.Entry(session).Property<DateTime>("CompletedAt").CurrentValue =
                i < tiedCount ? timestamp : timestamp.AddMinutes(i - tiedCount + 1);
            setup.ExerciseRecordProjections.Add(new ExerciseRecordProjection
            {
                WorkoutSessionId = ids[i],
                ExerciseId = exerciseId,
                CurrentMaximumWeight = i / 2 + 1,
                RecordStatus = "unavailable",
            });
        }
        await setup.SaveChangesAsync();
        await WorkoutRecordFactManager.EnqueueReclassificationAsync(setup, [exerciseId]);
        await setup.SaveChangesAsync();
        await setup.Database.ExecuteSqlRawAsync(
            "ANALYZE workout_tracker.workout_sessions; ANALYZE workout_tracker.exercise_record_projections");

        var interceptor = new PageQueryInterceptor();
        var options = new DbContextOptionsBuilder<WorkoutTrackerDbContext>()
            .UseNpgsql(setup.Database.GetConnectionString())
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(interceptor)
            .Options;
        await using var db = new WorkoutTrackerDbContext(options);

        for (var batch = 1; batch <= 3; batch++)
        {
            Assert.True(await WorkoutRecordFactManager.ProcessNextReclassificationBatchAsync(db));
            var expectedProcessed = Math.Min(batch * WorkoutRecordFactManager.ReclassificationBatchSize, totalCount);
            var projections = await db.ExerciseRecordProjections.AsNoTracking()
                .Where(projection => projection.ExerciseId == exerciseId)
                .ToDictionaryAsync(projection => projection.WorkoutSessionId);
            Assert.Equal(totalCount, projections.Count);
            for (var i = 0; i < totalCount; i++)
            {
                var projection = projections[ids[i]];
                if (i >= expectedProcessed)
                {
                    Assert.Equal("unavailable", projection.RecordStatus);
                    continue;
                }

                Assert.Equal(i % 2 == 0 ? "record" : "not-record", projection.RecordStatus);
                Assert.Equal(i == 0 ? null : (decimal?)((i - 1) / 2 + 1), projection.PriorMaximumWeight);
                Assert.Equal((decimal)(i / 2 + 1), projection.RecordWeight);
            }

            var job = await db.ExerciseRecordReclassificationJobs.AsNoTracking().SingleOrDefaultAsync();
            if (batch < 3)
            {
                Assert.NotNull(job);
                Assert.Equal(timestamp, job.LastCompletedAt);
                Assert.Equal(ids[expectedProcessed - 1], job.LastSessionId);
            }
            else
            {
                Assert.Null(job);
            }
        }

        Assert.False(await WorkoutRecordFactManager.ProcessNextReclassificationBatchAsync(db));

        await setup.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO workout_tracker.workout_sessions (workout_session_id, workout_name, completed_at)
            SELECT ('10000000-0000-0000-0000-' || lpad(to_hex(n), 12, '0'))::uuid,
                   'Plan history',
                   CASE WHEN n <= 20000 THEN {timestamp} ELSE {timestamp} + interval '1 day' END
            FROM generate_series(1, 40000) AS n
            """);
        await setup.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO workout_tracker.exercise_record_projections
                (workout_session_id, exercise_id, current_maximum_weight, has_malformed_weight,
                 prior_malformed_count, record_status)
            SELECT workout_session_id, {exerciseId}, 1, false, 0, 'unavailable'
            FROM workout_tracker.workout_sessions WHERE workout_name = 'Plan history'
            """);
        await setup.Database.ExecuteSqlRawAsync(
            "ANALYZE workout_tracker.workout_sessions; ANALYZE workout_tracker.exercise_record_projections");

        await using var connection = new NpgsqlConnection(setup.Database.GetConnectionString());
        await connection.OpenAsync();
        var tiePlans = 0;
        var laterPlans = 0;
        foreach (var query in interceptor.Queries)
        {
            await using var explain = connection.CreateCommand();
            explain.CommandText = "EXPLAIN (ANALYZE, BUFFERS, COSTS OFF) " + query.Sql;
            explain.Parameters.AddRange(query.Parameters.Select(p => (NpgsqlParameter)((ICloneable)p).Clone()).ToArray());
            await using var reader = await explain.ExecuteReaderAsync();
            var lines = new List<string>();
            while (await reader.ReadAsync())
            {
                lines.Add(reader.GetString(0));
            }
            output.WriteLine(query.Sql);
            output.WriteLine(string.Join('\n', lines));
            var plan = string.Join('\n', lines);
            if (query.Sql.Contains("w.completed_at = @cursorCompletedAt", StringComparison.Ordinal))
            {
                tiePlans++;
                Assert.Contains("e.workout_session_id > @cursorSessionId", query.Sql);
                Assert.DoesNotContain("CASE", query.Sql);
                Assert.Contains("ix_workout_sessions_completed_at_workout_session_id", plan);
                Assert.DoesNotContain("Sort", plan);
                Assert.Contains(lines, line => line.Contains("Index Cond:", StringComparison.Ordinal) &&
                    line.Contains("ROW(completed_at, workout_session_id) > ROW", StringComparison.Ordinal) &&
                    line.Contains("completed_at =", StringComparison.Ordinal));
                Assert.Contains(lines, line => line.Contains("Index Cond:", StringComparison.Ordinal) &&
                    line.Contains("workout_session_id >", StringComparison.Ordinal) &&
                    line.Contains("exercise_id =", StringComparison.Ordinal));
            }
            else if (query.Sql.Contains("w.completed_at > @cursorCompletedAt", StringComparison.Ordinal))
            {
                laterPlans++;
                Assert.Contains("ix_workout_sessions_completed_at_workout_session_id", plan);
                Assert.DoesNotContain("Sort", plan);
                Assert.Contains(lines, line => line.Contains("Index Cond:", StringComparison.Ordinal) &&
                    line.Contains("completed_at >", StringComparison.Ordinal));
            }
        }
        Assert.Equal(2, tiePlans);
        Assert.Equal(1, laterPlans);
    }

    private sealed class PageQueryInterceptor : DbCommandInterceptor
    {
        public List<(string Sql, NpgsqlParameter[] Parameters)> Queries { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("ORDER BY", StringComparison.Ordinal) &&
                command.CommandText.Contains("exercise_record_projections", StringComparison.Ordinal))
            {
                Queries.Add((command.CommandText,
                    command.Parameters.Cast<NpgsqlParameter>()
                        .Select(p => (NpgsqlParameter)((ICloneable)p).Clone()).ToArray()));
            }
            return ValueTask.FromResult(result);
        }
    }
}
