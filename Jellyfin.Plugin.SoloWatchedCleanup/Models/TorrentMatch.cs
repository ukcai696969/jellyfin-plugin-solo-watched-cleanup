using System.Collections.Generic;

namespace Jellyfin.Plugin.SoloWatchedCleanup.Models;

/// <summary>
/// A qBittorrent torrent, with the full paths of the files it contains.
/// </summary>
public sealed class TorrentMatch
{
    /// <summary>
    /// Gets or sets the torrent hash.
    /// </summary>
    public string Hash { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the torrent name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the torrent's save path.
    /// </summary>
    public string SavePath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the torrent's seed ratio.
    /// </summary>
    public double Ratio { get; set; }

    /// <summary>
    /// Gets or sets the torrent's total seeding time in seconds.
    /// </summary>
    public long SeedingTimeSeconds { get; set; }

    /// <summary>
    /// Gets or sets the full paths of the files in this torrent.
    /// </summary>
    public IReadOnlyList<string> FilePaths { get; set; } = [];
}
