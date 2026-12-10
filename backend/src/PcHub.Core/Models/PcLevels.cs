namespace PcHub.Core.Models;

/// <summary>
/// How loud the song Spotify is playing on the PC is right now, for the equalizer
/// behind Bobo. Sent to the screen on <c>/api/pc/levels</c> about 30 times a second while it
/// plays; never stored.
/// </summary>
public sealed class PcLevels
{
    /// <summary>
    /// Each band, 0–100, lowest first.
    /// </summary>
    public required IReadOnlyList<int> Levels { get; init; }
}
