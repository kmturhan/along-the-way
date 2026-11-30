using AlongTheWay.Core.Superchargers;

namespace AlongTheWay.Api.Services;

public sealed class DailySuperchargerWorker(
    SuperchargerIngestionService ingestionService,
    IConfiguration configuration,
    ILogger<DailySuperchargerWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var expectedCount = configuration.GetValue("TeslaIngestion:ExpectedStationCount", 34);
        var retryMinutes = configuration.GetValue("TeslaIngestion:RetryDelayMinutes", 360);
        var schedule = configuration["TeslaIngestion:DailyRunAtLocalTime"] ?? "03:00";
        var timeZoneId = configuration["TeslaIngestion:TimeZoneId"] ?? "Europe/Istanbul";

        if (!TimeOnly.TryParse(schedule, out var runAt))
        {
            throw new InvalidOperationException(
                $"TeslaIngestion:DailyRunAtLocalTime must be a valid time such as '03:00'; received '{schedule}'.");
        }

        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var result = await ingestionService.RunAsync(
                    expectedCount,
                    DateTimeOffset.UtcNow,
                    stoppingToken);

                if (result.MatchesExpectedCount)
                {
                    logger.LogInformation(
                        "Tesla Supercharger sync saved {StationCount} active stations at {FetchedAtUtc}.",
                        result.Snapshot.StationCount,
                        result.Snapshot.FetchedAtUtc);
                }
                else
                {
                    logger.LogWarning(
                        "Tesla Supercharger sync saved all {StationCount} active stations; expected around {ExpectedCount}.",
                        result.Snapshot.StationCount,
                        expectedCount);
                }

                await Task.Delay(GetDelayUntilNextRun(DateTimeOffset.UtcNow, runAt, timeZone), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Tesla Supercharger sync failed; retrying in {RetryMinutes} minutes.", retryMinutes);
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
