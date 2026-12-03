using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.SoloWatchedCleanup.Models;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SoloWatchedCleanup.Services;

/// <summary>
/// Finds watched items past their retention period and cleans them up:
/// unmonitor in Sonarr/Radarr, remove the torrent from qBittorrent once the
/// seeding rule is met, then delete the item from Jellyfin.
/// Never deletes unwatched or favourited items. Dry-run deletes nothing.
/// </summary>
public sealed class CleanupService
{
    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly IUserDataManager _userDataManager;
    private readonly SonarrClient _sonarr;
    private readonly RadarrClient _radarr;
    private readonly QBittorrentClient _qbittorrent;
    private readonly ILogger<CleanupService> _logger;

    private IReadOnlyList<PendingItem> _lastPendingItems = [];
    private DateTime? _lastScanAt;
    private CleanupRunSummary? _lastRun;

    /// <summary>
    /// Initializes a new instance of the <see cref="CleanupService"/> class.
    /// </summary>
    /// <param name="libraryManager">Library manager.</param>
    /// <param name="userManager">User manager.</param>
    /// <param name="userDataManager">User data manager.</param>
    /// <param name="sonarr">Sonarr client.</param>
    /// <param name="radarr">Radarr client.</param>
    /// <param name="qbittorrent">qBittorrent client.</param>
    /// <param name="logger">Logger.</param>
    public CleanupService(
        ILibraryManager libraryManager,
        IUserManager userManager,
        IUserDataManager userDataManager,
        SonarrClient sonarr,
        RadarrClient radarr,
        QBittorrentClient qbittorrent,
        ILogger<CleanupService> logger)
    {
        _libraryManager = libraryManager;
        _userManager = userManager;
        _userDataManager = userDataManager;
        _sonarr = sonarr;
        _radarr = radarr;
        _qbittorrent = qbittorrent;
        _logger = logger;
    }

    /// <summary>
    /// Gets the items found by the most recent scan (the "about to be deleted" list).
    /// </summary>
    public IReadOnlyList<PendingItem> LastPendingItems => _lastPendingItems;

    /// <summary>
    /// Gets when the library was last scanned for candidates.
    /// </summary>
    public DateTime? LastScanAt => _lastScanAt;

    /// <summary>
    /// Gets the summary of the most recent cleanup run, if any.
    /// </summary>
    public CleanupRunSummary? LastRun => _lastRun;

    /// <summary>
    /// Scans the library for watched episodes/movies past their retention period.
    /// Never includes unwatched or favourited items. Does not delete anything.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The candidate items, with seeding info attached.</returns>
    public async Task<IReadOnlyList<PendingItem>> GetPendingItemsAsync(CancellationToken cancellationToken)
    {
        var config = Plugin.Instance!.Configuration;
        var now = DateTime.UtcNow;
        var candidates = new List<PendingItem>();

        // Solo server: check every user on the server. An item only counts as
        // watched when at least one user played it, and it is skipped entirely
        // when any user favourited it.
        var users = _userManager.GetUsers().ToList();

        var kinds = new[]
        {
            (Kind: BaseItemKind.Episode, Label: "Episode", RetentionDays: config.EpisodeRetentionDays),
            (Kind: BaseItemKind.Movie, Label: "Movie", RetentionDays: config.MovieRetentionDays)
        };

        foreach (var (kind, label, retentionDays) in kinds)
        {
            if (retentionDays < 0)
            {
                continue;
            }

            var items = _libraryManager.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = [kind],
                Recursive = true
            });

            foreach (var item in items)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (string.IsNullOrWhiteSpace(item.Path))
                {
                    continue;
                }

                DateTime? lastPlayed = null;
                var played = false;
                var favourited = false;

                foreach (var user in users)
                {
                    var userData = _userDataManager.GetUserData(user, item);
                    if (userData is null)
                    {
                        continue;
                    }

                    if (userData.IsFavorite)
                    {
                        favourited = true;
                    }

                    if (userData.Played && userData.LastPlayedDate is { } playedDate)
                    {
                        played = true;
                        if (lastPlayed is not DateTime prevPlayed || playedDate > prevPlayed)
                        {
                            lastPlayed = playedDate;
                        }
                    }
                }

                // Never delete unwatched or favourited items.
                if (!played || favourited || lastPlayed is null)
                {
                    continue;
                }

                if (now < lastPlayed.Value.AddDays(retentionDays))
                {
                    continue;
                }

