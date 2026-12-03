using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.SoloWatchedCleanup.Models;
using Jellyfin.Plugin.SoloWatchedCleanup.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.SoloWatchedCleanup.Api;

/// <summary>
/// Admin-only API for the "about to be deleted" list and cleanup status.
/// Base route: /Plugins/SoloWatchedCleanup
/// </summary>
[ApiController]
[Route("Plugins/SoloWatchedCleanup")]
[Authorize(Policy = "RequiresElevation")]
public sealed class CleanupController : ControllerBase
{
    private readonly CleanupService _cleanup;

    /// <summary>
    /// Initializes a new instance of the <see cref="CleanupController"/> class.
    /// </summary>
    /// <param name="cleanup">Cleanup service.</param>
    public CleanupController(CleanupService cleanup)
    {
        _cleanup = cleanup;
    }

    /// <summary>
    /// Gets the items found by the most recent scan (the "about to be deleted" list).
    /// GET /Plugins/SoloWatchedCleanup/Pending
    /// </summary>
    /// <returns>The last scanned candidates.</returns>
    [HttpGet("Pending")]
    public ActionResult<IReadOnlyList<PendingItem>> GetPending()
    {
        return Ok(_cleanup.LastPendingItems);
    }

    /// <summary>
    /// Re-scans the library now and returns the fresh "about to be deleted" list.
    /// Nothing is deleted by this endpoint.
    /// POST /Plugins/SoloWatchedCleanup/Refresh
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The fresh candidates.</returns>
    [HttpPost("Refresh")]
    public async Task<ActionResult<IReadOnlyList<PendingItem>>> Refresh(CancellationToken cancellationToken)
    {
        var items = await _cleanup.GetPendingItemsAsync(cancellationToken).ConfigureAwait(false);
        return Ok(items);
    }

    /// <summary>
    /// Gets the last scan time and the summary of the last cleanup run.
    /// GET /Plugins/SoloWatchedCleanup/Status
    /// </summary>
    /// <returns>Status object.</returns>
    [HttpGet("Status")]
    public ActionResult<object> GetStatus()
    {
        return Ok(new
        {
            lastScanAt = _cleanup.LastScanAt,
            pendingCount = _cleanup.LastPendingItems.Count,
            dryRun = Plugin.Instance?.Configuration.DryRun,
            lastRun = _cleanup.LastRun
        });
    }
}
