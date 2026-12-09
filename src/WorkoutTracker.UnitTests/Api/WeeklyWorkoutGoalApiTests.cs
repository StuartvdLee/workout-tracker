using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using WorkoutTracker.Infrastructure.Data;
using WorkoutTracker.Infrastructure.Data.Models;
using WorkoutTracker.UnitTests.Infrastructure;
using Xunit;

namespace WorkoutTracker.UnitTests.Api;

[Collection("Api")]
public class WeeklyWorkoutGoalApiTests(ApiFixture fixture) : IAsyncLifetime
{
    private readonly HttpClient _client = fixture.CreateClient();

    public async ValueTask InitializeAsync() => await fixture.ResetDataAsync();
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task<long> RevisionAsync()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>()
            .WeeklySummaryRevisions.Select(row => row.Revision).SingleAsync();
    }

    [Fact]
    public async Task SessionWritesAdvanceRevisionOnlyOnceForCommittedMutations()
    {
        var workoutId = Guid.NewGuid();
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
            db.PlannedWorkouts.Add(new PlannedWorkout { PlannedWorkoutId = workoutId, Name = "Revision workout" });
            await db.SaveChangesAsync();
        }

        var operation = Guid.NewGuid();
        var request = new { sets = 3, completionOperationId = operation, loggedExercises = Array.Empty<object>() };
        var created = await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", request);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var body = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var sessionId = body.RootElement.GetProperty("workoutSessionId").GetGuid();
        Assert.Equal(1, await RevisionAsync());

        var replay = await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", request);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(1, await RevisionAsync());

        var rejected = await _client.PutAsJsonAsync($"/api/sessions/{sessionId}", new { sets = 4 });
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Equal(1, await RevisionAsync());

        var edited = await _client.PutAsJsonAsync($"/api/sessions/{sessionId}", new { sets = 5 });
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        Assert.Equal(2, await RevisionAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/sessions/{sessionId}")).StatusCode);
        Assert.Equal(3, await RevisionAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync($"/api/sessions/{sessionId}")).StatusCode);
        Assert.Equal(3, await RevisionAsync());
    }

    [Fact]
    public async Task WeeklyGoalDefaultsAndPersistsWithinValidBounds()
    {
        var initial = await _client.GetAsync("/api/workout-goals/weekly?timeZone=UTC");
        Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
        using (var body = JsonDocument.Parse(await initial.Content.ReadAsStringAsync()))
        {
            Assert.Equal("complete", body.RootElement.GetProperty("status").GetString());
            Assert.Equal(3, body.RootElement.GetProperty("currentWeek").GetProperty("goal").GetInt32());
            Assert.Equal(0, body.RootElement.GetProperty("currentWeek").GetProperty("completedSessions").GetInt64());
            Assert.Equal(0, body.RootElement.GetProperty("completedWeekStreak").GetInt64());
            Assert.Equal(0, body.RootElement.GetProperty("longestCompletedWeekStreak").GetInt64());
        }

        foreach (var goal in new[] { 1, int.MaxValue })
        {
            Assert.Equal(HttpStatusCode.OK, (await _client.PutAsJsonAsync(
                "/api/workout-goals/weekly", new { goal, timeZone = "UTC" })).StatusCode);
            var read = await _client.GetFromJsonAsync<JsonElement>("/api/workout-goals/weekly?timeZone=UTC");
            Assert.Equal(goal, read.GetProperty("currentWeek").GetProperty("goal").GetInt32());
        }

        Assert.Equal(2, await RevisionAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PutAsJsonAsync(
            "/api/workout-goals/weekly", new { goal = 0, timeZone = "UTC" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PutAsJsonAsync(
            "/api/workout-goals/weekly", new { goal = 2_147_483_648L, timeZone = "UTC" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync(
            "/api/workout-goals/weekly?timeZone=Not/AZone")).StatusCode);
        Assert.Equal(2, await RevisionAsync());
        await using var scope = fixture.Services.CreateAsyncScope();
        var events = await scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>()
            .WeeklyWorkoutGoalChanges.OrderBy(item => item.Revision).ToListAsync();
        Assert.Equal(new[] { 1, int.MaxValue }, events.Select(item => item.Goal));
        Assert.Equal(new long[] { 1, 2 }, events.Select(item => item.Revision));
        Assert.True(events[0].ChangedAt <= events[1].ChangedAt);
    }

    [Theory]
    [InlineData("""{"goal":0,"timeZone":"UTC"}""")]
    [InlineData("""{"goal":-1,"timeZone":"UTC"}""")]
    [InlineData("""{"goal":1.5,"timeZone":"UTC"}""")]
    [InlineData("""{"goal":"abc","timeZone":"UTC"}""")]
    [InlineData("""{"goal":2147483648,"timeZone":"UTC"}""")]
    [InlineData("""{"goal":2}""")]
    [InlineData("""{"goal":2,"timeZone":"Invalid/Zone"}""")]
    [InlineData("{\"goal\":2,\"timeZone\":\"UTC\"")]
    public async Task InvalidGoalPayloadDoesNotMutateState(string json)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PutAsync("/api/workout-goals/weekly", content)).StatusCode);
        Assert.Equal(0, await RevisionAsync());
    }

    [Fact]
    public async Task SummaryContinuesAcrossRowAndWeekLimitsAndRejectsReplayedTokens()
    {
        var now = DateTime.UtcNow;
        var monday = now.Date.AddDays(-((int)now.DayOfWeek + 6) % 7);
        var dates = Enumerable.Repeat(now, 600)
            .Concat(Enumerable.Range(1, 53).SelectMany(week =>
                Enumerable.Repeat(monday.AddDays(-7 * week + 1), 3)));
        await SeedSessionsAsync(dates);

        var response = await _client.GetAsync("/api/workout-goals/weekly?timeZone=UTC");
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var pending = await response.Content.ReadFromJsonAsync<JsonElement>();
        var firstToken = pending.GetProperty("continuation").GetString();
        long count = -1;
        long streak = -1;
        var requests = 0;
        while (response.StatusCode == HttpStatusCode.Accepted && requests++ < 10)
        {
            var token = pending.GetProperty("continuation").GetString();
            response = await _client.GetAsync($"/api/workout-goals/weekly?timeZone=UTC&continuation={token}");
            pending = await response.Content.ReadFromJsonAsync<JsonElement>();
            if (response.StatusCode == HttpStatusCode.OK)
            {
                count = pending.GetProperty("currentWeek").GetProperty("completedSessions").GetInt64();
                streak = pending.GetProperty("completedWeekStreak").GetInt64();
            }
        }
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(600, count);
        Assert.Equal(53, streak);
        Assert.Equal(HttpStatusCode.Gone, (await _client.GetAsync(
            $"/api/workout-goals/weekly?timeZone=UTC&continuation={firstToken}")).StatusCode);
    }

    [Fact]
    public async Task GoalChangeInvalidatesPendingCalculation()
    {
        await SeedSessionsAsync(Enumerable.Repeat(DateTime.UtcNow, 513));
        var pending = await (await _client.GetAsync("/api/workout-goals/weekly?timeZone=UTC"))
            .Content.ReadFromJsonAsync<JsonElement>();
        var token = pending.GetProperty("continuation").GetString();
        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsJsonAsync(
            "/api/workout-goals/weekly", new { goal = 2, timeZone = "UTC" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _client.GetAsync(
            $"/api/workout-goals/weekly?timeZone=UTC&continuation={token}")).StatusCode);
    }

    [Fact]
    public async Task GoalPutDoesNotAppendAgainWhenCommitAcknowledgementIsLost()
    {
        HttpClient? client = null;
        var interceptor = new LostGoalCommitAcknowledgementInterceptor(async () =>
        {
            var intervening = await client!.PutAsJsonAsync(
                "/api/workout-goals/weekly", new { goal = 6, timeZone = "UTC" });
            Assert.Equal(HttpStatusCode.OK, intervening.StatusCode);
        });
        using var host = fixture.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            var registrations = services.Where(descriptor =>
                descriptor.ServiceType == typeof(WorkoutTrackerDbContext) ||
                descriptor.ServiceType == typeof(DbContextOptions<WorkoutTrackerDbContext>) ||
                descriptor.ServiceType == typeof(DbContextOptions) ||
                (descriptor.ServiceType.IsGenericType &&
                 descriptor.ServiceType.GetGenericTypeDefinition() == typeof(IDbContextOptionsConfiguration<>) &&
                 descriptor.ServiceType.GenericTypeArguments[0] == typeof(WorkoutTrackerDbContext))).ToList();
            foreach (var registration in registrations) services.Remove(registration);
            var connection = Environment.GetEnvironmentVariable("TEST_DB_CONNECTION")
                ?? "Host=localhost;Port=5432;Database=workout_tracker_test;Username=postgres;Password=postgres";
            services.AddDbContext<WorkoutTrackerDbContext>(options => options
                .UseNpgsql(connection, npgsql => npgsql.EnableRetryOnFailure(1, TimeSpan.FromMilliseconds(10), null))
                .UseSnakeCaseNamingConvention().AddInterceptors(interceptor));
        }));
        using var clientLifetime = host.CreateClient();
        client = clientLifetime;

        var response = await clientLifetime.PutAsJsonAsync(
            "/api/workout-goals/weekly", new { goal = 5, timeZone = "UTC" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, interceptor.LostAcknowledgements);
        using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(5, result.RootElement.GetProperty("goal").GetInt32());
        Assert.Equal(2, await RevisionAsync());
        await using var verifyScope = fixture.Services.CreateAsyncScope();
        var changes = await verifyScope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>()
            .WeeklyWorkoutGoalChanges.OrderBy(item => item.Revision).ToListAsync();
        Assert.Equal(2, changes.Count);
        Assert.NotEqual(Guid.Empty, changes[0].OperationId);
        Assert.Equal(5, changes[0].Goal);
        Assert.Equal(6, changes[1].Goal);
    }

    [Fact]
    public async Task ActiveContinuationsRenewTheirIdleExpiry()
    {
        await SeedSessionsAsync(Enumerable.Repeat(DateTime.UtcNow, 1100));
        var first = await _client.GetAsync("/api/workout-goals/weekly?timeZone=UTC");
        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        var firstBody = await first.Content.ReadFromJsonAsync<JsonElement>();
        var token = firstBody.GetProperty("continuation").GetString()!;
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
            var state = await db.WeeklySummaryContinuations.SingleAsync(item => item.Token == Guid.ParseExact(token, "N"));
            state.ExpiresAt = DateTime.UtcNow.AddMinutes(1);
            await db.SaveChangesAsync();
        }
        var continued = await _client.GetAsync($"/api/workout-goals/weekly?timeZone=UTC&continuation={token}");
        Assert.Equal(HttpStatusCode.Accepted, continued.StatusCode);
        var next = (await continued.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("continuation").GetString()!;
        await using var verifyScope = fixture.Services.CreateAsyncScope();
        var expiry = await verifyScope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>()
            .WeeklySummaryContinuations.Where(item => item.Token == Guid.ParseExact(next, "N"))
            .Select(item => item.ExpiresAt).SingleAsync();
        Assert.True(expiry > DateTime.UtcNow.AddMinutes(4));
    }

    [Fact]
    public async Task LongestStreakContinuesAcrossMissedWeeksGapsAndBatchLimits()
    {
        var now = DateTime.UtcNow;
        var monday = now.Date.AddDays(-((int)now.DayOfWeek + 6) % 7);
        IEnumerable<DateTime> Weeks(int first, int count) =>
            Enumerable.Range(first, count).SelectMany(week => Enumerable.Repeat(monday.AddDays(-7 * week + 1), 3));
        await SeedSessionsAsync(Enumerable.Repeat(now, 600)
            .Concat(Weeks(1, 2))
            .Concat(Weeks(4, 60))
            .Concat(Weeks(130, 65)));

        var response = await _client.GetAsync("/api/workout-goals/weekly?timeZone=UTC");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var batches = 1;
        while (response.StatusCode == HttpStatusCode.Accepted && batches++ < 15)
        {
            response = await _client.GetAsync("/api/workout-goals/weekly?timeZone=UTC&continuation=" +
                body.GetProperty("continuation").GetString());
            body = await response.Content.ReadFromJsonAsync<JsonElement>();
        }

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(batches > 3);
        Assert.Equal(600, body.GetProperty("currentWeek").GetProperty("completedSessions").GetInt64());
        Assert.Equal(2, body.GetProperty("completedWeekStreak").GetInt64());
        Assert.Equal(65, body.GetProperty("longestCompletedWeekStreak").GetInt64());
    }

    [Fact]
    public async Task LongestStreakUsesHistoricalGoalsAndRecalculatesAfterDeletion()
    {
        var now = DateTime.UtcNow;
        var monday = now.Date.AddDays(-((int)now.DayOfWeek + 6) % 7);
        await SeedSessionsAsync(Enumerable.Range(1, 3).Select(week => monday.AddDays(-7 * week + 1)));
        Guid sessionId;
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
            db.WeeklyWorkoutGoalChanges.Add(new WeeklyWorkoutGoalChange
            {
                Revision = 1, ChangedAt = monday.AddDays(-29), Goal = 1,
            });
            (await db.WeeklySummaryRevisions.SingleAsync()).Revision = 1;
            sessionId = await db.WorkoutSessions.Where(item =>
                EF.Property<DateTime>(item, "CompletedAt") == monday.AddDays(-13))
                .Select(item => item.WorkoutSessionId).SingleAsync();
            await db.SaveChangesAsync();
        }
        var before = await _client.GetFromJsonAsync<JsonElement>("/api/workout-goals/weekly?timeZone=UTC");
        Assert.Equal(3, before.GetProperty("longestCompletedWeekStreak").GetInt64());
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/sessions/{sessionId}")).StatusCode);
        var after = await _client.GetFromJsonAsync<JsonElement>("/api/workout-goals/weekly?timeZone=UTC");
        Assert.Equal(1, after.GetProperty("completedWeekStreak").GetInt64());
        Assert.Equal(1, after.GetProperty("longestCompletedWeekStreak").GetInt64());
    }

    [Fact]
    public async Task LongestStreakHandlesTheEarliestRepresentableWeek()
    {
        await SeedSessionsAsync(Enumerable.Repeat(new DateTime(1, 1, 1, 12, 0, 0, DateTimeKind.Utc), 3));
        var response = await _client.GetAsync("/api/workout-goals/weekly?timeZone=UTC");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        while (response.StatusCode == HttpStatusCode.Accepted)
        {
            response = await _client.GetAsync("/api/workout-goals/weekly?timeZone=UTC&continuation=" +
                body.GetProperty("continuation").GetString());
            body = await response.Content.ReadFromJsonAsync<JsonElement>();
        }
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, body.GetProperty("completedWeekStreak").GetInt64());
        Assert.Equal(1, body.GetProperty("longestCompletedWeekStreak").GetInt64());
    }

    [Fact]
    public async Task SessionEditDeleteAndCreationInvalidatePendingCalculations()
    {
        await SeedSessionsAsync(Enumerable.Repeat(DateTime.UtcNow, 514));
        Guid workoutId;
        Guid sessionId;
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
            workoutId = await db.PlannedWorkouts.Select(item => item.PlannedWorkoutId).SingleAsync();
            sessionId = await db.WorkoutSessions.Select(item => item.WorkoutSessionId).FirstAsync();
        }
        async Task<string> StartAsync()
        {
            var response = await _client.GetAsync("/api/workout-goals/weekly?timeZone=UTC");
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("continuation").GetString()!;
        }
        async Task AssertStaleAsync(string token) => Assert.Equal(HttpStatusCode.Conflict,
            (await _client.GetAsync($"/api/workout-goals/weekly?timeZone=UTC&continuation={token}")).StatusCode);
        async Task<long> CountAsync()
        {
            var response = await _client.GetAsync("/api/workout-goals/weekly?timeZone=UTC");
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            while (response.StatusCode == HttpStatusCode.Accepted)
            {
                response = await _client.GetAsync("/api/workout-goals/weekly?timeZone=UTC&continuation=" +
                    body.GetProperty("continuation").GetString());
                body = await response.Content.ReadFromJsonAsync<JsonElement>();
            }
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return body.GetProperty("currentWeek").GetProperty("completedSessions").GetInt64();
        }

        var editToken = await StartAsync();
        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsJsonAsync($"/api/sessions/{sessionId}", new { sets = 5 })).StatusCode);
        await AssertStaleAsync(editToken);
        Assert.Equal(514, await CountAsync());
        var deleteToken = await StartAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/sessions/{sessionId}")).StatusCode);
        await AssertStaleAsync(deleteToken);
        Assert.Equal(513, await CountAsync());
        var createToken = await StartAsync();
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions",
            new { sets = 3, loggedExercises = Array.Empty<object>() })).StatusCode);
        await AssertStaleAsync(createToken);
        Assert.Equal(514, await CountAsync());
    }

    [Fact]
    public async Task PreviousWeekContinuationMustRestartAfterRollover()
    {
        await SeedSessionsAsync(Enumerable.Repeat(DateTime.UtcNow, 513));
        var pending = await (await _client.GetAsync("/api/workout-goals/weekly?timeZone=UTC"))
            .Content.ReadFromJsonAsync<JsonElement>();
        var token = pending.GetProperty("continuation").GetString()!;
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
            var state = await db.WeeklySummaryContinuations.SingleAsync(item => item.Token == Guid.ParseExact(token, "N"));
            state.CurrentWeek = state.CurrentWeek.AddDays(-7);
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Conflict, (await _client.GetAsync(
            $"/api/workout-goals/weekly?timeZone=UTC&continuation={token}")).StatusCode);
    }

    [Fact]
    public async Task RevisionInvalidContinuationsAreCleanedBeforeCapacityCheck()
    {
        await SeedSessionsAsync(Enumerable.Repeat(DateTime.UtcNow, 513));
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
            db.WeeklySummaryContinuations.AddRange(Enumerable.Range(0, 20).Select(_ => new WeeklySummaryContinuation
            {
                Token = Guid.NewGuid(), TimeZone = "UTC", ExpiresAt = DateTime.UtcNow.AddMinutes(2),
                SnapshotAt = DateTime.UtcNow, Revision = 0, CurrentWeek = new DateOnly(2026, 12, 7),
                ProcessingWeek = new DateOnly(2026, 12, 7), CurrentGoal = 3,
            }));
            await db.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsJsonAsync(
            "/api/workout-goals/weekly", new { goal = 4, timeZone = "UTC" })).StatusCode);
        var fresh = await _client.GetAsync("/api/workout-goals/weekly?timeZone=UTC");

        Assert.Equal(HttpStatusCode.Accepted, fresh.StatusCode);
        await using var verifyScope = fixture.Services.CreateAsyncScope();
        var continuations = await verifyScope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>()
            .WeeklySummaryContinuations.AsNoTracking().ToListAsync();
        var current = Assert.Single(continuations);
        Assert.Equal(1, current.Revision);
    }

    [Fact]
    public async Task InitialGetPrioritizesStaleActiveStatesOverExpiredBacklog()
    {
        await SeedSessionsAsync(Enumerable.Repeat(DateTime.UtcNow, 513));
        var now = DateTime.UtcNow;
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
            db.WeeklySummaryContinuations.AddRange(
                Enumerable.Range(0, 25).Select(_ => new WeeklySummaryContinuation
                {
                    Token = Guid.NewGuid(), TimeZone = "UTC", ExpiresAt = now.AddMinutes(-1),
                    SnapshotAt = now.AddMinutes(-6), Revision = 0, CurrentWeek = new DateOnly(2026, 12, 7),
                    ProcessingWeek = new DateOnly(2026, 12, 7), CurrentGoal = 3,
                }).Concat(Enumerable.Range(0, 20).Select(_ => new WeeklySummaryContinuation
                {
                    Token = Guid.NewGuid(), TimeZone = "UTC", ExpiresAt = now.AddMinutes(2),
                    SnapshotAt = now, Revision = 0, CurrentWeek = new DateOnly(2026, 12, 7),
                    ProcessingWeek = new DateOnly(2026, 12, 7), CurrentGoal = 3,
                })));
            await db.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsJsonAsync(
            "/api/workout-goals/weekly", new { goal = 4, timeZone = "UTC" })).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted,
            (await _client.GetAsync("/api/workout-goals/weekly?timeZone=UTC")).StatusCode);

        await using var verifyScope = fixture.Services.CreateAsyncScope();
        var states = await verifyScope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>()
            .WeeklySummaryContinuations.AsNoTracking().ToListAsync();
        Assert.Equal(25, states.Count(item => item.ExpiresAt <= now));
        Assert.DoesNotContain(states, item => item.Revision == 0 && item.ExpiresAt > now);
        Assert.Single(states, item => item.Revision == 1 && item.ExpiresAt > now);
    }

    [Fact]
    public async Task EachRequestCleansUpAtMostTwentyExpiredContinuations()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
        db.WeeklySummaryContinuations.AddRange(Enumerable.Range(0, 25).Select(_ => new WeeklySummaryContinuation
        {
            Token = Guid.NewGuid(), TimeZone = "UTC", ExpiresAt = DateTime.UtcNow.AddMinutes(-1),
            SnapshotAt = DateTime.UtcNow.AddMinutes(-6), CurrentWeek = new DateOnly(2020, 1, 6),
            ProcessingWeek = new DateOnly(2020, 1, 6), CurrentGoal = 3,
        }));
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/api/workout-goals/weekly?timeZone=UTC")).StatusCode);
        Assert.Equal(5, await db.WeeklySummaryContinuations.AsNoTracking().CountAsync());
    }

    [Fact]
    public async Task OversizedGoalBodyIsRejectedWithoutMutation()
    {
        using var content = new StringContent("{\"goal\":1,\"timeZone\":\"UTC\",\"padding\":\"" +
            new string('x', 4096) + "\"}", Encoding.UTF8, "application/json");
        var response = await _client.PutAsync("/api/workout-goals/weekly", content);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);

        using var chunked = new HttpRequestMessage(HttpMethod.Put, "/api/workout-goals/weekly");
        chunked.Headers.TransferEncodingChunked = true;
        chunked.Content = new StringContent("{\"goal\":1,\"timeZone\":\"UTC\",\"padding\":\"" +
            new string('x', 4096) + "\"}", Encoding.UTF8, "application/json");
        chunked.Content.Headers.ContentLength = null;
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await _client.SendAsync(chunked)).StatusCode);
        Assert.Equal(0, await RevisionAsync());
    }

    [Fact]
    public async Task DatabaseWideSummaryAdmissionDoesNotBlockGoalWrites()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("""
            SELECT pg_advisory_xact_lock(hashtext('workout-tracker-weekly-summary'), slot)
            FROM generate_series(1, 20) AS slot
            """);
        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await _client.GetAsync("/api/workout-goals/weekly?timeZone=UTC")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsJsonAsync(
            "/api/workout-goals/weekly", new { goal = 4, timeZone = "UTC" })).StatusCode);
    }

    [Fact]
    public async Task ConcurrentSummaryTrafficAllowsGoalMutationToProgress()
    {
        var now = DateTime.UtcNow;
        var monday = now.Date.AddDays(-((int)now.DayOfWeek + 6) % 7);
        await SeedSessionsAsync(Enumerable.Range(1, 52).SelectMany(week =>
            Enumerable.Repeat(monday.AddDays(-7 * week + 1), 3)));
        var reads = Enumerable.Range(0, 40)
            .Select(_ => _client.GetAsync("/api/workout-goals/weekly?timeZone=UTC")).ToArray();
        var write = _client.PutAsJsonAsync("/api/workout-goals/weekly", new { goal = 4, timeZone = "UTC" });
        Assert.Equal(HttpStatusCode.OK, (await write.WaitAsync(TimeSpan.FromSeconds(10))).StatusCode);
        var responses = await Task.WhenAll(reads);
        Assert.All(responses, response => Assert.Contains(response.StatusCode,
            new[] { HttpStatusCode.OK, HttpStatusCode.Accepted, HttpStatusCode.TooManyRequests }));
    }

    [Fact]
    public async Task FailedSessionSaveRollsBackRevision()
    {
        var workoutId = Guid.NewGuid();
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
            db.PlannedWorkouts.Add(new PlannedWorkout { PlannedWorkoutId = workoutId, Name = "Rollback workout" });
            await db.SaveChangesAsync();
        }
        using var host = fixture.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            var registrations = services.Where(descriptor =>
                descriptor.ServiceType == typeof(WorkoutTrackerDbContext) ||
                descriptor.ServiceType == typeof(DbContextOptions<WorkoutTrackerDbContext>) ||
                descriptor.ServiceType == typeof(DbContextOptions) ||
                (descriptor.ServiceType.IsGenericType &&
                 descriptor.ServiceType.GetGenericTypeDefinition() == typeof(IDbContextOptionsConfiguration<>) &&
                 descriptor.ServiceType.GenericTypeArguments[0] == typeof(WorkoutTrackerDbContext))).ToList();
            foreach (var registration in registrations) services.Remove(registration);
            var connection = Environment.GetEnvironmentVariable("TEST_DB_CONNECTION")
                ?? "Host=localhost;Port=5432;Database=workout_tracker_test;Username=postgres;Password=postgres";
            services.AddDbContext<WorkoutTrackerDbContext>(options => options.UseNpgsql(connection)
                .UseSnakeCaseNamingConvention().AddInterceptors(new FailSessionSaveInterceptor()));
        }));
        using var client = host.CreateClient();
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions",
                new { sets = 3, loggedExercises = Array.Empty<object>() }));
        Assert.Equal(0, await RevisionAsync());
        await using var verifyScope = fixture.Services.CreateAsyncScope();
        Assert.Empty(await verifyScope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>()
            .WorkoutSessions.ToListAsync());
    }

    [Fact]
    public async Task FailedGoalSaveRollsBackEventAndRevision()
    {
        using var host = fixture.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            var registrations = services.Where(descriptor =>
                descriptor.ServiceType == typeof(WorkoutTrackerDbContext) ||
                descriptor.ServiceType == typeof(DbContextOptions<WorkoutTrackerDbContext>) ||
                descriptor.ServiceType == typeof(DbContextOptions) ||
                (descriptor.ServiceType.IsGenericType &&
                 descriptor.ServiceType.GetGenericTypeDefinition() == typeof(IDbContextOptionsConfiguration<>) &&
                 descriptor.ServiceType.GenericTypeArguments[0] == typeof(WorkoutTrackerDbContext))).ToList();
            foreach (var registration in registrations) services.Remove(registration);
            var connection = Environment.GetEnvironmentVariable("TEST_DB_CONNECTION")
                ?? "Host=localhost;Port=5432;Database=workout_tracker_test;Username=postgres;Password=postgres";
            services.AddDbContext<WorkoutTrackerDbContext>(options => options.UseNpgsql(connection)
                .UseSnakeCaseNamingConvention().AddInterceptors(new FailGoalSaveInterceptor()));
        }));
        using var client = host.CreateClient();
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await client.PutAsJsonAsync("/api/workout-goals/weekly", new { goal = 5, timeZone = "UTC" }));
        Assert.Equal(0, await RevisionAsync());
        await using var verifyScope = fixture.Services.CreateAsyncScope();
        Assert.Empty(await verifyScope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>()
            .WeeklyWorkoutGoalChanges.ToListAsync());
    }

    private sealed class FailSessionSaveInterceptor : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<WorkoutSession>().Any(entry => entry.State == EntityState.Added))
                throw new InvalidOperationException("Simulated session save failure.");
            return ValueTask.FromResult(result);
        }
    }

    private sealed class FailGoalSaveInterceptor : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<WeeklyWorkoutGoalChange>().Any(entry => entry.State == EntityState.Added))
                throw new InvalidOperationException("Simulated goal save failure.");
            return ValueTask.FromResult(result);
        }
    }

    private sealed class LostGoalCommitAcknowledgementInterceptor : DbTransactionInterceptor
    {
        private readonly Func<Task> _saveInterveningGoal;
        private int _acknowledgementsLost;

        public LostGoalCommitAcknowledgementInterceptor(Func<Task> saveInterveningGoal) =>
            _saveInterveningGoal = saveInterveningGoal;

        public int LostAcknowledgements => Volatile.Read(ref _acknowledgementsLost);

        public override async Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            if (Interlocked.CompareExchange(ref _acknowledgementsLost, 1, 0) == 0)
            {
                await _saveInterveningGoal();
                throw new TimeoutException("Simulated lost commit acknowledgement.");
            }
        }
    }

    [Fact]
    public async Task CompletedWeekUsesGoalAtItsEndingInstantNotLaterGoal()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam");
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone);
        var monday = localNow.Date.AddDays(-((int)localNow.DayOfWeek + 6) % 7);
        var weekEnd = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(monday, DateTimeKind.Unspecified), zone);
        await SeedSessionsAsync(new[] { weekEnd.AddDays(-5), weekEnd.AddDays(-4), DateTime.UtcNow });
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
            db.WeeklyWorkoutGoalChanges.AddRange(
                new WeeklyWorkoutGoalChange { Revision = 1, ChangedAt = weekEnd.AddDays(-1), Goal = 2 },
                new WeeklyWorkoutGoalChange { Revision = 2, ChangedAt = weekEnd, Goal = 10 });
            (await db.WeeklySummaryRevisions.SingleAsync()).Revision = 2;
            await db.SaveChangesAsync();
        }

        var body = await _client.GetFromJsonAsync<JsonElement>(
            "/api/workout-goals/weekly?timeZone=Europe%2FAmsterdam");
        Assert.Equal(10, body.GetProperty("currentWeek").GetProperty("goal").GetInt32());
        Assert.Equal(1, body.GetProperty("currentWeek").GetProperty("completedSessions").GetInt64());
        Assert.Equal(1, body.GetProperty("completedWeekStreak").GetInt64());
    }

    [Fact]
    public async Task EqualTimestampGoalEventsUseRevisionOrderAndRemainHistorical()
    {
        var now = DateTime.UtcNow;
        var monday = now.Date.AddDays(-((int)now.DayOfWeek + 6) % 7);
        await SeedSessionsAsync(new[] { monday.AddDays(-5), monday.AddDays(-4) });
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
            db.WeeklyWorkoutGoalChanges.AddRange(
                new WeeklyWorkoutGoalChange { Revision = 1, ChangedAt = monday.AddDays(-1), Goal = 3 },
                new WeeklyWorkoutGoalChange { Revision = 2, ChangedAt = monday.AddDays(-1), Goal = 2 });
            (await db.WeeklySummaryRevisions.SingleAsync()).Revision = 2;
            await db.SaveChangesAsync();
        }
        var before = await _client.GetFromJsonAsync<JsonElement>("/api/workout-goals/weekly?timeZone=UTC");
        Assert.Equal(2, before.GetProperty("currentWeek").GetProperty("goal").GetInt32());
        Assert.Equal(1, before.GetProperty("completedWeekStreak").GetInt64());
        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsJsonAsync(
            "/api/workout-goals/weekly", new { goal = 10, timeZone = "UTC" })).StatusCode);
        var after = await _client.GetFromJsonAsync<JsonElement>("/api/workout-goals/weekly?timeZone=UTC");
        Assert.Equal(10, after.GetProperty("currentWeek").GetProperty("goal").GetInt32());
        Assert.Equal(1, after.GetProperty("completedWeekStreak").GetInt64());
    }

    [Fact]
    public async Task CurrentGoalChangeKeepsDefaultHistoricalGoalAndStopsAtMissedWeek()
    {
        var now = DateTime.UtcNow;
        var monday = now.Date.AddDays(-((int)now.DayOfWeek + 6) % 7);
        await SeedSessionsAsync(Enumerable.Repeat(now, 4)
            .Concat(Enumerable.Repeat(monday.AddDays(-3), 3))
            .Concat(Enumerable.Repeat(monday.AddDays(-10), 2))
            .Concat(Enumerable.Repeat(monday.AddDays(-17), 3)));

        var before = await _client.GetFromJsonAsync<JsonElement>("/api/workout-goals/weekly?timeZone=UTC");
        Assert.Equal(4, before.GetProperty("currentWeek").GetProperty("completedSessions").GetInt64());
        Assert.True(before.GetProperty("currentWeek").GetProperty("goalMet").GetBoolean());
        Assert.Equal(1, before.GetProperty("completedWeekStreak").GetInt64());

        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsJsonAsync(
            "/api/workout-goals/weekly", new { goal = 5, timeZone = "UTC" })).StatusCode);
        var after = await _client.GetFromJsonAsync<JsonElement>("/api/workout-goals/weekly?timeZone=UTC");
        Assert.Equal(4, after.GetProperty("currentWeek").GetProperty("completedSessions").GetInt64());
        Assert.False(after.GetProperty("currentWeek").GetProperty("goalMet").GetBoolean());
        Assert.Equal(1, after.GetProperty("completedWeekStreak").GetInt64());
    }

    [Fact]
    public async Task AmsterdamWeeksAcrossDstAndMondayBoundariesRemainDistinct()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam");
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone);
        var currentMonday = localNow.Date.AddDays(-((int)localNow.DayOfWeek + 6) % 7);
        var march31 = new DateTime(currentMonday.Year, 3, 31);
        var springSunday = march31.AddDays(-(int)march31.DayOfWeek);
        if (springSunday >= currentMonday)
        {
            march31 = new DateTime(currentMonday.Year - 1, 3, 31);
            springSunday = march31.AddDays(-(int)march31.DayOfWeek);
        }
        var springMonday = springSunday.AddDays(-6);
        var dates = new List<DateTime>();
        var expectedWeeks = 0;
        for (var monday = currentMonday.AddDays(-7); monday >= springMonday; monday = monday.AddDays(-7))
        {
            expectedWeeks++;
            foreach (var local in new[] { monday.AddDays(2).AddHours(12), monday.AddDays(6).AddMinutes(30),
                         monday.AddDays(6).AddHours(4) })
                dates.Add(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), zone));
        }
        var currentBoundary = TimeZoneInfo.ConvertTimeToUtc(
            DateTime.SpecifyKind(currentMonday, DateTimeKind.Unspecified), zone);
        dates.Add(currentBoundary.AddTicks(-10));
        dates.Add(currentBoundary);
        dates.Add(DateTime.UtcNow);
        await SeedSessionsAsync(dates);

        var response = await _client.GetAsync("/api/workout-goals/weekly?timeZone=Europe%2FAmsterdam");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        while (response.StatusCode == HttpStatusCode.Accepted)
        {
            response = await _client.GetAsync("/api/workout-goals/weekly?timeZone=Europe%2FAmsterdam&continuation=" +
                body.GetProperty("continuation").GetString());
            body = await response.Content.ReadFromJsonAsync<JsonElement>();
        }
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, body.GetProperty("currentWeek").GetProperty("completedSessions").GetInt64());
        Assert.Equal(expectedWeeks, body.GetProperty("completedWeekStreak").GetInt64());
    }

    [Fact]
    public async Task SwitchingZonesAndSavingDuringDifferentWeeksPreservesEndedWeek()
    {
        await SeedSessionsAsync(new[]
        {
            new DateTime(2026, 3, 25, 12, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 3, 27, 12, 0, 0, DateTimeKind.Utc),
        });
        var clock = new DatabaseClockInterceptor { Now = new DateTime(2026, 3, 29, 21, 0, 0, DateTimeKind.Utc) };
        using var host = fixture.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            var registrations = services.Where(descriptor =>
                descriptor.ServiceType == typeof(WorkoutTrackerDbContext) ||
                descriptor.ServiceType == typeof(DbContextOptions<WorkoutTrackerDbContext>) ||
                descriptor.ServiceType == typeof(DbContextOptions) ||
                (descriptor.ServiceType.IsGenericType &&
                 descriptor.ServiceType.GetGenericTypeDefinition() == typeof(IDbContextOptionsConfiguration<>) &&
                 descriptor.ServiceType.GenericTypeArguments[0] == typeof(WorkoutTrackerDbContext))).ToList();
            foreach (var registration in registrations) services.Remove(registration);
            var connection = Environment.GetEnvironmentVariable("TEST_DB_CONNECTION")
                ?? "Host=localhost;Port=5432;Database=workout_tracker_test;Username=postgres;Password=postgres";
            services.AddDbContext<WorkoutTrackerDbContext>(options => options.UseNpgsql(connection)
                .UseSnakeCaseNamingConvention().AddInterceptors(clock));
        }));
        using var client = host.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/workout-goals/weekly",
            new { goal = 2, timeZone = "Europe/Amsterdam" })).StatusCode);
        clock.Now = new DateTime(2026, 3, 29, 22, 30, 0, DateTimeKind.Utc);
        var before = await client.GetFromJsonAsync<JsonElement>(
            "/api/workout-goals/weekly?timeZone=Europe%2FAmsterdam");
        Assert.Equal(1, before.GetProperty("completedWeekStreak").GetInt64());
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/workout-goals/weekly",
            new { goal = 10, timeZone = "America/New_York" })).StatusCode);
        var otherZone = await client.GetFromJsonAsync<JsonElement>(
            "/api/workout-goals/weekly?timeZone=America%2FNew_York");
        Assert.Equal(2, otherZone.GetProperty("currentWeek").GetProperty("completedSessions").GetInt64());
        Assert.Equal(10, otherZone.GetProperty("currentWeek").GetProperty("goal").GetInt32());
        var after = await client.GetFromJsonAsync<JsonElement>(
            "/api/workout-goals/weekly?timeZone=Europe%2FAmsterdam");
        Assert.Equal(1, after.GetProperty("completedWeekStreak").GetInt64());
    }

    private sealed class DatabaseClockInterceptor : DbCommandInterceptor
    {
        public DateTime Now { get; set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("clock_timestamp()", StringComparison.Ordinal))
            {
                command.CommandText = command.CommandText.Replace("clock_timestamp()", "@goal_test_clock", StringComparison.Ordinal);
                var parameter = command.CreateParameter();
                parameter.ParameterName = "goal_test_clock";
                parameter.Value = Now;
                command.Parameters.Add(parameter);
            }
            return ValueTask.FromResult(result);
        }
    }

    [Fact]
    public async Task ContinuationsEnforceCapacityExpiryAndSingleUse()
    {
        await SeedSessionsAsync(Enumerable.Repeat(DateTime.UtcNow, 513));
        var tokens = new List<string>();
        for (var i = 0; i < 20; i++)
        {
            var response = await _client.GetAsync("/api/workout-goals/weekly?timeZone=UTC");
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            tokens.Add((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("continuation").GetString()!);
        }
        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await _client.GetAsync("/api/workout-goals/weekly?timeZone=UTC")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await _client.GetAsync("/api/workout-goals/weekly?timeZone=UTC&continuation=bad")).StatusCode);
        var uri = $"/api/workout-goals/weekly?timeZone=UTC&continuation={tokens[0]}";
        var concurrent = await Task.WhenAll(_client.GetAsync(uri), _client.GetAsync(uri));
        Assert.Single(concurrent, result => result.StatusCode == HttpStatusCode.OK);
        Assert.Single(concurrent, result => result.StatusCode == HttpStatusCode.Gone);

        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
            var expired = await db.WeeklySummaryContinuations.SingleAsync(item => item.Token == Guid.ParseExact(tokens[1], "N"));
            expired.ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Gone, (await _client.GetAsync(
            $"/api/workout-goals/weekly?timeZone=UTC&continuation={tokens[1]}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _client.GetAsync(
            $"/api/workout-goals/weekly?timeZone=Europe%2FAmsterdam&continuation={tokens[2]}")).StatusCode);
    }

    private async Task SeedSessionsAsync(IEnumerable<DateTime> dates)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
        var workout = new PlannedWorkout { PlannedWorkoutId = Guid.NewGuid(), Name = "History" };
        db.PlannedWorkouts.Add(workout);
        foreach (var date in dates)
        {
            var session = new WorkoutSession
            {
                WorkoutSessionId = Guid.NewGuid(),
                PlannedWorkoutId = workout.PlannedWorkoutId,
                WorkoutName = workout.Name,
            };
            db.WorkoutSessions.Add(session);
            db.Entry(session).Property<DateTime>("CompletedAt").CurrentValue = date;
        }
        await db.SaveChangesAsync();
    }
}
