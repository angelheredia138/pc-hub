using PcHubAgent.Models;
using PcHubAgent.State;

namespace PcHubAgent.Local;

/// <summary>
/// <see cref="ISelfMute"/> over the same path the Pi's Mute button takes, so the change
/// reaches the tracker (and the Pi) exactly as a tap on the hub would.
/// </summary>
public sealed class DiscordSelfMute : ISelfMute
{
    private readonly AgentCommandHandler Handler;
    private readonly CallStateTracker Tracker;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordSelfMute"/> class.
    /// </summary>
    /// <param name="handler">Executes the mute command against Discord.</param>
    /// <param name="tracker">The call state: whether there's a call, and the current mute.</param>
    public DiscordSelfMute(AgentCommandHandler handler, CallStateTracker tracker)
    {
        Handler = handler;
        Tracker = tracker;
    }

    /// <inheritdoc />
    public bool InCall => Tracker.CurrentChannelId != null;

    /// <inheritdoc />
    public bool? IsMuted => Tracker.Snapshot().State.VoiceSettings?.Mute;

    /// <inheritdoc />
    public async Task<string?> SetMuteAsync(bool mute, CancellationToken cancellationToken)
    {
        var response = await Handler.HandleAsync(
            new AgentCommand("local-" + Guid.NewGuid().ToString("N"), AgentCommandNames.SetSelfMute, Value: mute),
            cancellationToken);
        return response.Ok ? null : response.Error?.Message ?? "unknown error";
    }
}
