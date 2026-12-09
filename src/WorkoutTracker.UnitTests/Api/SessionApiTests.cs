using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Globalization;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using WorkoutTracker.Api;
using WorkoutTracker.Infrastructure.Data;
using WorkoutTracker.Infrastructure.Data.Models;
using Xunit;
using WorkoutTracker.UnitTests.Infrastructure;

namespace WorkoutTracker.UnitTests.Api;

[Collection("Api")]
public class SessionApiTests : IAsyncLifetime
{
    private readonly HttpClient _client;
    private readonly ApiFixture _fixture;

    public SessionApiTests(ApiFixture fixture)
    {
        _fixture = fixture;
        _client = fixture.CreateClient();
    }

    public async ValueTask InitializeAsync() => await _fixture.ResetDataAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    // --- GET /api/sessions ---

    [Fact]
    public async Task GetSessions_ReturnsEmptyList_WhenNoSessions()
    {
        var response = await _client.GetAsync("/api/sessions");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var sessions = await response.Content.ReadFromJsonAsync<List<SessionDto>>();
        Assert.NotNull(sessions);
        Assert.Empty(sessions);
    }

    [Fact]
    public async Task GetSessions_ReturnsSessions_AfterCreation()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Push Day", "Push-up");
        await CreateSessionAsync(workoutId, exerciseId);

        var response = await _client.GetAsync("/api/sessions");
        var sessions = await response.Content.ReadFromJsonAsync<List<SessionDto>>();

