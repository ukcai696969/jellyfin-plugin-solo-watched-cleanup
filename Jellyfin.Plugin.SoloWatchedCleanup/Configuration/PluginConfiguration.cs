using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.SoloWatchedCleanup.Configuration;

/// <summary>
/// Plugin configuration. Every setting lives here — nothing is hardcoded.
/// All URLs, API keys and passwords are placeholders until Cai fills them in
/// on the plugin's config page (Dashboard &gt; Plugins &gt; Solo Watched Cleanup).
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PluginConfiguration"/> class.
    /// </summary>
    public PluginConfiguration()
    {
        // Defaults are placeholders / safe values only. No real credentials.
        SonarrUrl = "http://sonarr:8989";
        SonarrApiKey = string.Empty;
        SonarrEnabled = true;

        RadarrUrl = "http://radarr:7878";
        RadarrApiKey = string.Empty;
        RadarrEnabled = true;

        QBittorrentUrl = "http://qbittorrent:8080";
        QBittorrentUsername = "admin";
        QBittorrentPassword = string.Empty;
        QBittorrentEnabled = true;

        EpisodeRetentionDays = 14;
        MovieRetentionDays = 30;

        MinSeedRatio = 1.0;
        MinSeedTimeHours = 72;

        // Safe by default: log what WOULD be deleted, delete nothing,
        // until Cai turns dry-run off.
        DryRun = true;
    }

    /// <summary>
    /// Gets or sets a value indicating whether Sonarr integration is enabled.
    /// </summary>
    public bool SonarrEnabled { get; set; }

    /// <summary>
    /// Gets or sets the Sonarr base URL, e.g. http://sonarr:8989.
    /// </summary>
    public string SonarrUrl { get; set; }

    /// <summary>
    /// Gets or sets the Sonarr API key (Settings &gt; General &gt; API Key in Sonarr).
    /// </summary>
    public string SonarrApiKey { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether Radarr integration is enabled.
    /// </summary>
    public bool RadarrEnabled { get; set; }

    /// <summary>
    /// Gets or sets the Radarr base URL, e.g. http://radarr:7878.
    /// </summary>
    public string RadarrUrl { get; set; }

    /// <summary>
    /// Gets or sets the Radarr API key (Settings &gt; General &gt; API Key in Radarr).
    /// </summary>
    public string RadarrApiKey { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether qBittorrent integration is enabled.
    /// </summary>
    public bool QBittorrentEnabled { get; set; }

    /// <summary>
    /// Gets or sets the qBittorrent Web UI base URL, e.g. http://qbittorrent:8080.
    /// </summary>
    public string QBittorrentUrl { get; set; }

    /// <summary>
    /// Gets or sets the qBittorrent Web UI username.
    /// </summary>
    public string QBittorrentUsername { get; set; }

    /// <summary>
    /// Gets or sets the qBittorrent Web UI password.
    /// </summary>
    public string QBittorrentPassword { get; set; }

    /// <summary>
    /// Gets or sets the number of days after an episode was last watched before it is eligible for deletion.
    /// </summary>
    public int EpisodeRetentionDays { get; set; }

    /// <summary>
    /// Gets or sets the number of days after a movie was last watched before it is eligible for deletion.
    /// </summary>
    public int MovieRetentionDays { get; set; }

    /// <summary>
    /// Gets or sets the minimum seed ratio a torrent must reach before its media may be deleted.
    /// A torrent passes the seeding rule when its ratio reaches this OR its seeding time reaches <see cref="MinSeedTimeHours"/>.
    /// Set both this and <see cref="MinSeedTimeHours"/> to 0 to disable the seeding rule.
    /// </summary>
    public double MinSeedRatio { get; set; }

    /// <summary>
    /// Gets or sets the minimum seeding time, in hours, a torrent must reach before its media may be deleted.
    /// A torrent passes the seeding rule when its seeding time reaches this OR its ratio reaches <see cref="MinSeedRatio"/>.
    /// Set both this and <see cref="MinSeedRatio"/> to 0 to disable the seeding rule.
    /// </summary>
    public int MinSeedTimeHours { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether dry-run mode is on. When on, the
    /// scheduled task only logs what it would delete and never unmonitors,
    /// removes torrents, or deletes files.
    /// </summary>
    public bool DryRun { get; set; }
}
