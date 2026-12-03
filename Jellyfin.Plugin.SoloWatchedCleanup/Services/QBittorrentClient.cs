using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.SoloWatchedCleanup.Configuration;
using Jellyfin.Plugin.SoloWatchedCleanup.Models;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SoloWatchedCleanup.Services;

/// <summary>
/// Minimal qBittorrent Web API client (api/v2): logs in, lists torrents with their
/// files, and removes a torrent (with its data) once the seeding rule is met.
/// </summary>
public sealed class QBittorrentClient
{
    private readonly ILogger<QBittorrentClient> _logger;
    private readonly CookieContainer _cookies = new();
    private HttpClient _http;
    private bool _loggedIn;

    /// <summary>
    /// Initializes a new instance of the <see cref="QBittorrentClient"/> class.
    /// </summary>
    /// <param name="logger">Logger.</param>
    public QBittorrentClient(ILogger<QBittorrentClient> logger)
    {
        _logger = logger;
        _http = CreateClient();
    }

    /// <summary>
    /// Lists all torrents with the full paths of the files they contain.
    /// Returns null when qBittorrent cannot be reached or login fails.
    /// </summary>
    /// <param name="config">Plugin configuration.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>All torrents, or null on failure.</returns>
    public async Task<IReadOnlyList<TorrentMatch>?> ListTorrentsAsync(
        PluginConfiguration config,
        CancellationToken cancellationToken)
    {
        if (!config.QBittorrentEnabled || string.IsNullOrWhiteSpace(config.QBittorrentUrl))
        {
            return [];
        }

        if (!await EnsureLoggedInAsync(config, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var baseUrl = config.QBittorrentUrl.TrimEnd('/');
        var info = await GetJsonArrayAsync(baseUrl, "/api/v2/torrents/info", cancellationToken).ConfigureAwait(false);
        if (info is null)
        {
            return null;
        }

        var result = new List<TorrentMatch>();
        foreach (var node in info)
        {
            if (node is not JsonObject torrent)
            {
                continue;
            }

            var hash = torrent["hash"]?.GetValue<string>();
            var name = torrent["name"]?.GetValue<string>() ?? string.Empty;
            var savePath = torrent["save_path"]?.GetValue<string>() ?? string.Empty;
            if (string.IsNullOrEmpty(hash))
            {
                continue;
            }

            var files = await GetJsonArrayAsync(baseUrl, "/api/v2/torrents/files?hash=" + hash, cancellationToken).ConfigureAwait(false);
            var filePaths = new List<string>();
            if (files is not null)
            {
                foreach (var fileNode in files)
                {
                    if (fileNode is not JsonObject file)
                    {
                        continue;
                    }

                    var fileName = file["name"]?.GetValue<string>();
                    if (!string.IsNullOrEmpty(fileName))
                    {
                        filePaths.Add(SonarrClient.NormalizePath(savePath + "/" + fileName));
                    }
                }
            }

            result.Add(new TorrentMatch
            {
                Hash = hash,
                Name = name,
                SavePath = savePath,
                Ratio = torrent["ratio"]?.GetValue<double>() ?? 0,
                SeedingTimeSeconds = torrent["seeding_time"]?.GetValue<long>() ?? 0,
                FilePaths = filePaths
            });
        }

        return result;
    }

    /// <summary>
    /// Removes a torrent from qBittorrent, deleting its data files as well.
    /// </summary>
    /// <param name="config">Plugin configuration.</param>
    /// <param name="hash">Torrent hash.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Whether the torrent was removed.</returns>
    public async Task<ExternalActionResult> DeleteTorrentAsync(
        PluginConfiguration config,
        string hash,
        CancellationToken cancellationToken)
    {
        if (!config.QBittorrentEnabled || string.IsNullOrWhiteSpace(config.QBittorrentUrl))
        {
            return ExternalActionResult.NotConfigured();
        }

        if (!await EnsureLoggedInAsync(config, cancellationToken).ConfigureAwait(false))
        {
            return ExternalActionResult.Failed("Could not log in to qBittorrent.");
        }

        try
        {
            var baseUrl = config.QBittorrentUrl.TrimEnd('/');
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["hashes"] = hash,
                ["deleteFiles"] = "true"
            });
            using var response = await _http.PostAsync(baseUrl + "/api/v2/torrents/delete", content, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                // Session expired mid-run: log in once more and retry.
                _loggedIn = false;
                if (await EnsureLoggedInAsync(config, cancellationToken).ConfigureAwait(false))
                {
                    using var retryContent = new FormUrlEncodedContent(new Dictionary<string, string>
                    {
                        ["hashes"] = hash,
                        ["deleteFiles"] = "true"
                    });
                    using var retry = await _http.PostAsync(baseUrl + "/api/v2/torrents/delete", retryContent, cancellationToken).ConfigureAwait(false);
                    if (!retry.IsSuccessStatusCode)
                    {
                        return ExternalActionResult.Failed("qBittorrent delete returned " + retry.StatusCode + ".");
                    }
                }
                else
                {
                    return ExternalActionResult.Failed("Could not log in to qBittorrent.");
                }
            }
            else if (!response.IsSuccessStatusCode)
            {
                return ExternalActionResult.Failed("qBittorrent delete returned " + response.StatusCode + ".");
            }

            _logger.LogInformation("Removed torrent {Hash} from qBittorrent (with data).", hash);
            return ExternalActionResult.Ok();
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Could not reach qBittorrent at {Url}", config.QBittorrentUrl);
            return ExternalActionResult.Failed("Could not reach qBittorrent: " + ex.Message);
        }
        catch (TaskCanceledException ex)
        {
            _logger.LogWarning(ex, "Timed out talking to qBittorrent");
            return ExternalActionResult.Failed("Timed out talking to qBittorrent.");
        }
    }

    private HttpClient CreateClient()
    {
        var handler = new HttpClientHandler { CookieContainer = _cookies };
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
    }

    private async Task<bool> EnsureLoggedInAsync(PluginConfiguration config, CancellationToken cancellationToken)
    {
        if (_loggedIn)
        {
            return true;
        }

        try
        {
            var baseUrl = config.QBittorrentUrl.TrimEnd('/');
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["username"] = config.QBittorrentUsername,
                ["password"] = config.QBittorrentPassword
            });
            using var response = await _http.PostAsync(baseUrl + "/api/v2/auth/login", content, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("qBittorrent login returned {Status}; check the URL, username and password.", response.StatusCode);
                return false;
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!string.Equals(body.Trim(), "Ok.", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning("qBittorrent login failed; check the username and password.");
                return false;
            }

            _loggedIn = true;
            return true;
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Could not reach qBittorrent at {Url}", config.QBittorrentUrl);
            return false;
        }
        catch (TaskCanceledException ex)
        {
            _logger.LogWarning(ex, "Timed out logging in to qBittorrent");
            return false;
        }
    }

    private async Task<JsonArray?> GetJsonArrayAsync(string baseUrl, string path, CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync(baseUrl + path, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            // Session expired; the caller re-logs in on the next ListTorrentsAsync call.
            _loggedIn = false;
            _logger.LogWarning("qBittorrent returned 403 for {Path}; session expired.", path);
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("qBittorrent GET {Path} returned {Status}", path, response.StatusCode);
            return null;
        }

        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return JsonNode.Parse(json) as JsonArray;
    }
}
