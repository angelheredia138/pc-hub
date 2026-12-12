using System.Text.Json;
using PcHubAgent.Local;
using PcHubAgent.Models;
using PcHubAgent.Pc;
using PcHubAgent.Rpc;
using PcHubAgent.State;
using PcHubAgent.Voice;

namespace PcHubAgent;

/// <summary>
/// Executes commands from the Pi against Discord, passes the PC's own commands to
/// <see cref="PcCommandHandler"/>, and builds their responses.
/// <para>
/// Responses carry success or failure only — never state. State reaches the Pi solely
/// through seq-stamped events, so a slow response can never overwrite fresher state.
/// Where Discord's response to a write includes the new values, they are applied to the
/// tracker, which emits the event <em>before</em> this method returns: the Pi therefore
/// sees the change before it sees the command succeed.
/// </para>
/// </summary>
public class AgentCommandHandler
{
    /// <summary>
    /// The per-user volume range Discord enforces. 250 is refused with error 4000.
    /// </summary>
    public const int MaxUserVolume = 200;

    private readonly DiscordSessionService Session;
    private readonly CallStateTracker Tracker;
    private readonly AgentSnapshot Snapshot;
    private readonly PcCommandHandler Pc;
    private readonly ClipCommandHandler Clips;
    private readonly VoiceCommandHandler Voice;
    private readonly ILogger<AgentCommandHandler> Logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="AgentCommandHandler"/> class.
    /// </summary>
    /// <param name="session">The Discord session.</param>
    /// <param name="tracker">The state tracker.</param>
    /// <param name="snapshot">The whole agent's state, for <c>getState</c>.</param>
    /// <param name="pc">The handler for the PC's own commands.</param>
    /// <param name="clips">The handler for GamingAutomation's clip commands.</param>
    /// <param name="voice">The handler for Bobo's voice and app commands.</param>
    /// <param name="logger">The logger instance.</param>
    public AgentCommandHandler(
        DiscordSessionService session,
        CallStateTracker tracker,
        AgentSnapshot snapshot,
        PcCommandHandler pc,
        ClipCommandHandler clips,
        VoiceCommandHandler voice,
        ILogger<AgentCommandHandler> logger)
    {
        Session = session;
        Tracker = tracker;
        Snapshot = snapshot;
        Pc = pc;
        Clips = clips;
        Voice = voice;
        Logger = logger;
    }

    /// <summary>
    /// Clamps a requested volume to Discord's accepted range.
    /// </summary>
    /// <param name="volume">The requested volume.</param>
    /// <returns>The volume, within 0–200.</returns>
    public static int ClampVolume(int volume) => Math.Clamp(volume, 0, MaxUserVolume);

    /// <summary>
    /// Classifies an RPC failure into a stable error code.
    /// </summary>
    /// <param name="exception">The failure.</param>
    /// <returns>The error to send.</returns>
    public static AgentError ClassifyRpcError(DiscordRpcException exception)
    {
        if (exception.IsInvalidUser)
        {
            return new AgentError(AgentErrorCodes.InvalidUser, "That user is not in the current call.", exception.Code);
        }

        // The voice-settings lock's error has never been captured (research §5.5); its
        // documented wording is about a "lock", so match on that until it is seen live.
        if (exception.Command == RpcCommands.SetVoiceSettings
            && exception.RpcMessage.Contains("lock", StringComparison.OrdinalIgnoreCase))
        {
            return new AgentError(AgentErrorCodes.VoiceSettingsLocked, "Another app controls Discord voice settings.", exception.Code);
        }

        return new AgentError(AgentErrorCodes.RpcError, exception.RpcMessage, exception.Code);
    }

    /// <summary>
    /// Executes a command.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The response.</returns>
    public async Task<ResponseMessage> HandleAsync(AgentCommand command, CancellationToken cancellationToken)
    {
        switch (command.Cmd)
        {
            case AgentCommandNames.Ping:
                return Ok(command);

            case AgentCommandNames.GetState:
                return new ResponseMessage(command.Id, true, Snapshot: Snapshot.Take());

            case AgentCommandNames.DismissIncoming:
                // Ignore: the Pi stops ringing and the PC goes quiet. Discord has no decline.
                Session.IgnoreIncomingCall(command.ChannelId);
                return Ok(command);
        }

        // The PC's own commands never wait on Discord.
        if (PcCommandHandler.Handles(command.Cmd))
        {
            return await Pc.HandleAsync(command);
        }

        if (ClipCommandHandler.Handles(command.Cmd))
        {
            return await Clips.HandleAsync(command, cancellationToken);
        }

        if (VoiceCommandHandler.Handles(command.Cmd))
        {
            return Voice.Handle(command);
        }

        var validation = Validate(command);
        if (validation != null)
        {
            return Fail(command, validation);
        }

        var client = Session.ReadyClient;
        if (client == null)
        {
            var state = Tracker.DiscordState;
            return Fail(command, new AgentError(
                AgentErrorCodes.DiscordUnavailable,
                $"Discord is not ready ({state}).",
                DiscordState: state));
        }

        try
        {
            await ExecuteAsync(client, command, cancellationToken);
            return Ok(command);
        }
        catch (DiscordRpcException ex)
        {
            Logger.LogInformation("{Command} refused by Discord: {Code} {Message}", command.Cmd, ex.Code, ex.RpcMessage);
            return Fail(command, ClassifyRpcError(ex));
        }
        catch (TimeoutException ex)
        {
            Logger.LogWarning("{Command} timed out", command.Cmd);
            return Fail(command, new AgentError(AgentErrorCodes.Timeout, ex.Message));
        }
        catch (DiscordRpcDisconnectedException)
        {
            return Fail(command, new AgentError(
                AgentErrorCodes.DiscordUnavailable,
                "The connection to Discord closed.",
                DiscordState: Tracker.DiscordState));
        }
    }

