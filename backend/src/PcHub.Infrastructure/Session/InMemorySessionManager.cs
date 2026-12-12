using System.Collections.Concurrent;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PcHub.Core.Configuration;
using PcHub.Core.Interfaces;
using PcHub.Core.Models;

namespace PcHub.Infrastructure.Session;

/// <summary>
/// Session manager for a single-user application. Holds Spotify tokens in memory keyed
/// by a generated session ID, backed by an encrypted on-disk store so a restart or a
/// reboot does not force the user to authenticate again.
/// <para>
/// A session's lifetime is governed by an idle timeout measured in days and is entirely
/// independent of the Spotify access token's one-hour lifetime. The access token expiry
/// decides only <em>when to refresh</em>; it never decides whether the session lives.
/// </para>
/// </summary>
public class InMemorySessionManager : ISessionManager, IHostedService, IDisposable
{
    /// <summary>
    /// How often expired sessions are swept.
    /// </summary>
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Safety margin applied when deciding whether the access token needs refreshing, so
    /// a token does not expire in flight between validation and the actual Spotify call.
    /// </summary>
    private static readonly TimeSpan TokenExpiryMargin = TimeSpan.FromSeconds(60);

    private readonly ConcurrentDictionary<string, SessionEntry> Sessions = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> RefreshLocks = new();
    private readonly IPersistentTokenStore TokenStore;
    private readonly ILogger<InMemorySessionManager> Logger;
    private readonly TimeProvider Clock;
    private readonly TimeSpan IdleTimeout;
    private readonly ITimer CleanupTimer;

    /// <summary>
    /// Initializes a new instance of the <see cref="InMemorySessionManager"/> class.
    /// </summary>
    /// <param name="tokenStore">The durable token store.</param>
    /// <param name="options">The session options.</param>
    /// <param name="logger">The logger instance.</param>
    /// <param name="timeProvider">
    /// The clock. Injected so the lifetime rules — which are measured in days and are
    /// exactly what the one-hour logout bug got wrong — can be tested without waiting.
    /// </param>
    public InMemorySessionManager(
        IPersistentTokenStore tokenStore,
        IOptions<SessionSettings> options,
        ILogger<InMemorySessionManager> logger,
        TimeProvider? timeProvider = null)
    {
        TokenStore = tokenStore;
        Logger = logger;
        Clock = timeProvider ?? TimeProvider.System;
        IdleTimeout = TimeSpan.FromDays(options.Value.IdleTimeoutDays);
        CleanupTimer = Clock.CreateTimer(_ => CleanupExpiredSessions(), null, CleanupInterval, CleanupInterval);
    }

    /// <summary>
    /// The current UTC time according to the injected clock.
    /// </summary>
    private DateTime UtcNow => Clock.GetUtcNow().UtcDateTime;

    /// <summary>
    /// How long the session cookie should live. Kept equal to the session's idle timeout
    /// so the browser's copy and the server's copy expire together.
    /// </summary>
    public TimeSpan CookieLifetime => IdleTimeout;

    /// <inheritdoc />
    public string CreateSession(SpotifyTokenResponse tokens)
    {
        var sessionId = Guid.NewGuid().ToString("N");
        var now = UtcNow;

        Sessions[sessionId] = new SessionEntry
        {
            Tokens = tokens,
            CreatedAt = now,
            AccessTokenExpiresAt = now.AddSeconds(tokens.ExpiresIn),
            LastAccessedAt = now,
            CookieIssuedAt = now
        };

        SchedulePersist();
        return sessionId;
    }

    /// <inheritdoc />
    public SpotifyTokenResponse? GetTokens(string sessionId)
    {
        return Sessions.TryGetValue(sessionId, out var entry) ? entry.Tokens : null;
    }

    /// <inheritdoc />
    public string? LatestSessionId() =>
        Sessions.OrderByDescending(s => s.Value.LastAccessedAt).Select(s => s.Key).FirstOrDefault();

    /// <inheritdoc />
    public void UpdateTokens(string sessionId, SpotifyTokenResponse tokens)
    {
        if (!Sessions.TryGetValue(sessionId, out var entry))
        {
            return;
        }

        var now = UtcNow;
        entry.Tokens = tokens;
        entry.AccessTokenExpiresAt = now.AddSeconds(tokens.ExpiresIn);
        entry.LastAccessedAt = now;

        SchedulePersist();
    }

    /// <inheritdoc />
    public void RemoveSession(string sessionId)
    {
        Sessions.TryRemove(sessionId, out _);
        RefreshLocks.TryRemove(sessionId, out _);
        SchedulePersist();
    }

    /// <inheritdoc />
    public bool IsTokenExpired(string sessionId)
    {
        if (!Sessions.TryGetValue(sessionId, out var entry))
        {
            return true;
        }

        return UtcNow >= entry.AccessTokenExpiresAt - TokenExpiryMargin;
    }

