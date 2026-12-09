using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using WorkoutTracker.Api;
using WorkoutTracker.Infrastructure.Data;
using WorkoutTracker.Infrastructure.Data.Models;

// Stable advisory lock key used to serialize muscle name duplicate checks + inserts in POST /api/muscles.
const long MuscleNameAdvisoryLockId = 610871121330421911;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.AddNpgsqlDbContext<WorkoutTrackerDbContext>("workout-tracker-db",
    configureDbContextOptions: options => options.UseSnakeCaseNamingConvention());
if (!builder.Environment.IsEnvironment("Test"))
{
    builder.Services.AddHostedService<ExerciseRecordReclassificationWorker>();
}

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    await using var scope = app.Services.CreateAsyncScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
    await dbContext.Database.MigrateAsync();
}

if (!app.Environment.IsEnvironment("Test"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
    await WorkoutRecordFactBackfiller.EnsureCompleteAsync(dbContext);
}

app.MapDefaultEndpoints();

app.MapGet("/api/workout-types", async (WorkoutTrackerDbContext db) =>
{
    var workoutTypes = await db.WorkoutTypes
        .OrderBy(wt => wt.Name)
        .Select(wt => new { wt.WorkoutTypeId, wt.Name })
        .ToListAsync();

    return Results.Ok(workoutTypes);
});

app.MapGet("/api/muscles", async (WorkoutTrackerDbContext db) =>
{
    var muscles = await db.Muscles
        .OrderBy(m => m.Name)
        .Select(m => new { m.MuscleId, m.Name })
        .ToListAsync();

    return Results.Ok(muscles);
});

app.MapPost("/api/muscles", async (HttpContext context, WorkoutTrackerDbContext db) =>
{
    var body = await context.Request.ReadFromJsonAsync<MuscleCreateRequest>();
    var name = body?.Name?.Trim() ?? "";

    if (string.IsNullOrWhiteSpace(name))
        return Results.Json(new { error = "Muscle name is required." }, statusCode: 400);

    if (name.Length > 100)
        return Results.Json(new { error = "Muscle name must be 100 characters or fewer." }, statusCode: 400);

    var normalizedName = ExerciseQueryHelper.EscapeLike(name);
    var muscleId = Guid.NewGuid();
    Muscle? muscle = null;

    var strategy = db.Database.CreateExecutionStrategy();
    var duplicate = false;

    await strategy.ExecuteInTransactionAsync(
        async () =>
        {
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock({0});", MuscleNameAdvisoryLockId);

            duplicate = await db.Muscles
                .AnyAsync(m => EF.Functions.ILike(m.Name, normalizedName, "\\"));

            if (!duplicate)
            {
                muscle = new Muscle { MuscleId = muscleId, Name = name };
                db.Muscles.Add(muscle);
                await db.SaveChangesAsync();
            }
        },
        async () =>
        {
            muscle = await db.Muscles.SingleOrDefaultAsync(m => m.MuscleId == muscleId);
            if (muscle is not null)
            {
                duplicate = false;
                return true;
            }

            if (duplicate)
                return true;

            return false;
        });

    if (duplicate)
        return Results.Json(new { error = "A muscle with this name already exists." }, statusCode: 400);

    var createdMuscle = muscle!;
    return Results.Json(new { createdMuscle.MuscleId, createdMuscle.Name }, statusCode: 201);
});

app.MapPatch("/api/muscles/{muscleId:guid}", async (Guid muscleId, HttpContext context, WorkoutTrackerDbContext db) =>
{
    var body = await context.Request.ReadFromJsonAsync<MuscleUpdateRequest>();
    var name = body?.Name?.Trim() ?? "";

    if (string.IsNullOrWhiteSpace(name))
        return Results.Json(new { error = "Muscle name is required." }, statusCode: 400);

    if (name.Length > 100)
        return Results.Json(new { error = "Muscle name must be 100 characters or fewer." }, statusCode: 400);

    var normalizedName = ExerciseQueryHelper.EscapeLike(name);
    var strategy = db.Database.CreateExecutionStrategy();
    var duplicate = false;
    var notFound = false;

    await strategy.ExecuteInTransactionAsync(
        async () =>
        {
            db.ChangeTracker.Clear();
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock({0});", MuscleNameAdvisoryLockId);

            var muscle = await db.Muscles.FirstOrDefaultAsync(m => m.MuscleId == muscleId);
            if (muscle is null)
            {
                notFound = true;
                return;
            }

            notFound = false;
            duplicate = await db.Muscles
                .AnyAsync(m => m.MuscleId != muscleId && EF.Functions.ILike(m.Name, normalizedName, "\\"));

            if (!duplicate)
            {
                muscle.Name = name;
                await db.SaveChangesAsync();
            }
        },
        async () =>
        {
            var current = await db.Muscles.AsNoTracking().SingleOrDefaultAsync(m => m.MuscleId == muscleId);
            if (current is null)
                return notFound;

            if (string.Equals(current.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                duplicate = false;
                notFound = false;
                return true;
            }

            if (duplicate)
                return true;

            return false;
        });

    if (notFound)
        return Results.Json(new { error = "Muscle not found." }, statusCode: 404);

    if (duplicate)
        return Results.Json(new { error = "A muscle with this name already exists." }, statusCode: 400);

    return Results.Ok(new { MuscleId = muscleId, Name = name });
});

app.MapDelete("/api/muscles/{muscleId:guid}", async (Guid muscleId, WorkoutTrackerDbContext db) =>
{
    var muscle = await db.Muscles.FirstOrDefaultAsync(m => m.MuscleId == muscleId);
    if (muscle is null)
        return Results.Json(new { error = "Muscle not found." }, statusCode: 404);

    db.Muscles.Remove(muscle);
    await db.SaveChangesAsync();
    return Results.NoContent();
});

app.MapGet("/api/exercises", async (WorkoutTrackerDbContext db) =>
{
    var exercises = await db.Exercises
        .Include(e => e.ExerciseMuscles)
        .ThenInclude(em => em.Muscle)
        .OrderBy(e => e.Name)
        .Select(e => new
        {
            e.ExerciseId,
            e.Name,
            Muscles = e.ExerciseMuscles
                .Select(em => new { em.Muscle.MuscleId, em.Muscle.Name })
                .OrderBy(m => m.Name)
                .ToList(),
        })
        .ToListAsync();

    return Results.Ok(exercises);
});

app.MapPost("/api/exercises", async (HttpContext context, WorkoutTrackerDbContext db) =>
{
    var body = await context.Request.ReadFromJsonAsync<ExerciseCreateRequest>();
    var name = body?.Name?.Trim() ?? "";

    if (string.IsNullOrWhiteSpace(name))
    {
        return Results.Json(new { error = "Exercise name is required." }, statusCode: 400);
    }

    if (name.Length > 150)
    {
        return Results.Json(new { error = "Exercise name must be 150 characters or fewer." }, statusCode: 400);
    }

    var normalizedName = ExerciseQueryHelper.EscapeLike(name);
    var duplicate = await db.Exercises
        .AnyAsync(e => EF.Functions.ILike(e.Name, normalizedName, "\\"));

    if (duplicate)
    {
        return Results.Json(new { error = "An exercise with this name already exists." }, statusCode: 400);
    }

    var muscleIds = (body?.MuscleIds ?? []).Distinct().ToArray();
    if (muscleIds.Length > 0)
    {
        var validMuscleCount = await db.Muscles
            .CountAsync(m => muscleIds.Contains(m.MuscleId));

        if (validMuscleCount != muscleIds.Length)
        {
            return Results.Json(new { error = "One or more selected muscles are invalid." }, statusCode: 400);
        }
    }

    var exercise = new Exercise
    {
        ExerciseId = Guid.NewGuid(),
        Name = name,
    };

    foreach (var muscleId in muscleIds)
    {
        exercise.ExerciseMuscles.Add(new ExerciseMuscle
        {
            ExerciseMuscleId = Guid.NewGuid(),
            ExerciseId = exercise.ExerciseId,
            MuscleId = muscleId,
        });
    }

    db.Exercises.Add(exercise);
    await db.SaveChangesAsync();

    var muscles = await db.ExerciseMuscles
        .Where(em => em.ExerciseId == exercise.ExerciseId)
        .Include(em => em.Muscle)
        .Select(em => new { em.Muscle.MuscleId, em.Muscle.Name })
        .ToListAsync();

    return Results.Json(new { exercise.ExerciseId, exercise.Name, Muscles = muscles }, statusCode: 201);
});

app.MapPut("/api/exercises/{exerciseId:guid}", async (Guid exerciseId, HttpContext context, WorkoutTrackerDbContext db) =>
{
    var exercise = await db.Exercises
        .FirstOrDefaultAsync(e => e.ExerciseId == exerciseId);

    if (exercise is null)
    {
        return Results.Json(new { error = "Exercise not found." }, statusCode: 404);
    }

    var body = await context.Request.ReadFromJsonAsync<ExerciseCreateRequest>();
    var name = body?.Name?.Trim() ?? "";

    if (string.IsNullOrWhiteSpace(name))
    {
        return Results.Json(new { error = "Exercise name is required." }, statusCode: 400);
    }

    if (name.Length > 150)
    {
        return Results.Json(new { error = "Exercise name must be 150 characters or fewer." }, statusCode: 400);
    }

    var normalizedName = ExerciseQueryHelper.EscapeLike(name);
    var duplicate = await db.Exercises
        .AnyAsync(e => e.ExerciseId != exerciseId && EF.Functions.ILike(e.Name, normalizedName, "\\"));

    if (duplicate)
    {
        return Results.Json(new { error = "An exercise with this name already exists." }, statusCode: 400);
    }

    var muscleIds = (body?.MuscleIds ?? []).Distinct().ToArray();
    if (muscleIds.Length > 0)
    {
        var validMuscleCount = await db.Muscles
            .CountAsync(m => muscleIds.Contains(m.MuscleId));

        if (validMuscleCount != muscleIds.Length)
        {
            return Results.Json(new { error = "One or more selected muscles are invalid." }, statusCode: 400);
        }
    }

    exercise.Name = name;

    // Delete existing muscles via bulk operation (bypasses change tracker)
    await db.ExerciseMuscles
        .Where(em => em.ExerciseId == exerciseId)
        .ExecuteDeleteAsync();

    foreach (var muscleId in muscleIds)
    {
        db.ExerciseMuscles.Add(new ExerciseMuscle
        {
            ExerciseMuscleId = Guid.NewGuid(),
            ExerciseId = exerciseId,
            MuscleId = muscleId,
        });
    }

    await db.SaveChangesAsync();

    var muscles = await db.ExerciseMuscles
        .Where(em => em.ExerciseId == exercise.ExerciseId)
        .Include(em => em.Muscle)
        .Select(em => new { em.Muscle.MuscleId, em.Muscle.Name })
        .ToListAsync();

    return Results.Ok(new { exercise.ExerciseId, exercise.Name, Muscles = muscles });
});

app.MapDelete("/api/exercises/{exerciseId:guid}", async (Guid exerciseId, WorkoutTrackerDbContext db) =>
{
    return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (!await db.Exercises.AnyAsync(exercise => exercise.ExerciseId == exerciseId))
        {
            return Results.Json(new { error = "Exercise not found." }, statusCode: 404);
        }

        await WorkoutRecordFactManager.AcquireLocksAsync(db, [$"exercise:{exerciseId:N}"]);

        db.ChangeTracker.Clear();
        var exercise = await db.Exercises.FirstOrDefaultAsync(candidate => candidate.ExerciseId == exerciseId);
        if (exercise is null)
        {
            return Results.Json(new { error = "Exercise not found." }, statusCode: 404);
        }

        var sessionsBeforeDelete = await db.WorkoutSessions
            .Include(session => session.LoggedExercises)
            .Where(session => session.LoggedExercises.Any(loggedExercise => loggedExercise.ExerciseId == exerciseId))
            .ToListAsync();
        var sessionIds = sessionsBeforeDelete.Select(session => session.WorkoutSessionId)
            .Concat(await db.ExerciseRecordProjections
                .Where(projection => projection.ExerciseId == exerciseId)
                .Select(projection => projection.WorkoutSessionId)
                .ToListAsync())
            .Distinct()
            .ToArray();
        var workoutIds = sessionsBeforeDelete
            .Where(session => session.PlannedWorkoutId is not null)
            .Select(session => session.PlannedWorkoutId!.Value)
            .Concat(await db.WorkoutTotalRecordProjections
                .Where(projection => sessionIds.Contains(projection.WorkoutSessionId) &&
                                     projection.PlannedWorkoutId != null)
                .Select(projection => projection.PlannedWorkoutId!.Value)
                .ToListAsync())
            .Distinct()
            .ToArray();
        await WorkoutRecordFactManager.AcquireLocksAsync(
            db,
            workoutIds.Select(workoutId => $"workout:{workoutId:N}"));

        db.ChangeTracker.Clear();
        exercise = await db.Exercises.FirstOrDefaultAsync(candidate => candidate.ExerciseId == exerciseId);
        if (exercise is null)
        {
            return Results.Json(new { error = "Exercise not found." }, statusCode: 404);
        }

        var sessions = await db.WorkoutSessions
            .Include(session => session.LoggedExercises)
            .Where(session => sessionIds.Contains(session.WorkoutSessionId) &&
                              session.LoggedExercises.Any(loggedExercise => loggedExercise.ExerciseId == exerciseId))
            .ToListAsync();
        var affectedWorkoutIds = new HashSet<Guid?>(workoutIds.Select(id => (Guid?)id));
        foreach (var session in sessions)
        {
            var deletedLoggedExercises = session.LoggedExercises
                .Where(loggedExercise => loggedExercise.ExerciseId == exerciseId)
                .ToArray();
            foreach (var loggedExercise in deletedLoggedExercises)
            {
                session.LoggedExercises.Remove(loggedExercise);
            }
            db.LoggedExercises.RemoveRange(deletedLoggedExercises);

            var affectedFacts = await WorkoutRecordFactManager.RefreshSessionContributionsAsync(db, session);
            affectedWorkoutIds.Add(affectedFacts.PlannedWorkoutId);
        }

        db.Exercises.Remove(exercise);
        await db.SaveChangesAsync();
        await WorkoutRecordFactManager.RebuildHeadsAsync(db, [], affectedWorkoutIds);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        return Results.NoContent();
    });
});

