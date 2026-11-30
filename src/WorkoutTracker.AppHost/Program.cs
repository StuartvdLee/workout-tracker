var builder = DistributedApplication.CreateBuilder(args);

var postgresPassword = builder.AddParameter("postgresPassword", secret: true);

var postgres = builder.AddPostgres("postgres", password: postgresPassword)
    .WithImage("postgres:17")
    .WithLifetime(ContainerLifetime.Persistent)
    .WithDataVolume();

var workoutDb = postgres.AddDatabase("workout-tracker-db", databaseName: "workout_tracker");

var api = builder.AddDotnetProject("api", "../WorkoutTracker.Api/WorkoutTracker.Api.csproj")
    .WithReference(workoutDb)
    .WaitFor(workoutDb);

builder.AddDotnetProject("web", "../WorkoutTracker.Web/WorkoutTracker.Web.csproj")
    .WithExternalHttpEndpoints()
    .WithReference(api)
    .WaitFor(api);

builder.Build().Run();
