using PcHub.Core.Models;

namespace PcHub.Core.Interfaces;

/// <summary>
/// Control of the PC itself, carried out by the agent: master volume, the default
/// output, the per-app mixer, and the media session.
/// </summary>
/// <remarks>
/// Commands throw <see cref="Exceptions.PcCommandException"/> on failure. Their effect
/// arrives through the state, never the return value, except for the mixer's app list,
/// which is fetched on demand.
/// </remarks>
public interface IPcService
{
    /// <summary>Gets the current state.</summary>
    /// <returns>The state.</returns>
    PcStateResponse GetState();

    /// <summary>Gets the current artwork.</summary>
    /// <param name="version">The version in the artwork URL; a stale one finds nothing.</param>
    /// <returns>The JPEG bytes, or null if there's none at that version.</returns>
    byte[]? GetArtwork(string? version);

    /// <summary>Gets a clip's thumbnail.</summary>
    /// <param name="clipId">The clip.</param>
    /// <param name="version">The version in the thumbnail URL; a stale one finds nothing.</param>
    /// <returns>The JPEG bytes, or null if there's none at that version.</returns>
    byte[]? GetClipThumbnail(string clipId, string? version);

    /// <summary>Saves OBS's replay buffer now ("Bobo, clip that"); the usual clip flow follows.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when OBS has started saving.</returns>
    Task SaveClipAsync(CancellationToken cancellationToken);

    /// <summary>Turns listening for "Bobo" on the PC's mic on or off.</summary>
    /// <param name="enabled">Whether to listen.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the agent has it.</returns>
    Task SetVoiceEnabledAsync(bool enabled, CancellationToken cancellationToken);

    /// <summary>
    /// Has the PC listen once more without the wake word, for the answer to Bobo's
    /// question; the answer comes back as a voice event under <paramref name="id"/>.
    /// </summary>
    /// <param name="id">The id the answer comes back under.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the PC has started listening.</returns>
    Task ListenForAnswerAsync(string id, CancellationToken cancellationToken);

    /// <summary>
    /// Bobo says <paramref name="text"/> out loud on the PC.
    /// </summary>
    /// <param name="id">The moment it answers.</param>
    /// <param name="text">What he says.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when he started speaking.</returns>
    Task SayAsync(string id, string text, CancellationToken cancellationToken);

    /// <summary>Closes an app from the PC's allowlist (a site: the browser tab in front).</summary>
    /// <param name="key">The allowlist key.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes once it was asked to close.</returns>
    Task CloseAppAsync(string key, CancellationToken cancellationToken);

    /// <summary>Closes the browser tab in front, if a browser is in front.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes once the tab was closed.</returns>
    Task CloseBrowserTabAsync(CancellationToken cancellationToken);

    /// <summary>Opens an app or site from the agent's allowlist.</summary>
    /// <param name="key">The allowlist key, such as "valorant".</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes once it has been started.</returns>
    Task OpenAppAsync(string key, CancellationToken cancellationToken);

    /// <summary>Stars or unstars a clip: GamingAutomation moves it into or out of its Starred folder.</summary>
    /// <param name="clipId">A <see cref="PcClip.Id"/>.</param>
    /// <param name="starred">True to star.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the file has moved.</returns>
    Task StarClipAsync(string clipId, bool starred, CancellationToken cancellationToken);

    /// <summary>Renames a clip back to the name OBS gave it.</summary>
    /// <param name="clipId">A <see cref="PcClip.Id"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the file is renamed.</returns>
    Task UndoClipNameAsync(string clipId, CancellationToken cancellationToken);

    /// <summary>Listens for a clip's name again; the clip is renamed once it's heard.</summary>
    /// <param name="clipId">A <see cref="PcClip.Id"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the PC has started listening.</returns>
    Task RetryClipNameAsync(string clipId, CancellationToken cancellationToken);

    /// <summary>Sets the master volume.</summary>
    /// <param name="volume">0–100; values outside are clamped.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the PC has applied it.</returns>
    Task SetVolumeAsync(int volume, CancellationToken cancellationToken);

    /// <summary>Mutes or unmutes the PC.</summary>
    /// <param name="mute">True to mute.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the PC has applied it.</returns>
    Task SetMuteAsync(bool mute, CancellationToken cancellationToken);

    /// <summary>Makes an output the default.</summary>
    /// <param name="deviceId">A <see cref="PcAudioOutput.Id"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the PC has switched.</returns>
    Task SetOutputAsync(string deviceId, CancellationToken cancellationToken);

    /// <summary>Lists the apps on the default output.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The apps, those making sound first.</returns>
    Task<IReadOnlyList<PcAudioSession>> GetSessionsAsync(CancellationToken cancellationToken);

    /// <summary>Sets one app's volume.</summary>
    /// <param name="sessionId">A <see cref="PcAudioSession.Id"/>.</param>
    /// <param name="volume">0–100; values outside are clamped.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the PC has applied it.</returns>
    Task SetSessionVolumeAsync(string sessionId, int volume, CancellationToken cancellationToken);

    /// <summary>Mutes or unmutes one app.</summary>
    /// <param name="sessionId">A <see cref="PcAudioSession.Id"/>.</param>
    /// <param name="mute">True to mute.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the PC has applied it.</returns>
    Task SetSessionMuteAsync(string sessionId, bool mute, CancellationToken cancellationToken);

    /// <summary>Toggles play and pause on what the state shows.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the PC has passed it on.</returns>
    Task PlayPauseAsync(CancellationToken cancellationToken);

    /// <summary>Skips forward.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the PC has passed it on.</returns>
    Task NextAsync(CancellationToken cancellationToken);

    /// <summary>Skips back.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the PC has passed it on.</returns>
    Task PreviousAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Turns the PC on with Wake-on-LAN, sent from the Pi. Does nothing if the PC is
    /// already connected.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the packets have been sent.</returns>
    Task WakeAsync(CancellationToken cancellationToken);

    /// <summary>Locks the PC.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the PC has locked.</returns>
    Task LockAsync(CancellationToken cancellationToken);

    /// <summary>Restarts the PC.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the PC has accepted it.</returns>
    Task RestartAsync(CancellationToken cancellationToken);

    /// <summary>Shuts the PC down.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the PC has accepted it.</returns>
    Task ShutDownAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Shuts the PC down if it's on, then powers the Pi off a few seconds later.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes once the PC has accepted (or was already off) and the Pi's power-off is scheduled.</returns>
    Task GoodnightAsync(CancellationToken cancellationToken);

    /// <summary>Shows both monitors, or the main one only.</summary>
    /// <param name="mode"><c>both</c> or <c>mainOnly</c>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when Windows has applied it.</returns>
    Task SetDisplayModeAsync(string mode, CancellationToken cancellationToken);
}
