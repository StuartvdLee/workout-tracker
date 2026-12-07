using Microsoft.EntityFrameworkCore;
using WorkoutTracker.Infrastructure.Data;

namespace WorkoutTracker.Api;

internal sealed partial class ExerciseRecordReclassificationWorker(
    IServiceScopeFactory serviceScopeFactory,
    ILogger<ExerciseRecordReclassificationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = serviceScopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<WorkoutTrackerDbContext>();
                var processedBatch = await WorkoutRecordFactManager.ProcessNextReclassificationBatchAsync(
                    db,
                    stoppingToken);
                if (!processedBatch)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                LogBatchFailure(logger, exception);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Exercise record reclassification batch failed; the durable job will be retried.")]
    private static partial void LogBatchFailure(
        ILogger<ExerciseRecordReclassificationWorker> logger,
        Exception exception);
}
