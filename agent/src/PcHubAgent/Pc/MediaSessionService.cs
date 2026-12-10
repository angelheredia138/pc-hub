using System.Runtime.InteropServices;
using System.Threading.Channels;
using PcHubAgent.Models;
using PcHubAgent.State;
using Windows.Graphics.Imaging;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace PcHubAgent.Pc;

/// <summary>
/// What's playing on the PC, from any app, through Windows' media sessions: the same
/// source as the media overlay Windows shows when you press a media key.
/// <para>
/// Event-driven like <see cref="CoreAudioService"/>: Windows reports sessions coming and
/// going, the current one changing, and each session's track and play state changing.
/// Those only raise a flag; the loop waits for the burst to settle (a track change sends
/// several), reads the chosen session and hands it to <see cref="PcStateTracker"/>.
/// </para>
/// </summary>
public sealed class MediaSessionService : BackgroundService, IMediaControl
{
    /// <summary>Apps announce a new track in pieces: title first, artwork a moment later.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(250);

    /// <summary>The artwork's longest side, in pixels: crisp on the hub's 64 px tile at 2×, and small on the wire.</summary>
    private const uint ArtworkSize = 192;

    private readonly PcStateTracker Tracker;
    private readonly ILogger<MediaSessionService> Logger;
    private readonly SemaphoreSlim MediaGate = new(1, 1);
    private readonly Channel<bool> Changes = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    private GlobalSystemMediaTransportControlsSessionManager? Manager;
    private List<GlobalSystemMediaTransportControlsSession> Watched = new();
    private GlobalSystemMediaTransportControlsSession? Shown;

    /// <summary>The last artwork encoded, so a play/pause doesn't re-encode it.</summary>
    private (string Key, string Jpeg)? ArtworkCache;

    /// <summary>
    /// Initializes a new instance of the <see cref="MediaSessionService"/> class.
    /// </summary>
    /// <param name="tracker">Where the media state goes.</param>
    /// <param name="logger">The logger instance.</param>
    public MediaSessionService(PcStateTracker tracker, ILogger<MediaSessionService> logger)
    {
        Tracker = tracker;
        Logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();

        try
        {
            Manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            Logger.LogError(ex, "Windows media sessions are unavailable; the hub will only show Spotify");
            return;
        }

        Manager.SessionsChanged += OnSessionsChanged;
        Manager.CurrentSessionChanged += OnCurrentSessionChanged;

        try
        {
            await MediaGate.WaitAsync(stoppingToken);
            try
            {
                WatchSessionsLocked();
            }
            finally
            {
                MediaGate.Release();
            }

            await RefreshAsync();

            while (await Changes.Reader.WaitToReadAsync(stoppingToken))
            {
                Changes.Reader.TryRead(out _);
                await Task.Delay(Settle, stoppingToken);
                Changes.Reader.TryRead(out _);
                await RefreshAsync();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            Manager.SessionsChanged -= OnSessionsChanged;
            Manager.CurrentSessionChanged -= OnCurrentSessionChanged;
            UnwatchSessions();
        }
    }

    /// <inheritdoc />
    public Task PlayPauseAsync() => SendAsync(s => s.TryTogglePlayPauseAsync().AsTask(), "play or pause");

    /// <inheritdoc />
    public Task NextAsync() => SendAsync(s => s.TrySkipNextAsync().AsTask(), "skip");

    /// <inheritdoc />
    public Task PreviousAsync() => SendAsync(s => s.TrySkipPreviousAsync().AsTask(), "go back");

    private async Task SendAsync(Func<GlobalSystemMediaTransportControlsSession, Task<bool>> action, string verb)
    {
        GlobalSystemMediaTransportControlsSession? session;
        await MediaGate.WaitAsync();
        try
        {
            session = Shown;
        }
        finally
        {
            MediaGate.Release();
        }

        if (session == null)
        {
            throw new PcControlException(AgentErrorCodes.MediaUnavailable, "Nothing is playing on the PC.");
        }

        if (!await action(session))
        {
            throw new PcControlException(AgentErrorCodes.MediaUnavailable, $"The app didn't {verb}.");
        }
    }

    private void Signal() => Changes.Writer.TryWrite(true);

    private void OnSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args)
    {
        // Re-subscribing needs the lock; do it on the loop, not on Windows' thread.
        _ = Task.Run(async () =>
        {
            await MediaGate.WaitAsync();
            try
            {
                WatchSessionsLocked();
            }
            finally
            {
                MediaGate.Release();
            }

            Signal();
        });
    }

