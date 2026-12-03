using System;

namespace Jellyfin.Plugin.SoloWatchedCleanup.Models;

/// <summary>
/// One library item that has passed its retention period and is a candidate for cleanup.
/// </summary>
public sealed class PendingItem
{
    /// <summary>
    /// Gets or sets the Jellyfin item id.
    /// </summary>
    public Guid ItemId { get; set; }

    /// <summary>
    /// Gets or sets the display name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the kind of item: "Episode" or "Movie".
    /// </summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the full file path on disk.
    /// </summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the most recent date any user watched this item (UTC).
    /// </summary>
    public DateTime? LastPlayedDate { get; set; }

    /// <summary>
    /// Gets or sets the retention period, in days, that applied to this item.
    /// </summary>
    public int RetentionDays { get; set; }

    /// <summary>
    /// Gets the date after which this item became eligible for deletion (UTC).
    /// </summary>
    public DateTime DeleteAfter => (LastPlayedDate ?? DateTime.UtcNow).AddDays(RetentionDays);

    /// <summary>
    /// Gets or sets the name of the matching qBittorrent torrent, if one was found.
    /// </summary>
    public string? TorrentName { get; set; }

    /// <summary>
    /// Gets or sets the hash of the matching qBittorrent torrent, if one was found.
    /// </summary>
    public string? TorrentHash { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a matching torrent was found in qBittorrent.
    /// </summary>
    public bool HasTorrent { get; set; }

    /// <summary>
    /// Gets or sets the matching torrent's seed ratio, if known.
    /// </summary>
    public double? SeedRatio { get; set; }

    /// <summary>
    /// Gets or sets the matching torrent's seeding time in seconds, if known.
    /// </summary>
    public long? SeedTimeSeconds { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the seeding rule is satisfied
    /// (or does not apply because no torrent was found / qBittorrent is disabled).
    /// </summary>
    public bool SeedRuleMet { get; set; }

    /// <summary>
    /// Gets or sets the reason this item must NOT be deleted this run, or null if it is ready.
    /// </summary>
    public string? BlockedReason { get; set; }

    /// <summary>
    /// Gets a value indicating whether this item is ready to be deleted.
    /// </summary>
    public bool ReadyToDelete => BlockedReason is null;
}
