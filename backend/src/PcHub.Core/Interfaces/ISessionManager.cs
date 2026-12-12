using PcHub.Core.Models;

namespace PcHub.Core.Interfaces;

/// <summary>
/// Defines the contract for managing user sessions and their associated Spotify tokens.
/// </summary>
public interface ISessionManager
{
    /// <summary>
    /// Creates a new session and stores the provided tokens.
    /// </summary>
    /// <param name="tokens">The Spotify tokens to store.</param>
    /// <returns>The generated session ID.</returns>
    string CreateSession(SpotifyTokenResponse tokens);

    /// <summary>
    /// Retrieves the stored tokens for a given session ID.
    /// </summary>
    /// <param name="sessionId">The session identifier.</param>
    /// <returns>The stored token response, or null if not found.</returns>
    SpotifyTokenResponse? GetTokens(string sessionId);

    /// <summary>
    /// The most recently used session, for work the hub does on its own (voice commands)
    /// rather than for a request carrying a cookie. Null when nobody is signed in.
    /// </summary>
    /// <returns>The session id, or null.</returns>
    string? LatestSessionId();

    /// <summary>
    /// Updates the stored tokens for an existing session (e.g., after a token refresh).
    /// </summary>
    /// <param name="sessionId">The session identifier.</param>
    /// <param name="tokens">The updated token response.</param>
    void UpdateTokens(string sessionId, SpotifyTokenResponse tokens);

    /// <summary>
    /// Removes a session and its associated tokens.
    /// </summary>
    /// <param name="sessionId">The session identifier to remove.</param>
    void RemoveSession(string sessionId);

    /// <summary>
    /// Checks whether the access token for a given session is expired or near expiry.
    /// </summary>
    /// <param name="sessionId">The session identifier.</param>
    /// <returns>True if the token is expired or near expiry.</returns>
    bool IsTokenExpired(string sessionId);

    /// <summary>
    /// Records that a session has been used, extending its idle timeout, and reports
    /// whether its cookie is due for a sliding renewal.
    /// </summary>
    /// <param name="sessionId">The session identifier.</param>
    /// <returns>
    /// True if the caller should re-issue the session cookie. Returns true only once per
    /// renewal threshold, so a polling client does not receive a <c>Set-Cookie</c> header
    /// on hundreds of responses per minute.
    /// </returns>
    bool TouchSession(string sessionId);

    /// <summary>
    /// Acquires the exclusive per-session refresh lock.
    /// <para>
    /// The client issues several authenticated requests in parallel on every sync. Without
    /// this lock, all of them observe the token as expired at the same instant and each
    /// calls Spotify's token endpoint independently — racing to overwrite each other's
    /// results. Callers must re-check <see cref="IsTokenExpired"/> inside the lock and
    /// reuse the winner's token if the race was already won.
    /// </para>
    /// </summary>
    /// <param name="sessionId">The session identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A handle that releases the lock when disposed.</returns>
    Task<IDisposable> AcquireRefreshLockAsync(string sessionId, CancellationToken cancellationToken);
}
