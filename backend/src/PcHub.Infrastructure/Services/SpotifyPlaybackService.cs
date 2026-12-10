using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using PcHub.Core.Constants;
using PcHub.Core.Interfaces;
using PcHub.Core.Models;
using PcHub.Infrastructure.Models;

namespace PcHub.Infrastructure.Services;

/// <summary>
/// Implements Spotify playback control operations using a typed HttpClient.
/// </summary>
public class SpotifyPlaybackService : ISpotifyPlaybackService
{
    /// <summary>
    /// How long an artist image URL stays cached. Artist artwork effectively never
    /// changes, and re-fetching it on every poll was a third of the app's Spotify traffic.
    /// </summary>
    private static readonly TimeSpan ArtistImageCacheDuration = TimeSpan.FromHours(1);

    /// <summary>
    /// How long a failed artist image lookup is remembered, so a transient failure is not
    /// retried on every poll but is not remembered for an hour either.
    /// </summary>
    private static readonly TimeSpan ArtistImageFailureCacheDuration = TimeSpan.FromMinutes(5);

    private const string ArtistImageCacheKeyPrefix = "spotify:artist-image:";

    /// <summary>
    /// Body sent with PUT commands that take no parameters. An empty string is not valid
    /// JSON; Spotify tolerates it today but has no obligation to.
    /// </summary>
    private const string EmptyJsonBody = "{}";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    private readonly HttpClient HttpClient;
    private readonly IMemoryCache Cache;
    private readonly ILogger<SpotifyPlaybackService> Logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="SpotifyPlaybackService"/> class.
    /// </summary>
    /// <param name="httpClient">The HTTP client injected via typed client registration.</param>
    /// <param name="cache">The memory cache used for artist artwork.</param>
    /// <param name="logger">The logger instance.</param>
    public SpotifyPlaybackService(
        HttpClient httpClient,
        IMemoryCache cache,
        ILogger<SpotifyPlaybackService> logger)
    {
        HttpClient = httpClient;
        Cache = cache;
        Logger = logger;
    }

    /// <inheritdoc />
    public async Task PlayAsync(string accessToken, string? deviceId, CancellationToken cancellationToken)
    {
        Logger.LogInformation("Resuming playback");
        await SendCommandAsync(HttpMethod.Put, SpotifyConstants.PlayUrl, accessToken, deviceId, "Resume playback", cancellationToken);
    }

    /// <inheritdoc />
    public async Task PauseAsync(string accessToken, string? deviceId, CancellationToken cancellationToken)
    {
        Logger.LogInformation("Pausing playback");
        await SendCommandAsync(HttpMethod.Put, SpotifyConstants.PauseUrl, accessToken, deviceId, "Pause playback", cancellationToken);
    }

    /// <inheritdoc />
    public async Task SkipNextAsync(string accessToken, string? deviceId, CancellationToken cancellationToken)
    {
        Logger.LogInformation("Skipping to next track");
        await SendCommandAsync(HttpMethod.Post, SpotifyConstants.NextUrl, accessToken, deviceId, "Skip to next track", cancellationToken);
    }

    /// <inheritdoc />
    public async Task SkipPreviousAsync(string accessToken, string? deviceId, CancellationToken cancellationToken)
    {
        Logger.LogInformation("Skipping to previous track");
        await SendCommandAsync(HttpMethod.Post, SpotifyConstants.PreviousUrl, accessToken, deviceId, "Skip to previous track", cancellationToken);
    }

    /// <inheritdoc />
    public async Task SeekAsync(string accessToken, int positionMs, string? deviceId, CancellationToken cancellationToken)
    {
        Logger.LogInformation("Seeking to position {PositionMs}ms", positionMs);
        var url = $"{SpotifyConstants.SeekUrl}?position_ms={positionMs}";
        await SendCommandAsync(HttpMethod.Put, url, accessToken, deviceId, "Seek", cancellationToken);
    }

