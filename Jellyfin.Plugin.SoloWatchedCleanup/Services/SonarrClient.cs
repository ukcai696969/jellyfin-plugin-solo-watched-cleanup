using System;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.SoloWatchedCleanup.Configuration;
using Jellyfin.Plugin.SoloWatchedCleanup.Models;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SoloWatchedCleanup.Services;

/// <summary>
/// Minimal Sonarr API (v3) client: finds the episode for a file on disk and unmonitors it
/// so Sonarr never re-downloads it, then removes the episode-file record.
/// </summary>
public sealed class SonarrClient
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly ILogger<SonarrClient> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="SonarrClient"/> class.
    /// </summary>
    /// <param name="logger">Logger.</param>
    public SonarrClient(ILogger<SonarrClient> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Unmonitors the episode that owns <paramref name="mediaPath"/> and removes its
    /// episode-file record from Sonarr.
    /// </summary>
    /// <param name="config">Plugin configuration.</param>
    /// <param name="mediaPath">Full path of the media file on disk.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Whether a matching episode was found and whether the action succeeded.</returns>
    public async Task<ExternalActionResult> UnmonitorEpisodeAsync(
        PluginConfiguration config,
        string mediaPath,
        CancellationToken cancellationToken)
    {
        if (!config.SonarrEnabled
            || string.IsNullOrWhiteSpace(config.SonarrUrl)
            || string.IsNullOrWhiteSpace(config.SonarrApiKey))
        {
            _logger.LogDebug("Sonarr is disabled or not configured; skipping unmonitor for {Path}", mediaPath);
            return ExternalActionResult.NotConfigured();
        }

        try
        {
            var baseUrl = config.SonarrUrl.TrimEnd('/');

            var series = await GetJsonArrayAsync(baseUrl, config.SonarrApiKey, "/api/v3/series", cancellationToken).ConfigureAwait(false);
            if (series is null)
            {
                return ExternalActionResult.Failed("Could not list series from Sonarr.");
            }

            // Find the series whose root path is the longest prefix of the media path.
            JsonObject? bestSeries = null;
            var bestLength = -1;
            foreach (var node in series)
            {
                if (node is not JsonObject s)
                {
                    continue;
                }

                var seriesPath = s["path"]?.GetValue<string>();
                if (string.IsNullOrEmpty(seriesPath))
                {
                    continue;
                }

                var normalized = NormalizePath(seriesPath);
                if (NormalizePath(mediaPath).StartsWith(normalized, StringComparison.OrdinalIgnoreCase)
                    && normalized.Length > bestLength)
                {
                    bestSeries = s;
                    bestLength = normalized.Length;
                }
            }

            if (bestSeries is null)
            {
                _logger.LogInformation("No Sonarr series matches {Path}; nothing to unmonitor.", mediaPath);
                return ExternalActionResult.NotFound();
            }

            var seriesId = bestSeries["id"]?.GetValue<int>();
            if (seriesId is null)
            {
                return ExternalActionResult.Failed("Sonarr series had no id.");
            }

            var episodes = await GetJsonArrayAsync(
                baseUrl,
                config.SonarrApiKey,
                "/api/v3/episode?seriesId=" + seriesId.Value + "&includeEpisodeFile=true",
                cancellationToken).ConfigureAwait(false);
            if (episodes is null)
            {
                return ExternalActionResult.Failed("Could not list episodes from Sonarr.");
            }

            JsonObject? match = null;
            JsonObject? matchFile = null;
            foreach (var node in episodes)
            {
                if (node is not JsonObject ep)
                {
                    continue;
                }

                if (ep["episodeFile"] is not JsonObject file)
                {
                    continue;
                }

                var filePath = file["path"]?.GetValue<string>();
                if (string.IsNullOrEmpty(filePath))
                {
                    continue;
                }

                if (string.Equals(NormalizePath(filePath), NormalizePath(mediaPath), StringComparison.OrdinalIgnoreCase))
                {
                    match = ep;
                    matchFile = file;
                    break;
                }
            }

            if (match is null || matchFile is null)
            {
                _logger.LogInformation("No Sonarr episode file matches {Path}; nothing to unmonitor.", mediaPath);
                return ExternalActionResult.NotFound();
            }

            var episodeId = match["id"]?.GetValue<int>();
            var episodeFileId = matchFile["id"]?.GetValue<int>();
            if (episodeId is null || episodeFileId is null)
            {
                return ExternalActionResult.Failed("Sonarr episode or episode file had no id.");
            }

            // Unmonitor the episode (PUT the full episode resource with monitored=false).
            match["monitored"] = false;
            var putOk = await PutJsonAsync(
                baseUrl,
                config.SonarrApiKey,
                "/api/v3/episode/" + episodeId.Value,
                match.ToJsonString(),
                cancellationToken).ConfigureAwait(false);
            if (!putOk)
            {
                return ExternalActionResult.Failed("Failed to unmonitor episode " + episodeId.Value + " in Sonarr.");
            }

            // Remove the episode-file record (the file itself is deleted by Jellyfin/qBittorrent).
            var deleteOk = await DeleteAsync(
                baseUrl,
                config.SonarrApiKey,
                "/api/v3/episodefile/" + episodeFileId.Value,
                cancellationToken).ConfigureAwait(false);
            if (!deleteOk)
            {
                return ExternalActionResult.Failed("Unmonitored episode " + episodeId.Value + " but failed to delete its episode-file record in Sonarr.");
            }

            _logger.LogInformation("Unmonitored Sonarr episode {EpisodeId} and removed episode file {EpisodeFileId} for {Path}", episodeId.Value, episodeFileId.Value, mediaPath);
            return ExternalActionResult.Ok();
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Could not reach Sonarr at {Url}", config.SonarrUrl);
            return ExternalActionResult.Failed("Could not reach Sonarr: " + ex.Message);
        }
        catch (TaskCanceledException ex)
        {
            _logger.LogWarning(ex, "Timed out talking to Sonarr");
            return ExternalActionResult.Failed("Timed out talking to Sonarr.");
        }
    }

    internal static string NormalizePath(string path) => path.Replace('\\', '/').TrimEnd('/');

    private async Task<JsonArray?> GetJsonArrayAsync(string baseUrl, string apiKey, string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, baseUrl + path);
        request.Headers.Add("X-Api-Key", apiKey);
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Sonarr GET {Path} returned {Status}", path, response.StatusCode);
            return null;
        }

        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return JsonNode.Parse(json) as JsonArray;
    }

    private async Task<bool> PutJsonAsync(string baseUrl, string apiKey, string path, string json, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, baseUrl + path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        request.Headers.Add("X-Api-Key", apiKey);
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Sonarr PUT {Path} returned {Status}", path, response.StatusCode);
            return false;
        }

        return true;
    }

    private async Task<bool> DeleteAsync(string baseUrl, string apiKey, string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, baseUrl + path);
        request.Headers.Add("X-Api-Key", apiKey);
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Sonarr DELETE {Path} returned {Status}", path, response.StatusCode);
            return false;
        }

        return true;
    }
}