app.MapGet("/api/workouts", async (WorkoutTrackerDbContext db) =>
{
    var workouts = await db.PlannedWorkouts
        .Include(pw => pw.Exercises)
        .ThenInclude(e => e.Exercise)
        .OrderBy(pw => pw.Name)
        .Select(pw => new
        {
            pw.PlannedWorkoutId,
            pw.Name,
            ExerciseCount = pw.Exercises.Count,
            Exercises = pw.Exercises
                .OrderBy(e => e.Sequence)
                .Select(e => new { e.ExerciseId, Name = e.Exercise.Name, e.TargetReps, e.TargetWeight })
                .ToList(),
        })
        .ToListAsync();

    return Results.Ok(workouts);
});

app.MapGet("/api/workouts/{workoutId:guid}", async (Guid workoutId, WorkoutTrackerDbContext db) =>
{
    var workout = await db.PlannedWorkouts
        .Include(pw => pw.Exercises)
        .ThenInclude(e => e.Exercise)
        .FirstOrDefaultAsync(pw => pw.PlannedWorkoutId == workoutId);

    if (workout is null)
    {
        return Results.Json(new { error = "Workout not found." }, statusCode: 404);
    }

    return Results.Ok(new
    {
        workout.PlannedWorkoutId,
        workout.Name,
        ExerciseCount = workout.Exercises.Count,
        Exercises = workout.Exercises
            .OrderBy(e => e.Sequence)
            .Select(e => new { e.ExerciseId, Name = e.Exercise.Name, e.TargetReps, e.TargetWeight })
            .ToList(),
    });
});