    /// <inheritdoc />
    public async Task SetVolumeAsync(string accessToken, int volumePercent, string? deviceId, CancellationToken cancellationToken)
    {
        Logger.LogInformation("Setting volume to {VolumePercent}%", volumePercent);
        var url = $"{SpotifyConstants.VolumeUrl}?volume_percent={volumePercent}";
        await SendCommandAsync(HttpMethod.Put, url, accessToken, deviceId, "Set volume", cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ShuffleToggleResponse> ToggleShuffleAsync(string accessToken, string? deviceId, CancellationToken cancellationToken)
    {
        Logger.LogInformation("Toggling shuffle mode");

        var player = await FetchPlayerAsync(accessToken, cancellationToken);
        var currentShuffle = player?.ShuffleState ?? false;
        var newShuffle = !currentShuffle;

        var url = $"{SpotifyConstants.ShuffleUrl}?state={(newShuffle ? "true" : "false")}";
        await SendCommandAsync(HttpMethod.Put, url, accessToken, deviceId, "Toggle shuffle", cancellationToken);

        Logger.LogInformation("Shuffle toggled from {Old} to {New}", currentShuffle, newShuffle);
        return new ShuffleToggleResponse { NewShuffleState = newShuffle };
    }

    /// <inheritdoc />
    public async Task RestartAsync(string accessToken, string? deviceId, CancellationToken cancellationToken)
    {
        Logger.LogInformation("Restarting current track");
        await SeekAsync(accessToken, 0, deviceId, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<PlaybackSnapshotResponse> GetSnapshotAsync(string accessToken, CancellationToken cancellationToken)
    {
        Logger.LogInformation("Getting playback snapshot");

        var player = await FetchPlayerAsync(accessToken, cancellationToken);
        if (player == null)
        {
            return new PlaybackSnapshotResponse();
        }

        return new PlaybackSnapshotResponse
        {
            State = MapPlaybackState(player),
            Track = await MapCurrentTrackAsync(player, accessToken, cancellationToken)
        };
    }

    /// <inheritdoc />
    public async Task<PlaybackStateResponse?> GetPlaybackStateAsync(string accessToken, CancellationToken cancellationToken)
    {
        Logger.LogInformation("Getting playback state");
        var player = await FetchPlayerAsync(accessToken, cancellationToken);
        return player == null ? null : MapPlaybackState(player);
    }

    /// <inheritdoc />
    public async Task<CurrentTrackResponse?> GetCurrentlyPlayingAsync(string accessToken, CancellationToken cancellationToken)
    {
        Logger.LogInformation("Getting currently playing track");
        var player = await FetchPlayerAsync(accessToken, cancellationToken);
        return player == null ? null : await MapCurrentTrackAsync(player, accessToken, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<DeviceListResponse> GetDevicesAsync(string accessToken, CancellationToken cancellationToken)
    {
        Logger.LogInformation("Getting available devices");

        var request = CreateRequest(HttpMethod.Get, SpotifyConstants.DevicesUrl, accessToken);
        var response = await HttpClient.SendAsync(request, cancellationToken);
        await SpotifyResponseGuard.EnsureSuccessAsync(response, "Get devices", Logger, cancellationToken);

        var payload = await response.Content.ReadFromJsonAsync<SpotifyDeviceListDto>(JsonOptions, cancellationToken);

        var devices = (payload?.Devices ?? [])
            .Where(device => device != null)
            .Select(MapDevice)
            .ToList();

        return new DeviceListResponse { Devices = devices };
    }

    /// <inheritdoc />
    public async Task TransferPlaybackAsync(string accessToken, string deviceId, bool play, CancellationToken cancellationToken)
    {
        Logger.LogInformation("Transferring playback to device {DeviceId}", deviceId);

        var body = JsonSerializer.Serialize(new { device_ids = new[] { deviceId }, play });
        var request = CreateRequest(HttpMethod.Put, SpotifyConstants.TransferUrl, accessToken);
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");

        var response = await HttpClient.SendAsync(request, cancellationToken);
        await SpotifyResponseGuard.EnsureSuccessAsync(response, "Transfer playback", Logger, cancellationToken);
    }

    /// <summary>
    /// Fetches Spotify's player state, the single call every read in this service is built on.
    /// </summary>
    /// <returns>The player state, or null when Spotify reports nothing playing (204).</returns>
    private async Task<SpotifyPlayerDto?> FetchPlayerAsync(string accessToken, CancellationToken cancellationToken)
    {
        var request = CreateRequest(HttpMethod.Get, SpotifyConstants.PlayerUrl, accessToken);
        var response = await HttpClient.SendAsync(request, cancellationToken);
        await SpotifyResponseGuard.EnsureSuccessAsync(response, "Get playback state", Logger, cancellationToken);

        if (response.StatusCode == HttpStatusCode.NoContent)
        {
            return null;
        }

        return await response.Content.ReadFromJsonAsync<SpotifyPlayerDto>(JsonOptions, cancellationToken);
    }

    /// <summary>
    /// Maps Spotify's player payload onto the playback state the client consumes.
    /// </summary>
    private static PlaybackStateResponse MapPlaybackState(SpotifyPlayerDto player)
    {
        return new PlaybackStateResponse
        {
            IsPlaying = player.IsPlaying ?? false,
            ShuffleState = player.ShuffleState ?? false,
            ProgressMs = player.ProgressMs ?? 0,
            DurationMs = player.Item?.DurationMs ?? 0,
            ContextUri = player.Context?.Uri,
            Device = player.Device == null ? null : MapDevice(player.Device)
        };
    }

    /// <summary>
    /// Maps a Spotify device onto the response shape the client consumes.
    /// </summary>
    private static DeviceResponse MapDevice(SpotifyDeviceDto device)
    {
        return new DeviceResponse
        {
            Id = device.Id,
            Name = device.Name ?? string.Empty,
            Type = device.Type ?? string.Empty,
            IsActive = device.IsActive ?? false,
            VolumePercent = device.VolumePercent ?? 0,
            SupportsVolume = device.SupportsVolume ?? true
        };
    }

    /// <summary>
    /// Maps the playing item onto the current-track response, resolving artwork.
    /// <para>
    /// Returns null when there is no item — which is what Spotify sends during an ad break,
    /// not an error.
    /// </para>
    /// </summary>
    private async Task<CurrentTrackResponse?> MapCurrentTrackAsync(
        SpotifyPlayerDto player,
        string accessToken,
        CancellationToken cancellationToken)
    {
        var item = player.Item;
        if (item == null)
        {
            return null;
        }

        var primaryArtist = item.Artists?.FirstOrDefault(artist => artist != null);

        var track = new CurrentTrackResponse
        {
            Title = item.Name ?? string.Empty,
            TrackId = item.Id ?? string.Empty,
            DurationMs = item.DurationMs ?? 0,
            ProgressMs = player.ProgressMs ?? 0,

            // Podcast episodes carry a show instead of artists and an album.
            Artist = primaryArtist?.Name ?? item.Show?.Name ?? string.Empty,
            AlbumImageUrl = FirstImageUrl(item.Album?.Images) ?? FirstImageUrl(item.Show?.Images)
        };

        if (!string.IsNullOrEmpty(primaryArtist?.Id))
        {
            track.ArtistImageUrl = await GetArtistImageAsync(primaryArtist.Id, accessToken, cancellationToken);
        }

        return track;
    }

    /// <summary>
    /// Returns the artist's profile image, hitting Spotify at most once per artist per hour.
    /// </summary>
    private async Task<string?> GetArtistImageAsync(string artistId, string accessToken, CancellationToken cancellationToken)
    {
        var cacheKey = ArtistImageCacheKeyPrefix + artistId;
        if (Cache.TryGetValue(cacheKey, out string? cached))
        {
            return cached;
        }

        var imageUrl = await FetchArtistImageAsync(artistId, accessToken, cancellationToken);

        Cache.Set(
            cacheKey,
            imageUrl,
            imageUrl == null ? ArtistImageFailureCacheDuration : ArtistImageCacheDuration);

        return imageUrl;
    }

    /// <summary>
    /// Fetches the artist profile image from the Spotify Artists API.
    /// Artwork is decorative, so any failure degrades to no image rather than failing the request.
    /// </summary>
    private async Task<string?> FetchArtistImageAsync(string artistId, string accessToken, CancellationToken cancellationToken)
    {
        try
        {
            var url = $"{SpotifyConstants.ArtistBaseUrl}/{artistId}";
            var request = CreateRequest(HttpMethod.Get, url, accessToken);
            var response = await HttpClient.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                Logger.LogWarning("Failed to fetch artist image: {StatusCode}", response.StatusCode);
                return null;
            }

            var artist = await response.Content.ReadFromJsonAsync<SpotifyArtistDto>(JsonOptions, cancellationToken);
            return FirstImageUrl(artist?.Images);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Failed to fetch artist image — continuing without it");
            return null;
        }
    }

    /// <summary>
    /// Returns the first usable URL from a Spotify image list.
    /// </summary>
    private static string? FirstImageUrl(IReadOnlyList<SpotifyImageDto>? images)
    {
        return images?.FirstOrDefault(image => !string.IsNullOrEmpty(image?.Url))?.Url;
    }

    /// <summary>
    /// Creates an HttpRequestMessage with bearer auth.
    /// </summary>
    private static HttpRequestMessage CreateRequest(HttpMethod method, string url, string accessToken)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return request;
    }

    /// <summary>
    /// Sends a playback command, optionally targeting a specific device, and translates the response.
    /// </summary>
    private async Task SendCommandAsync(
        HttpMethod method,
        string url,
        string accessToken,
        string? deviceId,
        string operation,
        CancellationToken cancellationToken)
    {
        var request = CreateRequest(method, AppendDeviceId(url, deviceId), accessToken);

        if (method == HttpMethod.Put)
        {
            request.Content = new StringContent(EmptyJsonBody, Encoding.UTF8, "application/json");
        }

        var response = await HttpClient.SendAsync(request, cancellationToken);
        await SpotifyResponseGuard.EnsureSuccessAsync(response, operation, Logger, cancellationToken);
    }

    /// <summary>
    /// Appends the <c>device_id</c> query parameter when a target device was specified.
    /// </summary>
    private static string AppendDeviceId(string url, string? deviceId)
    {
        if (string.IsNullOrEmpty(deviceId))
        {
            return url;
        }

        var separator = url.Contains('?') ? '&' : '?';
        return $"{url}{separator}device_id={Uri.EscapeDataString(deviceId)}";
    }
}
