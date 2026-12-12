using Microsoft.Extensions.Logging;
using PcHub.Core.Exceptions;
using PcHub.Core.Interfaces;

namespace PcHub.Infrastructure.Voice;

/// <summary>
/// A Spotify access token for work the hub does on its own, such as "Bobo, pause": the
/// most recently used session's, refreshed when due. The same rules as the controllers:
/// refresh under the session's lock, and only a rejected refresh token ends a session.
/// </summary>
public interface IHubSpotifyToken
{
    /// <summary>
    /// Gets a usable access token.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The token, or null when nobody is signed in to Spotify or it can't be refreshed now.</returns>
    Task<string?> GetAsync(CancellationToken cancellationToken);
}

/// <summary>
/// <see cref="IHubSpotifyToken"/> over the session manager.
/// </summary>
public sealed class HubSpotifyToken : IHubSpotifyToken
{
    private readonly ISessionManager Sessions;
    private readonly ISpotifyAuthService Auth;
    private readonly ILogger<HubSpotifyToken> Logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="HubSpotifyToken"/> class.
    /// </summary>
    /// <param name="sessions">The sessions.</param>
    /// <param name="auth">For refreshing.</param>
    /// <param name="logger">The logger instance.</param>
    public HubSpotifyToken(ISessionManager sessions, ISpotifyAuthService auth, ILogger<HubSpotifyToken> logger)
    {
        Sessions = sessions;
        Auth = auth;
        Logger = logger;
    }

    /// <inheritdoc />
    public async Task<string?> GetAsync(CancellationToken cancellationToken)
    {
        var sessionId = Sessions.LatestSessionId();
        if (sessionId == null)
        {
            return null;
        }

        var tokens = Sessions.GetTokens(sessionId);
        if (tokens == null)
        {
            return null;
        }

        if (!Sessions.IsTokenExpired(sessionId))
        {
            return tokens.AccessToken;
        }

        using var refreshLock = await Sessions.AcquireRefreshLockAsync(sessionId, cancellationToken);
        tokens = Sessions.GetTokens(sessionId);
        if (tokens == null)
        {
            return null;
        }

        if (!Sessions.IsTokenExpired(sessionId))
        {
            return tokens.AccessToken;
        }

        try
        {
            var fresh = await Auth.RefreshTokenAsync(tokens.RefreshToken, cancellationToken);
            Sessions.UpdateTokens(sessionId, fresh);
            return fresh.AccessToken;
        }
        catch (SpotifyAuthException ex) when (ex.IsGrantRejected)
        {
            Logger.LogWarning(ex, "Spotify rejected the refresh token — destroying session");
            Sessions.RemoveSession(sessionId);
            return null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Token refresh for a voice command failed — session left intact");
            return null;
        }
    }
}
