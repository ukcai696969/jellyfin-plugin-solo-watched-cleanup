using System;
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
/// Minimal Radarr API (v3) client: finds the movie for a file on disk and unmonitors it
/// so Radarr never re-downloads it, then removes the movie-file record.
/// </summary>
public sealed class RadarrClient
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly ILogger<RadarrClient> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="RadarrClient"/> class.
    /// </summary>
    /// <param name="logger">Logger.</param>
    public RadarrClient(ILogger<RadarrClient> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Unmonitors the movie that owns <paramref name="mediaPath"/> and removes its
    /// movie-file record from Radarr.
    /// </summary>
    /// <param name="config">Plugin configuration.</param>
    /// <param name="mediaPath">Full path of the media file on disk.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Whether a matching movie was found and whether the action succeeded.</returns>
    public async Task<ExternalActionResult> UnmonitorMovieAsync(
        PluginConfiguration config,
        string mediaPath,
        CancellationToken cancellationToken)
    {
        if (!config.RadarrEnabled
            || string.IsNullOrWhiteSpace(config.RadarrUrl)
            || string.IsNullOrWhiteSpace(config.RadarrApiKey))
        {
            _logger.LogDebug("Radarr is disabled or not configured; skipping unmonitor for {Path}", mediaPath);
            return ExternalActionResult.NotConfigured();
        }

        try
        {
            var baseUrl = config.RadarrUrl.TrimEnd('/');

            var movies = await GetJsonArrayAsync(baseUrl, config.RadarrApiKey, "/api/v3/movie", cancellationToken).ConfigureAwait(false);
            if (movies is null)
            {
                return ExternalActionResult.Failed("Could not list movies from Radarr.");
            }

            JsonObject? match = null;
            JsonObject? matchFile = null;
            foreach (var node in movies)
            {
                if (node is not JsonObject movie)
                {
                    continue;
                }

                if (movie["movieFile"] is not JsonObject file)
                {
                    continue;
                }

                var filePath = file["path"]?.GetValue<string>();
                if (string.IsNullOrEmpty(filePath))
                {
                    continue;
                }

                if (string.Equals(SonarrClient.NormalizePath(filePath), SonarrClient.NormalizePath(mediaPath), StringComparison.OrdinalIgnoreCase))
                {
                    match = movie;
                    matchFile = file;
                    break;
                }
            }

            if (match is null || matchFile is null)
            {
                _logger.LogInformation("No Radarr movie file matches {Path}; nothing to unmonitor.", mediaPath);
                return ExternalActionResult.NotFound();
            }

            var movieId = match["id"]?.GetValue<int>();
            var movieFileId = matchFile["id"]?.GetValue<int>();
            if (movieId is null || movieFileId is null)
            {
                return ExternalActionResult.Failed("Radarr movie or movie file had no id.");
            }

            // Unmonitor the movie (PUT the full movie resource with monitored=false).
            // The movie itself stays in Radarr, just unmonitored, so it is never re-downloaded.
            match["monitored"] = false;
            var putOk = await PutJsonAsync(
                baseUrl,
                config.RadarrApiKey,
                "/api/v3/movie/" + movieId.Value,
                match.ToJsonString(),
                cancellationToken).ConfigureAwait(false);
            if (!putOk)
            {
                return ExternalActionResult.Failed("Failed to unmonitor movie " + movieId.Value + " in Radarr.");
            }

            // Remove the movie-file record (the file itself is deleted by Jellyfin/qBittorrent).
            var deleteOk = await DeleteAsync(
                baseUrl,
                config.RadarrApiKey,
                "/api/v3/moviefile/" + movieFileId.Value,
                cancellationToken).ConfigureAwait(false);
            if (!deleteOk)
            {
                return ExternalActionResult.Failed("Unmonitored movie " + movieId.Value + " but failed to delete its movie-file record in Radarr.");
            }

            _logger.LogInformation("Unmonitored Radarr movie {MovieId} and removed movie file {MovieFileId} for {Path}", movieId.Value, movieFileId.Value, mediaPath);
            return ExternalActionResult.Ok();
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Could not reach Radarr at {Url}", config.RadarrUrl);
            return ExternalActionResult.Failed("Could not reach Radarr: " + ex.Message);
        }
        catch (TaskCanceledException ex)
        {
            _logger.LogWarning(ex, "Timed out talking to Radarr");
            return ExternalActionResult.Failed("Timed out talking to Radarr.");
        }
    }

    private async Task<JsonArray?> GetJsonArrayAsync(string baseUrl, string apiKey, string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, baseUrl + path);
        request.Headers.Add("X-Api-Key", apiKey);
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Radarr GET {Path} returned {Status}", path, response.StatusCode);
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
            _logger.LogWarning("Radarr PUT {Path} returned {Status}", path, response.StatusCode);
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
            _logger.LogWarning("Radarr DELETE {Path} returned {Status}", path, response.StatusCode);
            return false;
        }

        return true;
    }
}