app.MapGet("/api/workouts/{workoutId:guid}/previous-performance", async (Guid workoutId, WorkoutTrackerDbContext db) =>
{
    var workout = await db.PlannedWorkouts
        .Where(pw => pw.PlannedWorkoutId == workoutId)
        .Select(pw => new
        {
            ExerciseIds = pw.Exercises.Select(pwe => pwe.ExerciseId).ToList(),
        })
        .FirstOrDefaultAsync();

    if (workout is null)
    {
        return Results.Json(new { error = "Workout not found." }, statusCode: 404);
    }

    var targetExerciseIds = workout.ExerciseIds.ToHashSet();
    var sessions = await db.WorkoutSessions
        .Where(ws => ws.PlannedWorkoutId == workoutId)
        .OrderByDescending(ws => EF.Property<DateTime>(ws, "CompletedAt"))
        .ThenByDescending(ws => ws.WorkoutSessionId)
        .Take(PreviousExerciseDataSelector.MaxSessionsToScan)
        .Select(ws => new
        {
            ws.WorkoutSessionId,
            CompletedAt = EF.Property<DateTime>(ws, "CompletedAt"),
            ws.Sets,
            LoggedExercises = ws.LoggedExercises
                .Where(le => workout.ExerciseIds.Contains(le.ExerciseId))
                .Select(le => new HistoricalExerciseData(
                    le.ExerciseId,
                    le.LoggedWeight,
                    le.Effort,
                    le.Sequence))
                .ToList(),
        })
        .ToListAsync();

    var latestExercises = PreviousExerciseDataSelector.SelectLatestUsablePerExercise(
        sessions.Select(s => new HistoricalSessionData(s.WorkoutSessionId, s.CompletedAt, null, s.Sets, s.LoggedExercises)),
        targetExerciseIds);

    if (latestExercises.Count == 0)
    {
        return Results.Ok(new
        {
            hasPreviousSession = false,
            completedAt = (DateTime?)null,
            exercises = Array.Empty<object>(),
        });
    }

    return Results.Ok(new
    {
        hasPreviousSession = true,
        completedAt = (DateTime?)latestExercises.Values.Max(e => e.CompletedAt),
        exercises = latestExercises.Values
            .OrderBy(e => e.ExerciseId)
            .Select(e => new
            {
                e.ExerciseId,
                e.LoggedWeight,
                e.Effort,
                e.Sequence,
                e.Sets,
                e.CompletedAt,
            })
            .ToList(),
    });
});

app.MapGet("/api/workouts/{workoutId:guid}/session-trends", async (Guid workoutId, WorkoutTrackerDbContext db) =>
{
    var workoutExists = await db.PlannedWorkouts
        .AnyAsync(pw => pw.PlannedWorkoutId == workoutId);

    if (!workoutExists)
    {
        return Results.Json(new { error = "Workout not found." }, statusCode: 404);
    }

    var sessions = await db.WorkoutSessions
        .Where(ws => ws.PlannedWorkoutId == workoutId)
        .OrderByDescending(ws => EF.Property<DateTime>(ws, "CompletedAt"))
        .ThenByDescending(ws => ws.WorkoutSessionId)
        .Take(50)
        .Select(ws => new
        {
            CompletedAt = EF.Property<DateTime>(ws, "CompletedAt"),
            ws.OverallEffort,
            ws.Sets,
            Exercises = ws.LoggedExercises
                .OrderBy(le => le.Sequence)
                .Select(le => new
                {
                    le.ExerciseId,
                    le.Exercise!.Name,
                    le.LoggedWeight,
                    le.Effort,
                }).ToList(),
        })
        .ToListAsync();

    // Reverse to chronological order
    sessions.Reverse();

    return Results.Ok(new
    {
        dataPoints = sessions.Select(s => new
        {
            completedAt = s.CompletedAt,
            overallEffort = s.OverallEffort,
            sets = s.Sets,
            exercises = s.Exercises.Select(e => new
            {
                exerciseId = e.ExerciseId,
                exerciseName = e.Name,
                loggedWeight = e.LoggedWeight,
                effort = e.Effort,
            }),
        }),
    });
});

app.MapPost("/api/workouts", async (HttpContext context, WorkoutTrackerDbContext db) =>
{
    var body = await context.Request.ReadFromJsonAsync<WorkoutCreateRequest>();
    var name = body?.Name?.Trim() ?? "";

    if (string.IsNullOrWhiteSpace(name))
    {
        return Results.Json(new { error = "Workout name is required." }, statusCode: 400);
    }

    if (name.Length > 150)
    {
        return Results.Json(new { error = "Workout name must be 150 characters or fewer." }, statusCode: 400);
    }

    var normalizedName = ExerciseQueryHelper.EscapeLike(name);
    var duplicate = await db.PlannedWorkouts
        .AnyAsync(pw => EF.Functions.ILike(pw.Name, normalizedName, "\\"));

    if (duplicate)
    {
        return Results.Json(new { error = "A workout with this name already exists." }, statusCode: 400);
    }

    var exercises = body?.Exercises ?? [];
    if (exercises.Length == 0)
    {
        return Results.Json(new { error = "At least one exercise is required." }, statusCode: 400);
    }

    var exerciseIds = exercises.Select(e => e.ExerciseId).ToArray();
    var distinctExerciseIds = exerciseIds.Distinct().ToArray();
    if (distinctExerciseIds.Length != exerciseIds.Length)
    {
        return Results.Json(new { error = "Each exercise may only be included once in a workout." }, statusCode: 400);
    }

    var validExerciseCount = await db.Exercises.CountAsync(e => distinctExerciseIds.Contains(e.ExerciseId));
    if (validExerciseCount != distinctExerciseIds.Length)
    {
        return Results.Json(new { error = "One or more selected exercises are invalid." }, statusCode: 400);
    }

    var plannedWorkout = new PlannedWorkout
    {
        PlannedWorkoutId = Guid.NewGuid(),
        Name = name,
    };

    for (var i = 0; i < exercises.Length; i++)
    {
        plannedWorkout.Exercises.Add(new PlannedWorkoutExercise
        {
            PlannedWorkoutExerciseId = Guid.NewGuid(),
            PlannedWorkoutId = plannedWorkout.PlannedWorkoutId,
            ExerciseId = exercises[i].ExerciseId,
            Sequence = i + 1,
            TargetReps = exercises[i].TargetReps,
            TargetWeight = exercises[i].TargetWeight,
        });
    }

    db.PlannedWorkouts.Add(plannedWorkout);
    await db.SaveChangesAsync();

    var created = await db.PlannedWorkouts
        .Include(pw => pw.Exercises)
        .ThenInclude(e => e.Exercise)
        .FirstAsync(pw => pw.PlannedWorkoutId == plannedWorkout.PlannedWorkoutId);

    return Results.Json(new
    {
        created.PlannedWorkoutId,
        created.Name,
        ExerciseCount = created.Exercises.Count,
        Exercises = created.Exercises
            .OrderBy(e => e.Sequence)
            .Select(e => new { e.ExerciseId, Name = e.Exercise.Name, e.TargetReps, e.TargetWeight })
            .ToList(),
    }, statusCode: 201);
});

