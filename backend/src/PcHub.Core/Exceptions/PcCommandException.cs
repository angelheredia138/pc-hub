namespace PcHub.Core.Exceptions;

/// <summary>
/// Why a command to the PC failed.
/// </summary>
public enum PcFailureKind
{
    /// <summary>The agent link is disabled in configuration.</summary>
    Disabled,

    /// <summary>The agent is not running on the PC.</summary>
    AgentOffline,

    /// <summary>The PC stopped answering: it is asleep or off, or the network dropped.</summary>
    AgentUnreachable,

    /// <summary>The PC did not answer in time.</summary>
    Timeout,

    /// <summary>The request was malformed, or the agent is too old to know the command.</summary>
    BadRequest,

    /// <summary>The PC has no usable output, or Windows refused the change.</summary>
    AudioUnavailable,

    /// <summary>Nothing is playing that the PC's media controls can reach.</summary>
    MediaUnavailable,

    /// <summary>The output or app is gone.</summary>
    NotFound,

    /// <summary>The second monitor isn't set up or connected, or Windows refused.</summary>
    DisplayUnavailable,

    /// <summary>"Turn on PC" isn't set up: no MAC address on the Pi.</summary>
    WakeNotConfigured,

    /// <summary>GamingAutomation isn't running on the PC, or it refused the clip change (the message says why).</summary>
    ClipsUnavailable,

    /// <summary>The agent failed internally.</summary>
    AgentError
}

/// <summary>
/// Thrown when a command to the PC cannot be completed. Each kind maps to its own
/// status code, as <see cref="DiscordAgentException"/>'s do.
/// </summary>
public class PcCommandException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PcCommandException"/> class.
    /// </summary>
    /// <param name="kind">Why the command failed.</param>
    /// <param name="message">A human-readable description, suitable for display.</param>
    public PcCommandException(PcFailureKind kind, string message)
        : base(message)
    {
        Kind = kind;
    }

    /// <summary>
    /// Why the command failed.
    /// </summary>
    public PcFailureKind Kind { get; }
}