        Assert.NotNull(sessions);
        Assert.Single(sessions);
    }

    [Fact]
    public async Task GetSessionDetail_IncludesSummaryAndPersonalRecordStates()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Records workout", "Records exercise");
        var first = await CreateSessionAsync(workoutId, exerciseId, "20", null, 3);
        var firstDetail = await _client.GetAsync($"/api/sessions/{first.WorkoutSessionId}");
        using var firstBody = JsonDocument.Parse(await firstDetail.Content.ReadAsStringAsync());

        var firstSummary = firstBody.RootElement.GetProperty("summary");
        Assert.Equal(1, firstSummary.GetProperty("exerciseCount").GetInt32());
        Assert.Equal(3, firstSummary.GetProperty("completedSets").GetInt32());
        Assert.Equal(30, firstSummary.GetProperty("totalReps").GetInt32());
        Assert.Equal(600m, firstSummary.GetProperty("totalWeightMoved").GetDecimal());
        Assert.Equal("complete", firstSummary.GetProperty("weightStatus").GetString());
        Assert.Equal("record", firstSummary.GetProperty("workoutTotalRecord").GetProperty("status").GetString());
        Assert.Equal("record", Assert.Single(firstBody.RootElement.GetProperty("exercises").EnumerateArray())
            .GetProperty("exerciseRecord").GetProperty("status").GetString());
        Assert.True(Assert.Single(firstBody.RootElement.GetProperty("exercises").EnumerateArray())
            .GetProperty("isRecordWeight").GetBoolean());

        var second = await CreateSessionAsync(workoutId, exerciseId, "15", null, 3);
        var secondDetail = await _client.GetAsync($"/api/sessions/{second.WorkoutSessionId}");
        using var secondBody = JsonDocument.Parse(await secondDetail.Content.ReadAsStringAsync());

        Assert.Equal("not-record", secondBody.RootElement.GetProperty("summary")
            .GetProperty("workoutTotalRecord").GetProperty("status").GetString());
        Assert.Equal("not-record", Assert.Single(secondBody.RootElement.GetProperty("exercises").EnumerateArray())
            .GetProperty("exerciseRecord").GetProperty("status").GetString());
        Assert.False(Assert.Single(secondBody.RootElement.GetProperty("exercises").EnumerateArray())
            .GetProperty("isRecordWeight").GetBoolean());
    }

    [Fact]
    public async Task GetSessionDetail_MarksOnlyRowsMatchingTheExerciseRecordWeight()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Duplicate exercise rows", "Repeated movement");
        var createResponse = await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", new
        {
            Sets = 3,
            LoggedExercises = new[]
            {
                new { ExerciseId = exerciseId, LoggedWeight = "20", Sequence = 0 },
                new { ExerciseId = exerciseId, LoggedWeight = "30", Sequence = 1 },
            },
        });
        createResponse.EnsureSuccessStatusCode();
        using var created = JsonDocument.Parse(await createResponse.Content.ReadAsStringAsync());
        var sessionId = created.RootElement.GetProperty("workoutSessionId").GetGuid();

        var detail = await _client.GetAsync($"/api/sessions/{sessionId}");
        using var body = JsonDocument.Parse(await detail.Content.ReadAsStringAsync());
        var exercises = body.RootElement.GetProperty("exercises").EnumerateArray().ToArray();

        Assert.Equal(2, exercises.Length);
        Assert.All(exercises, exercise =>
            Assert.Equal("record", exercise.GetProperty("exerciseRecord").GetProperty("status").GetString()));
        Assert.False(exercises[0].GetProperty("isRecordWeight").GetBoolean());
        Assert.True(exercises[1].GetProperty("isRecordWeight").GetBoolean());
    }

    [Fact]
    public async Task GetSessionDetail_MarksAllDuplicateRowsTiedForTheRecordWeight()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Tied duplicate exercise rows", "Repeated movement");
        var createResponse = await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", new
        {
            Sets = 3,
            LoggedExercises = new[]
            {
                new { ExerciseId = exerciseId, LoggedWeight = "25", Sequence = 0 },
                new { ExerciseId = exerciseId, LoggedWeight = "25.0", Sequence = 1 },
            },
        });
        createResponse.EnsureSuccessStatusCode();
        using var created = JsonDocument.Parse(await createResponse.Content.ReadAsStringAsync());
        var sessionId = created.RootElement.GetProperty("workoutSessionId").GetGuid();

        var detail = await _client.GetAsync($"/api/sessions/{sessionId}");
        using var body = JsonDocument.Parse(await detail.Content.ReadAsStringAsync());
        var exercises = body.RootElement.GetProperty("exercises").EnumerateArray().ToArray();

        Assert.Equal(2, exercises.Length);
        Assert.All(exercises, exercise =>
        {
            Assert.Equal("record", exercise.GetProperty("exerciseRecord").GetProperty("status").GetString());
            Assert.True(exercise.GetProperty("isRecordWeight").GetBoolean());
        });
    }

    [Fact]
    public async Task UpdateSession_ConcurrentPartialEditsRefreshFromLockedSourceValues()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Concurrent edit workout", "Concurrent edit exercise");
        var session = await CreateSessionAsync(workoutId, exerciseId, "20", null, 3);
        var loggedExerciseId = session.LoggedExercises.Single().LoggedExerciseId;
        var arrivalInterceptor = new RevisionLockArrivalInterceptor(2);
        using var host = _fixture.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            var registrations = services.Where(descriptor =>
                descriptor.ServiceType == typeof(WorkoutTrackerDbContext) ||
                descriptor.ServiceType == typeof(DbContextOptions<WorkoutTrackerDbContext>) ||
                descriptor.ServiceType == typeof(DbContextOptions) ||
                (descriptor.ServiceType.IsGenericType &&
                 descriptor.ServiceType.GetGenericTypeDefinition() == typeof(IDbContextOptionsConfiguration<>) &&
                 descriptor.ServiceType.GenericTypeArguments[0] == typeof(WorkoutTrackerDbContext))).ToList();
            foreach (var registration in registrations)
            {
                services.Remove(registration);
            }

            var connection = Environment.GetEnvironmentVariable("TEST_DB_CONNECTION")
                ?? "Host=localhost;Port=5432;Database=workout_tracker_test;Username=postgres;Password=postgres";
            services.AddDbContext<WorkoutTrackerDbContext>(options => options
                .UseNpgsql(connection)
                .UseSnakeCaseNamingConvention()
                .AddInterceptors(arrivalInterceptor));
        }));
        using var client = host.CreateClient();

        await using var scope = _fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
        await using var blocker = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync(
            "SELECT id FROM workout_tracker.weekly_summary_revisions WHERE id = 1 FOR UPDATE");

        var setsEdit = client.PutAsJsonAsync($"/api/sessions/{session.WorkoutSessionId}", new { Sets = 5 });
        var weightEdit = client.PutAsJsonAsync($"/api/sessions/{session.WorkoutSessionId}", new
        {
            LoggedExercises = new[] { new { LoggedExerciseId = loggedExerciseId, LoggedWeight = "30" } },
        });
        await arrivalInterceptor.WaitForArrivalsAsync();
        await blocker.CommitAsync();
        var responses = await Task.WhenAll(setsEdit, weightEdit);

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        var updatedSession = await db.WorkoutSessions
            .Include(item => item.LoggedExercises)
            .SingleAsync(item => item.WorkoutSessionId == session.WorkoutSessionId);
        Assert.Equal(5, updatedSession.Sets);
        Assert.Equal("30", Assert.Single(updatedSession.LoggedExercises).LoggedWeight);
        Assert.Equal(1_500m, await db.WorkoutTotalRecordProjections
            .Where(projection => projection.WorkoutSessionId == session.WorkoutSessionId)
            .Select(projection => projection.CurrentTotalWeight)
            .SingleAsync());
    }

    [Fact]
    public async Task UpdateAndDeleteSession_RetryExplicitTransactionsWithNpgsqlStrategy()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Retry session edits", "Retry session exercise");
        var session = await CreateSessionAsync(workoutId, exerciseId, "20", null, 3);
        var interceptor = new FailFirstCommitInterceptor();
        using var retryHost = _fixture.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            var registrations = services.Where(descriptor =>
                descriptor.ServiceType == typeof(WorkoutTrackerDbContext) ||
                descriptor.ServiceType == typeof(DbContextOptions<WorkoutTrackerDbContext>) ||
                descriptor.ServiceType == typeof(DbContextOptions) ||
                (descriptor.ServiceType.IsGenericType &&
                 descriptor.ServiceType.GetGenericTypeDefinition() == typeof(IDbContextOptionsConfiguration<>) &&
                 descriptor.ServiceType.GenericTypeArguments[0] == typeof(WorkoutTrackerDbContext))).ToList();
            foreach (var registration in registrations)
            {
                services.Remove(registration);
            }

            var connection = Environment.GetEnvironmentVariable("TEST_DB_CONNECTION")
                ?? "Host=localhost;Port=5432;Database=workout_tracker_test;Username=postgres;Password=postgres";
            services.AddDbContext<WorkoutTrackerDbContext>(options => options
                .UseNpgsql(connection, npgsql => npgsql.EnableRetryOnFailure(1, TimeSpan.FromMilliseconds(10), null))
                .UseSnakeCaseNamingConvention()
                .AddInterceptors(interceptor));
        }));
        using var retryClient = retryHost.CreateClient();

        var update = await retryClient.PutAsJsonAsync($"/api/sessions/{session.WorkoutSessionId}", new { Sets = 5 });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal(2, interceptor.CommitAttempts);

        var delete = await retryClient.DeleteAsync($"/api/sessions/{session.WorkoutSessionId}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(3, interceptor.CommitAttempts);
    }

    [Fact]
    public async Task GetSessionDetail_ComparesExercisesAcrossWorkoutsButScopesTotalRecords()
    {
        var (firstWorkoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Cross workout A", "Shared exercise");
        await CreateSessionAsync(firstWorkoutId, exerciseId, "50", null, 3);

        var otherExerciseResponse = await _client.PostAsJsonAsync("/api/exercises", new { Name = "Separate heavy exercise" });
        var otherExerciseId = (await otherExerciseResponse.Content.ReadFromJsonAsync<ExerciseDto>())!.ExerciseId;
        var otherWorkoutResponse = await _client.PostAsJsonAsync("/api/workouts", new
        {
            Name = "Unrelated high-total workout",
            Exercises = new[] { new { ExerciseId = otherExerciseId } },
        });
        var otherWorkoutId = (await otherWorkoutResponse.Content.ReadFromJsonAsync<WorkoutDto>())!.PlannedWorkoutId;
        await CreateSessionAsync(otherWorkoutId, otherExerciseId, "500", null, 5);

        var workoutResponse = await _client.PostAsJsonAsync("/api/workouts", new
        {
            Name = "Cross workout B",
            Exercises = new[] { new { ExerciseId = exerciseId } },
        });
        var workoutId = (await workoutResponse.Content.ReadFromJsonAsync<WorkoutDto>())!.PlannedWorkoutId;
        var current = await CreateSessionAsync(workoutId, exerciseId, "55", null, 3);
        var detail = await _client.GetAsync($"/api/sessions/{current.WorkoutSessionId}");
        using var body = JsonDocument.Parse(await detail.Content.ReadAsStringAsync());

        Assert.Equal("record", Assert.Single(body.RootElement.GetProperty("exercises").EnumerateArray())
            .GetProperty("exerciseRecord").GetProperty("status").GetString());
        Assert.Equal("record", body.RootElement.GetProperty("summary")
            .GetProperty("workoutTotalRecord").GetProperty("status").GetString());
    }

    [Fact]
    public async Task GetSessionDetail_MalformedExerciseAndIncompleteWorkoutHistoryPreventUnsupportedRecords()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Incomplete history", "Incomplete exercise");
        await CreateSessionAsync(workoutId, exerciseId, "not-a-weight", null, 3);
        var current = await CreateSessionAsync(workoutId, exerciseId, "35", null, 3);
        var detail = await _client.GetAsync($"/api/sessions/{current.WorkoutSessionId}");
        using var body = JsonDocument.Parse(await detail.Content.ReadAsStringAsync());

        Assert.Equal("complete", body.RootElement.GetProperty("summary").GetProperty("weightStatus").GetString());
        Assert.Equal("unavailable", Assert.Single(body.RootElement.GetProperty("exercises").EnumerateArray())
            .GetProperty("exerciseRecord").GetProperty("status").GetString());
        Assert.Equal("unavailable", body.RootElement.GetProperty("summary")
            .GetProperty("workoutTotalRecord").GetProperty("status").GetString());
    }

    [Fact]
    public async Task DeleteSession_RepairsMaximumForFutureRecordComparisons()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Repair workout", "Repair exercise");
        var maximum = await CreateSessionAsync(workoutId, exerciseId, "30", null, 3);
        var historical = await CreateSessionAsync(workoutId, exerciseId, "20", null, 3);

        Assert.Equal(HttpStatusCode.NoContent,
            (await _client.DeleteAsync($"/api/sessions/{maximum.WorkoutSessionId}")).StatusCode);
        var pendingHistorical = await _client.GetAsync($"/api/sessions/{historical.WorkoutSessionId}");
        using (var pendingBody = JsonDocument.Parse(await pendingHistorical.Content.ReadAsStringAsync()))
        {
            Assert.Equal("unavailable", Assert.Single(pendingBody.RootElement.GetProperty("exercises").EnumerateArray())
                .GetProperty("exerciseRecord").GetProperty("status").GetString());
        }
        await using var reclassificationScope = _fixture.Services.CreateAsyncScope();
        await WorkoutRecordFactManager.ProcessAllReclassificationBatchesAsync(
            reclassificationScope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>());

        var historicalDetail = await _client.GetAsync($"/api/sessions/{historical.WorkoutSessionId}");
        using var historicalBody = JsonDocument.Parse(await historicalDetail.Content.ReadAsStringAsync());
        Assert.Equal("record", Assert.Single(historicalBody.RootElement.GetProperty("exercises").EnumerateArray())
            .GetProperty("exerciseRecord").GetProperty("status").GetString());

        var next = await CreateSessionAsync(workoutId, exerciseId, "25", null, 3);
        var detail = await _client.GetAsync($"/api/sessions/{next.WorkoutSessionId}");
        using var body = JsonDocument.Parse(await detail.Content.ReadAsStringAsync());

        Assert.Equal("record", Assert.Single(body.RootElement.GetProperty("exercises").EnumerateArray())
            .GetProperty("exerciseRecord").GetProperty("status").GetString());
        Assert.Equal(25m, Assert.Single(body.RootElement.GetProperty("exercises").EnumerateArray())
            .GetProperty("exerciseRecord").GetProperty("weight").GetDecimal());
    }

    [Fact]
    public async Task DeleteExercise_RefreshesWorkoutContributionsAndPreservesRecordSnapshots()
    {
        var firstExerciseResponse = await _client.PostAsJsonAsync("/api/exercises", new { Name = "Retained delete exercise" });
        var firstExercise = (await firstExerciseResponse.Content.ReadFromJsonAsync<ExerciseDto>())!;
        var deletedExerciseResponse = await _client.PostAsJsonAsync("/api/exercises", new { Name = "Removed delete exercise" });
        var deletedExercise = (await deletedExerciseResponse.Content.ReadFromJsonAsync<ExerciseDto>())!;
        var workoutResponse = await _client.PostAsJsonAsync("/api/workouts", new
        {
            Name = "Delete exercise totals",
            Exercises = new[]
            {
                new { ExerciseId = firstExercise.ExerciseId },
                new { ExerciseId = deletedExercise.ExerciseId },
            },
        });
        var workout = (await workoutResponse.Content.ReadFromJsonAsync<WorkoutDto>())!;
        var originalResponse = await _client.PostAsJsonAsync($"/api/workouts/{workout.PlannedWorkoutId}/sessions", new
        {
            Sets = 3,
            LoggedExercises = new[]
            {
                new { ExerciseId = firstExercise.ExerciseId, LoggedWeight = "20" },
                new { ExerciseId = deletedExercise.ExerciseId, LoggedWeight = "30" },
            },
        });
        originalResponse.EnsureSuccessStatusCode();
        using var originalBody = JsonDocument.Parse(await originalResponse.Content.ReadAsStringAsync());
        var originalSessionId = originalBody.RootElement.GetProperty("workoutSessionId").GetGuid();

        var deletion = await _client.DeleteAsync($"/api/exercises/{deletedExercise.ExerciseId}");
        Assert.Equal(HttpStatusCode.NoContent, deletion.StatusCode);

        await using var scope = _fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
        var originalTotal = await db.WorkoutTotalRecordProjections
            .SingleAsync(projection => projection.WorkoutSessionId == originalSessionId);
        Assert.Equal(600m, originalTotal.CurrentTotalWeight);
        Assert.Equal(1_500m, originalTotal.RecordTotalWeight);
        Assert.Equal("record", originalTotal.RecordStatus);
        Assert.Equal(600m, await db.WorkoutTotalRecordHeads
            .Where(head => head.PlannedWorkoutId == workout.PlannedWorkoutId)
            .Select(head => head.MaximumTotalWeight)
            .SingleAsync());

        var nextResponse = await _client.PostAsJsonAsync($"/api/workouts/{workout.PlannedWorkoutId}/sessions", new
        {
            Sets = 3,
            LoggedExercises = new[]
            {
                new { ExerciseId = firstExercise.ExerciseId, LoggedWeight = "25" },
            },
        });
        nextResponse.EnsureSuccessStatusCode();
        using var createdNext = JsonDocument.Parse(await nextResponse.Content.ReadAsStringAsync());
        var nextSessionId = createdNext.RootElement.GetProperty("workoutSessionId").GetGuid();
        using var nextBody = JsonDocument.Parse(await (await _client.GetAsync($"/api/sessions/{nextSessionId}"))
            .Content.ReadAsStringAsync());
        Assert.Equal("record", nextBody.RootElement.GetProperty("summary")
            .GetProperty("workoutTotalRecord").GetProperty("status").GetString());
    }

    [Fact]
    public async Task UpdateSession_RepairsMaximumForFutureRecordComparisons()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Edit repair workout", "Edit repair exercise");
        var maximum = await CreateSessionAsync(workoutId, exerciseId, "30", null, 3);
        await CreateSessionAsync(workoutId, exerciseId, "20", null, 3);

        var update = await _client.PutAsJsonAsync($"/api/sessions/{maximum.WorkoutSessionId}", new
        {
            Sets = 3,
            LoggedExercises = new[]
            {
                new
                {
                    LoggedExerciseId = maximum.LoggedExercises.Single().LoggedExerciseId,
                    LoggedWeight = "10",
                },
            },
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        using (var pendingBody = JsonDocument.Parse(await update.Content.ReadAsStringAsync()))
        {
            Assert.Equal("unavailable", Assert.Single(pendingBody.RootElement.GetProperty("exercises").EnumerateArray())
                .GetProperty("exerciseRecord").GetProperty("status").GetString());
        }
        await using var reclassificationScope = _fixture.Services.CreateAsyncScope();
        await WorkoutRecordFactManager.ProcessAllReclassificationBatchesAsync(
            reclassificationScope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>());

        var editedDetail = await _client.GetAsync($"/api/sessions/{maximum.WorkoutSessionId}");
        using var editedBody = JsonDocument.Parse(await editedDetail.Content.ReadAsStringAsync());
        var editedExercise = Assert.Single(editedBody.RootElement.GetProperty("exercises").EnumerateArray());
        Assert.Equal("record", editedExercise.GetProperty("exerciseRecord").GetProperty("status").GetString());
        Assert.Equal(10m, editedExercise.GetProperty("exerciseRecord").GetProperty("weight").GetDecimal());
        Assert.Equal(300m, editedBody.RootElement.GetProperty("summary").GetProperty("totalWeightMoved").GetDecimal());

        var next = await CreateSessionAsync(workoutId, exerciseId, "25", null, 3);
        var detail = await _client.GetAsync($"/api/sessions/{next.WorkoutSessionId}");
        using var body = JsonDocument.Parse(await detail.Content.ReadAsStringAsync());

        Assert.Equal("record", Assert.Single(body.RootElement.GetProperty("exercises").EnumerateArray())
            .GetProperty("exerciseRecord").GetProperty("status").GetString());
    }

    [Fact]
    public async Task UpdateSession_DoesNotReclassifyWhenExerciseContributionIsUnchanged()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Unchanged contribution workout", "Unchanged contribution exercise");
        var session = await CreateSessionAsync(workoutId, exerciseId, "20", null, 3);
        var loggedExerciseId = session.LoggedExercises.Single().LoggedExerciseId;

        await using var scope = _fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();

        var sessionFieldsUpdate = await _client.PutAsJsonAsync($"/api/sessions/{session.WorkoutSessionId}", new
        {
            Sets = 5,
            OverallEffort = 8,
            LoggedExercises = Array.Empty<object>(),
        });
        Assert.Equal(HttpStatusCode.OK, sessionFieldsUpdate.StatusCode);
        Assert.Empty(await db.ExerciseRecordReclassificationJobs.ToListAsync());

        var unchangedContributionUpdate = await _client.PutAsJsonAsync($"/api/sessions/{session.WorkoutSessionId}", new
        {
            LoggedExercises = new[] { new { LoggedExerciseId = loggedExerciseId, LoggedWeight = "20.0" } },
        });
        Assert.Equal(HttpStatusCode.OK, unchangedContributionUpdate.StatusCode);
        Assert.Empty(await db.ExerciseRecordReclassificationJobs.ToListAsync());

        var detailResponse = await _client.GetAsync($"/api/sessions/{session.WorkoutSessionId}");
        using var detail = JsonDocument.Parse(await detailResponse.Content.ReadAsStringAsync());
        Assert.Equal("record", Assert.Single(detail.RootElement.GetProperty("exercises").EnumerateArray())
            .GetProperty("exerciseRecord").GetProperty("status").GetString());
    }

    [Fact]
    public async Task UpdateSession_OnlyReclassifiesExercisesWithChangedContributions()
    {
        var firstExerciseResponse = await _client.PostAsJsonAsync("/api/exercises", new { Name = "Changed contribution exercise" });
        firstExerciseResponse.EnsureSuccessStatusCode();
        var changedExerciseId = (await firstExerciseResponse.Content.ReadFromJsonAsync<ExerciseDto>())!.ExerciseId;
        var secondExerciseResponse = await _client.PostAsJsonAsync("/api/exercises", new { Name = "Unchanged mixed exercise" });
        secondExerciseResponse.EnsureSuccessStatusCode();
        var unchangedExerciseId = (await secondExerciseResponse.Content.ReadFromJsonAsync<ExerciseDto>())!.ExerciseId;
        var workoutResponse = await _client.PostAsJsonAsync("/api/workouts", new
        {
            Name = "Mixed contribution workout",
            Exercises = new[] { new { ExerciseId = changedExerciseId }, new { ExerciseId = unchangedExerciseId } },
        });
        workoutResponse.EnsureSuccessStatusCode();
        var workoutId = (await workoutResponse.Content.ReadFromJsonAsync<WorkoutDto>())!.PlannedWorkoutId;

        var createResponse = await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", new
        {
            Sets = 3,
            LoggedExercises = new[]
            {
                new { ExerciseId = changedExerciseId, LoggedWeight = "20" },
                new { ExerciseId = unchangedExerciseId, LoggedWeight = "30" },
            },
        });
        createResponse.EnsureSuccessStatusCode();
        var session = (await createResponse.Content.ReadFromJsonAsync<SessionDetailDto>())!;

        var update = await _client.PutAsJsonAsync($"/api/sessions/{session.WorkoutSessionId}", new
        {
            LoggedExercises = new[]
            {
                new
                {
                    LoggedExerciseId = session.LoggedExercises.Single(item => item.ExerciseId == changedExerciseId).LoggedExerciseId,
                    LoggedWeight = "25",
                },
                new
                {
                    LoggedExerciseId = session.LoggedExercises.Single(item => item.ExerciseId == unchangedExerciseId).LoggedExerciseId,
                    LoggedWeight = "30.0",
                },
            },
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        await using var scope = _fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
        Assert.Equal(changedExerciseId, Assert.Single(await db.ExerciseRecordReclassificationJobs.ToListAsync()).ExerciseId);

        using var detail = JsonDocument.Parse(await update.Content.ReadAsStringAsync());
        var exercises = detail.RootElement.GetProperty("exercises").EnumerateArray()
            .ToDictionary(item => item.GetProperty("exerciseId").GetGuid());
        Assert.Equal("unavailable", exercises[changedExerciseId].GetProperty("exerciseRecord").GetProperty("status").GetString());
        Assert.Equal("record", exercises[unchangedExerciseId].GetProperty("exerciseRecord").GetProperty("status").GetString());
        Assert.True(exercises[unchangedExerciseId].GetProperty("isRecordWeight").GetBoolean());
    }

    [Theory]
    [InlineData("invalid", "10")]
    [InlineData("30", null)]
    public async Task UpdateSession_ReclassifiesWhenContributionBecomesValidOrNull(string oldWeight, string? newWeight)
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Contribution transition workout", "Contribution transition exercise");
        var first = await CreateSessionAsync(workoutId, exerciseId, oldWeight, null, 3);
        var later = await CreateSessionAsync(workoutId, exerciseId, "20", null, 3);

        var update = await _client.PutAsJsonAsync($"/api/sessions/{first.WorkoutSessionId}", new
        {
            LoggedExercises = new[] { new { first.LoggedExercises.Single().LoggedExerciseId, LoggedWeight = newWeight } },
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        await using var scope = _fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
        Assert.Equal(exerciseId, Assert.Single(await db.ExerciseRecordReclassificationJobs.ToListAsync()).ExerciseId);

        var pendingDetail = await _client.GetAsync($"/api/sessions/{later.WorkoutSessionId}");
        using (var pending = JsonDocument.Parse(await pendingDetail.Content.ReadAsStringAsync()))
        {
            Assert.Equal("unavailable", Assert.Single(pending.RootElement.GetProperty("exercises").EnumerateArray())
                .GetProperty("exerciseRecord").GetProperty("status").GetString());
        }

        await WorkoutRecordFactManager.ProcessAllReclassificationBatchesAsync(db);
        var detailResponse = await _client.GetAsync($"/api/sessions/{later.WorkoutSessionId}");
        using var detail = JsonDocument.Parse(await detailResponse.Content.ReadAsStringAsync());
        Assert.Equal("record", Assert.Single(detail.RootElement.GetProperty("exercises").EnumerateArray())
            .GetProperty("exerciseRecord").GetProperty("status").GetString());
    }

    [Fact]
    public async Task Backfill_RebuildsProjectionsChronologicallyAndIsIdempotent()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Backfill workout", "Backfill exercise");
        await CreateSessionAsync(workoutId, exerciseId, "20", null, 3);
        var improved = await CreateSessionAsync(workoutId, exerciseId, "30", null, 3);

        await using var scope = _fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
        await db.ExerciseRecordProjections.ExecuteDeleteAsync();
        await db.WorkoutTotalRecordProjections.ExecuteDeleteAsync();
        await db.ExerciseRecordHeads.ExecuteDeleteAsync();
        await db.WorkoutTotalRecordHeads.ExecuteDeleteAsync();
        var state = await db.RecordFactBackfillStates.SingleAsync(item => item.Id == 1);
        state.IsComplete = false;
        state.LastCompletedAt = null;
        state.LastSessionId = null;
        await db.SaveChangesAsync();

        await WorkoutRecordFactBackfiller.EnsureCompleteAsync(db);
        await WorkoutRecordFactBackfiller.EnsureCompleteAsync(db);
        await WorkoutRecordFactManager.ProcessAllReclassificationBatchesAsync(db);

        Assert.True(await db.RecordFactBackfillStates.Where(item => item.Id == 1).Select(item => item.IsComplete).SingleAsync());
        Assert.Equal(2, await db.ExerciseRecordProjections.CountAsync());
        Assert.Equal(30m, await db.ExerciseRecordHeads.Where(head => head.ExerciseId == exerciseId)
            .Select(head => head.MaximumWeight).SingleAsync());
        var detail = await _client.GetAsync($"/api/sessions/{improved.WorkoutSessionId}");
        using var body = JsonDocument.Parse(await detail.Content.ReadAsStringAsync());
        Assert.Equal("record", Assert.Single(body.RootElement.GetProperty("exercises").EnumerateArray())
            .GetProperty("exerciseRecord").GetProperty("status").GetString());
    }

    [Fact]
    public async Task Reconciliation_RepairsStaleHistoryAfterLegacyBackfillIsComplete()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Reconcile stale history", "Reconcile exercise");
        var first = await CreateSessionAsync(workoutId, exerciseId, "20", null, 3);
        var improved = await CreateSessionAsync(workoutId, exerciseId, "30", null, 3);

        await using var scope = _fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
        await db.ExerciseRecordReclassificationJobs.ExecuteDeleteAsync();
        await db.ExerciseRecordProjections
            .Where(projection => projection.ExerciseId == exerciseId)
            .ExecuteUpdateAsync(update => update.SetProperty(projection => projection.RecordStatus, "not-record"));
        var reconciliationState = await db.ExerciseRecordReconciliationStates.SingleAsync(state => state.Id == 1);
        reconciliationState.IsInitialScanComplete = false;
        reconciliationState.LastExerciseId = null;
        await db.SaveChangesAsync();

        Assert.True(await db.RecordFactBackfillStates.Where(state => state.Id == 1)
            .Select(state => state.IsComplete).SingleAsync());
        await WorkoutRecordFactBackfiller.EnsureExerciseRecordReconciliationQueuedAsync(db);
        await WorkoutRecordFactBackfiller.EnsureExerciseRecordReconciliationQueuedAsync(db);

        Assert.True(await db.ExerciseRecordReconciliationStates.Where(state => state.Id == 1)
            .Select(state => state.IsInitialScanComplete).SingleAsync());
        var job = await db.ExerciseRecordReclassificationJobs.SingleAsync();
        Assert.Equal(exerciseId, job.ExerciseId);
        Assert.Equal(1, job.Generation);

        var pendingDetail = await _client.GetAsync($"/api/sessions/{improved.WorkoutSessionId}");
        using (var pendingBody = JsonDocument.Parse(await pendingDetail.Content.ReadAsStringAsync()))
        {
            Assert.Equal("unavailable", Assert.Single(pendingBody.RootElement.GetProperty("exercises").EnumerateArray())
                .GetProperty("exerciseRecord").GetProperty("status").GetString());
        }

        await WorkoutRecordFactManager.ProcessAllReclassificationBatchesAsync(db);
        foreach (var session in new[] { first, improved })
        {
            var detail = await _client.GetAsync($"/api/sessions/{session.WorkoutSessionId}");
            using var body = JsonDocument.Parse(await detail.Content.ReadAsStringAsync());
            Assert.Equal("record", Assert.Single(body.RootElement.GetProperty("exercises").EnumerateArray())
                .GetProperty("exerciseRecord").GetProperty("status").GetString());
        }
        Assert.Empty(await db.ExerciseRecordReclassificationJobs.ToListAsync());
    }

    [Fact]
    public async Task Reconciliation_ProcessesHistoryInBoundedResumableBatches()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Bounded reconciliation", "Bounded exercise");
        await using var scope = _fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
        var sessions = Enumerable.Range(1, WorkoutRecordFactManager.ReclassificationBatchSize + 1)
            .Select(_ => new WorkoutSession
            {
                WorkoutSessionId = Guid.NewGuid(),
                PlannedWorkoutId = workoutId,
                WorkoutName = "Bounded reconciliation",
                Sets = 3,
            })
            .ToArray();
        for (var index = 0; index < sessions.Length; index++)
        {
            db.Entry(sessions[index]).Property<DateTime>("CompletedAt").CurrentValue =
                DateTime.UnixEpoch.AddMinutes(index + 1);
            db.ExerciseRecordProjections.Add(new ExerciseRecordProjection
            {
                WorkoutSessionId = sessions[index].WorkoutSessionId,
                ExerciseId = exerciseId,
                CurrentMaximumWeight = index + 1,
                RecordStatus = "unavailable",
            });
        }
        db.WorkoutSessions.AddRange(sessions);
        await db.SaveChangesAsync();
        await WorkoutRecordFactManager.EnqueueReclassificationAsync(db, [exerciseId]);
        await db.SaveChangesAsync();

        Assert.True(await WorkoutRecordFactManager.ProcessNextReclassificationBatchAsync(db));
        Assert.Equal(WorkoutRecordFactManager.ReclassificationBatchSize,
            await db.ExerciseRecordProjections.CountAsync(projection => projection.RecordStatus == "record"));
        var job = await db.ExerciseRecordReclassificationJobs.SingleAsync();
        Assert.Equal(sessions[^2].WorkoutSessionId, job.LastSessionId);
        Assert.Equal(1, job.Generation);

        await WorkoutRecordFactManager.EnqueueReclassificationAsync(db, [exerciseId]);
        await db.SaveChangesAsync();
        job = await db.ExerciseRecordReclassificationJobs.SingleAsync();
        Assert.Equal(2, job.Generation);
        Assert.Null(job.LastCompletedAt);
        Assert.Null(job.LastSessionId);
        Assert.Null(job.PriorMaximumWeight);
        Assert.Equal(0, job.PriorMalformedCount);

        Assert.True(await WorkoutRecordFactManager.ProcessNextReclassificationBatchAsync(db));
        Assert.True(await WorkoutRecordFactManager.ProcessNextReclassificationBatchAsync(db));
        Assert.Empty(await db.ExerciseRecordReclassificationJobs.ToListAsync());
        Assert.Equal(sessions.Length,
            await db.ExerciseRecordProjections.CountAsync(projection => projection.RecordStatus == "record"));
    }

    [Fact]
    public async Task UpdateSession_EnqueueQueryCountIsIndependentOfHistorySize()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Mutation scale workout", "Mutation scale exercise");
        var session = await CreateSessionAsync(workoutId, exerciseId, "2000", null, 3);
        var loggedExerciseId = session.LoggedExercises.Single().LoggedExerciseId;

        _fixture.ResetCommandCount();
        var baselineUpdate = await _client.PutAsJsonAsync($"/api/sessions/{session.WorkoutSessionId}", new
        {
            LoggedExercises = new[] { new { LoggedExerciseId = loggedExerciseId, LoggedWeight = "1800" } },
        });
        Assert.Equal(HttpStatusCode.OK, baselineUpdate.StatusCode);
        var baselineCommandCount = _fixture.ExecutedCommandCount;

        await using var scope = _fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
        var history = Enumerable.Range(1, 1_000).Select(index => new WorkoutSession
        {
            WorkoutSessionId = Guid.NewGuid(),
            PlannedWorkoutId = workoutId,
            WorkoutName = "Mutation scale workout",
            Sets = 3,
            LoggedExercises =
            [
                new LoggedExercise
                {
                    LoggedExerciseId = Guid.NewGuid(),
                    ExerciseId = exerciseId,
                    LoggedReps = 10,
                    LoggedWeight = index.ToString(CultureInfo.InvariantCulture),
                    Sequence = 0,
                },
            ],
        }).ToArray();
        for (var index = 0; index < history.Length; index++)
        {
            db.Entry(history[index]).Property<DateTime>("CompletedAt").CurrentValue =
                DateTime.UnixEpoch.AddMinutes(index + 1);
            var weight = index + 1;
            db.ExerciseRecordProjections.Add(new ExerciseRecordProjection
            {
                WorkoutSessionId = history[index].WorkoutSessionId,
                ExerciseId = exerciseId,
                CurrentMaximumWeight = weight,
                RecordWeight = weight,
                RecordStatus = "record",
            });
            db.WorkoutTotalRecordProjections.Add(new WorkoutTotalRecordProjection
            {
                WorkoutSessionId = history[index].WorkoutSessionId,
                PlannedWorkoutId = workoutId,
                CurrentTotalWeight = weight * 30m,
                RecordTotalWeight = weight * 30m,
                IsComplete = true,
                RecordStatus = "record",
            });
        }
        db.WorkoutSessions.AddRange(history);
        await db.ExerciseRecordHeads
            .Where(head => head.ExerciseId == exerciseId)
            .ExecuteUpdateAsync(update => update.SetProperty(head => head.MaximumWeight, 1_800m));
        await db.WorkoutTotalRecordHeads
            .Where(head => head.PlannedWorkoutId == workoutId)
            .ExecuteUpdateAsync(update => update.SetProperty(head => head.MaximumTotalWeight, 54_000m));
        await db.SaveChangesAsync();

        _fixture.ResetCommandCount();
        var scaledUpdate = await _client.PutAsJsonAsync($"/api/sessions/{session.WorkoutSessionId}", new
        {
            LoggedExercises = new[] { new { LoggedExerciseId = loggedExerciseId, LoggedWeight = "1700" } },
        });
        Assert.Equal(HttpStatusCode.OK, scaledUpdate.StatusCode);
        Assert.True(
            _fixture.ExecutedCommandCount <= baselineCommandCount,
            $"A 1,000-session history added database commands: baseline {baselineCommandCount}, scaled {_fixture.ExecutedCommandCount}.");
    }

    [Fact]
    public async Task Backfill_RetriesWholeBatchWithNpgsqlExecutionStrategy()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Retry backfill workout", "Retry backfill exercise");
        await CreateSessionAsync(workoutId, exerciseId, "20", null, 3);

        var interceptor = new FailFirstCommitInterceptor();
        var connection = Environment.GetEnvironmentVariable("TEST_DB_CONNECTION")
            ?? "Host=localhost;Port=5432;Database=workout_tracker_test;Username=postgres;Password=postgres";
        var options = new DbContextOptionsBuilder<WorkoutTrackerDbContext>()
            .UseNpgsql(connection, npgsql => npgsql.EnableRetryOnFailure(1, TimeSpan.FromMilliseconds(10), null))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(interceptor)
            .Options;
        await using var db = new WorkoutTrackerDbContext(options);
        await db.ExerciseRecordProjections.ExecuteDeleteAsync();
        await db.WorkoutTotalRecordProjections.ExecuteDeleteAsync();
        await db.ExerciseRecordHeads.ExecuteDeleteAsync();
        await db.WorkoutTotalRecordHeads.ExecuteDeleteAsync();
        var state = await db.RecordFactBackfillStates.SingleAsync(item => item.Id == 1);
        state.IsComplete = false;
        state.LastCompletedAt = null;
        state.LastSessionId = null;
        await db.SaveChangesAsync();

        await WorkoutRecordFactBackfiller.EnsureCompleteAsync(db);

        Assert.Equal(5, interceptor.CommitAttempts);
        Assert.Single(await db.ExerciseRecordProjections.ToListAsync());
        Assert.Equal(20m, await db.ExerciseRecordHeads.Where(head => head.ExerciseId == exerciseId)
            .Select(head => head.MaximumWeight).SingleAsync());
    }

    [Fact]
    public async Task CreateSession_ConcurrentRecordUpdatesUseSerializedHeadState()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Concurrent records", "Concurrent record exercise");
        var responses = await Task.WhenAll(
            _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", new
            {
                Sets = 3,
                LoggedExercises = new[] { new { ExerciseId = exerciseId, LoggedWeight = "20" } },
            }),
            _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", new
            {
                Sets = 3,
                LoggedExercises = new[] { new { ExerciseId = exerciseId, LoggedWeight = "30" } },
            }));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));
        var detailResults = new List<(DateTime CompletedAt, Guid SessionId, decimal Weight, string Status)>();
        foreach (var response in responses)
        {
            var created = (await response.Content.ReadFromJsonAsync<SessionDetailDto>())!;
            var detail = await _client.GetAsync($"/api/sessions/{created.WorkoutSessionId}");
            using var body = JsonDocument.Parse(await detail.Content.ReadAsStringAsync());
            var exercise = Assert.Single(body.RootElement.GetProperty("exercises").EnumerateArray());
            detailResults.Add((
                body.RootElement.GetProperty("completedAt").GetDateTime(),
                created.WorkoutSessionId,
                decimal.Parse(created.LoggedExercises.Single().LoggedWeight!, CultureInfo.InvariantCulture),
                exercise.GetProperty("exerciseRecord").GetProperty("status").GetString()!));
        }

        var ordered = detailResults
            .OrderBy(result => result.CompletedAt)
            .ThenBy(result => result.SessionId)
            .ToArray();
        Assert.Equal("record", ordered[0].Status);
        Assert.Equal(ordered[1].Weight > ordered[0].Weight ? "record" : "not-record", ordered[1].Status);
    }

    [Fact]
    public async Task GetWorkoutStatistics_FiltersHalfOpenRangeAndDeduplicatesExerciseAppearances()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Stats workout", "Stats exercise");
        var first = await CreateSessionWithOverallEffortAsync(workoutId, exerciseId, null, null, 7);
        var second = await CreateSessionWithOverallEffortAsync(workoutId, exerciseId, null, null, 5);
        var noEffort = await CreateSessionWithOverallEffortAsync(workoutId, exerciseId, null, null, null);
        var atEnd = await CreateSessionWithOverallEffortAsync(workoutId, exerciseId, null, null, 9);
        var earlier = await CreateSessionWithOverallEffortAsync(workoutId, exerciseId, null, null, null);
        var startUtc = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        var endUtc = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc);

        await SetCompletedAtAsync(first.WorkoutSessionId, startUtc);
        await SetCompletedAtAsync(second.WorkoutSessionId, startUtc.AddDays(10));
        await SetCompletedAtAsync(noEffort.WorkoutSessionId, startUtc.AddDays(5));
        await SetCompletedAtAsync(atEnd.WorkoutSessionId, endUtc);
        await SetCompletedAtAsync(earlier.WorkoutSessionId, startUtc.AddMonths(-2));

        await using (var scope = _fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
            db.LoggedExercises.Add(new LoggedExercise
            {
                LoggedExerciseId = Guid.NewGuid(),
                WorkoutSessionId = first.WorkoutSessionId,
                ExerciseId = exerciseId,
            });
            await db.SaveChangesAsync();
        }

        var response = await _client.GetAsync(
            $"/api/statistics/workouts?startUtc={Uri.EscapeDataString(startUtc.ToString("O"))}&endUtc={Uri.EscapeDataString(endUtc.ToString("O"))}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        Assert.Equal(3, root.GetProperty("workoutCount").GetInt32());
        var history = root.GetProperty("history");
        Assert.Equal(4, history.GetProperty("workoutCount").GetInt32());
        Assert.Equal(startUtc.AddMonths(-2), history.GetProperty("firstCompletedAt").GetDateTime());
        var exercise = Assert.Single(root.GetProperty("exerciseActivity").EnumerateArray());
        Assert.Equal(exerciseId, exercise.GetProperty("exerciseId").GetGuid());
        Assert.Equal("Stats exercise", exercise.GetProperty("name").GetString());
        Assert.Equal(3, exercise.GetProperty("workoutCount").GetInt32());
        var observations = root.GetProperty("effort").GetProperty("observations").EnumerateArray().ToArray();
        Assert.Equal(2, root.GetProperty("effort").GetProperty("contributingCount").GetInt32());
        Assert.Equal(7, observations[0].GetProperty("value").GetInt32());
        Assert.Equal(5, observations[1].GetProperty("value").GetInt32());
        Assert.Equal(first.WorkoutSessionId, observations[0].GetProperty("sessionId").GetGuid());
        Assert.Equal(second.WorkoutSessionId, observations[1].GetProperty("sessionId").GetGuid());
    }

    [Fact]
    public async Task GetWorkoutStatistics_ReturnsEmptySummaryForValidPeriodWithoutWorkouts()
    {
        var response = await _client.GetAsync(
            "/api/statistics/workouts?startUtc=2026-03-01T00%3A00%3A00Z&endUtc=2026-04-01T00%3A00%3A00Z");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        Assert.Equal(0, root.GetProperty("workoutCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("history").ValueKind);
        Assert.Empty(root.GetProperty("exerciseActivity").EnumerateArray());
        Assert.Equal(0, root.GetProperty("effort").GetProperty("contributingCount").GetInt32());
        Assert.Empty(root.GetProperty("effort").GetProperty("observations").EnumerateArray());
    }

    [Fact]
    public async Task GetWorkoutStatistics_RejectsMissingMalformedNonUtcReversedAndOverlongRanges()
    {
        var invalidQueries = new[]
        {
            "?endUtc=2026-04-01T00%3A00%3A00Z",
            "?startUtc=2026-03-01T00%3A00%3A00Z",
            "?startUtc=not-a-date&endUtc=2026-04-01T00%3A00%3A00Z",
            "?startUtc=2026-03-01T00%3A00%3A00%2B00%3A00&endUtc=2026-04-01T00%3A00%3A00Z",
            "?startUtc=2026-04-01T00%3A00%3A00Z&endUtc=2026-03-01T00%3A00%3A00Z",
            "?startUtc=2025-01-01T00%3A00%3A00Z&endUtc=2026-02-06T00%3A00%3A00Z",
        };

        foreach (var query in invalidQueries)
        {
            var response = await _client.GetAsync($"/api/statistics/workouts{query}");
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    // --- POST /api/workouts/{id}/sessions ---

    [Fact]
    public async Task CreateSession_RepeatedOperationCreatesOnlyOneSession()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Retry workout", "Retry exercise");
        var operationId = Guid.NewGuid();
        var payload = new
        {
            CompletionOperationId = operationId,
            Sets = 3,
            LoggedExercises = new[] { new { ExerciseId = exerciseId, LoggedWeight = "20", Effort = 5, Sequence = 0 } },
        };
        var first = await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", payload);
        var replay = await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", payload);
        var created = await first.Content.ReadFromJsonAsync<SessionDetailDto>();
        var repeated = await replay.Content.ReadFromJsonAsync<SessionDetailDto>();
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(created!.WorkoutSessionId, repeated!.WorkoutSessionId);
        Assert.Single((await _client.GetFromJsonAsync<List<SessionDto>>("/api/sessions"))!);
    }

    [Fact]
    public async Task CreateSession_ConcurrentRetriesAndDeletedSessionDoNotDuplicate()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Concurrent workout", "Concurrent exercise");
        var payload = new { CompletionOperationId = Guid.NewGuid(), Sets = 3, LoggedExercises = new[] { new { ExerciseId = exerciseId } } };
        var responses = await Task.WhenAll(
            _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", payload),
            _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", payload));
        Assert.Contains(responses, response => response.StatusCode == HttpStatusCode.Created);
        Assert.Contains(responses, response => response.StatusCode == HttpStatusCode.OK);
        var session = await responses[0].Content.ReadFromJsonAsync<SessionDetailDto>();
        Assert.NotNull(session);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/sessions/{session.WorkoutSessionId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", payload)).StatusCode);
    }

    [Fact]
    public async Task CreateSession_OperationConflictsAndReplaysAfterWorkoutDeletion()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Original workout", "Original exercise");
        var (otherId, _) = await CreateWorkoutWithExerciseAsync("Other workout", "Other exercise");
        var operationId = Guid.NewGuid();
        var payload = new { CompletionOperationId = operationId, Sets = 3, LoggedExercises = new[] { new { ExerciseId = exerciseId } } };
        var created = await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", payload);
        var session = await created.Content.ReadFromJsonAsync<SessionDetailDto>();
        var changed = new { CompletionOperationId = operationId, Sets = 5, LoggedExercises = new[] { new { ExerciseId = exerciseId } } };

        var sameWorkoutConflict = await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", changed);
        Assert.Equal(HttpStatusCode.Conflict, sameWorkoutConflict.StatusCode);
        using var sameWorkoutBody = JsonDocument.Parse(await sameWorkoutConflict.Content.ReadAsStringAsync());
        Assert.Equal(session!.WorkoutSessionId, sameWorkoutBody.RootElement.GetProperty("workoutSessionId").GetGuid());
        var otherWorkoutConflict = await _client.PostAsJsonAsync($"/api/workouts/{otherId}/sessions", payload);
        Assert.Equal(HttpStatusCode.Conflict, otherWorkoutConflict.StatusCode);
        using var otherWorkoutBody = JsonDocument.Parse(await otherWorkoutConflict.Content.ReadAsStringAsync());
        Assert.False(otherWorkoutBody.RootElement.TryGetProperty("workoutSessionId", out _));

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/workouts/{workoutId}")).StatusCode);
        var replay = await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", payload);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        using var replayBody = JsonDocument.Parse(await replay.Content.ReadAsStringAsync());
        Assert.Equal(session.WorkoutSessionId, replayBody.RootElement.GetProperty("workoutSessionId").GetGuid());
        Assert.Single(replayBody.RootElement.EnumerateObject());
    }

    [Fact]
    public async Task CreateSession_ConcurrentDifferentPayloadsYieldOneConflict()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Concurrent conflict", "Concurrent conflict exercise");
        var operationId = Guid.NewGuid();
        var responses = await Task.WhenAll(
            _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", new { CompletionOperationId = operationId, Sets = 3, LoggedExercises = new[] { new { ExerciseId = exerciseId } } }),
            _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", new { CompletionOperationId = operationId, Sets = 5, LoggedExercises = new[] { new { ExerciseId = exerciseId } } }));
        Assert.Contains(responses, response => response.StatusCode == HttpStatusCode.Created);
        Assert.Contains(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.Single((await _client.GetFromJsonAsync<List<SessionDto>>("/api/sessions"))!);
    }

    [Fact]
    public async Task CreateSession_RejectedOperationIsFencedBeforeCorrection()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Rejected workout", "Rejected exercise");
        var operationId = Guid.NewGuid();
        var invalid = new { CompletionOperationId = operationId, Sets = 4, LoggedExercises = new[] { new { ExerciseId = exerciseId } } };
        var corrected = new { CompletionOperationId = operationId, Sets = 3, LoggedExercises = new[] { new { ExerciseId = exerciseId } } };

        var rejected = await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", invalid);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        using var rejectedBody = JsonDocument.Parse(await rejected.Content.ReadAsStringAsync());
        Assert.True(rejectedBody.RootElement.GetProperty("safeToEdit").GetBoolean());
        var repeated = await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", invalid);
        Assert.Equal(HttpStatusCode.BadRequest, repeated.StatusCode);
        using var repeatedBody = JsonDocument.Parse(await repeated.Content.ReadAsStringAsync());
        Assert.True(repeatedBody.RootElement.GetProperty("safeToEdit").GetBoolean());
        var created = await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", corrected);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", invalid)).StatusCode);
        Assert.Single((await _client.GetFromJsonAsync<List<SessionDto>>("/api/sessions"))!);
    }

    [Fact]
    public async Task CreateSession_RejectedPayloadStaysFencedAfterTemplateChanges()
    {
        var (workoutId, originalId) = await CreateWorkoutWithExerciseAsync("Changing workout", "Original movement");
        var exerciseResponse = await _client.PostAsJsonAsync("/api/exercises", new { Name = "Later movement" });
        var laterId = (await exerciseResponse.Content.ReadFromJsonAsync<ExerciseDto>())!.ExerciseId;
        var operationId = Guid.NewGuid();
        var delayed = new { CompletionOperationId = operationId, Sets = 3, LoggedExercises = new[] { new { ExerciseId = laterId } } };
        var rejected = await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", delayed);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);

        var update = await _client.PutAsJsonAsync($"/api/workouts/{workoutId}", new
        {
            Name = "Changing workout",
            Exercises = new[] { new { ExerciseId = originalId }, new { ExerciseId = laterId } },
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var replay = await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", delayed);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        using var replayBody = JsonDocument.Parse(await replay.Content.ReadAsStringAsync());
        Assert.True(replayBody.RootElement.GetProperty("safeToEdit").GetBoolean());
        Assert.Empty((await _client.GetFromJsonAsync<List<SessionDto>>("/api/sessions"))!);

        var corrected = new { CompletionOperationId = operationId, Sets = 5, LoggedExercises = new[] { new { ExerciseId = laterId } } };
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", corrected)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", delayed)).StatusCode);
    }

    [Fact]
    public async Task CreateSession_IdempotentCompletionNeedsNoAdditionalConfiguration()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Unconfigured workout", "Unconfigured exercise");
        var payload = new
        {
            CompletionOperationId = Guid.NewGuid(), Sets = 3, LoggedExercises = new[] { new { ExerciseId = exerciseId } },
        };
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", payload)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", payload)).StatusCode);
        Assert.Single((await _client.GetFromJsonAsync<List<SessionDto>>("/api/sessions"))!);
    }

    [Fact]
    public async Task CreateSession_StoresVersionedSha256Fingerprint()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Protected workout", "Protected exercise");
        var operationId = Guid.NewGuid();
        var response = await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", new
        {
            CompletionOperationId = operationId, Sets = 3,
            LoggedExercises = new[] { new { ExerciseId = exerciseId, LoggedWeight = "25" } },
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await using var scope = _fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
        var receipt = await db.WorkoutCompletionReceipts.SingleAsync(r => r.OperationId == operationId);
        Assert.Matches("^s1:[0-9A-F]{64}$", receipt.RequestFingerprint);
    }

    [Fact]
    public async Task CreateSession_LegacyRejectionCannotBeBypassed()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Legacy fence workout", "Legacy fence exercise");
        var operationId = Guid.NewGuid();
        await using (var scope = _fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE workout_tracker.workout_completion_rejections DROP CONSTRAINT ck_completion_rejection_fingerprint_version");
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO workout_tracker.workout_completion_rejections (operation_id, request_fingerprint, error, status_code) VALUES ({operationId}, {"v1:legacy"}, {"error"}, {400})");
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE workout_tracker.workout_completion_rejections ADD CONSTRAINT ck_completion_rejection_fingerprint_version CHECK (request_fingerprint LIKE 's1:%') NOT VALID");
            await transaction.CommitAsync();
        }
        var corrected = new { CompletionOperationId = operationId, Sets = 3, LoggedExercises = new[] { new { ExerciseId = exerciseId } } };
        var response = await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", corrected);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(body.RootElement.TryGetProperty("safeToEdit", out _));
        Assert.Empty((await _client.GetFromJsonAsync<List<SessionDto>>("/api/sessions"))!);
    }

    [Fact]
    public async Task CreateSession_DatabaseRejectsOlderFingerprintWrites()
    {
        await using var scope = _fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
        var exception = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO workout_tracker.workout_completion_rejections (operation_id, request_fingerprint, error, status_code) VALUES ({Guid.NewGuid()}, {"v1:legacy"}, {"error"}, {400})"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
    }

    [Fact]
    public async Task CreateSession_FingerprintMigrationCannotBeRolledBackPastRejection()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Rollback fence workout", "Rollback fence exercise");
        var payload = new { CompletionOperationId = Guid.NewGuid(), Sets = 4, LoggedExercises = new[] { new { ExerciseId = exerciseId } } };
        var endpoint = $"/api/workouts/{workoutId}/sessions";
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync(endpoint, payload)).StatusCode);
        await using var scope = _fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
        try
        {
            await Assert.ThrowsAsync<NotSupportedException>(() =>
                db.GetService<IMigrator>().MigrateAsync("20261127095856_ProtectCompletionFingerprintsAndFenceRejections"));
        }
        finally
        {
            await db.Database.MigrateAsync();
            await WorkoutRecordFactBackfiller.EnsureCompleteAsync(db);
        }
        var replay = await _client.PostAsJsonAsync(endpoint, payload);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        using var body = JsonDocument.Parse(await replay.Content.ReadAsStringAsync());
        Assert.True(body.RootElement.GetProperty("safeToEdit").GetBoolean());
        var exception = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO workout_tracker.workout_completion_rejections (operation_id, request_fingerprint, error, status_code) VALUES ({Guid.NewGuid()}, {"v1:legacy"}, {"error"}, {400})"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
    }

    [Fact]
    public async Task CreateSession_RejectsOversizedAndInvalidCompletionInputs()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Bounded workout", "Bounded exercise");
        var endpoint = $"/api/workouts/{workoutId}/sessions";
        var tooMany = new { CompletionOperationId = Guid.NewGuid(), Sets = 3, LoggedExercises = Enumerable.Range(0, 1001).Select(_ => new { ExerciseId = exerciseId }).ToArray() };
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync(endpoint, tooMany)).StatusCode);
        var excessiveNotes = new { CompletionOperationId = Guid.NewGuid(), Sets = 3, LoggedExercises = new[] { new { ExerciseId = exerciseId, Notes = new string('x', 1001) } } };
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync(endpoint, excessiveNotes)).StatusCode);
        var nullEntry = new { CompletionOperationId = Guid.NewGuid(), Sets = 3, LoggedExercises = new object?[] { null } };
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync(endpoint, nullEntry)).StatusCode);
        var legacyTooMany = new { Sets = 3, LoggedExercises = Enumerable.Range(0, 1001).Select(_ => new { ExerciseId = exerciseId }).ToArray() };
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync(endpoint, legacyTooMany)).StatusCode);
        var legacyNotes = new { Sets = 3, LoggedExercises = new[] { new { ExerciseId = exerciseId, Notes = new string('x', 1001) } } };
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync(endpoint, legacyNotes)).StatusCode);
        using var oversized = new StringContent(new string('x', 1_048_577), Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await _client.PostAsync(endpoint, oversized)).StatusCode);
        Assert.Empty((await _client.GetFromJsonAsync<List<SessionDto>>("/api/sessions"))!);
    }

    [Fact]
    public async Task CreateSession_LimitsRejectedAttemptsWithoutBlockingValidCorrection()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Bounded rejections", "Bounded rejection exercise");
        var endpoint = $"/api/workouts/{workoutId}/sessions";
        var operationId = Guid.NewGuid();
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var invalid = new { CompletionOperationId = operationId, Sets = 4, OverallEffort = attempt, LoggedExercises = new[] { new { ExerciseId = exerciseId } } };
            Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync(endpoint, invalid)).StatusCode);
        }
        var excess = new { CompletionOperationId = operationId, Sets = 4, OverallEffort = 100, LoggedExercises = new[] { new { ExerciseId = exerciseId } } };
        var response = await _client.PostAsJsonAsync(endpoint, excess);
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(body.RootElement.TryGetProperty("safeToEdit", out _));
        var corrected = new { CompletionOperationId = operationId, Sets = 3, LoggedExercises = new[] { new { ExerciseId = exerciseId } } };
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync(endpoint, corrected)).StatusCode);
    }

    [Fact]
    public async Task CreateSession_ConcurrentRejectionsRespectGlobalFenceLimit()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Global limit workout", "Global limit exercise");
        var endpoint = $"/api/workouts/{workoutId}/sessions";
        var initial = new { CompletionOperationId = Guid.NewGuid(), Sets = 4, LoggedExercises = new[] { new { ExerciseId = exerciseId } } };
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync(endpoint, initial)).StatusCode);
        await using (var scope = _fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO workout_tracker.workout_completion_rejections (operation_id, request_fingerprint, error, status_code)
                SELECT md5('global-limit-test-' || n::text)::uuid, 's1:test', 'error', 400
                FROM generate_series(1, 9998) AS n
                """);
            await transaction.CommitAsync();
        }
        var first = new { CompletionOperationId = Guid.NewGuid(), Sets = 4, LoggedExercises = new[] { new { ExerciseId = exerciseId } } };
        var second = new { CompletionOperationId = Guid.NewGuid(), Sets = 4, LoggedExercises = new[] { new { ExerciseId = exerciseId } } };
        var responses = await Task.WhenAll(_client.PostAsJsonAsync(endpoint, first), _client.PostAsJsonAsync(endpoint, second));
        Assert.Contains(responses, response => response.StatusCode == HttpStatusCode.BadRequest);
        var limited = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.TooManyRequests);
        using var body = JsonDocument.Parse(await limited.Content.ReadAsStringAsync());
        Assert.False(body.RootElement.TryGetProperty("safeToEdit", out _));
        await using var finalScope = _fixture.Services.CreateAsyncScope();
        var finalDb = finalScope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
        Assert.Equal(10_000, await finalDb.WorkoutCompletionRejections.CountAsync());
    }

    [Fact]
    public async Task CreateSession_TransientCommitFailureRetriesWithCleanTracking()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Retry transaction workout", "Retry transaction exercise");
        var interceptor = new FailFirstCommitInterceptor();
        using var retryHost = _fixture.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            var registrations = services.Where(d =>
                d.ServiceType == typeof(WorkoutTrackerDbContext) ||
                d.ServiceType == typeof(DbContextOptions<WorkoutTrackerDbContext>) ||
                d.ServiceType == typeof(DbContextOptions) ||
                (d.ServiceType.IsGenericType &&
                 d.ServiceType.GetGenericTypeDefinition() == typeof(IDbContextOptionsConfiguration<>) &&
                 d.ServiceType.GenericTypeArguments[0] == typeof(WorkoutTrackerDbContext))).ToList();
            foreach (var registration in registrations) services.Remove(registration);
            var connection = Environment.GetEnvironmentVariable("TEST_DB_CONNECTION")
                ?? "Host=localhost;Port=5432;Database=workout_tracker_test;Username=postgres;Password=postgres";
            services.AddDbContext<WorkoutTrackerDbContext>(options => options
                .UseNpgsql(connection, npgsql => npgsql.EnableRetryOnFailure(1, TimeSpan.FromMilliseconds(10), null))
                .UseSnakeCaseNamingConvention()
                .AddInterceptors(interceptor));
        }));
        using var retryClient = retryHost.CreateClient();
        var payload = new { CompletionOperationId = Guid.NewGuid(), Sets = 3, LoggedExercises = new[] { new { ExerciseId = exerciseId } } };
        var response = await retryClient.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", payload);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(2, interceptor.CommitAttempts);
        Assert.Single((await _client.GetFromJsonAsync<List<SessionDto>>("/api/sessions"))!);
        Assert.Equal(HttpStatusCode.OK, (await retryClient.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", payload)).StatusCode);
    }

    private sealed class FailFirstCommitInterceptor : DbTransactionInterceptor
    {
        private int _attempts;
        public int CommitAttempts => _attempts;

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _attempts) == 1) throw new TimeoutException("Simulated transient commit failure.");
            return ValueTask.FromResult(result);
        }
    }

    private sealed class RevisionLockArrivalInterceptor(int expectedArrivals) : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _arrivals =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrivalCount;

        public Task WaitForArrivalsAsync() => _arrivals.Task.WaitAsync(TimeSpan.FromSeconds(15));

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            RegisterArrival(command);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<object> result,
            CancellationToken cancellationToken = default)
        {
            RegisterArrival(command);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            RegisterArrival(command);
            return ValueTask.FromResult(result);
        }

        private void RegisterArrival(DbCommand command)
        {
            if (command.CommandText.Contains("weekly_summary_revisions", StringComparison.Ordinal) &&
                command.CommandText.Contains("FOR UPDATE", StringComparison.Ordinal) &&
                Interlocked.Increment(ref _arrivalCount) >= expectedArrivals)
            {
                _arrivals.TrySetResult();
            }
        }
    }

    [Fact]
    public async Task CreateSession_ReplayAfterHistoryEditReturnsOnlyOriginalId()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Edit replay", "Edit replay exercise");
        var payload = new { CompletionOperationId = Guid.NewGuid(), Sets = 3, LoggedExercises = new[] { new { ExerciseId = exerciseId, LoggedWeight = "20" } } };
        var created = await (await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", payload)).Content.ReadFromJsonAsync<SessionDetailDto>();
        var logged = Assert.Single(created!.LoggedExercises);
        var update = await _client.PutAsJsonAsync($"/api/sessions/{created.WorkoutSessionId}", new
        {
            OverallEffort = 5,
            LoggedExercises = new[] { new { logged.LoggedExerciseId, LoggedWeight = "30", Effort = (int?)6 } },
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var replay = await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", payload);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        using var body = JsonDocument.Parse(await replay.Content.ReadAsStringAsync());
        Assert.Single(body.RootElement.EnumerateObject());
        Assert.Equal(created.WorkoutSessionId, body.RootElement.GetProperty("workoutSessionId").GetGuid());
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    public async Task CreateSession_PersistsAllowedSetsAndReturnsItFromCreateAndList(int sets)
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync($"Sets {sets}", $"Exercise {sets}");

        var response = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new { Sets = sets, LoggedExercises = new[] { new { ExerciseId = exerciseId } } });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<SessionDetailDto>();
        Assert.Equal(sets, created?.Sets);

        var listed = await _client.GetFromJsonAsync<List<SessionDto>>("/api/sessions");
        Assert.Equal(sets, Assert.Single(listed!).Sets);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(6)]
    public async Task CreateSession_RejectsMissingNullOrInvalidSets(int? sets)
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync($"Invalid Sets {sets}", Guid.NewGuid().ToString());
        object payload = sets is null
            ? new { LoggedExercises = new[] { new { ExerciseId = exerciseId } } }
            : new { Sets = sets, LoggedExercises = new[] { new { ExerciseId = exerciseId } } };

        var response = await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", payload);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Sets must be 3 or 5.", (await response.Content.ReadFromJsonAsync<ErrorDto>())?.Error);
    }

    [Fact]
    public async Task CreateSession_RejectsExplicitNullSets()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Null Sets", "Null Sets Exercise");

        var response = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new { Sets = (int?)null, LoggedExercises = new[] { new { ExerciseId = exerciseId } } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Sets must be 3 or 5.", (await response.Content.ReadFromJsonAsync<ErrorDto>())?.Error);
    }

    [Fact]
    public async Task DatabaseConstraint_RejectsInvalidSets()
    {
        var (workoutId, _) = await CreateWorkoutWithExerciseAsync("Constraint Sets", "Constraint Exercise");
        await using var scope = _fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
        db.WorkoutSessions.Add(new WorkoutSession
        {
            WorkoutSessionId = Guid.NewGuid(),
            PlannedWorkoutId = workoutId,
            WorkoutName = "Constraint Sets",
            Sets = 4,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task CreateSession_Returns201_WhenWorkoutExists()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Legs", "Squat");

        var response = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new
            {
                Sets = 3,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseId, LoggedWeight = "100", Notes = "Felt strong", Effort = 7 }
                }
            });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var session = await response.Content.ReadFromJsonAsync<SessionDetailDto>();
        Assert.NotNull(session);
        Assert.Equal(workoutId, session.PlannedWorkoutId);
        Assert.Single(session.LoggedExercises);
    }

    [Fact]
    public async Task CreateSession_DoesNotRequireReps()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Legs", "Deadlift");

        var response = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new
            {
                Sets = 3,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseId, LoggedWeight = "80", Notes = (string?)null, Effort = (int?)null }
                }
            });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task CreateSession_StoresEffort_WhenProvided()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Effort Day", "Bench Press");

        var postResponse = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new
            {
                Sets = 3,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseId, LoggedWeight = "60", Notes = (string?)null, Effort = 8 }
                }
            });

        Assert.Equal(HttpStatusCode.Created, postResponse.StatusCode);

        var response = await _client.GetAsync("/api/sessions");
        var sessions = await response.Content.ReadFromJsonAsync<List<SessionWithDetailDto>>();
        Assert.NotNull(sessions);
        Assert.Single(sessions);
        Assert.Equal(8, sessions[0].LoggedExercises[0].Effort);
    }

    [Fact]
    public async Task CreateSession_StoresNullEffort_WhenNotProvided()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Light Day", "Curl");

        var postResponse = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new
            {
                Sets = 3,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseId, LoggedWeight = (string?)null, Notes = (string?)null, Effort = (int?)null }
                }
            });

        Assert.Equal(HttpStatusCode.Created, postResponse.StatusCode);
        var session = await postResponse.Content.ReadFromJsonAsync<SessionDetailDto>();
        Assert.NotNull(session);
        Assert.Single(session.LoggedExercises);
        Assert.Null(session.LoggedExercises[0].Effort);
    }

    [Fact]
    public async Task CreateSession_StoresNullEffort_WhenEffortOmittedFromPayload()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Light Day Omit", "Plank");

        var postResponse = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new
            {
                Sets = 3,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseId, LoggedWeight = (string?)null }
                }
            });

        Assert.Equal(HttpStatusCode.Created, postResponse.StatusCode);
        var session = await postResponse.Content.ReadFromJsonAsync<SessionDetailDto>();
        Assert.NotNull(session);
        Assert.Single(session.LoggedExercises);
        Assert.Null(session.LoggedExercises[0].Effort);
    }

    [Fact]
    public async Task CreateSession_Returns400_WhenEffortOutOfRange()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Bad Effort", "Row");

        var responseTooHigh = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new
            {
                Sets = 3,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseId, LoggedWeight = (string?)null, Notes = (string?)null, Effort = 11 }
                }
            });

        Assert.Equal(HttpStatusCode.BadRequest, responseTooHigh.StatusCode);
        var errorHigh = await responseTooHigh.Content.ReadFromJsonAsync<ErrorDto>();
        Assert.Equal("Effort must be between 1 and 10.", errorHigh?.Error);

        var responseTooLow = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new
            {
                Sets = 3,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseId, LoggedWeight = (string?)null, Notes = (string?)null, Effort = 0 }
                }
            });

        Assert.Equal(HttpStatusCode.BadRequest, responseTooLow.StatusCode);
        var errorLow = await responseTooLow.Content.ReadFromJsonAsync<ErrorDto>();
        Assert.Equal("Effort must be between 1 and 10.", errorLow?.Error);
    }

    [Fact]
    public async Task CreateSession_Returns400_WhenWeightTooLong()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Long Weight", "Shrug");

        var response = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new
            {
                Sets = 3,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseId, LoggedWeight = new string('x', 101), Notes = (string?)null, Effort = (int?)null }
                }
            });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorDto>();
        Assert.Equal("Logged weight must not exceed 100 characters.", error?.Error);
    }

    [Theory]
    [InlineData("1.000000004")]
    [InlineData("100000000000000000000")]
    [InlineData("79228162514264337593543950335")]
    [InlineData("1e1000")]
    public async Task CreateSession_Returns400_WhenWeightIsOutsideSupportedRangeOrPrecision(string weight)
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Unsupported Weight", "Shrug");

        var response = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new
            {
                Sets = 3,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseId, LoggedWeight = weight, Notes = (string?)null, Effort = (int?)null }
                },
            });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorDto>();
        Assert.Equal("Logged weight is outside the supported numeric range or precision.", error?.Error);
    }

    [Fact]
    public async Task GetSessions_DoesNotReturnLoggedReps()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("No Reps", "Plank");
        await CreateSessionAsync(workoutId, exerciseId);

        var response = await _client.GetAsync("/api/sessions");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("loggedReps", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetSessions_ReturnsEffortAndWeightWithoutReps()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Full Session", "Pull-up");
        await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new
            {
                Sets = 3,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseId, LoggedWeight = "75", Notes = (string?)null, Effort = 6 }
                }
            });

        var response = await _client.GetAsync("/api/sessions");
        var sessions = await response.Content.ReadFromJsonAsync<List<SessionWithDetailDto>>();
        Assert.NotNull(sessions);
        Assert.Single(sessions);
        var ex = sessions[0].LoggedExercises[0];
        Assert.Equal("75", ex.LoggedWeight);
        Assert.Equal(6, ex.Effort);
    }

    [Fact]
    public async Task CreateSession_Returns201_WithEmptyLoggedExercises()
    {
        var (workoutId, _) = await CreateWorkoutWithExerciseAsync("Quick Session", "Jumping Jack");

        var response = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new { Sets = 3, LoggedExercises = Array.Empty<object>() });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task CreateSession_Returns404_WhenWorkoutNotFound()
    {
        var response = await _client.PostAsJsonAsync(
            $"/api/workouts/{Guid.NewGuid()}/sessions",
            new { Sets = 3, LoggedExercises = Array.Empty<object>() });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorDto>();
        Assert.Equal("Workout not found.", error?.Error);
    }

    [Fact]
    public async Task CreateSession_StoresWorkoutName()
    {
        var (workoutId, _) = await CreateWorkoutWithExerciseAsync("Test Workout", "Box Jump");

        await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new { Sets = 3, LoggedExercises = Array.Empty<object>() });

        var sessionsResponse = await _client.GetAsync("/api/sessions");
        var sessions = await sessionsResponse.Content.ReadFromJsonAsync<List<SessionDto>>();

        Assert.NotNull(sessions);
        Assert.Equal("Test Workout", sessions[0].WorkoutName);
    }

    // --- POST /api/workouts/{id}/sessions — Sequence field ---

    [Fact]
    public async Task CreateSession_StoresSequence_WhenProvided()
    {
        var exerciseAResponse = await _client.PostAsJsonAsync("/api/exercises", new { Name = "Sequence Exercise A" });
        exerciseAResponse.EnsureSuccessStatusCode();
        var exerciseA = (await exerciseAResponse.Content.ReadFromJsonAsync<ExerciseDto>())!;

        var exerciseBResponse = await _client.PostAsJsonAsync("/api/exercises", new { Name = "Sequence Exercise B" });
        exerciseBResponse.EnsureSuccessStatusCode();
        var exerciseB = (await exerciseBResponse.Content.ReadFromJsonAsync<ExerciseDto>())!;

        var workoutResponse = await _client.PostAsJsonAsync("/api/workouts", new
        {
            Name = "Sequence Workout",
            Exercises = new[]
            {
                new { ExerciseId = exerciseA.ExerciseId },
                new { ExerciseId = exerciseB.ExerciseId },
            }
        });
        workoutResponse.EnsureSuccessStatusCode();
        var workout = (await workoutResponse.Content.ReadFromJsonAsync<WorkoutDto>())!;

        // Submit with reversed (shuffled) sequence: B first (0), A second (1)
        var postResponse = await _client.PostAsJsonAsync(
            $"/api/workouts/{workout.PlannedWorkoutId}/sessions",
            new
            {
                Sets = 3,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseB.ExerciseId, LoggedWeight = (string?)null, Effort = (int?)null, Sequence = (int?)0 },
                    new { ExerciseId = exerciseA.ExerciseId, LoggedWeight = (string?)null, Effort = (int?)null, Sequence = (int?)1 },
                }
            });

        Assert.Equal(HttpStatusCode.Created, postResponse.StatusCode);

        var session = await postResponse.Content.ReadFromJsonAsync<SessionDetailDto>();
        Assert.NotNull(session);
        Assert.Equal(2, session.LoggedExercises.Count);

        var loggedB = session.LoggedExercises.First(le => le.ExerciseId == exerciseB.ExerciseId);
        var loggedA = session.LoggedExercises.First(le => le.ExerciseId == exerciseA.ExerciseId);
        Assert.Equal(0, loggedB.Sequence);
        Assert.Equal(1, loggedA.Sequence);
    }

    [Fact]
    public async Task CreateSession_AcceptsNullSequence_ForBackwardCompatibility()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Null Sequence Workout", "Null Sequence Exercise");

        var postResponse = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new
            {
                Sets = 3,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseId, LoggedWeight = (string?)null, Effort = (int?)null, Sequence = (int?)null }
                }
            });

        Assert.Equal(HttpStatusCode.Created, postResponse.StatusCode);

        var session = await postResponse.Content.ReadFromJsonAsync<SessionDetailDto>();
        Assert.NotNull(session);
        Assert.Single(session.LoggedExercises);
        Assert.Null(session.LoggedExercises[0].Sequence);
    }

    [Fact]
    public async Task CreateSession_StoresNullSequence_WhenSequenceOmittedFromPayload()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Omitted Sequence Workout", "Omitted Sequence Exercise");

        var postResponse = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new
            {
                Sets = 3,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseId, LoggedWeight = (string?)null }
                }
            });

        Assert.Equal(HttpStatusCode.Created, postResponse.StatusCode);

        var session = await postResponse.Content.ReadFromJsonAsync<SessionDetailDto>();
        Assert.NotNull(session);
        Assert.Single(session.LoggedExercises);
        Assert.Null(session.LoggedExercises[0].Sequence);
    }

    [Fact]
    public async Task CreateSession_WithShuffledSequence_DoesNotModifyWorkoutTemplateOrder()
    {
        var exerciseAResponse = await _client.PostAsJsonAsync("/api/exercises", new { Name = "Template Order A" });
        exerciseAResponse.EnsureSuccessStatusCode();
        var exerciseA = (await exerciseAResponse.Content.ReadFromJsonAsync<ExerciseDto>())!;

        var exerciseBResponse = await _client.PostAsJsonAsync("/api/exercises", new { Name = "Template Order B" });
        exerciseBResponse.EnsureSuccessStatusCode();
        var exerciseB = (await exerciseBResponse.Content.ReadFromJsonAsync<ExerciseDto>())!;

        var exerciseCResponse = await _client.PostAsJsonAsync("/api/exercises", new { Name = "Template Order C" });
        exerciseCResponse.EnsureSuccessStatusCode();
        var exerciseC = (await exerciseCResponse.Content.ReadFromJsonAsync<ExerciseDto>())!;

        // Create workout with A→B→C order
        var workoutResponse = await _client.PostAsJsonAsync("/api/workouts", new
        {
            Name = "Template Immutability Workout",
            Exercises = new[]
            {
                new { ExerciseId = exerciseA.ExerciseId },
                new { ExerciseId = exerciseB.ExerciseId },
                new { ExerciseId = exerciseC.ExerciseId },
            }
        });
        workoutResponse.EnsureSuccessStatusCode();
        var workout = (await workoutResponse.Content.ReadFromJsonAsync<WorkoutDto>())!;

        // Submit session with shuffled order: C first (0), A second (1), B third (2)
        var postResponse = await _client.PostAsJsonAsync(
            $"/api/workouts/{workout.PlannedWorkoutId}/sessions",
            new
            {
                Sets = 3,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseC.ExerciseId, LoggedWeight = (string?)null, Sequence = (int?)0 },
                    new { ExerciseId = exerciseA.ExerciseId, LoggedWeight = (string?)null, Sequence = (int?)1 },
                    new { ExerciseId = exerciseB.ExerciseId, LoggedWeight = (string?)null, Sequence = (int?)2 },
                }
            });
        Assert.Equal(HttpStatusCode.Created, postResponse.StatusCode);

        // Verify that GET /api/workouts/{id} still returns exercises in A→B→C template order
        var templateResponse = await _client.GetAsync($"/api/workouts/{workout.PlannedWorkoutId}");
        Assert.Equal(HttpStatusCode.OK, templateResponse.StatusCode);

        var templateWorkout = await templateResponse.Content.ReadFromJsonAsync<WorkoutDetailDto>();
        Assert.NotNull(templateWorkout);
        Assert.Equal(3, templateWorkout.Exercises.Count);
        Assert.Equal(exerciseA.ExerciseId, templateWorkout.Exercises[0].ExerciseId);
        Assert.Equal(exerciseB.ExerciseId, templateWorkout.Exercises[1].ExerciseId);
        Assert.Equal(exerciseC.ExerciseId, templateWorkout.Exercises[2].ExerciseId);
    }

    // --- GET /api/workouts/{id}/previous-performance ---

    [Fact]
    public async Task GetPreviousPerformance_ReturnsNoSession_WhenNoSessionsExist()
    {
        var (workoutId, _) = await CreateWorkoutWithExerciseAsync("Prev Perf Empty", "Lunge");

        var response = await _client.GetAsync($"/api/workouts/{workoutId}/previous-performance");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<PreviousPerformanceDto>();
        Assert.NotNull(result);
        Assert.False(result.HasPreviousSession);
        Assert.Empty(result.Exercises);
    }

    [Fact]
    public async Task GetPreviousPerformance_ReturnsSequence_FromLastSession()
    {
        var exerciseAResponse = await _client.PostAsJsonAsync("/api/exercises", new { Name = "Seq Exercise A" });
        exerciseAResponse.EnsureSuccessStatusCode();
        var exerciseA = (await exerciseAResponse.Content.ReadFromJsonAsync<ExerciseDto>())!;

        var exerciseBResponse = await _client.PostAsJsonAsync("/api/exercises", new { Name = "Seq Exercise B" });
        exerciseBResponse.EnsureSuccessStatusCode();
        var exerciseB = (await exerciseBResponse.Content.ReadFromJsonAsync<ExerciseDto>())!;

        var exerciseCResponse = await _client.PostAsJsonAsync("/api/exercises", new { Name = "Seq Exercise C" });
        exerciseCResponse.EnsureSuccessStatusCode();
        var exerciseC = (await exerciseCResponse.Content.ReadFromJsonAsync<ExerciseDto>())!;

        var workoutResponse = await _client.PostAsJsonAsync("/api/workouts", new
        {
            Name = "Sequence Test Workout",
            Exercises = new[]
            {
                new { ExerciseId = exerciseA.ExerciseId },
                new { ExerciseId = exerciseB.ExerciseId },
                new { ExerciseId = exerciseC.ExerciseId },
            }
        });
        workoutResponse.EnsureSuccessStatusCode();
        var workout = (await workoutResponse.Content.ReadFromJsonAsync<WorkoutDto>())!;

        await _client.PostAsJsonAsync(
            $"/api/workouts/{workout.PlannedWorkoutId}/sessions",
            new
            {
                Sets = 5,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseA.ExerciseId, LoggedWeight = (string?)"80", Notes = (string?)null, Effort = (int?)7, Sequence = (int?)0 },
                    new { ExerciseId = exerciseB.ExerciseId, LoggedWeight = (string?)"60", Notes = (string?)null, Effort = (int?)5, Sequence = (int?)1 },
                    new { ExerciseId = exerciseC.ExerciseId, LoggedWeight = (string?)null, Notes = (string?)null, Effort = (int?)null, Sequence = (int?)2 },
                }
            });

        var response = await _client.GetAsync($"/api/workouts/{workout.PlannedWorkoutId}/previous-performance");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<PreviousPerformanceDto>();
        Assert.NotNull(result);
        Assert.True(result.HasPreviousSession);
        Assert.Equal(2, result.Exercises.Count);

        var exA = result.Exercises.First(e => e.ExerciseId == exerciseA.ExerciseId);
        Assert.Equal(0, exA.Sequence);
        Assert.Equal("80", exA.LoggedWeight);
        Assert.Equal(7, exA.Effort);

        var exB = result.Exercises.First(e => e.ExerciseId == exerciseB.ExerciseId);
        Assert.Equal(1, exB.Sequence);

        Assert.DoesNotContain(result.Exercises, e => e.ExerciseId == exerciseC.ExerciseId);
    }

    [Fact]
    public async Task GetPreviousPerformance_ReturnsWeightAndEffort_FromLastSession()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Prev Perf Data", "Bench Press");

        await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new
            {
                Sets = 3,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseId, LoggedWeight = "80", Notes = (string?)null, Effort = 7 }
                }
            });

        var response = await _client.GetAsync($"/api/workouts/{workoutId}/previous-performance");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<PreviousPerformanceDto>();
        Assert.NotNull(result);
        Assert.True(result.HasPreviousSession);
        Assert.Single(result.Exercises);
        Assert.Equal("80", result.Exercises[0].LoggedWeight);
        Assert.Equal(7, result.Exercises[0].Effort);
        Assert.Equal(exerciseId, result.Exercises[0].ExerciseId);
        Assert.Null(result.Exercises[0].Sequence);
    }

    [Fact]
    public async Task GetPreviousPerformance_Returns404_WhenWorkoutNotFound()
    {
        var response = await _client.GetAsync($"/api/workouts/{Guid.NewGuid()}/previous-performance");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorDto>();
        Assert.Equal("Workout not found.", error?.Error);
    }

    [Fact]
    public async Task GetPreviousPerformance_HandlesPartialData_WhenFieldsAreNull()
    {
        var exerciseAResponse = await _client.PostAsJsonAsync("/api/exercises", new { Name = "Exercise A Partial" });
        exerciseAResponse.EnsureSuccessStatusCode();
        var exerciseA = (await exerciseAResponse.Content.ReadFromJsonAsync<ExerciseDto>())!;

        var exerciseBResponse = await _client.PostAsJsonAsync("/api/exercises", new { Name = "Exercise B Partial" });
        exerciseBResponse.EnsureSuccessStatusCode();
        var exerciseB = (await exerciseBResponse.Content.ReadFromJsonAsync<ExerciseDto>())!;

        var workoutResponse = await _client.PostAsJsonAsync("/api/workouts", new
        {
            Name = "Partial Data Workout",
            Exercises = new[]
            {
                new { ExerciseId = exerciseA.ExerciseId },
                new { ExerciseId = exerciseB.ExerciseId },
            }
        });
        workoutResponse.EnsureSuccessStatusCode();
        var workout = (await workoutResponse.Content.ReadFromJsonAsync<WorkoutDto>())!;

        await _client.PostAsJsonAsync(
            $"/api/workouts/{workout.PlannedWorkoutId}/sessions",
            new
            {
                Sets = 3,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseA.ExerciseId, LoggedWeight = (string?)"60", Notes = (string?)null, Effort = (int?)null },
                    new { ExerciseId = exerciseB.ExerciseId, LoggedWeight = (string?)null, Notes = (string?)null, Effort = (int?)null },
                }
            });

        var response = await _client.GetAsync($"/api/workouts/{workout.PlannedWorkoutId}/previous-performance");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<PreviousPerformanceDto>();
        Assert.NotNull(result);
        Assert.True(result.HasPreviousSession);
        Assert.Single(result.Exercises);

        var exA = result.Exercises.First(e => e.ExerciseId == exerciseA.ExerciseId);
        Assert.Equal("60", exA.LoggedWeight);
        Assert.Null(exA.Effort);

        Assert.DoesNotContain(result.Exercises, e => e.ExerciseId == exerciseB.ExerciseId);
    }

    [Fact]
    public async Task GetPreviousPerformance_FallsBackToOlderUsableExerciseData_WhenLatestRowIsEmpty()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Skipped Latest Workout", "Deadlift");

        await CreateSessionAsync(workoutId, exerciseId, "120", 8);
        await CreateSessionAsync(workoutId, exerciseId, null, null);

        var response = await _client.GetAsync($"/api/workouts/{workoutId}/previous-performance");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<PreviousPerformanceDto>();
        Assert.NotNull(result);
        Assert.True(result.HasPreviousSession);
        Assert.Single(result.Exercises);
        Assert.Equal(exerciseId, result.Exercises[0].ExerciseId);
        Assert.Equal("120", result.Exercises[0].LoggedWeight);
        Assert.Equal(8, result.Exercises[0].Effort);
        Assert.NotNull(result.Exercises[0].CompletedAt);
    }

    [Fact]
    public async Task GetPreviousPerformance_ReturnsLatestUsableExerciseData_WhenLatestRowHasWeightOrEffort()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Latest Usable Workout", "Row");

        await CreateSessionAsync(workoutId, exerciseId, "50", 5);
        await CreateSessionAsync(workoutId, exerciseId, null, 7);

        var response = await _client.GetAsync($"/api/workouts/{workoutId}/previous-performance");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<PreviousPerformanceDto>();
        Assert.NotNull(result);
        Assert.True(result.HasPreviousSession);
        Assert.Single(result.Exercises);
        Assert.Null(result.Exercises[0].LoggedWeight);
        Assert.Equal(7, result.Exercises[0].Effort);
    }

    [Fact]
    public async Task GetPreviousPerformance_ReturnsNoUsableData_WhenHistoryOnlyHasEmptyRows()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Only Empty History", "Curl");

        await CreateSessionAsync(workoutId, exerciseId, null, null);

        var response = await _client.GetAsync($"/api/workouts/{workoutId}/previous-performance");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<PreviousPerformanceDto>();
        Assert.NotNull(result);
        Assert.False(result.HasPreviousSession);
        Assert.Null(result.CompletedAt);
        Assert.Empty(result.Exercises);
    }

    [Fact]
    public async Task GetPreviousPerformance_ReturnsMostRecentSession_WhenMultipleSessionsExist()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Multi Session Workout", "Squat");

        await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new
            {
                Sets = 3,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseId, LoggedWeight = "60", Notes = (string?)null, Effort = 5 }
                }
            });

        await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new
            {
                Sets = 3,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseId, LoggedWeight = "80", Notes = (string?)null, Effort = 7 }
                }
            });

        var response = await _client.GetAsync($"/api/workouts/{workoutId}/previous-performance");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<PreviousPerformanceDto>();
        Assert.NotNull(result);
        Assert.True(result.HasPreviousSession);
        Assert.Equal("80", result.Exercises[0].LoggedWeight);
    }

    [Fact]
    public async Task GetPreviousPerformance_ReturnsOnlyDataFromSpecifiedWorkout()
    {
        var exerciseResponse = await _client.PostAsJsonAsync("/api/exercises", new { Name = "Shared Exercise Isolation" });
        exerciseResponse.EnsureSuccessStatusCode();
        var exercise = (await exerciseResponse.Content.ReadFromJsonAsync<ExerciseDto>())!;

        var workoutAResponse = await _client.PostAsJsonAsync("/api/workouts", new
        {
            Name = "Isolation Workout A",
            Exercises = new[] { new { ExerciseId = exercise.ExerciseId } }
        });
        workoutAResponse.EnsureSuccessStatusCode();
        var workoutA = (await workoutAResponse.Content.ReadFromJsonAsync<WorkoutDto>())!;

        var workoutBResponse = await _client.PostAsJsonAsync("/api/workouts", new
        {
            Name = "Isolation Workout B",
            Exercises = new[] { new { ExerciseId = exercise.ExerciseId } }
        });
        workoutBResponse.EnsureSuccessStatusCode();
        var workoutB = (await workoutBResponse.Content.ReadFromJsonAsync<WorkoutDto>())!;

        await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutB.PlannedWorkoutId}/sessions",
            new
            {
                Sets = 3,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exercise.ExerciseId, LoggedWeight = "100", Notes = (string?)null, Effort = 9 }
                }
            });

        // Workout A has no sessions — assert its previous-performance shows no data
        var response = await _client.GetAsync($"/api/workouts/{workoutA.PlannedWorkoutId}/previous-performance");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<PreviousPerformanceDto>();
        Assert.NotNull(result);
        Assert.False(result.HasPreviousSession);
        Assert.Empty(result.Exercises);
    }

    [Fact]
    public async Task GetPreviousPerformance_SelectsEachExerciseFromItsOwnLatestUsableSession()
    {
        var exerciseAResponse = await _client.PostAsJsonAsync("/api/exercises", new { Name = "Independent A" });
        exerciseAResponse.EnsureSuccessStatusCode();
        var exerciseA = (await exerciseAResponse.Content.ReadFromJsonAsync<ExerciseDto>())!;

        var exerciseBResponse = await _client.PostAsJsonAsync("/api/exercises", new { Name = "Independent B" });
        exerciseBResponse.EnsureSuccessStatusCode();
        var exerciseB = (await exerciseBResponse.Content.ReadFromJsonAsync<ExerciseDto>())!;

        var workoutResponse = await _client.PostAsJsonAsync("/api/workouts", new
        {
            Name = "Independent Exercise Workout",
            Exercises = new[]
            {
                new { ExerciseId = exerciseA.ExerciseId },
                new { ExerciseId = exerciseB.ExerciseId },
            }
        });
        workoutResponse.EnsureSuccessStatusCode();
        var workout = (await workoutResponse.Content.ReadFromJsonAsync<WorkoutDto>())!;

        await _client.PostAsJsonAsync(
            $"/api/workouts/{workout.PlannedWorkoutId}/sessions",
            new
            {
                Sets = 3,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseA.ExerciseId, LoggedWeight = "40", Notes = (string?)null, Effort = (int?)5 },
                    new { ExerciseId = exerciseB.ExerciseId, LoggedWeight = "60", Notes = (string?)null, Effort = (int?)6 },
                }
            });

        await _client.PostAsJsonAsync(
            $"/api/workouts/{workout.PlannedWorkoutId}/sessions",
            new
            {
                Sets = 5,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseA.ExerciseId, LoggedWeight = (string?)"45", Notes = (string?)null, Effort = (int?)7 },
                    new { ExerciseId = exerciseB.ExerciseId, LoggedWeight = (string?)null, Notes = (string?)null, Effort = (int?)null },
                }
            });

        var response = await _client.GetAsync($"/api/workouts/{workout.PlannedWorkoutId}/previous-performance");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<PreviousPerformanceDto>();
        Assert.NotNull(result);
        Assert.True(result.HasPreviousSession);
        Assert.Equal(2, result.Exercises.Count);

        var exA = result.Exercises.First(e => e.ExerciseId == exerciseA.ExerciseId);
        Assert.Equal("45", exA.LoggedWeight);
        Assert.Equal(7, exA.Effort);
        Assert.Equal(5, exA.Sets);

        var exB = result.Exercises.First(e => e.ExerciseId == exerciseB.ExerciseId);
        Assert.Equal("60", exB.LoggedWeight);
        Assert.Equal(6, exB.Effort);
        Assert.Equal(3, exB.Sets);
    }

    [Fact]
    public async Task GetPreviousPerformance_ReturnsSetsFromEachSelectedSourceSession()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Previous Sets", "Bench Press");
        await CreateSessionAsync(workoutId, exerciseId, "70", 6, 3);
        await CreateSessionAsync(workoutId, exerciseId, null, null, 5);

        var response = await _client.GetAsync($"/api/workouts/{workoutId}/previous-performance");

        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<PreviousPerformanceDto>();
        var exercise = Assert.Single(result!.Exercises);
        Assert.Equal("70", exercise.LoggedWeight);
        Assert.Equal(3, exercise.Sets);
    }

    [Fact]
    public async Task GetPreviousPerformance_ReturnsNullSetsForLegacySession()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Legacy Previous Sets", "Legacy Row");
        var session = await CreateSessionAsync(workoutId, exerciseId, "70", 6, 3);
        var clearResponse = await _client.PutAsJsonAsync(
            $"/api/sessions/{session.WorkoutSessionId}",
            new { Sets = (int?)null, LoggedExercises = Array.Empty<object>() });
        clearResponse.EnsureSuccessStatusCode();

        var result = await _client.GetFromJsonAsync<PreviousPerformanceDto>(
            $"/api/workouts/{workoutId}/previous-performance");

        Assert.Null(Assert.Single(result!.Exercises).Sets);
    }

    [Fact]
    public async Task GetPreviousPerformance_UsesExactlyTwoDatabaseQueries()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Query Budget Previous", "Row");
        await CreateSessionAsync(workoutId, exerciseId, "80", 7, 5);
        _fixture.ResetCommandCount();

        var response = await _client.GetAsync($"/api/workouts/{workoutId}/previous-performance");

        response.EnsureSuccessStatusCode();
        Assert.Equal(2, _fixture.ExecutedCommandCount);
    }

    // --- GET /api/sessions/latest ---

    [Fact]
    public async Task GetLatestSession_ReturnsHasSessionFalse_WhenNoSessions()
    {
        var response = await _client.GetAsync("/api/sessions/latest");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<LatestSessionDto>();
        Assert.NotNull(result);
        Assert.False(result.HasSession);
    }

    [Fact]
    public async Task GetLatestSession_ReturnsWorkoutNameAndDate_AfterOneSession()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Push Day", "Push-up");
        await CreateSessionAsync(workoutId, exerciseId);

        var response = await _client.GetAsync("/api/sessions/latest");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<LatestSessionDto>();
        Assert.NotNull(result);
        Assert.True(result.HasSession);
        Assert.Equal("Push Day", result.WorkoutName);
        Assert.NotNull(result.CompletedAt);
    }

    [Fact]
    public async Task GetLatestSession_ReturnsMostRecentSession_WhenMultipleSessionsExist()
    {
        var (workoutIdA, exerciseIdA) = await CreateWorkoutWithExerciseAsync("Push Day", "Push-up");
        var (workoutIdB, exerciseIdB) = await CreateWorkoutWithExerciseAsync("Pull Day", "Pull-up");

        await CreateSessionAsync(workoutIdA, exerciseIdA);
        await CreateSessionAsync(workoutIdB, exerciseIdB);

        var response = await _client.GetAsync("/api/sessions/latest");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<LatestSessionDto>();
        Assert.NotNull(result);
        Assert.True(result.HasSession);
        Assert.Equal("Pull Day", result.WorkoutName);
    }

    [Fact]
    public async Task GetLatestSession_ReturnsHasSessionFalse_AfterReset()
    {
        var response = await _client.GetAsync("/api/sessions/latest");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonDocument>();
        Assert.NotNull(doc);
        var root = doc.RootElement;
        Assert.False(root.GetProperty("hasSession").GetBoolean());
        Assert.False(root.TryGetProperty("workoutName", out _));
        Assert.False(root.TryGetProperty("completedAt", out _));
    }

    // --- GET /api/sessions/{sessionId} ---

    [Fact]
    public async Task GetSessionDetail_Returns404_WhenSessionNotFound()
    {
        var response = await _client.GetAsync($"/api/sessions/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorDto>();
        Assert.NotNull(error);
        Assert.Equal("Session not found.", error.Error);
    }

    [Fact]
    public async Task GetSessionDetail_ReturnsSessionData_WithExercises()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Push Day", "Bench Press");
        var session = await CreateSessionAsync(workoutId, exerciseId, "80 KG", 7);

        var response = await _client.GetAsync($"/api/sessions/{session.WorkoutSessionId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await response.Content.ReadFromJsonAsync<SessionDetailWithPreviousDto>();
        Assert.NotNull(detail);
        Assert.Equal("Push Day", detail.WorkoutName);
        Assert.NotEqual(default, detail.CompletedAt);
        Assert.Single(detail.Exercises);
        Assert.Equal(exerciseId, detail.Exercises[0].ExerciseId);
        Assert.Equal("Bench Press", detail.Exercises[0].ExerciseName);
        Assert.Equal("80 KG", detail.Exercises[0].LoggedWeight);
        Assert.Equal(7, detail.Exercises[0].Effort);
    }

    [Fact]
    public async Task GetSessionDetail_ReturnsEmptyExercises_WhenNoneLogged()
    {
        var (workoutId, _) = await CreateWorkoutWithExerciseAsync("Rest Day", "Stretch");
        var response = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new { Sets = 3, LoggedExercises = Array.Empty<object>() });
        response.EnsureSuccessStatusCode();
        var session = (await response.Content.ReadFromJsonAsync<SessionDetailDto>())!;

        var detailResponse = await _client.GetAsync($"/api/sessions/{session.WorkoutSessionId}");

        Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
        var detail = await detailResponse.Content.ReadFromJsonAsync<SessionDetailWithPreviousDto>();
        Assert.NotNull(detail);
        Assert.Empty(detail.Exercises);
    }

    [Fact]
    public async Task GetSessionDetail_ReturnsPreviousData_WhenPriorSessionExists()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Push Day", "Bench Press");
        await CreateSessionAsync(workoutId, exerciseId, "70 KG", 6);
        var secondSession = await CreateSessionAsync(workoutId, exerciseId, "75 KG", 7);

        var response = await _client.GetAsync($"/api/sessions/{secondSession.WorkoutSessionId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await response.Content.ReadFromJsonAsync<SessionDetailWithPreviousDto>();
        Assert.NotNull(detail);
        Assert.Single(detail.Exercises);
        Assert.Equal("75 KG", detail.Exercises[0].LoggedWeight);
        Assert.Equal(7, detail.Exercises[0].Effort);
        Assert.Equal("70 KG", detail.Exercises[0].PreviousWeight);
        Assert.Equal(6, detail.Exercises[0].PreviousEffort);
    }

    [Fact]
    public async Task GetSessionDetail_ReturnsCurrentAndPreviousSets()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Detail Sets", "Squat");
        await CreateSessionAsync(workoutId, exerciseId, "100", 7, 3);
        var current = await CreateSessionAsync(workoutId, exerciseId, "105", 8, 5);

        var detail = await _client.GetFromJsonAsync<SessionDetailWithPreviousDto>(
            $"/api/sessions/{current.WorkoutSessionId}");

        Assert.Equal(5, detail?.Sets);
        Assert.Equal(3, Assert.Single(detail!.Exercises).PreviousSets);
    }

    [Fact]
    public async Task GetSessionDetail_ReturnsPreviousSetsFromDifferentSourceSessionsPerExercise()
    {
        var firstExercise = await _client.PostAsJsonAsync("/api/exercises", new { Name = "Sets Source A" });
        var firstId = (await firstExercise.Content.ReadFromJsonAsync<ExerciseDto>())!.ExerciseId;
        var secondExercise = await _client.PostAsJsonAsync("/api/exercises", new { Name = "Sets Source B" });
        var secondId = (await secondExercise.Content.ReadFromJsonAsync<ExerciseDto>())!.ExerciseId;
        var workoutResponse = await _client.PostAsJsonAsync("/api/workouts", new
        {
            Name = "Different Sets Sources",
            Exercises = new[] { new { ExerciseId = firstId }, new { ExerciseId = secondId } },
        });
        var workoutId = (await workoutResponse.Content.ReadFromJsonAsync<WorkoutDto>())!.PlannedWorkoutId;
        await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", new
        {
            Sets = 3,
            LoggedExercises = new[]
            {
                new { ExerciseId = firstId, LoggedWeight = (string?)"40" },
                new { ExerciseId = secondId, LoggedWeight = (string?)"60" },
            },
        });
        await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", new
        {
            Sets = 5,
            LoggedExercises = new[]
            {
                new { ExerciseId = firstId, LoggedWeight = (string?)"45" },
                new { ExerciseId = secondId, LoggedWeight = (string?)null },
            },
        });
        var currentResponse = await _client.PostAsJsonAsync($"/api/workouts/{workoutId}/sessions", new
        {
            Sets = 5,
            LoggedExercises = new[]
            {
                new { ExerciseId = firstId, LoggedWeight = (string?)"50" },
                new { ExerciseId = secondId, LoggedWeight = (string?)"65" },
            },
        });
        var current = (await currentResponse.Content.ReadFromJsonAsync<SessionDetailDto>())!;

        var detail = await _client.GetFromJsonAsync<SessionDetailWithPreviousDto>(
            $"/api/sessions/{current.WorkoutSessionId}");

        Assert.Equal(5, detail!.Exercises.Single(ex => ex.ExerciseId == firstId).PreviousSets);
        Assert.Equal(3, detail.Exercises.Single(ex => ex.ExerciseId == secondId).PreviousSets);
    }

    [Fact]
    public async Task GetSessionDetail_UsesThreeDatabaseQueries()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Query Budget Detail", "Press");
        var session = await CreateSessionAsync(workoutId, exerciseId, "60", 6, 3);
        _fixture.ResetCommandCount();

        var response = await _client.GetAsync($"/api/sessions/{session.WorkoutSessionId}");

        response.EnsureSuccessStatusCode();
        Assert.Equal(3, _fixture.ExecutedCommandCount);
    }

    [Fact]
    public async Task GetSessionDetail_FallsBackToOlderUsableExerciseData_WhenPriorSessionRowIsEmpty()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Review Fallback Workout", "Bench Press");
        await CreateSessionAsync(workoutId, exerciseId, "70 KG", 6);
        await CreateSessionAsync(workoutId, exerciseId, null, null);
        var currentSession = await CreateSessionAsync(workoutId, exerciseId, "75 KG", 7);

        var response = await _client.GetAsync($"/api/sessions/{currentSession.WorkoutSessionId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await response.Content.ReadFromJsonAsync<SessionDetailWithPreviousDto>();
        Assert.NotNull(detail);
        Assert.Single(detail.Exercises);
        Assert.Equal("70 KG", detail.Exercises[0].PreviousWeight);
        Assert.Equal(6, detail.Exercises[0].PreviousEffort);
    }

    [Fact]
    public async Task GetSessionDetail_ReturnsNullPreviousData_WhenNoPriorSession()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Push Day", "Bench Press");
        var session = await CreateSessionAsync(workoutId, exerciseId, "80 KG", 7);

        var response = await _client.GetAsync($"/api/sessions/{session.WorkoutSessionId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await response.Content.ReadFromJsonAsync<SessionDetailWithPreviousDto>();
        Assert.NotNull(detail);
        Assert.Single(detail.Exercises);
        Assert.Null(detail.Exercises[0].PreviousWeight);
        Assert.Null(detail.Exercises[0].PreviousEffort);
    }

    [Fact]
    public async Task GetSessionDetail_ReturnsNullPreviousFields_WhenExerciseMissingFromPriorSession()
    {
        // Create both exercises first
        var exRespA = await _client.PostAsJsonAsync("/api/exercises", new { Name = "Bench Press" });
        exRespA.EnsureSuccessStatusCode();
        var exerciseIdA = (await exRespA.Content.ReadFromJsonAsync<ExerciseDto>())!.ExerciseId;

        var exRespB = await _client.PostAsJsonAsync("/api/exercises", new { Name = "Overhead Press" });
        exRespB.EnsureSuccessStatusCode();
        var exerciseIdB = (await exRespB.Content.ReadFromJsonAsync<ExerciseDto>())!.ExerciseId;

        // Create workout with both exercises
        var workoutResp = await _client.PostAsJsonAsync("/api/workouts", new
        {
            Name = "Push Day",
            Exercises = new[]
            {
                new { ExerciseId = exerciseIdA },
                new { ExerciseId = exerciseIdB },
            }
        });
        workoutResp.EnsureSuccessStatusCode();
        var workoutId = (await workoutResp.Content.ReadFromJsonAsync<WorkoutDto>())!.PlannedWorkoutId;

        // First session: only log exercise A
        await CreateSessionAsync(workoutId, exerciseIdA, "80 KG", 7);

        // Second session: log both exercises A and B
        var secondResp = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new
            {
                Sets = 3,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseIdA, LoggedWeight = "85 KG", Notes = (string?)null, Effort = (int?)8 },
                    new { ExerciseId = exerciseIdB, LoggedWeight = "60 KG", Notes = (string?)null, Effort = (int?)6 },
                }
            });
        secondResp.EnsureSuccessStatusCode();
        var secondSession = (await secondResp.Content.ReadFromJsonAsync<SessionDetailDto>())!;

        var response = await _client.GetAsync($"/api/sessions/{secondSession.WorkoutSessionId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await response.Content.ReadFromJsonAsync<SessionDetailWithPreviousDto>();
        Assert.NotNull(detail);
        Assert.Equal(2, detail.Exercises.Count);

        var benchPress = detail.Exercises.First(e => e.ExerciseName == "Bench Press");
        Assert.Equal("80 KG", benchPress.PreviousWeight);
        Assert.Equal(7, benchPress.PreviousEffort);

        var overheadPress = detail.Exercises.First(e => e.ExerciseName == "Overhead Press");
        Assert.Null(overheadPress.PreviousWeight);
        Assert.Null(overheadPress.PreviousEffort);
    }

    // --- Overall effort tests ---

    [Fact]
    public async Task CreateSession_StoresOverallEffort_WhenProvided()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Effort Test", "Bench Press");

        var response = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new
            {
                Sets = 3,
                OverallEffort = 7,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseId, LoggedWeight = (string?)null, Notes = (string?)null, Effort = (int?)null }
                }
            });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var session = await response.Content.ReadFromJsonAsync<SessionDetailDto>();
        Assert.NotNull(session);
        // Verify OverallEffort round-trips via GET
        var getResp = await _client.GetAsync($"/api/sessions/{session.WorkoutSessionId}");
        getResp.EnsureSuccessStatusCode();
        using var doc = await getResp.Content.ReadFromJsonAsync<System.Text.Json.JsonDocument>();
        Assert.Equal(7, doc!.RootElement.GetProperty("overallEffort").GetInt32());
    }

    [Fact]
    public async Task CreateSession_StoresNullOverallEffort_WhenNotProvided()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("No Effort Test", "Squat");

        var response = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new
            {
                Sets = 3,
                OverallEffort = (int?)null,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseId, LoggedWeight = (string?)null, Notes = (string?)null, Effort = (int?)null }
                }
            });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var session = await response.Content.ReadFromJsonAsync<SessionDetailDto>();
        Assert.NotNull(session);
        var getResp = await _client.GetAsync($"/api/sessions/{session.WorkoutSessionId}");
        getResp.EnsureSuccessStatusCode();
        using var doc = await getResp.Content.ReadFromJsonAsync<System.Text.Json.JsonDocument>();
        Assert.Equal(System.Text.Json.JsonValueKind.Null, doc!.RootElement.GetProperty("overallEffort").ValueKind);
    }

    [Fact]
    public async Task CreateSession_StoresNullOverallEffort_WhenOverallEffortOmitted()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Omit Effort Test", "Deadlift");

        var response = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new
            {
                Sets = 3,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseId, LoggedWeight = (string?)null, Notes = (string?)null, Effort = (int?)null }
                }
            });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var session = await response.Content.ReadFromJsonAsync<SessionDetailDto>();
        Assert.NotNull(session);
        var getResp = await _client.GetAsync($"/api/sessions/{session.WorkoutSessionId}");
        getResp.EnsureSuccessStatusCode();
        using var doc = await getResp.Content.ReadFromJsonAsync<System.Text.Json.JsonDocument>();
        Assert.Equal(System.Text.Json.JsonValueKind.Null, doc!.RootElement.GetProperty("overallEffort").ValueKind);
    }

    [Fact]
    public async Task CreateSession_Returns400_WhenOverallEffortOutOfRange()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Bad Overall Effort", "Row");

        // Too low
        var responseLow = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new { Sets = 3, OverallEffort = 0, LoggedExercises = new[] { new { ExerciseId = exerciseId } } });
        Assert.Equal(HttpStatusCode.BadRequest, responseLow.StatusCode);

        // Too high
        var responseHigh = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new { Sets = 3, OverallEffort = 11, LoggedExercises = new[] { new { ExerciseId = exerciseId } } });
        Assert.Equal(HttpStatusCode.BadRequest, responseHigh.StatusCode);
    }

    [Fact]
    public async Task GetSessions_ReturnsOverallEffort()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Get Sessions Effort", "Curl");

        var postResp = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new { Sets = 3, OverallEffort = 5, LoggedExercises = new[] { new { ExerciseId = exerciseId } } });
        postResp.EnsureSuccessStatusCode();

        var response = await _client.GetAsync("/api/sessions");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonDocument>();
        Assert.NotNull(doc);
        var sessions = doc.RootElement.EnumerateArray().ToList();
        var session = sessions.FirstOrDefault(s => s.GetProperty("plannedWorkoutId").GetString() == workoutId.ToString());
        Assert.Equal(5, session.GetProperty("overallEffort").GetInt32());
    }

    [Fact]
    public async Task GetSessionDetail_ReturnsOverallEffort()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Detail Effort", "Bench Press");
        var session = await CreateSessionWithOverallEffortAsync(workoutId, exerciseId, "80 KG", 7, 8);

        var response = await _client.GetAsync($"/api/sessions/{session.WorkoutSessionId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await response.Content.ReadFromJsonAsync<SessionDetailWithPreviousDto>();
        Assert.NotNull(detail);
        Assert.Equal(8, detail.OverallEffort);
    }

    [Fact]
    public async Task GetSessionDetail_ReturnsPreviousOverallEffort_WhenPriorSessionExists()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Two Sessions Effort", "Squat");
        await CreateSessionWithOverallEffortAsync(workoutId, exerciseId, "70 KG", 6, 6);
        var secondSession = await CreateSessionWithOverallEffortAsync(workoutId, exerciseId, "75 KG", 7, 8);

        var response = await _client.GetAsync($"/api/sessions/{secondSession.WorkoutSessionId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await response.Content.ReadFromJsonAsync<SessionDetailWithPreviousDto>();
        Assert.NotNull(detail);
        Assert.Equal(8, detail.OverallEffort);
        Assert.Equal(6, detail.PreviousOverallEffort);
    }

    [Fact]
    public async Task GetSessionDetail_ReturnsNullPreviousOverallEffort_WhenNoPriorSession()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("First Session Effort", "Deadlift");
        var session = await CreateSessionWithOverallEffortAsync(workoutId, exerciseId, "100 KG", 9, 9);

        var response = await _client.GetAsync($"/api/sessions/{session.WorkoutSessionId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await response.Content.ReadFromJsonAsync<SessionDetailWithPreviousDto>();
        Assert.NotNull(detail);
        Assert.Equal(9, detail.OverallEffort);
        Assert.Null(detail.PreviousOverallEffort);
    }

    // --- PUT /api/sessions/{sessionId} ---

    [Fact]
    public async Task UpdateSession_UpdatesLoggedExerciseAndOverallEffort()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Edit Session Workout", "Bench Press");
        var session = await CreateSessionWithOverallEffortAsync(workoutId, exerciseId, "80 KG", 7, 6);
        var loggedExercise = session.LoggedExercises.Single();

        var response = await _client.PutAsJsonAsync($"/api/sessions/{session.WorkoutSessionId}", new
        {
            OverallEffort = 8,
            LoggedExercises = new[]
            {
                new { loggedExercise.LoggedExerciseId, LoggedWeight = "82.5 KG", Effort = (int?)9 },
            },
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await response.Content.ReadFromJsonAsync<SessionDetailWithPreviousDto>();
        Assert.NotNull(detail);
        Assert.Equal(session.WorkoutSessionId, detail.WorkoutSessionId);
        Assert.Equal(workoutId, detail.PlannedWorkoutId);
        Assert.Equal(8, detail.OverallEffort);
        var updatedExercise = Assert.Single(detail.Exercises);
        Assert.Equal(loggedExercise.LoggedExerciseId, updatedExercise.LoggedExerciseId);
        Assert.Equal(exerciseId, updatedExercise.ExerciseId);
        Assert.Equal("82.5 KG", updatedExercise.LoggedWeight);
        Assert.Equal(9, updatedExercise.Effort);
    }

    [Fact]
    public async Task UpdateSession_ClearsOptionalExerciseValuesAndOverallEffort()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Clear Session Workout", "Squat");
        var session = await CreateSessionWithOverallEffortAsync(workoutId, exerciseId, "100 KG", 8, 9);
        var loggedExercise = session.LoggedExercises.Single();

        var response = await _client.PutAsJsonAsync($"/api/sessions/{session.WorkoutSessionId}", new
        {
            OverallEffort = (int?)null,
            LoggedExercises = new[]
            {
                new { loggedExercise.LoggedExerciseId, LoggedWeight = "", Effort = (int?)null },
            },
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await response.Content.ReadFromJsonAsync<SessionDetailWithPreviousDto>();
        Assert.NotNull(detail);
        Assert.Null(detail.OverallEffort);
        var updatedExercise = Assert.Single(detail.Exercises);
        Assert.Null(updatedExercise.LoggedWeight);
        Assert.Null(updatedExercise.Effort);
    }

    [Fact]
    public async Task UpdateSession_OmittedSetsPreservesValue()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Preserve Sets", "Curl");
        var session = await CreateSessionAsync(workoutId, exerciseId, "20", 5, 5);

        var response = await _client.PutAsJsonAsync(
            $"/api/sessions/{session.WorkoutSessionId}",
            new { OverallEffort = (int?)null, LoggedExercises = Array.Empty<object>() });

        response.EnsureSuccessStatusCode();
        Assert.Equal(5, (await response.Content.ReadFromJsonAsync<SessionDetailWithPreviousDto>())?.Sets);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(3)]
    [InlineData(5)]
    public async Task UpdateSession_ExplicitSetsValueReplacesOrClears(int? sets)
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync($"Replace Sets {sets}", Guid.NewGuid().ToString());
        var session = await CreateSessionAsync(workoutId, exerciseId, "20", 5, 3);

        var response = await _client.PutAsJsonAsync(
            $"/api/sessions/{session.WorkoutSessionId}",
            new { Sets = sets, OverallEffort = (int?)null, LoggedExercises = Array.Empty<object>() });

        response.EnsureSuccessStatusCode();
        Assert.Equal(sets, (await response.Content.ReadFromJsonAsync<SessionDetailWithPreviousDto>())?.Sets);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(6)]
    public async Task UpdateSession_RejectsInvalidSets(int sets)
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync($"Reject Sets {sets}", Guid.NewGuid().ToString());
        var session = await CreateSessionAsync(workoutId, exerciseId);

        var response = await _client.PutAsJsonAsync(
            $"/api/sessions/{session.WorkoutSessionId}",
            new { Sets = sets, LoggedExercises = Array.Empty<object>() });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Sets must be 3 or 5.", (await response.Content.ReadFromJsonAsync<ErrorDto>())?.Error);
    }

    [Fact]
    public async Task CreateSession_UsesOneTopLevelSetsFieldAndMeetsLocalPerformanceBudget()
    {
        var exerciseIds = new List<Guid>();
        for (var index = 0; index < 25; index++)
        {
            var response = await _client.PostAsJsonAsync("/api/exercises", new { Name = $"Performance Exercise {index}" });
            response.EnsureSuccessStatusCode();
            exerciseIds.Add((await response.Content.ReadFromJsonAsync<ExerciseDto>())!.ExerciseId);
        }

        var workoutResponse = await _client.PostAsJsonAsync("/api/workouts", new
        {
            Name = "Performance Workout",
            Exercises = exerciseIds.Select(id => new { ExerciseId = id }).ToArray(),
        });
        workoutResponse.EnsureSuccessStatusCode();
        var workout = (await workoutResponse.Content.ReadFromJsonAsync<WorkoutDto>())!;
        var payload = new
        {
            Sets = 5,
            LoggedExercises = exerciseIds.Select(id => new
            {
                ExerciseId = id,
                LoggedWeight = "50",
                Effort = (int?)5,
            }).ToArray(),
        };
        var json = System.Text.Json.JsonSerializer.Serialize(payload);
        using var document = System.Text.Json.JsonDocument.Parse(json);
        Assert.True(document.RootElement.TryGetProperty("Sets", out _));
        Assert.All(document.RootElement.GetProperty("LoggedExercises").EnumerateArray(), exercise =>
            Assert.False(exercise.TryGetProperty("Sets", out _)));

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var createResponse = await _client.PostAsJsonAsync(
            $"/api/workouts/{workout.PlannedWorkoutId}/sessions",
            payload);
        stopwatch.Stop();

        createResponse.EnsureSuccessStatusCode();
        Assert.True(stopwatch.ElapsedMilliseconds < 2000,
            $"Session creation took {stopwatch.ElapsedMilliseconds}ms, expected < 2000ms.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateSession_RejectsMissingOrEmptyJsonBody(bool includeEmptyJsonContent)
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Missing Body Workout", "Press");
        var session = await CreateSessionWithOverallEffortAsync(workoutId, exerciseId, "55 KG", 7, 8);

        using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/sessions/{session.WorkoutSessionId}");
        if (includeEmptyJsonContent)
        {
            request.Content = new StringContent("", Encoding.UTF8, "application/json");
        }

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorDto>();
        Assert.Equal("A JSON request body is required.", error?.Error);

        var detailResponse = await _client.GetAsync($"/api/sessions/{session.WorkoutSessionId}");
        var detail = await detailResponse.Content.ReadFromJsonAsync<SessionDetailWithPreviousDto>();
        Assert.NotNull(detail);
        Assert.Equal(8, detail.OverallEffort);
        var exercise = Assert.Single(detail.Exercises);
        Assert.Equal("55 KG", exercise.LoggedWeight);
        Assert.Equal(7, exercise.Effort);
    }

    [Theory]
    [InlineData(0, "Overall effort must be between 1 and 10.")]
    [InlineData(11, "Overall effort must be between 1 and 10.")]
    public async Task UpdateSession_RejectsInvalidOverallEffort(int overallEffort, string expectedError)
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Invalid Overall Effort", "Row");
        var session = await CreateSessionAsync(workoutId, exerciseId);

        var response = await _client.PutAsJsonAsync($"/api/sessions/{session.WorkoutSessionId}", new
        {
            OverallEffort = overallEffort,
            LoggedExercises = Array.Empty<object>(),
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorDto>();
        Assert.NotNull(error);
        Assert.Equal(expectedError, error.Error);
    }

    [Fact]
    public async Task UpdateSession_RejectsInvalidLoggedExerciseValues()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Invalid Exercise Values", "Row");
        var session = await CreateSessionAsync(workoutId, exerciseId);
        var loggedExercise = session.LoggedExercises.Single();

        var response = await _client.PutAsJsonAsync($"/api/sessions/{session.WorkoutSessionId}", new
        {
            OverallEffort = (int?)null,
            LoggedExercises = new[]
            {
                new { loggedExercise.LoggedExerciseId, LoggedWeight = new string('x', 101), Effort = (int?)5 },
            },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorDto>();
        Assert.NotNull(error);
        Assert.Equal("Logged weight must not exceed 100 characters.", error.Error);

        response = await _client.PutAsJsonAsync($"/api/sessions/{session.WorkoutSessionId}", new
        {
            OverallEffort = (int?)null,
            LoggedExercises = new[]
            {
                new { loggedExercise.LoggedExerciseId, LoggedWeight = "1.000000004", Effort = (int?)5 },
            },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        error = await response.Content.ReadFromJsonAsync<ErrorDto>();
        Assert.Equal("Logged weight is outside the supported numeric range or precision.", error?.Error);

        response = await _client.PutAsJsonAsync($"/api/sessions/{session.WorkoutSessionId}", new
        {
            OverallEffort = (int?)null,
            LoggedExercises = new[]
            {
                new { loggedExercise.LoggedExerciseId, LoggedWeight = "1e1000", Effort = (int?)5 },
            },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        error = await response.Content.ReadFromJsonAsync<ErrorDto>();
        Assert.Equal("Logged weight is outside the supported numeric range or precision.", error?.Error);

        response = await _client.PutAsJsonAsync($"/api/sessions/{session.WorkoutSessionId}", new
        {
            OverallEffort = (int?)null,
            LoggedExercises = new[]
            {
                new { loggedExercise.LoggedExerciseId, LoggedWeight = (string?)null, Effort = (int?)11 },
            },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        error = await response.Content.ReadFromJsonAsync<ErrorDto>();
        Assert.NotNull(error);
        Assert.Equal("Effort must be between 1 and 10.", error.Error);
    }

    [Fact]
    public async Task UpdateSession_RejectsDuplicateOrForeignLoggedExercises()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Duplicate Edit Workout", "Curl");
        var session = await CreateSessionAsync(workoutId, exerciseId);
        var otherSession = await CreateSessionAsync(workoutId, exerciseId);
        var loggedExercise = session.LoggedExercises.Single();
        var otherLoggedExercise = otherSession.LoggedExercises.Single();

        var duplicateResponse = await _client.PutAsJsonAsync($"/api/sessions/{session.WorkoutSessionId}", new
        {
            OverallEffort = (int?)null,
            LoggedExercises = new[]
            {
                new { loggedExercise.LoggedExerciseId, LoggedWeight = "20 KG", Effort = (int?)5 },
                new { loggedExercise.LoggedExerciseId, LoggedWeight = "22 KG", Effort = (int?)6 },
            },
        });

        Assert.Equal(HttpStatusCode.BadRequest, duplicateResponse.StatusCode);
        var error = await duplicateResponse.Content.ReadFromJsonAsync<ErrorDto>();
        Assert.NotNull(error);
        Assert.Equal("Each logged exercise may only be included once.", error.Error);

        var foreignResponse = await _client.PutAsJsonAsync($"/api/sessions/{session.WorkoutSessionId}", new
        {
            OverallEffort = (int?)null,
            LoggedExercises = new[]
            {
                new { otherLoggedExercise.LoggedExerciseId, LoggedWeight = "20 KG", Effort = (int?)5 },
            },
        });

        Assert.Equal(HttpStatusCode.BadRequest, foreignResponse.StatusCode);
        error = await foreignResponse.Content.ReadFromJsonAsync<ErrorDto>();
        Assert.NotNull(error);
        Assert.Equal("One or more logged exercises are not part of this session.", error.Error);
    }

    // --- T001: GET /api/workouts/{workoutId}/session-trends ---

    [Fact]
    public async Task GetSessionTrends_ReturnsNotFound_WhenWorkoutDoesNotExist()
    {
        var nonExistentId = Guid.NewGuid();
        var response = await _client.GetAsync($"/api/workouts/{nonExistentId}/session-trends");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetSessionTrends_ReturnsEmptyDataPoints_WhenWorkoutHasNoSessions()
    {
        var (workoutId, _) = await CreateWorkoutWithExerciseAsync("No Sessions Workout", "No Sessions Exercise");

        var response = await _client.GetAsync($"/api/workouts/{workoutId}/session-trends");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<SessionTrendsDto>();
        Assert.NotNull(result);
        Assert.Empty(result.DataPoints);
    }

    [Fact]
    public async Task GetSessionTrends_ReturnsSingleDataPoint_WhenWorkoutHasOneSession()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("One Session Workout", "One Session Exercise");
        await CreateSessionWithOverallEffortAsync(workoutId, exerciseId, "80", 7, 7);

        var response = await _client.GetAsync($"/api/workouts/{workoutId}/session-trends");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<SessionTrendsDto>();
        Assert.NotNull(result);
        Assert.Single(result.DataPoints);
        Assert.Equal(7, result.DataPoints[0].OverallEffort);
        Assert.NotNull(result.DataPoints[0].Exercises);
        Assert.Single(result.DataPoints[0].Exercises);
        Assert.Equal("80", result.DataPoints[0].Exercises[0].LoggedWeight);
    }

    [Fact]
    public async Task GetSessionTrends_ReturnsDataPointsInChronologicalOrder()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Ordered Sessions Workout", "Ordered Sessions Exercise");
        var session1 = await CreateSessionWithOverallEffortAsync(workoutId, exerciseId, "60", 5, 5);
        var session2 = await CreateSessionWithOverallEffortAsync(workoutId, exerciseId, "70", 6, 6);
        var session3 = await CreateSessionWithOverallEffortAsync(workoutId, exerciseId, "80", 7, 7);

        var response = await _client.GetAsync($"/api/workouts/{workoutId}/session-trends");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<SessionTrendsDto>();
        Assert.NotNull(result);
        Assert.Equal(3, result.DataPoints.Count);

        // Data points should be in ascending CompletedAt order
        for (int i = 1; i < result.DataPoints.Count; i++)
        {
            Assert.True(result.DataPoints[i].CompletedAt >= result.DataPoints[i - 1].CompletedAt);
        }
    }

    [Fact]
    public async Task GetSessionTrends_ReturnsCappedAt50Sessions_WhenMoreThan50SessionsExist()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Many Sessions Workout", "Many Sessions Exercise");
        for (int i = 0; i < 55; i++)
        {
            await CreateSessionAsync(workoutId, exerciseId, $"{50 + i}", null);
        }

        var response = await _client.GetAsync($"/api/workouts/{workoutId}/session-trends");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<SessionTrendsDto>();
        Assert.NotNull(result);
        Assert.Equal(50, result.DataPoints.Count);
    }

    [Fact]
    public async Task GetSessionTrends_ReturnsNullOverallEffort_WhenSessionHasNoOverallEffort()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("No Effort Workout", "No Effort Exercise");
        await CreateSessionAsync(workoutId, exerciseId, "75", null);

        var response = await _client.GetAsync($"/api/workouts/{workoutId}/session-trends");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<SessionTrendsDto>();
        Assert.NotNull(result);
        Assert.Single(result.DataPoints);
        Assert.Null(result.DataPoints[0].OverallEffort);
    }

    [Fact]
    public async Task GetSessionTrends_ReturnsSetsForEachDataPoint()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Trend Sets Workout", "Trend Sets Exercise");
        await CreateSessionAsync(workoutId, exerciseId, "60", 5, sets: 3);
        await CreateSessionAsync(workoutId, exerciseId, "65", 6, sets: 5);

        var response = await _client.GetAsync($"/api/workouts/{workoutId}/session-trends");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<SessionTrendsDto>();
        Assert.NotNull(result);
        Assert.Equal(2, result.DataPoints.Count);
        Assert.Equal(3, result.DataPoints[0].Sets);
        Assert.Equal(5, result.DataPoints[1].Sets);
    }

    [Fact]
    public async Task GetSessionTrends_LoggedWeightIsAlwaysSingleNumericStringOrNull()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Weight Invariant Workout", "Weight Invariant Exercise");
        await CreateSessionAsync(workoutId, exerciseId, "82.5", null);
        await CreateSessionAsync(workoutId, exerciseId, null, null);

        var response = await _client.GetAsync($"/api/workouts/{workoutId}/session-trends");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<SessionTrendsDto>();
        Assert.NotNull(result);
        foreach (var dp in result.DataPoints)
        {
            foreach (var ex in dp.Exercises)
            {
                // loggedWeight must be null or parseable as a double — never a compound string
                if (ex.LoggedWeight is not null)
                {
                    Assert.True(double.TryParse(ex.LoggedWeight, out _),
                        $"loggedWeight '{ex.LoggedWeight}' is not a single numeric string");
                }
            }
        }
    }

    // --- DELETE /api/sessions/{sessionId} ---

    [Fact]
    public async Task DeleteSession_Returns204_AndSessionNoLongerRetrievable()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Delete Test Workout", "Delete Test Exercise");
        var session = await CreateSessionAsync(workoutId, exerciseId);

        var deleteResponse = await _client.DeleteAsync($"/api/sessions/{session.WorkoutSessionId}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        var getResponse = await _client.GetAsync($"/api/sessions/{session.WorkoutSessionId}");
        Assert.Equal(HttpStatusCode.NotFound, getResponse.StatusCode);
    }

    [Fact]
    public async Task DeleteSession_Returns204_AndSessionAbsentFromList()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Delete List Test", "Delete List Exercise");
        var session = await CreateSessionAsync(workoutId, exerciseId);

        var deleteResponse = await _client.DeleteAsync($"/api/sessions/{session.WorkoutSessionId}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        var listResponse = await _client.GetAsync("/api/sessions");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var sessions = await listResponse.Content.ReadFromJsonAsync<List<SessionDto>>();
        Assert.NotNull(sessions);
        Assert.DoesNotContain(sessions, s => s.WorkoutSessionId == session.WorkoutSessionId);
    }

    [Fact]
    public async Task DeleteSession_Returns204_AndCascadesLoggedExercises()
    {
        var (workoutId, exerciseId) = await CreateWorkoutWithExerciseAsync("Cascade Test Workout", "Cascade Test Exercise");
        var session = await CreateSessionAsync(workoutId, exerciseId, "100", 8);

        var deleteResponse = await _client.DeleteAsync($"/api/sessions/{session.WorkoutSessionId}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        // Session is gone
        var getResponse = await _client.GetAsync($"/api/sessions/{session.WorkoutSessionId}");
        Assert.Equal(HttpStatusCode.NotFound, getResponse.StatusCode);

        // Session list is empty
        var listResponse = await _client.GetAsync("/api/sessions");
        var sessions = await listResponse.Content.ReadFromJsonAsync<List<SessionDto>>();
        Assert.NotNull(sessions);
        Assert.DoesNotContain(sessions, s => s.WorkoutSessionId == session.WorkoutSessionId);
    }

    [Fact]
    public async Task DeleteSession_Returns404_WhenSessionDoesNotExist()
    {
        var nonExistentId = Guid.NewGuid();

        var response = await _client.DeleteAsync($"/api/sessions/{nonExistentId}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync<ErrorDto>();
        Assert.NotNull(error);
        Assert.Equal("Session not found.", error.Error);
    }

    // --- Helpers ---

    private async Task SetCompletedAtAsync(Guid sessionId, DateTime completedAt)
    {
        await using var scope = _fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE workout_tracker.workout_sessions SET completed_at = {completedAt} WHERE workout_session_id = {sessionId}");
    }

    private async Task<(Guid WorkoutId, Guid ExerciseId)> CreateWorkoutWithExerciseAsync(
        string workoutName, string exerciseName)
    {
        var exerciseResponse = await _client.PostAsJsonAsync("/api/exercises", new { Name = exerciseName });
        exerciseResponse.EnsureSuccessStatusCode();
        var exercise = (await exerciseResponse.Content.ReadFromJsonAsync<ExerciseDto>())!;

        var workoutResponse = await _client.PostAsJsonAsync("/api/workouts", new
        {
            Name = workoutName,
            Exercises = new[] { new { ExerciseId = exercise.ExerciseId } }
        });
        workoutResponse.EnsureSuccessStatusCode();
        var workout = (await workoutResponse.Content.ReadFromJsonAsync<WorkoutDto>())!;

        return (workout.PlannedWorkoutId, exercise.ExerciseId);
    }

    private async Task<SessionDetailDto> CreateSessionAsync(Guid workoutId, Guid exerciseId) =>
        await CreateSessionAsync(workoutId, exerciseId, null, null);

    private async Task<SessionDetailDto> CreateSessionAsync(
        Guid workoutId, Guid exerciseId, string? loggedWeight, int? effort, int sets = 3)
    {
        var response = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new
            {
                Sets = sets,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseId, LoggedWeight = loggedWeight, Notes = (string?)null, Effort = effort }
                }
            });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<SessionDetailDto>())!;
    }

    private async Task<SessionDetailDto> CreateSessionWithOverallEffortAsync(
        Guid workoutId, Guid exerciseId, string? loggedWeight, int? effort, int? overallEffort)
    {
        var response = await _client.PostAsJsonAsync(
            $"/api/workouts/{workoutId}/sessions",
            new
            {
                Sets = 3,
                OverallEffort = overallEffort,
                LoggedExercises = new[]
                {
                    new { ExerciseId = exerciseId, LoggedWeight = loggedWeight, Notes = (string?)null, Effort = effort }
                }
            });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<SessionDetailDto>())!;
    }

    private sealed record ExerciseDto(Guid ExerciseId, string Name, List<object> Muscles);
    private sealed record WorkoutDto(Guid PlannedWorkoutId, string Name, int ExerciseCount);
    private sealed record WorkoutDetailDto(Guid PlannedWorkoutId, string Name, int ExerciseCount, List<WorkoutExerciseDto> Exercises);
    private sealed record WorkoutExerciseDto(Guid ExerciseId, string Name, string? TargetReps, string? TargetWeight);
    private sealed record SessionDto(Guid WorkoutSessionId, Guid? PlannedWorkoutId, string? WorkoutName, int? Sets);
    private sealed record SessionDetailDto(Guid WorkoutSessionId, Guid PlannedWorkoutId, string WorkoutName, int? Sets, List<SessionLoggedExerciseDto> LoggedExercises);
    private sealed record SessionLoggedExerciseDto(Guid LoggedExerciseId, Guid ExerciseId, string? LoggedWeight, string? Notes, int? Effort, int? Sequence);
    private sealed record SessionWithDetailDto(Guid WorkoutSessionId, Guid? PlannedWorkoutId, string? WorkoutName, List<SessionLoggedExerciseDto> LoggedExercises);
    private sealed record PreviousPerformanceDto(bool HasPreviousSession, DateTime? CompletedAt, List<PreviousExerciseDataDto> Exercises);
    private sealed record PreviousExerciseDataDto(Guid ExerciseId, string? LoggedWeight, int? Effort, int? Sequence, int? Sets, DateTime? CompletedAt);
    private sealed record LatestSessionDto(bool HasSession, string? WorkoutName, DateTime? CompletedAt);
    private sealed record ErrorDto(string Error);
    private sealed record SessionDetailWithPreviousDto(
        Guid WorkoutSessionId,
        Guid? PlannedWorkoutId,
        string? WorkoutName,
        DateTime CompletedAt,
        int? OverallEffort,
        int? Sets,
        int? PreviousOverallEffort,
        List<SessionExerciseWithPreviousDto> Exercises);
    private sealed record SessionExerciseWithPreviousDto(
        Guid LoggedExerciseId,
        Guid ExerciseId,
        string ExerciseName,
        string? LoggedWeight,
        int? Effort,
        string? PreviousWeight,
        int? PreviousEffort,
        int? PreviousSets);
    private sealed record SessionTrendsDto(List<SessionTrendsDataPointDto> DataPoints);
    private sealed record SessionTrendsDataPointDto(
        DateTime CompletedAt,
        int? OverallEffort,
        int? Sets,
        List<SessionTrendsExerciseDto> Exercises);
    private sealed record SessionTrendsExerciseDto(
        Guid ExerciseId,
        string ExerciseName,
        string? LoggedWeight,
        int? Effort);
}
