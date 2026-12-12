namespace PcHub.Core.Interfaces;

/// <summary>What a Spotify search result is.</summary>
public enum SpotifyItemKind
{
    /// <summary>An artist (plays their songs).</summary>
    Artist,

    /// <summary>An album.</summary>
    Album,

    /// <summary>One song.</summary>
    Track,

    /// <summary>A playlist.</summary>
    Playlist
}

/// <summary>One thing Spotify can play.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Uri">Its Spotify URI ("spotify:artist:…").</param>
/// <param name="Name">Its name.</param>
/// <param name="Artist">For an album or song: its first artist.</param>
public sealed record SpotifyItem(SpotifyItemKind Kind, string Uri, string Name, string? Artist = null);

/// <summary>
/// Spotify's catalog, for "Bobo, play …": search, playing one thing, shuffle and repeat.
/// </summary>
public interface ISpotifyCatalogService
{
    /// <summary>
    /// Searches Spotify.
    /// </summary>
    /// <param name="accessToken">A user access token.</param>
    /// <param name="query">What to look for (Spotify's query syntax, such as <c>track:x artist:y</c>).</param>
    /// <param name="kinds">Which kinds to look for (artist, album, track).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Spotify's best few of each kind, best first.</returns>
    Task<IReadOnlyList<SpotifyItem>> SearchAsync(
        string accessToken, string query, IReadOnlyCollection<SpotifyItemKind> kinds, CancellationToken cancellationToken);

    /// <summary>
    /// Plays one thing on the active device: an artist, album or playlist from its start, or a song.
    /// </summary>
    /// <param name="accessToken">A user access token.</param>
    /// <param name="item">What to play.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when Spotify accepted it.</returns>
    Task PlayItemAsync(string accessToken, SpotifyItem item, CancellationToken cancellationToken);

    /// <summary>
    /// Turns shuffle on or off.
    /// </summary>
    /// <param name="accessToken">A user access token.</param>
    /// <param name="on">Whether to shuffle.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when Spotify accepted it.</returns>
    Task SetShuffleAsync(string accessToken, bool on, CancellationToken cancellationToken);

    /// <summary>
    /// Sets repeat.
    /// </summary>
    /// <param name="accessToken">A user access token.</param>
    /// <param name="mode"><c>track</c>, <c>context</c> or <c>off</c>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when Spotify accepted it.</returns>
    Task SetRepeatAsync(string accessToken, string mode, CancellationToken cancellationToken);

    /// <summary>
    /// The name of what a context URI names: a playlist, album or artist.
    /// </summary>
    /// <param name="accessToken">A user access token.</param>
    /// <param name="contextUri">A context URI from the playback state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Its kind and name, or null when it can't be read.</returns>
    Task<SpotifyItem?> GetContextAsync(string accessToken, string contextUri, CancellationToken cancellationToken);
}