    /// <inheritdoc />
    public bool TouchSession(string sessionId)
    {
        if (!Sessions.TryGetValue(sessionId, out var entry))
        {
            return false;
        }

        var now = UtcNow;
        lock (entry)
        {
            entry.LastAccessedAt = now;

            // Renew only once the cookie is past halfway through its life. Renewing on
            // every request would add a Set-Cookie header to hundreds of poll responses
            // per minute for no benefit.
            if (now - entry.CookieIssuedAt < IdleTimeout / 2)
            {
                return false;
            }

            entry.CookieIssuedAt = now;
            return true;
        }
    }

    /// <inheritdoc />
    public async Task<IDisposable> AcquireRefreshLockAsync(string sessionId, CancellationToken cancellationToken)
    {
        var semaphore = RefreshLocks.GetOrAdd(sessionId, _ => new SemaphoreSlim(1, 1));
        await semaphore.WaitAsync(cancellationToken);
        return new RefreshLock(semaphore);
    }

    /// <summary>
    /// Removes sessions that have sat unused past the idle timeout, along with their
    /// refresh locks. Access token expiry is deliberately not consulted — a session
    /// whose access token expired an hour ago is perfectly healthy and refreshable.
    /// </summary>
    public void CleanupExpiredSessions()
    {
        var now = UtcNow;
        var removedAny = false;

        foreach (var key in Sessions.Keys)
        {
            if (Sessions.TryGetValue(key, out var entry) && now - entry.LastAccessedAt >= IdleTimeout)
            {
                Sessions.TryRemove(key, out _);
                RefreshLocks.TryRemove(key, out _);
                removedAny = true;
                Logger.LogInformation("Removed session idle for longer than {IdleTimeout}", IdleTimeout);
            }
        }

        // Drop locks left behind by sessions removed elsewhere.
        foreach (var key in RefreshLocks.Keys)
        {
            if (!Sessions.ContainsKey(key))
            {
                RefreshLocks.TryRemove(key, out _);
            }
        }

        if (removedAny)
        {
            SchedulePersist();
        }
    }

    /// <summary>
    /// Restores the persisted session, if any, before the first request is served.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var persisted = await TokenStore.LoadAsync(cancellationToken);

        if (persisted == null
            || string.IsNullOrEmpty(persisted.SessionId)
            || string.IsNullOrEmpty(persisted.Tokens.RefreshToken))
        {
            Logger.LogInformation("No persisted session to restore");
            return;
        }

        if (UtcNow - persisted.LastAccessedAt >= IdleTimeout)
        {
            Logger.LogInformation("Persisted session exceeded its idle timeout — discarding");
            await TokenStore.ClearAsync(cancellationToken);
            return;
        }

        Sessions[persisted.SessionId] = new SessionEntry
        {
            Tokens = persisted.Tokens,
            CreatedAt = persisted.CreatedAt,
            AccessTokenExpiresAt = persisted.AccessTokenExpiresAt,
            LastAccessedAt = persisted.LastAccessedAt,

            // The age of the browser's copy of the cookie is unknowable from here, so
            // force a renewal on the first request after startup. The kiosk then leaves
            // every reboot holding a cookie with a full lifetime ahead of it.
            CookieIssuedAt = DateTime.MinValue
        };

        Logger.LogInformation("Restored persisted session created at {CreatedAt}", persisted.CreatedAt);
    }

    /// <summary>
    /// Flushes the current session to durable storage on shutdown.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await PersistAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Failed to flush session on shutdown");
        }
    }

    /// <summary>
    /// Queues a durable write without making callers wait on disk I/O. Failures are
    /// logged and swallowed: losing persistence costs one login, whereas throwing from
    /// a session mutation would fail the request that triggered it.
    /// </summary>
    private void SchedulePersist()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await PersistAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Failed to persist session");
            }
        });
    }

    /// <summary>
    /// Writes the most recently used session to durable storage, or clears the store when
    /// there is nothing left to persist. This is a single-user appliance, so exactly one
    /// session is worth keeping.
    /// </summary>
    private async Task PersistAsync(CancellationToken cancellationToken)
    {
        var newest = Sessions
            .OrderByDescending(pair => pair.Value.LastAccessedAt)
            .Select(pair => (SessionId: pair.Key, Entry: pair.Value))
            .FirstOrDefault();

        if (newest.SessionId == null)
        {
            await TokenStore.ClearAsync(cancellationToken);
            return;
        }

        await TokenStore.SaveAsync(
            new PersistedSession
            {
                SessionId = newest.SessionId,
                Tokens = newest.Entry.Tokens,
                CreatedAt = newest.Entry.CreatedAt,
                AccessTokenExpiresAt = newest.Entry.AccessTokenExpiresAt,
                LastAccessedAt = newest.Entry.LastAccessedAt
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        CleanupTimer.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Releases a per-session refresh lock exactly once, however many times it is disposed.
    /// </summary>
    private sealed class RefreshLock : IDisposable
    {
        private SemaphoreSlim? Semaphore;

        public RefreshLock(SemaphoreSlim semaphore)
        {
            Semaphore = semaphore;
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref Semaphore, null)?.Release();
        }
    }
}