app.MapPut("/api/workouts/{workoutId:guid}", async (Guid workoutId, HttpContext context, WorkoutTrackerDbContext db) =>
{
    var workout = await db.PlannedWorkouts
        .FirstOrDefaultAsync(pw => pw.PlannedWorkoutId == workoutId);

    if (workout is null)
    {
        return Results.Json(new { error = "Workout not found." }, statusCode: 404);
    }

    var body = await context.Request.ReadFromJsonAsync<WorkoutCreateRequest>();
    var name = body?.Name?.Trim() ?? "";

    if (string.IsNullOrWhiteSpace(name))
    {
        return Results.Json(new { error = "Workout name is required." }, statusCode: 400);
    }

    if (name.Length > 150)
    {
        return Results.Json(new { error = "Workout name must be 150 characters or fewer." }, statusCode: 400);
    }

    var normalizedName = ExerciseQueryHelper.EscapeLike(name);
    var duplicate = await db.PlannedWorkouts
        .AnyAsync(pw => pw.PlannedWorkoutId != workoutId && EF.Functions.ILike(pw.Name, normalizedName, "\\"));

    if (duplicate)
    {
        return Results.Json(new { error = "A workout with this name already exists." }, statusCode: 400);
    }

    var exercises = body?.Exercises ?? [];
    if (exercises.Length == 0)
    {
        return Results.Json(new { error = "At least one exercise is required." }, statusCode: 400);
    }

    var exerciseIds = exercises.Select(e => e.ExerciseId).ToArray();
    var distinctExerciseIds = exerciseIds.Distinct().ToArray();
    if (distinctExerciseIds.Length != exerciseIds.Length)
    {
        return Results.Json(new { error = "Each exercise may only be included once in a workout." }, statusCode: 400);
    }

    var validExerciseCount = await db.Exercises.CountAsync(e => distinctExerciseIds.Contains(e.ExerciseId));
    if (validExerciseCount != distinctExerciseIds.Length)
    {
        return Results.Json(new { error = "One or more selected exercises are invalid." }, statusCode: 400);
    }

    workout.Name = name;

    await db.PlannedWorkoutExercises
        .Where(pwe => pwe.PlannedWorkoutId == workoutId)
        .ExecuteDeleteAsync();

    for (var i = 0; i < exercises.Length; i++)
    {
        db.PlannedWorkoutExercises.Add(new PlannedWorkoutExercise
        {
            PlannedWorkoutExerciseId = Guid.NewGuid(),
            PlannedWorkoutId = workoutId,
            ExerciseId = exercises[i].ExerciseId,
            Sequence = i + 1,
            TargetReps = exercises[i].TargetReps,
            TargetWeight = exercises[i].TargetWeight,
        });
    }

    await db.SaveChangesAsync();

    var updated = await db.PlannedWorkouts
        .Include(pw => pw.Exercises)
        .ThenInclude(e => e.Exercise)
        .FirstAsync(pw => pw.PlannedWorkoutId == workoutId);

    return Results.Ok(new
    {
        updated.PlannedWorkoutId,
        updated.Name,
        ExerciseCount = updated.Exercises.Count,
        Exercises = updated.Exercises
            .OrderBy(e => e.Sequence)
            .Select(e => new { e.ExerciseId, Name = e.Exercise.Name, e.TargetReps, e.TargetWeight })
            .ToList(),
    });
});

app.MapDelete("/api/workouts/{workoutId:guid}", async (Guid workoutId, WorkoutTrackerDbContext db) =>
{
    var workout = await db.PlannedWorkouts
        .FirstOrDefaultAsync(pw => pw.PlannedWorkoutId == workoutId);

    if (workout is null)
    {
        return Results.Json(new { error = "Workout not found." }, statusCode: 404);
    }

    db.PlannedWorkouts.Remove(workout);
    await db.SaveChangesAsync();

    return Results.NoContent();
});

