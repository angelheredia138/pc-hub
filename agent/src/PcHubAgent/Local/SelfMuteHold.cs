namespace PcHubAgent.Local;

/// <summary>
/// The user's own Discord microphone mute, as <see cref="SelfMuteHold"/> needs it.
/// </summary>
public interface ISelfMute
{
    /// <summary>Whether the user is in a voice call right now.</summary>
    bool InCall { get; }

    /// <summary>Whether the user is self-muted; null if Discord hasn't said.</summary>
    bool? IsMuted { get; }

    /// <summary>
    /// Self-mutes or unmutes.
    /// </summary>
    /// <param name="mute">True to mute.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Null on success, otherwise why it failed.</returns>
    Task<string?> SetMuteAsync(bool mute, CancellationToken cancellationToken);
}

/// <summary>
/// The answers <see cref="SelfMuteHold.BeginAsync"/> gives, sent as-is over the local pipe.
/// </summary>
public static class MuteHoldOutcomes
{
    /// <summary>The user was unmuted and is now muted; the hold puts it back.</summary>
    public const string Muted = "muted";

    /// <summary>The user was already muted; nothing to do or undo.</summary>
    public const string AlreadyMuted = "already-muted";

    /// <summary>Not in a call, so nobody can hear the user anyway.</summary>
    public const string NotInCall = "not-in-call";

    /// <summary>Another hold is active.</summary>
    public const string Busy = "busy";

    /// <summary>Prefix of a failure; the reason follows after a space.</summary>
    public const string Failed = "failed";
}

/// <summary>
/// Mutes the user in Discord for a short while and puts it back afterwards, for
/// GamingAutomation's clip naming: the user says a clip's name into the mic right after
/// saving it, and friends in the call shouldn't hear that.
/// <para>
/// Only what the hold changed is undone: if the user was already muted, it stays muted;
/// if the user unmuted by hand during the hold, nothing is sent at the end.
/// </para>
/// </summary>
public sealed class SelfMuteHold
{
    private readonly ISelfMute Mute;
    private readonly SemaphoreSlim Gate = new(1, 1);
    private bool MutedByHold;

    /// <summary>
    /// Initializes a new instance of the <see cref="SelfMuteHold"/> class.
    /// </summary>
    /// <param name="mute">The user's Discord mute.</param>
    public SelfMuteHold(ISelfMute mute)
    {
        Mute = mute;
    }

    /// <summary>
    /// Mutes the user if they're in a call and not muted already.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>One of <see cref="MuteHoldOutcomes"/>; a failure carries its reason after a space.</returns>
    public async Task<string> BeginAsync(CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            if (MutedByHold)
            {
                return MuteHoldOutcomes.Busy;
            }

            if (!Mute.InCall)
            {
                return MuteHoldOutcomes.NotInCall;
            }

            if (Mute.IsMuted == true)
            {
                return MuteHoldOutcomes.AlreadyMuted;
            }

            var error = await Mute.SetMuteAsync(true, cancellationToken);
            if (error != null)
            {
                return MuteHoldOutcomes.Failed + " " + error;
            }

            MutedByHold = true;
            return MuteHoldOutcomes.Muted;
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>
    /// Ends the hold: unmutes if <see cref="BeginAsync"/> muted and the user is still muted.
    /// Safe to call more than once, and without a hold.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Null if nothing failed, otherwise why the unmute failed.</returns>
    public async Task<string?> EndAsync(CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            if (!MutedByHold)
            {
                return null;
            }

            MutedByHold = false;
            if (Mute.IsMuted == false)
            {
                return null;
            }

            return await Mute.SetMuteAsync(false, cancellationToken);
        }
        finally
        {
            Gate.Release();
        }
    }
}
