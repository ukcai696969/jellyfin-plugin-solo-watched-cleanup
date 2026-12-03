namespace Jellyfin.Plugin.SoloWatchedCleanup.Models;

/// <summary>
/// The outcome of one action against an external service (Sonarr, Radarr, qBittorrent).
/// </summary>
public sealed class ExternalActionResult
{
    private ExternalActionResult(bool found, bool success, string? error)
    {
        Found = found;
        Success = success;
        Error = error;
    }

    /// <summary>
    /// Gets a value indicating whether a matching entry was found in the external service.
    /// </summary>
    public bool Found { get; }

    /// <summary>
    /// Gets a value indicating whether the requested action succeeded
    /// (or was unnecessary because nothing was found).
    /// </summary>
    public bool Success { get; }

    /// <summary>
    /// Gets the error message when <see cref="Success"/> is false, otherwise null.
    /// </summary>
    public string? Error { get; }

    /// <summary>
    /// Creates a result for when the service is disabled or not configured.
    /// </summary>
    /// <returns>A successful, not-found result.</returns>
    public static ExternalActionResult NotConfigured() => new(false, true, null);

    /// <summary>
    /// Creates a result for when no matching entry exists in the service.
    /// </summary>
    /// <returns>A successful, not-found result.</returns>
    public static ExternalActionResult NotFound() => new(false, true, null);

    /// <summary>
    /// Creates a successful result.
    /// </summary>
    /// <returns>A successful result.</returns>
    public static ExternalActionResult Ok() => new(true, true, null);

    /// <summary>
    /// Creates a failed result.
    /// </summary>
    /// <param name="error">What went wrong.</param>
    /// <returns>A failed result.</returns>
    public static ExternalActionResult Failed(string error) => new(true, false, error);
}