app.MapPost("/api/workouts/{workoutId:guid}/sessions", async (Guid workoutId, HttpContext context, WorkoutTrackerDbContext db) =>
{
    const long maxRequestBytes = 1_048_576;
    if (context.Request.ContentLength > maxRequestBytes)
        return Results.Json(new { error = "Workout completion request is too large." }, statusCode: 413);
    var sizeFeature = context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
    if (sizeFeature is { IsReadOnly: false }) sizeFeature.MaxRequestBodySize = maxRequestBytes;
    var body = await context.Request.ReadFromJsonAsync<SessionCreateRequest>();
    if (body?.CompletionOperationId == Guid.Empty)
        return Results.Json(new { error = "Completion operation ID must not be empty." }, statusCode: 400);

    var fingerprint = body?.CompletionOperationId is not null
        ? "s1:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            WorkoutId = workoutId,
            body.Sets,
            body.OverallEffort,
            LoggedExercises = body.LoggedExercises ?? [],
        }))))
        : null;

    async Task<IResult?> FindReceiptAsync()
    {
        var receipt = await db.WorkoutCompletionReceipts.AsNoTracking()
            .FirstOrDefaultAsync(r => r.OperationId == body!.CompletionOperationId);
        if (receipt is null) return null;

        var exists = await db.WorkoutSessions.AnyAsync(s => s.WorkoutSessionId == receipt.WorkoutSessionId);
        if (receipt.WorkoutId != workoutId || receipt.RequestFingerprint != fingerprint)
            return receipt.WorkoutId == workoutId && exists
                ? Results.Json(new { error = "Completion operation conflicts with an existing request.", receipt.WorkoutSessionId }, statusCode: 409)
                : Results.Json(new { error = "Completion operation conflicts with an existing request." }, statusCode: 409);
        return exists
            ? Results.Ok(new { receipt.WorkoutSessionId })
            : Results.Json(new { error = "The completed workout has been deleted." }, statusCode: 410);
    }

    async Task<IResult> CreateSessionAsync()
    {
    if (fingerprint is not null && await FindReceiptAsync() is { } replay)
        return replay;

    if (fingerprint is not null)
    {
        if (await db.WorkoutCompletionRejections.AsNoTracking().AnyAsync(
            r => r.OperationId == body!.CompletionOperationId && !r.RequestFingerprint.StartsWith("s1:")))
            return Results.Json(new { error = "This completion has a rejection recorded by an incompatible version and cannot be retried safely." }, statusCode: 409);

        var rejection = await db.WorkoutCompletionRejections.AsNoTracking().FirstOrDefaultAsync(
            r => r.OperationId == body!.CompletionOperationId && r.RequestFingerprint == fingerprint);
        if (rejection is not null)
            return Results.Json(new { error = rejection.Error, safeToEdit = true }, statusCode: rejection.StatusCode);
    }

    async Task<IResult> RejectAsync(string error, int statusCode = 400)
    {
        if (fingerprint is null)
            return Results.Json(new { error }, statusCode: statusCode);
        if (await db.WorkoutCompletionRejections.CountAsync(r => r.OperationId == body!.CompletionOperationId) >= 100)
            return Results.Json(new { error = "Too many rejected attempts for this completion. The saved completion remains locked." }, statusCode: 429);
        await db.Database.ExecuteSqlRawAsync(
            "SELECT pg_advisory_xact_lock(hashtextextended('workout-tracker-rejection-cap', 0))");
        if (await db.WorkoutCompletionRejections.CountAsync() >= 10_000)
            return Results.Json(new { error = "Workout completion rejection storage is full. The saved completion remains locked." }, statusCode: 429);
        db.WorkoutCompletionRejections.Add(new WorkoutCompletionRejection
        {
            OperationId = body!.CompletionOperationId!.Value,
            RequestFingerprint = fingerprint,
            Error = error,
            StatusCode = statusCode,
        });
        await db.SaveChangesAsync();
        return Results.Json(new { error, safeToEdit = true }, statusCode: statusCode);
    }

    var workout = await db.PlannedWorkouts
        .FirstOrDefaultAsync(pw => pw.PlannedWorkoutId == workoutId);

    if (workout is null)
    {
        return await RejectAsync("Workout not found.", 404);
    }

    var loggedExercises = body?.LoggedExercises ?? [];

    if (body?.Sets is not 3 and not 5)
        return await RejectAsync("Sets must be 3 or 5.");
    if (loggedExercises.Length > 1_000)
        return await RejectAsync("A completion must contain at most 1,000 exercises.");

    foreach (var item in loggedExercises)
    {
        if (item is null)
            return await RejectAsync("Logged exercises must not contain null entries.");
        if (item.Notes is { Length: > 1_000 })
            return await RejectAsync("Completion notes must not exceed 1,000 characters.");
        if (item.LoggedWeight is { Length: > 100 })
            return await RejectAsync("Logged weight must not exceed 100 characters.");
        if (!string.IsNullOrWhiteSpace(item.LoggedWeight) &&
            WorkoutSummaryCalculator.HasNumericWeightSyntax(item.LoggedWeight) &&
            !WorkoutSummaryCalculator.TryParseWeight(item.LoggedWeight, out _))
            return await RejectAsync("Logged weight is outside the supported numeric range or precision.");

        if (item.Effort is not null && (item.Effort < 1 || item.Effort > 10))
            return await RejectAsync("Effort must be between 1 and 10.");
    }

    if (body?.OverallEffort is not null && (body.OverallEffort < 1 || body.OverallEffort > 10))
        return await RejectAsync("Overall effort must be between 1 and 10.");

    if (loggedExercises.Length > 0)
    {
        var loggedExerciseIds = loggedExercises.Select(le => le.ExerciseId).Distinct().ToArray();
        var validPlannedExerciseIds = await db.PlannedWorkoutExercises
            .Where(pwe => pwe.PlannedWorkoutId == workoutId)
            .Select(pwe => pwe.ExerciseId)
            .ToListAsync();

        var invalidIds = loggedExerciseIds.Except(validPlannedExerciseIds).ToArray();
        if (invalidIds.Length > 0)
        {
            return await RejectAsync("One or more logged exercises are not part of this workout.");
        }
    }

    var session = new WorkoutSession
    {
        WorkoutSessionId = Guid.NewGuid(),
        PlannedWorkoutId = workoutId,
        WorkoutName = workout.Name,
        OverallEffort = body?.OverallEffort,
        Sets = body!.Sets,
    };

    foreach (var item in loggedExercises)
    {
        session.LoggedExercises.Add(new LoggedExercise
        {
            LoggedExerciseId = Guid.NewGuid(),
            WorkoutSessionId = session.WorkoutSessionId,
            ExerciseId = item.ExerciseId,
            LoggedWeight = item.LoggedWeight,
            Notes = item.Notes,
            Effort = item.Effort,
            Sequence = item.Sequence,
        });
    }

    await db.Database.ExecuteSqlRawAsync(
        "UPDATE workout_tracker.weekly_summary_revisions SET revision = revision + 1 WHERE id = 1");
    db.WorkoutSessions.Add(session);
    await WorkoutRecordFactManager.AcquireSessionLocksAsync(db, session);
    db.Entry(session).Property<DateTime>("CompletedAt").CurrentValue =
        await db.Database.SqlQuery<DateTime>($"SELECT clock_timestamp() AS \"Value\"").SingleAsync();
    await WorkoutRecordFactManager.BuildSessionFactsAsync(db, session);
    await WorkoutRecordFactManager.EnqueuePendingReclassificationAsync(
        db,
        session.LoggedExercises.Select(exercise => exercise.ExerciseId));
    if (fingerprint is not null)
        db.WorkoutCompletionReceipts.Add(new WorkoutCompletionReceipt
        {
            OperationId = body!.CompletionOperationId!.Value,
            WorkoutId = workoutId,
            WorkoutSessionId = session.WorkoutSessionId,
            RequestFingerprint = fingerprint,
        });
    try
    {
        await db.SaveChangesAsync();
    }
    catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "pk_workout_completion_receipts" })
    {
        db.ChangeTracker.Clear();
        return await FindReceiptAsync()
            ?? throw new InvalidOperationException("The completion receipt was not found after a unique-key conflict.", ex);
    }

    return Results.Json(new
    {
        session.WorkoutSessionId,
        session.PlannedWorkoutId,
        session.WorkoutName,
        session.OverallEffort,
        session.Sets,
        LoggedExercises = session.LoggedExercises.Select(le => new
        {
            le.LoggedExerciseId,
            le.ExerciseId,
            le.LoggedWeight,
            le.Notes,
            le.Effort,
            le.Sequence,
        }).ToList(),
    }, statusCode: 201);
    }

    return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (fingerprint is not null)
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({body!.CompletionOperationId!.Value.ToString()}, 0))");
        }
        var result = await CreateSessionAsync();
        await transaction.CommitAsync();
        return result;
    });
});

app.MapGet("/api/sessions", async (WorkoutTrackerDbContext db) =>
{
    var sessions = await db.WorkoutSessions
        .Include(ws => ws.PlannedWorkout)
        .Include(ws => ws.LoggedExercises)
        .ThenInclude(le => le.Exercise)
        .OrderByDescending(ws => EF.Property<DateTime>(ws, "CompletedAt"))
        .Select(ws => new
        {
            ws.WorkoutSessionId,
            ws.PlannedWorkoutId,
            WorkoutName = ws.WorkoutName ?? (ws.PlannedWorkout != null ? ws.PlannedWorkout.Name : null),
            CompletedAt = EF.Property<DateTime>(ws, "CompletedAt"),
            OverallEffort = ws.OverallEffort,
            Sets = ws.Sets,
            LoggedExercises = ws.LoggedExercises.Select(le => new
            {
                le.LoggedExerciseId,
                le.ExerciseId,
                ExerciseName = le.Exercise.Name,
                le.LoggedWeight,
                le.Notes,
                le.Effort,
            }).ToList(),
        })
        .ToListAsync();

    return Results.Ok(sessions);
});

