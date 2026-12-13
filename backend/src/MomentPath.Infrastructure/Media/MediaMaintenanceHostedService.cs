using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MomentPath.Application.Moments;

namespace MomentPath.Infrastructure.Media;

/// <summary>
/// Runs the two media maintenance passes on a schedule (I-37).
/// </summary>
/// <remarks>
/// <para>
/// <strong>A background service rather than a migration, an endpoint or a script</strong>, and each
/// of those was the wrong shape for a different reason. A migration must not read and rewrite
/// megabytes of media inside a transaction. An endpoint would be a way for a request to start an
/// unbounded amount of work, and would need an authorisation story for an operation no user
/// performs. A script is a thing somebody has to remember to run, and the orphan sweep is not a
/// one-off - a process can die between writing a file and committing its row on any day, not only
/// before today.
/// </para>
/// <para>
/// <strong>It is deliberately dull about failure.</strong> Nothing it does is on a request path and
/// nothing depends on it having run, so a pass that throws is logged and the next one is scheduled.
/// A background service that stops the host because a file was locked would turn a tidy-up into an
/// outage, which is the same reasoning the media store's delete path already follows.
/// </para>
/// <para>
/// Each cycle takes its own dependency-injection scope. The stores are scoped, because the database
/// context is, and a long-lived background loop holding one context would accumulate every entity
/// it had ever touched in the change tracker.
/// </para>
/// </remarks>
public sealed class MediaMaintenanceHostedService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    IOptions<MediaMaintenanceOptions> options,
    ILogger<MediaMaintenanceHostedService> logger) : BackgroundService
{
    private readonly MediaMaintenanceOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            // Said out loud rather than passed over in silence. "The stripping pass is disabled" is
            // something somebody reading the log while wondering why a backlog is not shrinking
            // needs to find, and M-06 is not a thing to be quietly switched off.
            logger.LogWarning("Media maintenance is disabled, so no pass will run.");

            return;
        }

        try
        {
            await Task.Delay(_options.StartupDelay, timeProvider, stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                await RunOnceAsync(stoppingToken);

                await Task.Delay(_options.Interval, timeProvider, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // The host is shutting down. Not a failure, and not worth an error in the log.
        }
    }

    /// <summary>One cycle: strip what was never stripped, then sweep what nothing points at.</summary>
    /// <remarks>
    /// <para>
    /// <strong>Stripping runs first, and the honest version of why is "defence in depth".</strong>
    /// Stripping a photograph writes a temporary file beside it and moves it over the original, and
    /// a sweep that ran first could in principle see that file and find no row for it. What
    /// actually prevents it being deleted is the grace period: a rewrite in progress is seconds old
    /// and the sweep will not touch anything younger than an hour. So the order is not what makes
    /// this safe - it is a second reason the case cannot arise, chosen because it costs nothing.
    /// </para>
    /// <para>
    /// Each pass is caught separately, so a stripping failure still lets the sweep run and a sweep
    /// failure does not discard what stripping achieved.
    /// </para>
    /// </remarks>
    private async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();

        var maintenance = scope.ServiceProvider.GetRequiredService<MediaMaintenanceService>();

        try
        {
            await maintenance.StripStoredMediaAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "The media stripping pass failed and will be retried.");
        }

        try
        {
            await maintenance.SweepOrphansAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "The orphan sweep failed and will be retried.");
        }
    }
}
