using AlongTheWay.Core.Superchargers;

namespace AlongTheWay.Api.Services;

public sealed class DailyStationIngestionWorker(
    IEnumerable<IStationSource> sources,
    IStationRepository repository,
    IConfiguration configuration,
    ILogger<DailyStationIngestionWorker> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var sourceTasks = sources
            .Select(source => RunSourceAsync(source, stoppingToken))
            .ToArray();
        return Task.WhenAll(sourceTasks);
    }

    private async Task RunSourceAsync(IStationSource source, CancellationToken stoppingToken)
    {
        var section = configuration.GetSection($"StationIngestion:Sources:{source.SourceId}");
        if (!section.GetValue("Enabled", true))
        {
            logger.LogInformation("Station source {SourceId} is disabled.", source.SourceId);
            return;
        }

        var expectedCount = section.GetValue<int?>("ExpectedStationCount");
        var retryMinutes = section.GetValue("RetryDelayMinutes", 360);
        var schedule = section["DailyRunAtLocalTime"] ?? "03:00";
        var timeZoneId = section["TimeZoneId"] ?? "Europe/Istanbul";
        if (!TimeOnly.TryParse(schedule, out var runAt))
        {
            throw new InvalidOperationException(
                $"StationIngestion:Sources:{source.SourceId}:DailyRunAtLocalTime must be a valid time such as '03:00'; received '{schedule}'.");
        }

        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        var ingestion = new StationIngestionService(source, repository);

        while (!stoppingToken.IsCancellationRequested)
        {
            var attemptedAtUtc = DateTimeOffset.UtcNow;
            try
            {
                await repository.RecordSourceAttemptAsync(
                    source.SourceId,
                    attemptedAtUtc,
                    stoppingToken);
                var result = await ingestion.RunAsync(
                    expectedCount,
                    attemptedAtUtc,
                    stoppingToken);

                if (result.MatchesExpectedCount is false)
                {
                    logger.LogWarning(
                        "Station source {SourceId} saved {StationCount} active stations; expected around {ExpectedCount}.",
                        source.SourceId,
                        result.Snapshot.StationCount,
                        expectedCount);
                }
                else
                {
                    logger.LogInformation(
                        "Station source {SourceId} saved {StationCount} active stations at {FetchedAtUtc}.",
                        source.SourceId,
                        result.Snapshot.StationCount,
                        result.Snapshot.FetchedAtUtc);
                }

                await Task.Delay(GetDelayUntilNextRun(DateTimeOffset.UtcNow, runAt, timeZone), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(
                    exception,
                    "Station source {SourceId} sync failed; retrying in {RetryMinutes} minutes.",
                    source.SourceId,
                    retryMinutes);
                try
                {
                    var httpStatusCode = exception is HttpRequestException requestException &&
                        requestException.StatusCode is { } statusCode
                        ? (int?)statusCode
                        : null;
                    await repository.RecordSourceFailureAsync(
                        source.SourceId,
                        attemptedAtUtc,
                        exception.GetType().Name,
                        httpStatusCode,
                        stoppingToken);
                }
                catch (Exception statusException) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(
                        statusException,
                        "Could not update status for station source {SourceId}.",
                        source.SourceId);
                }

                await Task.Delay(TimeSpan.FromMinutes(retryMinutes), stoppingToken);
            }
        }
    }

    private static TimeSpan GetDelayUntilNextRun(
        DateTimeOffset nowUtc,
        TimeOnly runAt,
        TimeZoneInfo timeZone)
    {
        var nowLocal = TimeZoneInfo.ConvertTime(nowUtc, timeZone);
        var nextLocal = nowLocal.Date.Add(runAt.ToTimeSpan());
        if (nextLocal <= nowLocal.DateTime)
        {
            nextLocal = nextLocal.AddDays(1);
        }

        var nextUtc = TimeZoneInfo.ConvertTimeToUtc(
            DateTime.SpecifyKind(nextLocal, DateTimeKind.Unspecified),
            timeZone);
        return nextUtc - nowUtc.UtcDateTime;
    }
}
