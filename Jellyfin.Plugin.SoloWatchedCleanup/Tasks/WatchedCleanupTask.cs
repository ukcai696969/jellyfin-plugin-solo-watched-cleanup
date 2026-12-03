using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.SoloWatchedCleanup.Services;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SoloWatchedCleanup.Tasks;

/// <summary>
/// Scheduled task that runs the watched cleanup once a day.
/// </summary>
public sealed class WatchedCleanupTask : IScheduledTask
{
    private readonly CleanupService _cleanup;
    private readonly ILogger<WatchedCleanupTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="WatchedCleanupTask"/> class.
    /// </summary>
    /// <param name="cleanup">Cleanup service.</param>
    /// <param name="logger">Logger.</param>
    public WatchedCleanupTask(CleanupService cleanup, ILogger<WatchedCleanupTask> logger)
    {
        _cleanup = cleanup;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "Solo Watched Cleanup";

    /// <inheritdoc />
    public string Description => "Deletes watched episodes (default: 14 days after watching) and movies (default: 30 days), unmonitors them in Sonarr/Radarr, and removes the torrent from qBittorrent once the seeding rule is met. Never deletes unwatched or favourited items.";

    /// <inheritdoc />
    public string Category => "Library";

    /// <inheritdoc />
    public string Key => "SoloWatchedCleanup";

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        // Once a day at 03:00.
        return [new TaskTriggerInfo { Type = TaskTriggerInfoType.DailyTrigger, TimeOfDayTicks = TimeSpan.FromHours(3).Ticks }];
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Solo Watched Cleanup task started.");
        var summary = await _cleanup.RunCleanupAsync(progress, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation(
            "Solo Watched Cleanup task finished: {Deleted} deleted, {WouldDelete} would delete (dry-run: {DryRun}), {Blocked} blocked, {Failed} failed.",
            summary.Deleted,
            summary.WouldDelete,
            summary.DryRun,
            summary.Blocked,
            summary.Failed);
    }
}
