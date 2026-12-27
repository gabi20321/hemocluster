using HemoCluster.Infrastructure.Jobs;

namespace HemoCluster.Api.Background;

internal sealed class LeaseReclaimService(
    ExpiredLeaseReclaimer reclaimer,
    ILogger<LeaseReclaimService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                foreach (var job in await reclaimer.ExecuteAsync(stoppingToken))
                {
                    logger.LogWarning(
                        "Lease of job {JobId} expired on attempt {Attempts}, moved to {Status}",
                        job.Id, job.Attempts, job.Status);
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // an unhandled exception here would stop the whole api, so wait for the next tick instead
                logger.LogError(exception, "Could not reclaim expired leases");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