    private async Task ExecuteAsync(DiscordRpcClient client, AgentCommand command, CancellationToken cancellationToken)
    {
        switch (command.Cmd)
        {
            case AgentCommandNames.Answer:
                // force: join even if already in another call — the person tapped Answer.
                await client.SendCommandAsync(
                    RpcCommands.SelectVoiceChannel,
                    new { ChannelId = command.ChannelId, Force = true },
                    cancellationToken);
                break;

            case AgentCommandNames.Leave:
                await client.SendCommandAsync(
                    RpcCommands.SelectVoiceChannel,
                    new { ChannelId = (string?)null, Force = true },
                    cancellationToken);
                break;

            case AgentCommandNames.SetSelfMute:
                ApplyVoiceSettings(await client.SendCommandAsync(
                    RpcCommands.SetVoiceSettings,
                    new { Mute = command.Value!.Value },
                    cancellationToken));
                break;

            case AgentCommandNames.SetSelfDeaf:
                ApplyVoiceSettings(await client.SendCommandAsync(
                    RpcCommands.SetVoiceSettings,
                    new { Deaf = command.Value!.Value },
                    cancellationToken));
                break;

            case AgentCommandNames.SetUserVolume:
                ApplyUserVoiceSettings(command.UserId!, await client.SendCommandAsync(
                    RpcCommands.SetUserVoiceSettings,
                    new { UserId = command.UserId, Volume = ClampVolume(command.Volume!.Value) },
                    cancellationToken));
                break;

            case AgentCommandNames.SetUserMute:
                ApplyUserVoiceSettings(command.UserId!, await client.SendCommandAsync(
                    RpcCommands.SetUserVoiceSettings,
                    new { UserId = command.UserId, Mute = command.Value!.Value },
                    cancellationToken));
                break;
        }
    }

    private void ApplyVoiceSettings(JsonElement response)
    {
        if (RpcPayloads.ParseVoiceSettings(response) is { } settings)
        {
            Tracker.SetVoiceSettings(settings);
        }
    }

    private void ApplyUserVoiceSettings(string userId, JsonElement response)
    {
        double? volume = response.ValueKind == JsonValueKind.Object
                         && response.TryGetProperty("volume", out var volumeElement)
                         && volumeElement.ValueKind == JsonValueKind.Number
            ? volumeElement.GetDouble()
            : null;

        bool? muted = response.ValueKind == JsonValueKind.Object
                      && response.TryGetProperty("mute", out var muteElement)
                      && muteElement.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? muteElement.GetBoolean()
            : null;

        Tracker.ApplyUserVoiceSettings(userId, volume, muted);
    }

    /// <summary>
    /// Checks that a command carries the fields it needs.
    /// </summary>
    /// <returns>The validation error, or null if valid.</returns>
    private static AgentError? Validate(AgentCommand command)
    {
        return command.Cmd switch
        {
            AgentCommandNames.Answer when !IsSnowflake(command.ChannelId) =>
                BadRequest("answer requires a channelId."),
            AgentCommandNames.Leave => null,
            AgentCommandNames.SetSelfMute or AgentCommandNames.SetSelfDeaf when command.Value == null =>
                BadRequest($"{command.Cmd} requires a value."),
            AgentCommandNames.SetUserVolume when !IsSnowflake(command.UserId) || command.Volume == null =>
                BadRequest("setUserVolume requires a userId and a volume."),
            AgentCommandNames.SetUserMute when !IsSnowflake(command.UserId) || command.Value == null =>
                BadRequest("setUserMute requires a userId and a value."),
            AgentCommandNames.Answer or AgentCommandNames.SetSelfMute or AgentCommandNames.SetSelfDeaf
                or AgentCommandNames.SetUserVolume or AgentCommandNames.SetUserMute => null,
            _ => BadRequest($"Unknown command '{command.Cmd}'.")
        };
    }

    private static bool IsSnowflake(string? id)
    {
        return !string.IsNullOrEmpty(id) && id.Length <= 20 && id.All(char.IsAsciiDigit);
    }

    private static AgentError BadRequest(string message) => new(AgentErrorCodes.BadRequest, message);

    private static ResponseMessage Ok(AgentCommand command) => new(command.Id, true);

    private static ResponseMessage Fail(AgentCommand command, AgentError error) => new(command.Id, false, error);
}
