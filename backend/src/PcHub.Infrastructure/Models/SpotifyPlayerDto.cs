namespace PcHub.Infrastructure.Models;

/// <summary>
/// DTO mirroring Spotify's <c>/me/player</c> response.
/// <para>
/// Every member is nullable on purpose. Spotify legitimately omits fields for podcast
/// episodes, ad breaks and restricted contexts, and a required field is a 500 waiting
/// to happen the first time one of those plays.
/// </para>
/// </summary>
public record SpotifyPlayerDto
{
    /// <summary>The device playback is running on, if any.</summary>
    public SpotifyDeviceDto? Device { get; init; }

    /// <summary>Whether playback is currently active.</summary>
    public bool? IsPlaying { get; init; }

    /// <summary>Whether shuffle is enabled.</summary>
    public bool? ShuffleState { get; init; }

    /// <summary>The repeat mode: <c>off</c>, <c>track</c> or <c>context</c>.</summary>
    public string? RepeatState { get; init; }

    /// <summary>Playback position within the current item, in milliseconds.</summary>
    public int? ProgressMs { get; init; }

    /// <summary>The item being played. Null during ad breaks.</summary>
    public SpotifyTrackDto? Item { get; init; }

    /// <summary>The context playback was started from, such as a playlist.</summary>
    public SpotifyContextDto? Context { get; init; }

    /// <summary>The kind of item playing: <c>track</c>, <c>episode</c>, <c>ad</c> or <c>unknown</c>.</summary>
    public string? CurrentlyPlayingType { get; init; }
}

/// <summary>
/// DTO mirroring a Spotify Connect device.
/// </summary>
public record SpotifyDeviceDto
{
    /// <summary>The device ID. Spotify may withhold this.</summary>
    public string? Id { get; init; }

    /// <summary>The device name.</summary>
    public string? Name { get; init; }

    /// <summary>The device type, such as <c>Computer</c> or <c>Smartphone</c>.</summary>
    public string? Type { get; init; }

    /// <summary>Whether this device is the active one.</summary>
    public bool? IsActive { get; init; }

    /// <summary>Current volume, 0–100. Null for devices that do not report volume.</summary>
    public int? VolumePercent { get; init; }

    /// <summary>Whether the Web API may set this device's volume (false for some phones).</summary>
    public bool? SupportsVolume { get; init; }
}

/// <summary>
/// DTO mirroring Spotify's <c>/me/player/devices</c> response.
/// </summary>
public record SpotifyDeviceListDto
{
    /// <summary>The available devices.</summary>
    public IReadOnlyList<SpotifyDeviceDto>? Devices { get; init; }
}

/// <summary>
/// DTO mirroring the playback context (the playlist or album playback was started from).
/// </summary>
public record SpotifyContextDto
{
    /// <summary>The context URI, for example <c>spotify:playlist:37i9dQ...</c>.</summary>
    public string? Uri { get; init; }

    /// <summary>The context type, for example <c>playlist</c>.</summary>
    public string? Type { get; init; }
}