app.MapGet("/api/statistics/workouts", async (
    string? startUtc,
    string? endUtc,
    WorkoutTrackerDbContext db) =>
{
    if (!TryParseUtcInstant(startUtc, out var start) ||
        !TryParseUtcInstant(endUtc, out var end) ||
        start >= end ||
        end - start > TimeSpan.FromDays(370))
    {
        return Results.BadRequest(new { error = "Invalid statistics date range." });
    }

    var sessions = await db.WorkoutSessions
        .AsNoTracking()
        .Where(session =>
            EF.Property<DateTime>(session, "CompletedAt") >= start &&
            EF.Property<DateTime>(session, "CompletedAt") < end)
        .OrderBy(session => EF.Property<DateTime>(session, "CompletedAt"))
        .ThenBy(session => session.WorkoutSessionId)
        .Select(session => new
        {
            session.WorkoutSessionId,
            CompletedAt = EF.Property<DateTime>(session, "CompletedAt"),
            session.OverallEffort,
        })
        .ToListAsync();

    var sessionIds = sessions.Select(session => session.WorkoutSessionId).ToArray();
    var exerciseRows = await db.LoggedExercises
        .AsNoTracking()
        .Where(loggedExercise => sessionIds.Contains(loggedExercise.WorkoutSessionId))
        .Select(loggedExercise => new
        {
            loggedExercise.WorkoutSessionId,
            loggedExercise.ExerciseId,
            ExerciseName = loggedExercise.Exercise.Name,
        })
        .ToListAsync();

    var exerciseActivity = exerciseRows
        .GroupBy(row => row.ExerciseId)
        .Select(group => new
        {
            exerciseId = group.Key,
            name = string.IsNullOrWhiteSpace(group.First().ExerciseName)
                ? "Unnamed exercise"
                : group.First().ExerciseName,
            workoutCount = group.Select(row => row.WorkoutSessionId).Distinct().Count(),
        })
        .OrderBy(activity => activity.name, StringComparer.OrdinalIgnoreCase)
        .ThenBy(activity => activity.exerciseId)
        .ToArray();

    var observations = sessions
        .Where(session => session.OverallEffort is >= 1 and <= 10)
        .Select(session => new
        {
            sessionId = session.WorkoutSessionId,
            completedAt = session.CompletedAt,
            value = session.OverallEffort!.Value,
        })
        .ToArray();

    var history = await db.WorkoutSessions
        .AsNoTracking()
        .Where(session => EF.Property<DateTime>(session, "CompletedAt") < end)
        .GroupBy(_ => 1)
        .Select(group => new
        {
            workoutCount = group.Count(),
            firstCompletedAt = group.Min(session => EF.Property<DateTime>(session, "CompletedAt")),
        })
        .SingleOrDefaultAsync();

    return Results.Ok(new
    {
        workoutCount = sessions.Count,
        exerciseActivity,
        history,
        effort = new
        {
            contributingCount = observations.Length,
            observations,
        },
    });
});

app.MapGet("/api/sessions/latest", async (WorkoutTrackerDbContext db) =>
{
    var latest = await db.WorkoutSessions
        .Include(ws => ws.PlannedWorkout)
        .OrderByDescending(ws => EF.Property<DateTime>(ws, "CompletedAt"))
        .ThenByDescending(ws => ws.WorkoutSessionId)
        .Select(ws => new
        {
            WorkoutName = ws.WorkoutName ?? (ws.PlannedWorkout != null ? ws.PlannedWorkout.Name : null),
            CompletedAt = EF.Property<DateTime>(ws, "CompletedAt"),
        })
        .FirstOrDefaultAsync();

    if (latest is null)
    {
        return Results.Ok(new { hasSession = false });
    }

    return Results.Ok(new
    {
        hasSession = true,
        workoutName = latest.WorkoutName,
        completedAt = (DateTime?)latest.CompletedAt,
    });
});

static bool TryParseUtcInstant(string? value, out DateTime utc)
{
    utc = default;
    if (string.IsNullOrWhiteSpace(value) ||
        !value.EndsWith('Z') ||
        !DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed))
    {
        return false;
    }

    utc = parsed.UtcDateTime;
    return true;
}

app.MapGet("/api/sessions/{sessionId:guid}", async (Guid sessionId, WorkoutTrackerDbContext db) =>
    await SessionDetailResponseBuilder.BuildAsync(sessionId, db));