                candidates.Add(new PendingItem
                {
                    ItemId = item.Id,
                    Name = item.Name,
                    Kind = label,
                    Path = item.Path,
                    LastPlayedDate = lastPlayed,
                    RetentionDays = retentionDays,
                    SeedRuleMet = true
                });
            }
        }

        // Attach seeding info from qBittorrent. If qBittorrent is enabled but
        // cannot be reached, nothing is deleted this run: we cannot verify the
        // seeding rule, so every candidate is blocked rather than risking a
        // torrent being pulled while it still needs to seed.
        if (config.QBittorrentEnabled && candidates.Count > 0)
        {
            var torrents = await _qbittorrent.ListTorrentsAsync(config, cancellationToken).ConfigureAwait(false);
            if (torrents is null)
            {
                foreach (var candidate in candidates)
                {
                    candidate.BlockedReason = "qBittorrent could not be reached, so the seeding rule cannot be verified.";
                    candidate.SeedRuleMet = false;
                }
            }
            else
            {
                foreach (var candidate in candidates)
                {
                    AttachTorrentInfo(candidate, torrents, config);
                }
            }
        }

        _lastPendingItems = candidates;
        _lastScanAt = now;
        _logger.LogInformation("Solo Watched Cleanup scan found {Count} watched item(s) past retention.", candidates.Count);
        return candidates;
    }

    /// <summary>
    /// Runs one cleanup pass. In dry-run mode it only logs what would be deleted.
    /// </summary>
    /// <param name="progress">Progress reporter.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A summary of the run.</returns>
    public async Task<CleanupRunSummary> RunCleanupAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var config = Plugin.Instance!.Configuration;
        var pending = await GetPendingItemsAsync(cancellationToken).ConfigureAwait(false);
        var ready = pending.Where(p => p.ReadyToDelete).ToList();
        var blocked = pending.Where(p => !p.ReadyToDelete).ToList();

        _logger.LogInformation(
            "Solo Watched Cleanup: {Ready} item(s) ready to delete, {Blocked} blocked, dry-run: {DryRun}.",
            ready.Count,
            blocked.Count,
            config.DryRun);

        foreach (var item in blocked)
        {
            _logger.LogInformation("Blocked: {Kind} {Name} ({Path}) — {Reason}", item.Kind, item.Name, item.Path, item.BlockedReason);
        }

        var summary = new CleanupRunSummary
        {
            RunAt = DateTime.UtcNow,
            DryRun = config.DryRun,
            Candidates = pending.Count,
            Blocked = blocked.Count,
            Deleted = 0,
            Failed = 0
        };

        if (config.DryRun)
        {
            foreach (var item in ready)
            {
                _logger.LogInformation(
                    "[Dry-run] Would delete {Kind} {Name} ({Path}), last watched {LastPlayed:u}, torrent: {Torrent}.",
                    item.Kind,
                    item.Name,
                    item.Path,
                    item.LastPlayedDate,
                    item.HasTorrent ? item.TorrentName : "none");
            }

            summary.WouldDelete = ready.Count;
            _lastRun = summary;
            progress.Report(100);
            return summary;
        }

        var done = 0;
        foreach (var item in ready)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // 1. Unmonitor in Sonarr/Radarr FIRST, so a deleted file is never re-downloaded.
            ExternalActionResult unmonitor;
            if (string.Equals(item.Kind, "Episode", StringComparison.OrdinalIgnoreCase))
            {
                unmonitor = await _sonarr.UnmonitorEpisodeAsync(config, item.Path, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                unmonitor = await _radarr.UnmonitorMovieAsync(config, item.Path, cancellationToken).ConfigureAwait(false);
            }

            if (!unmonitor.Success)
            {
                _logger.LogWarning("Skipping {Kind} {Name}: could not unmonitor it ({Error}).", item.Kind, item.Name, unmonitor.Error);
                summary.Failed++;
                continue;
            }

            // 2. Remove the torrent from qBittorrent (with its data).
            if (item.HasTorrent && !string.IsNullOrEmpty(item.TorrentHash))
            {
                var removed = await _qbittorrent.DeleteTorrentAsync(config, item.TorrentHash, cancellationToken).ConfigureAwait(false);
                if (!removed.Success)
                {
                    _logger.LogWarning("Skipping {Kind} {Name}: could not remove its torrent ({Error}).", item.Kind, item.Name, removed.Error);
                    summary.Failed++;
                    continue;
                }
            }

            // 3. Delete the item from Jellyfin (and its file, if anything is left).
            var jellyfinItem = _libraryManager.GetItemById(item.ItemId);
            if (jellyfinItem is null)
            {
                _logger.LogInformation("{Kind} {Name} is already gone from the library.", item.Kind, item.Name);
                summary.Deleted++;
            }
            else
            {
                try
                {
                    _libraryManager.DeleteItem(jellyfinItem, new DeleteOptions { DeleteFileLocation = true }, false);
                    _logger.LogInformation("Deleted {Kind} {Name} ({Path}).", item.Kind, item.Name, item.Path);
                    summary.Deleted++;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to delete {Kind} {Name} ({Path}) from Jellyfin.", item.Kind, item.Name, item.Path);
                    summary.Failed++;
                }
            }

            done++;
            progress.Report(ready.Count == 0 ? 100 : done * 100.0 / ready.Count);
        }

        _lastRun = summary;
        progress.Report(100);
        _logger.LogInformation(
            "Solo Watched Cleanup finished: {Deleted} deleted, {Failed} failed, {Blocked} blocked.",
            summary.Deleted,
            summary.Failed,
            summary.Blocked);
        return summary;
    }

    private static void AttachTorrentInfo(PendingItem candidate, IReadOnlyList<TorrentMatch> torrents, Jellyfin.Plugin.SoloWatchedCleanup.Configuration.PluginConfiguration config)
    {
        var normalizedPath = SonarrClient.NormalizePath(candidate.Path);

        // Exact file-path match first.
        var match = torrents.FirstOrDefault(t => t.FilePaths.Any(f => string.Equals(f, normalizedPath, StringComparison.OrdinalIgnoreCase)));

        // Fallback: same file name (covers path-mount differences between
        // Jellyfin and qBittorrent, e.g. /data vs /downloads pointing at the same files).
        var fallback = false;
        if (match is null)
        {
            var fileName = Path.GetFileName(normalizedPath);
            match = torrents.FirstOrDefault(t => t.FilePaths.Any(f => string.Equals(Path.GetFileName(f), fileName, StringComparison.OrdinalIgnoreCase)));
            fallback = match is not null;
        }

        if (match is null)
        {
            candidate.HasTorrent = false;
            candidate.SeedRuleMet = true;
            return;
        }

        candidate.HasTorrent = true;
        candidate.TorrentName = match.Name;
        candidate.TorrentHash = match.Hash;
        candidate.SeedRatio = match.Ratio;
        candidate.SeedTimeSeconds = match.SeedingTimeSeconds;

        var ruleDisabled = config.MinSeedRatio <= 0 && config.MinSeedTimeHours <= 0;
        var ratioMet = match.Ratio >= config.MinSeedRatio;
        var timeMet = match.SeedingTimeSeconds >= (long)config.MinSeedTimeHours * 3600;
        candidate.SeedRuleMet = ruleDisabled || ratioMet || timeMet;

        if (fallback)
        {
            // Log it so a wrong-name collision is visible instead of silent.
            // (Logger is instance-level; keep the fallback visible on the item itself too.)
            candidate.TorrentName += " (matched by file name only)";
        }

        if (!candidate.SeedRuleMet)
        {
            candidate.BlockedReason = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "Seeding rule not met for torrent \"{0}\": ratio {1:0.00} (needs {2:0.00}) and seeding time {3}h (needs {4}h).",
                match.Name,
                match.Ratio,
                config.MinSeedRatio,
                match.SeedingTimeSeconds / 3600,
                config.MinSeedTimeHours);
        }
    }

    /// <summary>
    /// Summary of one cleanup run.
    /// </summary>
    public sealed class CleanupRunSummary
    {
        /// <summary>
        /// Gets or sets when the run happened (UTC).
        /// </summary>
        public DateTime RunAt { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the run was a dry run.
        /// </summary>
        public bool DryRun { get; set; }

        /// <summary>
        /// Gets or sets the number of candidates found.
        /// </summary>
        public int Candidates { get; set; }

        /// <summary>
        /// Gets or sets the number of candidates that would have been deleted in a dry run.
        /// </summary>
        public int WouldDelete { get; set; }

        /// <summary>
        /// Gets or sets the number of candidates blocked (e.g. seeding rule not met).
        /// </summary>
        public int Blocked { get; set; }

        /// <summary>
        /// Gets or sets the number of items deleted.
        /// </summary>
        public int Deleted { get; set; }

        /// <summary>
        /// Gets or sets the number of items that failed part of the cleanup and were skipped.
        /// </summary>
        public int Failed { get; set; }
    }
}