    private void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args) => Signal();

    private void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) => Signal();

    private void OnPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) => Signal();

    /// <summary>
    /// Subscribes to every session's changes, dropping the old subscriptions first.
    /// </summary>
    private void WatchSessionsLocked()
    {
        UnwatchSessions();
        if (Manager == null)
        {
            return;
        }

        Watched = Manager.GetSessions().ToList();
        foreach (var session in Watched)
        {
            session.MediaPropertiesChanged += OnMediaPropertiesChanged;
            session.PlaybackInfoChanged += OnPlaybackInfoChanged;
        }
    }

    private void UnwatchSessions()
    {
        foreach (var session in Watched)
        {
            try
            {
                session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
                session.PlaybackInfoChanged -= OnPlaybackInfoChanged;
            }
            catch (COMException)
            {
                // The app has already gone.
            }
        }

        Watched = new List<GlobalSystemMediaTransportControlsSession>();
    }

    private async Task RefreshAsync()
    {
        await MediaGate.WaitAsync();
        try
        {
            if (Manager == null)
            {
                return;
            }

            var current = Manager.GetCurrentSession();
            var chosen = MediaModel.Choose(Watched, Watched.FirstOrDefault(s => SameApp(s, current)) ?? current, IsPlaying);
            Shown = chosen;
            Tracker.SetMedia(chosen == null ? null : await ReadAsync(chosen));
        }
        catch (COMException ex)
        {
            // An app closing mid-read. The next event reads again.
            Logger.LogDebug(ex, "Could not read a media session");
        }
        finally
        {
            MediaGate.Release();
        }
    }

    private static bool SameApp(GlobalSystemMediaTransportControlsSession session, GlobalSystemMediaTransportControlsSession? other) =>
        other != null && session.SourceAppUserModelId == other.SourceAppUserModelId;

    private static bool IsPlaying(GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            return session.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        }
        catch (COMException)
        {
            return false;
        }
    }

    private async Task<MediaStateDto?> ReadAsync(GlobalSystemMediaTransportControlsSession session)
    {
        var properties = await session.TryGetMediaPropertiesAsync();
        if (properties == null || string.IsNullOrWhiteSpace(properties.Title))
        {
            // Browsers keep a session for a tab that played something once; with no title
            // there is nothing worth showing.
            return null;
        }

        var playback = session.GetPlaybackInfo();
        var controls = playback?.Controls;
        var appId = session.SourceAppUserModelId;

        return new MediaStateDto(
            AppName(appId),
            properties.Title.Trim(),
            NullIfBlank(properties.Artist),
            NullIfBlank(properties.AlbumTitle),
            playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
            controls?.IsPlayPauseToggleEnabled ?? false,
            controls?.IsNextEnabled ?? false,
            controls?.IsPreviousEnabled ?? false,
            MediaModel.IsSpotify(appId),
            await ArtworkAsync(appId, properties));
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string AppName(string? appId)
    {
        if (!string.IsNullOrWhiteSpace(appId))
        {
            try
            {
                // Windows knows the real name of Store apps and of most installed ones.
                var name = Windows.ApplicationModel.AppInfo.GetFromAppUserModelId(appId)?.DisplayInfo?.DisplayName;
                if (!string.IsNullOrWhiteSpace(name))
                {
                    return name.Trim();
                }
            }
            catch (Exception ex) when (ex is COMException or ArgumentException or UnauthorizedAccessException)
            {
                // Not registered under that ID; fall back to reading the ID itself.
            }
        }

        return MediaModel.AppNameFromId(appId);
    }

    /// <summary>
    /// The artwork, shrunk to a small JPEG and base64-encoded, or null if the app gives none.
    /// </summary>
    private async Task<string?> ArtworkAsync(string? appId, GlobalSystemMediaTransportControlsSessionMediaProperties properties)
    {
        if (properties.Thumbnail == null)
        {
            return null;
        }

        var key = string.Join('\u001f', appId, properties.Title, properties.Artist, properties.AlbumTitle);
        if (ArtworkCache is { } cached && cached.Key == key)
        {
            return cached.Jpeg;
        }

        try
        {
            using var source = await properties.Thumbnail.OpenReadAsync();
            var jpeg = await JpegShrinker.ShrinkAsync(source, ArtworkSize);
            ArtworkCache = (key, jpeg);
            return jpeg;
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or InvalidOperationException or OverflowException)
        {
            // Some apps hand over a thumbnail that isn't there by the time it's read.
            Logger.LogDebug(ex, "Could not read the media artwork");
            return null;
        }
    }
}