app.MapPut("/api/sessions/{sessionId:guid}", async (Guid sessionId, HttpContext context, WorkoutTrackerDbContext db) =>
{
    var session = await db.WorkoutSessions
        .Include(ws => ws.LoggedExercises)
        .FirstOrDefaultAsync(ws => ws.WorkoutSessionId == sessionId);

    if (session is null)
    {
        return Results.Json(new { error = "Session not found." }, statusCode: 404);
    }

    SessionUpdateRequest? body;
    bool setsSpecified;
    try
    {
        using var document = await JsonDocument.ParseAsync(context.Request.Body);
        setsSpecified = document.RootElement.EnumerateObject()
            .Any(property => property.Name.Equals("sets", StringComparison.OrdinalIgnoreCase));
        body = document.RootElement.Deserialize<SessionUpdateRequest>(
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }
    catch (JsonException)
    {
        return Results.Json(new { error = "A JSON request body is required." }, statusCode: 400);
    }
    catch (BadHttpRequestException)
    {
        return Results.Json(new { error = "A JSON request body is required." }, statusCode: 400);
    }
    catch (InvalidOperationException)
    {
        return Results.Json(new { error = "A JSON request body is required." }, statusCode: 400);
    }

    if (body is null)
    {
        return Results.Json(new { error = "A JSON request body is required." }, statusCode: 400);
    }

    var loggedExercises = body.LoggedExercises ?? [];

    if (setsSpecified && body.Sets is not null and not 3 and not 5)
        return Results.Json(new { error = "Sets must be 3 or 5." }, statusCode: 400);

    if (body.OverallEffort is not null && (body.OverallEffort < 1 || body.OverallEffort > 10))
        return Results.Json(new { error = "Overall effort must be between 1 and 10." }, statusCode: 400);

    foreach (var item in loggedExercises)
    {
        if (item.LoggedWeight is { Length: > 100 })
            return Results.Json(new { error = "Logged weight must not exceed 100 characters." }, statusCode: 400);
        if (!string.IsNullOrWhiteSpace(item.LoggedWeight) &&
            WorkoutSummaryCalculator.HasNumericWeightSyntax(item.LoggedWeight) &&
            !WorkoutSummaryCalculator.TryParseWeight(item.LoggedWeight, out _))
            return Results.Json(
                new { error = "Logged weight is outside the supported numeric range or precision." },
                statusCode: 400);

        if (item.Effort is not null && (item.Effort < 1 || item.Effort > 10))
            return Results.Json(new { error = "Effort must be between 1 and 10." }, statusCode: 400);
    }

    var requestedLoggedExerciseIds = loggedExercises.Select(le => le.LoggedExerciseId).ToArray();
    if (requestedLoggedExerciseIds.Distinct().Count() != requestedLoggedExerciseIds.Length)
    {
        return Results.Json(new { error = "Each logged exercise may only be included once." }, statusCode: 400);
    }

    IResult? updateFailure = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync(
            "SELECT id FROM workout_tracker.weekly_summary_revisions WHERE id = 1 FOR UPDATE");
        var sessionToLock = await db.WorkoutSessions
            .Include(ws => ws.LoggedExercises)
            .FirstOrDefaultAsync(ws => ws.WorkoutSessionId == sessionId);

        if (sessionToLock is null)
        {
            return Results.Json(new { error = "Session not found." }, statusCode: 404);
        }

        await WorkoutRecordFactManager.AcquireSessionLocksAsync(db, sessionToLock);

        db.ChangeTracker.Clear();
        var currentSession = await db.WorkoutSessions
            .Include(ws => ws.LoggedExercises)
            .FirstOrDefaultAsync(ws => ws.WorkoutSessionId == sessionId);
        if (currentSession is null)
        {
            return Results.Json(new { error = "Session not found." }, statusCode: 404);
        }

        var sessionLoggedExercises = currentSession.LoggedExercises.ToDictionary(le => le.LoggedExerciseId);
        if (requestedLoggedExerciseIds.Any(id => !sessionLoggedExercises.ContainsKey(id)))
        {
            return Results.Json(
                new { error = "One or more logged exercises are not part of this session." },
                statusCode: 400);
        }

        currentSession.OverallEffort = body.OverallEffort;
        if (setsSpecified)
        {
            currentSession.Sets = body.Sets;
        }
        foreach (var item in loggedExercises)
        {
            var loggedExercise = sessionLoggedExercises[item.LoggedExerciseId];
            loggedExercise.LoggedWeight = string.IsNullOrWhiteSpace(item.LoggedWeight) ? null : item.LoggedWeight;
            loggedExercise.Effort = item.Effort;
        }

        var affectedFacts = await WorkoutRecordFactManager.RefreshSessionContributionsAsync(db, currentSession);
        await WorkoutRecordFactManager.EnqueueReclassificationAsync(db, affectedFacts.ExerciseIds);
        await db.Database.ExecuteSqlRawAsync(
            "UPDATE workout_tracker.weekly_summary_revisions SET revision = revision + 1 WHERE id = 1");
        await db.SaveChangesAsync();
        await WorkoutRecordFactManager.RebuildHeadsAsync(db, [], [affectedFacts.PlannedWorkoutId]);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return null;
    });

    if (updateFailure is not null)
    {
        return updateFailure;
    }

    return await SessionDetailResponseBuilder.BuildAsync(sessionId, db);
});

app.MapDelete("/api/sessions/{sessionId:guid}", async (Guid sessionId, WorkoutTrackerDbContext db) =>
{
    return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync(
            "SELECT id FROM workout_tracker.weekly_summary_revisions WHERE id = 1 FOR UPDATE");
        var sessionToLock = await db.WorkoutSessions
            .Include(ws => ws.LoggedExercises)
            .FirstOrDefaultAsync(ws => ws.WorkoutSessionId == sessionId);

        if (sessionToLock is null)
        {
            return Results.Json(new { error = "Session not found." }, statusCode: 404);
        }

        await WorkoutRecordFactManager.AcquireSessionLocksAsync(db, sessionToLock);

        db.ChangeTracker.Clear();
        var session = await db.WorkoutSessions
            .Include(ws => ws.LoggedExercises)
            .FirstOrDefaultAsync(ws => ws.WorkoutSessionId == sessionId);
        if (session is null)
        {
            return Results.Json(new { error = "Session not found." }, statusCode: 404);
        }

        var affectedFacts = await WorkoutRecordFactManager.RemoveSessionContributionsAsync(db, session);
        db.WorkoutSessions.Remove(session);
        await WorkoutRecordFactManager.EnqueueReclassificationAsync(db, affectedFacts.ExerciseIds);
        await db.Database.ExecuteSqlRawAsync(
            "UPDATE workout_tracker.weekly_summary_revisions SET revision = revision + 1 WHERE id = 1");
        await db.SaveChangesAsync();
        await WorkoutRecordFactManager.RebuildHeadsAsync(db, [], [affectedFacts.PlannedWorkoutId]);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return Results.NoContent();
    });
});

app.MapWeeklyWorkoutGoals();
app.Run();

// Expose Program class for WebApplicationFactory in tests
public partial class Program { }

internal sealed class WorkoutCreateRequest
{
    public string? Name { get; set; }
    public WorkoutExerciseItem[] Exercises { get; set; } = [];
}

internal sealed class WorkoutExerciseItem
{
    public Guid ExerciseId { get; set; }
    public string? TargetReps { get; set; }
    public string? TargetWeight { get; set; }
}

internal sealed class SessionCreateRequest
{
    public Guid? CompletionOperationId { get; set; }
    public int? Sets { get; set; }
    public int? OverallEffort { get; set; }
    public SessionLoggedExerciseItem[] LoggedExercises { get; set; } = [];
}

internal sealed class SessionLoggedExerciseItem
{
    public Guid ExerciseId { get; set; }
    public string? LoggedWeight { get; set; }
    public string? Notes { get; set; }
    public int? Effort { get; set; }
    public int? Sequence { get; set; }
}

internal sealed class SessionUpdateRequest
{
    public int? Sets { get; set; }
    public int? OverallEffort { get; set; }
    public SessionUpdateLoggedExerciseItem[] LoggedExercises { get; set; } = [];
}

internal sealed class SessionUpdateLoggedExerciseItem
{
    public Guid LoggedExerciseId { get; set; }
    public string? LoggedWeight { get; set; }
    public int? Effort { get; set; }
}

internal sealed class ExerciseCreateRequest
{
    public string? Name { get; set; }
    public Guid[] MuscleIds { get; set; } = [];
}

internal sealed class MuscleCreateRequest
{
    public string? Name { get; set; }
}

internal sealed class MuscleUpdateRequest
{
    public string? Name { get; set; }
}

internal sealed record HistoricalExerciseData(Guid ExerciseId, string? LoggedWeight, int? Effort, int? Sequence);

internal sealed record HistoricalSessionData(
    Guid WorkoutSessionId,
    DateTime CompletedAt,
    int? OverallEffort,
    int? Sets,
    List<HistoricalExerciseData> LoggedExercises);

internal sealed record LatestExerciseComparison(
    Guid ExerciseId,
    string? LoggedWeight,
    int? Effort,
    int? Sequence,
    int? Sets,
    DateTime CompletedAt);

internal static class PreviousExerciseDataSelector
{
    internal const int MaxSessionsToScan = 200;

    internal static Dictionary<Guid, LatestExerciseComparison> SelectLatestUsablePerExercise(
        IEnumerable<HistoricalSessionData> sessions,
        ISet<Guid> targetExerciseIds)
    {
        var selected = new Dictionary<Guid, LatestExerciseComparison>();

        foreach (var session in sessions.Take(MaxSessionsToScan))
        {
            foreach (var loggedExercise in session.LoggedExercises)
            {
                if (!targetExerciseIds.Contains(loggedExercise.ExerciseId) ||
                    selected.ContainsKey(loggedExercise.ExerciseId) ||
                    !HasUsableComparisonData(loggedExercise.LoggedWeight, loggedExercise.Effort))
                {
                    continue;
                }

                selected[loggedExercise.ExerciseId] = new LatestExerciseComparison(
                    loggedExercise.ExerciseId,
                    loggedExercise.LoggedWeight,
                    loggedExercise.Effort,
                    loggedExercise.Sequence,
                    session.Sets,
                    session.CompletedAt);
            }

            if (selected.Count == targetExerciseIds.Count)
            {
                break;
            }
        }

        return selected;
    }

    internal static bool HasUsableComparisonData(string? loggedWeight, int? effort) =>
        !string.IsNullOrWhiteSpace(loggedWeight) || effort is not null;
}

internal static class SessionDetailResponseBuilder
{
    internal static async Task<IResult> BuildAsync(Guid sessionId, WorkoutTrackerDbContext db)
    {
        var session = await db.WorkoutSessions
            .Where(ws => ws.WorkoutSessionId == sessionId)
            .Select(ws => new
            {
                ws.WorkoutSessionId,
                ws.PlannedWorkoutId,
                WorkoutName = ws.WorkoutName ?? (ws.PlannedWorkout != null ? ws.PlannedWorkout.Name : null),
                CompletedAt = EF.Property<DateTime>(ws, "CompletedAt"),
                ws.OverallEffort,
                ws.Sets,
                Exercises = ws.LoggedExercises
                    .OrderBy(le => le.Sequence)
                    .Select(le => new
                    {
                        le.LoggedExerciseId,
                        le.ExerciseId,
                        ExerciseName = le.Exercise.Name,
                        le.LoggedWeight,
                        le.Effort,
                    }).ToList(),
            })
            .FirstOrDefaultAsync();

        if (session is null)
        {
            return Results.Json(new { error = "Session not found." }, statusCode: 404);
        }

        var summary = WorkoutSummaryCalculator.Calculate(
            session.Sets,
            session.Exercises.Select(exercise =>
                new WorkoutSummaryInputExercise(exercise.ExerciseId, exercise.LoggedWeight)));
        var recordProjections = await db.ExerciseRecordProjections
            .AsNoTracking()
            .Where(projection => projection.WorkoutSessionId == sessionId)
            .Select(projection => new
            {
                ExerciseId = (Guid?)projection.ExerciseId,
                projection.RecordStatus,
                Weight = projection.RecordWeight,
                IsPending = !db.ExerciseRecordReconciliationStates
                    .Any(state => state.Id == 1 && state.IsInitialScanComplete) ||
                    db.ExerciseRecordReclassificationJobs.Any(job => job.ExerciseId == projection.ExerciseId),
                IsWorkoutTotal = false,
            })
            .Concat(db.WorkoutTotalRecordProjections
                .AsNoTracking()
                .Where(projection => projection.WorkoutSessionId == sessionId)
                .Select(projection => new
                {
                    ExerciseId = (Guid?)null,
                    projection.RecordStatus,
                    Weight = projection.RecordTotalWeight,
                    IsPending = false,
                    IsWorkoutTotal = true,
                }))
            .ToListAsync();
        var exerciseRecordProjections = recordProjections
            .Where(projection => !projection.IsWorkoutTotal && projection.ExerciseId is not null)
            .ToDictionary(projection => projection.ExerciseId!.Value);
        var workoutTotalProjection = recordProjections.SingleOrDefault(projection => projection.IsWorkoutTotal);

        var sessionExerciseIds = session.Exercises.Select(e => e.ExerciseId).ToHashSet();
        var priorSessions = session.PlannedWorkoutId is null
            ? new List<HistoricalSessionData>()
            : await db.WorkoutSessions
                .Where(ws =>
                    ws.PlannedWorkoutId == session.PlannedWorkoutId &&
                    (
                        EF.Property<DateTime>(ws, "CompletedAt") < session.CompletedAt ||
                        (EF.Property<DateTime>(ws, "CompletedAt") == session.CompletedAt &&
                         ws.WorkoutSessionId.CompareTo(sessionId) < 0)
                    ))
                .OrderByDescending(ws => EF.Property<DateTime>(ws, "CompletedAt"))
                .ThenByDescending(ws => ws.WorkoutSessionId)
                .Take(PreviousExerciseDataSelector.MaxSessionsToScan)
                .Select(ws => new HistoricalSessionData(
                    ws.WorkoutSessionId,
                    EF.Property<DateTime>(ws, "CompletedAt"),
                    ws.OverallEffort,
                    ws.Sets,
                    ws.LoggedExercises
                        .Where(le => sessionExerciseIds.Contains(le.ExerciseId))
                        .Select(le => new HistoricalExerciseData(
                            le.ExerciseId,
                            le.LoggedWeight,
                            le.Effort,
                            le.Sequence))
                        .ToList()))
                .ToListAsync();

        var priorSession = priorSessions.FirstOrDefault();
        var previousExercises = PreviousExerciseDataSelector.SelectLatestUsablePerExercise(priorSessions, sessionExerciseIds);

        return Results.Ok(new
        {
            session.WorkoutSessionId,
            session.PlannedWorkoutId,
            session.WorkoutName,
            session.CompletedAt,
            session.OverallEffort,
            session.Sets,
            PreviousOverallEffort = priorSession?.OverallEffort,
            Exercises = session.Exercises.Select(le =>
            {
                // Single-user app: no cross-user access control needed (consistent with features 008 and 013)
                previousExercises.TryGetValue(le.ExerciseId, out var prior);
                exerciseRecordProjections.TryGetValue(le.ExerciseId, out var projection);
                var exerciseRecordStatus = projection is null || projection.IsPending
                    ? "unavailable"
                    : projection.RecordStatus;
                var isRecordWeight =
                    exerciseRecordStatus == "record" &&
                    projection?.Weight is { } recordWeight &&
                    WorkoutSummaryCalculator.TryParseWeight(le.LoggedWeight, out var loggedWeight) &&
                    loggedWeight == recordWeight;
                return new
                {
                    le.LoggedExerciseId,
                    le.ExerciseId,
                    le.ExerciseName,
                    le.LoggedWeight,
                    le.Effort,
                    PreviousWeight = prior?.LoggedWeight,
                    PreviousEffort = prior?.Effort,
                    PreviousSets = prior?.Sets,
                    IsRecordWeight = isRecordWeight,
                    ExerciseRecord = new { Status = exerciseRecordStatus, Weight = projection?.Weight },
                };
            }).ToList(),
            Summary = new
            {
                summary.ExerciseCount,
                summary.CompletedSets,
                summary.TotalReps,
                summary.TotalWeightMoved,
                summary.WeightStatus,
                WorkoutTotalRecord = workoutTotalProjection is null
                    ? new { Status = "unavailable", Weight = (decimal?)null }
                    : new { Status = workoutTotalProjection.RecordStatus, Weight = workoutTotalProjection.Weight },
            },
        });
    }
}

internal static class ExerciseQueryHelper
{
    /// <summary>
    /// Escapes LIKE pattern special characters so the value is matched literally by ILike.
    /// </summary>
    internal static string EscapeLike(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
