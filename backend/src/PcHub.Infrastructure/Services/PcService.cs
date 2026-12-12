using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PcHub.Core.Configuration;
using PcHub.Core.Exceptions;
using PcHub.Core.Interfaces;
using PcHub.Core.Models;
using PcHub.Infrastructure.Discord;
using PcHub.Infrastructure.Pc;

namespace PcHub.Infrastructure.Services;

/// <summary>
/// Control of the PC itself, carried out by the agent over the same link as Discord.
/// Clamps input, then maps the agent's error codes and the link's failures onto
/// <see cref="PcFailureKind"/>.
/// </summary>
public class PcService : IPcService
{
    private readonly AgentStateStore Store;
    private readonly IAgentCommandSender Agent;
    private readonly DiscordAgentOptions Options;
    private readonly PcOptions PcSettings;
    private readonly IWakeOnLan WakeOnLan;
    private readonly IHubPower HubPower;
    private readonly ILogger<PcService> Logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="PcService"/> class.
    /// </summary>
    /// <param name="store">The state store.</param>
    /// <param name="agent">The agent command sender.</param>
    /// <param name="options">The agent link options.</param>
    /// <param name="pcOptions">The PC's power settings.</param>
    /// <param name="wakeOnLan">Sends wake packets.</param>
    /// <param name="hubPower">Powers the Pi off, for Goodnight.</param>
    /// <param name="logger">The logger instance.</param>
    public PcService(
        AgentStateStore store,
        IAgentCommandSender agent,
        IOptions<DiscordAgentOptions> options,
        IOptions<PcOptions> pcOptions,
        IWakeOnLan wakeOnLan,
        IHubPower hubPower,
        ILogger<PcService> logger)
    {
        Store = store;
        Agent = agent;
        Options = options.Value;
        PcSettings = pcOptions.Value;
        WakeOnLan = wakeOnLan;
        HubPower = hubPower;
        Logger = logger;
    }

    /// <summary>
    /// Clamps a percentage to 0–100.
    /// </summary>
    /// <param name="value">The requested value.</param>
    /// <returns>The value, within 0–100.</returns>
    public static int ClampPercent(int value) => Math.Clamp(value, 0, 100);

    /// <summary>
    /// Maps a failed response's error onto a typed exception.
    /// </summary>
    /// <param name="error">The agent's error.</param>
    /// <returns>The exception to throw.</returns>
    public static PcCommandException MapError(AgentError? error)
    {
        return error?.Code switch
        {
            AgentErrorCodes.BadRequest => new PcCommandException(PcFailureKind.BadRequest, error.Message),
            AgentErrorCodes.AudioUnavailable => new PcCommandException(PcFailureKind.AudioUnavailable, error.Message),
            AgentErrorCodes.MediaUnavailable => new PcCommandException(PcFailureKind.MediaUnavailable, error.Message),
            AgentErrorCodes.NotFound => new PcCommandException(PcFailureKind.NotFound, error.Message),
            AgentErrorCodes.DisplayUnavailable => new PcCommandException(PcFailureKind.DisplayUnavailable, error.Message),
            AgentErrorCodes.ClipsUnavailable => new PcCommandException(PcFailureKind.ClipsUnavailable, error.Message),
            AgentErrorCodes.Timeout => new PcCommandException(PcFailureKind.Timeout, "The PC did not answer in time."),
            null => new PcCommandException(PcFailureKind.AgentError, "The PC reported an unspecified failure."),
            _ => new PcCommandException(PcFailureKind.AgentError, error.Message)
        };
    }

    /// <inheritdoc />
    public PcStateResponse GetState() => Store.GetPcState();

    /// <inheritdoc />
    public byte[]? GetArtwork(string? version) => Store.GetArtwork(version);

    /// <inheritdoc />
    public byte[]? GetClipThumbnail(string clipId, string? version) => Store.GetClipThumbnail(clipId, version);

    /// <inheritdoc />
    public Task SaveClipAsync(CancellationToken cancellationToken) =>
        ExecuteAsync(new AgentCommand(string.Empty, AgentCommandNames.ClipsSave), cancellationToken);

    /// <inheritdoc />
    public Task SetVoiceEnabledAsync(bool enabled, CancellationToken cancellationToken) =>
        ExecuteAsync(new AgentCommand(string.Empty, AgentCommandNames.VoiceSetEnabled, Value: enabled), cancellationToken);

    /// <inheritdoc />
    public Task ListenForAnswerAsync(string id, CancellationToken cancellationToken)
    {
        RequireId(id, "id");
        return ExecuteAsync(new AgentCommand(string.Empty, AgentCommandNames.VoiceListen, Mode: id), cancellationToken);
    }

    /// <inheritdoc />
    public Task SayAsync(string id, string text, CancellationToken cancellationToken)
    {
        RequireId(id, "id");
        if (string.IsNullOrWhiteSpace(text) || text.Length > 500)
        {
            throw new ArgumentException("Say needs 1–500 characters.", nameof(text));
        }

        return ExecuteAsync(new AgentCommand(string.Empty, AgentCommandNames.VoiceSay, Mode: id, Text: text), cancellationToken);
    }

    /// <inheritdoc />
    public Task CloseAppAsync(string key, CancellationToken cancellationToken)
    {
        RequireId(key, "key");
        return ExecuteAsync(new AgentCommand(string.Empty, AgentCommandNames.AppsClose, Mode: key), cancellationToken);
    }

    /// <inheritdoc />
    public Task CloseBrowserTabAsync(CancellationToken cancellationToken) =>
        ExecuteAsync(new AgentCommand(string.Empty, AgentCommandNames.BrowserCloseTab), cancellationToken);

    /// <inheritdoc />
    public Task OpenAppAsync(string key, CancellationToken cancellationToken)
    {
        RequireId(key, "key");
        return ExecuteAsync(new AgentCommand(string.Empty, AgentCommandNames.AppsOpen, Mode: key), cancellationToken);
    }

    /// <inheritdoc />
    public Task StarClipAsync(string clipId, bool starred, CancellationToken cancellationToken)
    {
        RequireId(clipId, "clipId");
        return ExecuteAsync(new AgentCommand(string.Empty, AgentCommandNames.ClipsStar, Value: starred, ClipId: clipId), cancellationToken);
    }

    /// <inheritdoc />
    public Task UndoClipNameAsync(string clipId, CancellationToken cancellationToken)
    {
        RequireId(clipId, "clipId");
        return ExecuteAsync(new AgentCommand(string.Empty, AgentCommandNames.ClipsUndoName, ClipId: clipId), cancellationToken);
    }

    /// <inheritdoc />
    public Task RetryClipNameAsync(string clipId, CancellationToken cancellationToken)
    {
        RequireId(clipId, "clipId");
        return ExecuteAsync(new AgentCommand(string.Empty, AgentCommandNames.ClipsRetryName, ClipId: clipId), cancellationToken);
    }

    /// <inheritdoc />
    public Task SetVolumeAsync(int volume, CancellationToken cancellationToken) =>
        ExecuteAsync(new AgentCommand(string.Empty, AgentCommandNames.AudioSetVolume, Volume: ClampPercent(volume)), cancellationToken);

    /// <inheritdoc />
    public Task SetMuteAsync(bool mute, CancellationToken cancellationToken) =>
        ExecuteAsync(new AgentCommand(string.Empty, AgentCommandNames.AudioSetMute, Value: mute), cancellationToken);

    /// <inheritdoc />
    public Task SetOutputAsync(string deviceId, CancellationToken cancellationToken)
    {
        RequireId(deviceId, "deviceId");
        return ExecuteAsync(new AgentCommand(string.Empty, AgentCommandNames.AudioSetOutput, DeviceId: deviceId), cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PcAudioSession>> GetSessionsAsync(CancellationToken cancellationToken)
    {
        var response = await ExecuteAsync(new AgentCommand(string.Empty, AgentCommandNames.AudioGetSessions), cancellationToken);
        return (response.Sessions ?? Array.Empty<AudioSessionDto>())
            .Select(s => new PcAudioSession
            {
                Id = s.Id,
                Name = s.Name,
                Volume = s.Volume,
                IsMuted = s.Muted,
                IsActive = s.IsActive
            })
            .ToList();
    }

    /// <inheritdoc />
    public Task SetSessionVolumeAsync(string sessionId, int volume, CancellationToken cancellationToken)
    {
        RequireId(sessionId, "sessionId");
        return ExecuteAsync(
            new AgentCommand(string.Empty, AgentCommandNames.AudioSetSessionVolume, Volume: ClampPercent(volume), SessionId: sessionId),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task SetSessionMuteAsync(string sessionId, bool mute, CancellationToken cancellationToken)
    {
        RequireId(sessionId, "sessionId");
        return ExecuteAsync(
            new AgentCommand(string.Empty, AgentCommandNames.AudioSetSessionMute, Value: mute, SessionId: sessionId),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task PlayPauseAsync(CancellationToken cancellationToken) =>
        ExecuteAsync(new AgentCommand(string.Empty, AgentCommandNames.MediaPlayPause), cancellationToken);

    /// <inheritdoc />
    public Task NextAsync(CancellationToken cancellationToken) =>
        ExecuteAsync(new AgentCommand(string.Empty, AgentCommandNames.MediaNext), cancellationToken);

    /// <inheritdoc />
    public Task PreviousAsync(CancellationToken cancellationToken) =>
        ExecuteAsync(new AgentCommand(string.Empty, AgentCommandNames.MediaPrevious), cancellationToken);

    /// <inheritdoc />
    public async Task WakeAsync(CancellationToken cancellationToken)
    {
        var mac = Pc.WakeOnLan.ParseMac(PcSettings.MacAddress)
                  ?? throw new PcCommandException(PcFailureKind.WakeNotConfigured, "Turn on PC isn't set up on the Pi.");

        if (Store.LinkState == DiscordAgentLinkState.Connected)
        {
            return; // Already on.
        }

        await WakeOnLan.SendAsync(mac, cancellationToken);
        Store.MarkWakeSent();
    }

    /// <inheritdoc />
    public Task LockAsync(CancellationToken cancellationToken) =>
        ExecuteAsync(new AgentCommand(string.Empty, AgentCommandNames.PowerLock), cancellationToken);

    /// <inheritdoc />
    public Task RestartAsync(CancellationToken cancellationToken) =>
        ExecuteAsync(new AgentCommand(string.Empty, AgentCommandNames.PowerRestart), cancellationToken);

    /// <inheritdoc />
    public Task ShutDownAsync(CancellationToken cancellationToken) =>
        ExecuteAsync(new AgentCommand(string.Empty, AgentCommandNames.PowerShutdown), cancellationToken);

    /// <inheritdoc />
    public async Task GoodnightAsync(CancellationToken cancellationToken)
    {
        try
        {
            await ShutDownAsync(cancellationToken);
        }
        catch (PcCommandException ex) when (ex.Kind is PcFailureKind.AgentOffline or PcFailureKind.AgentUnreachable or PcFailureKind.Disabled)
        {
            // Already off, or never on: the Pi still goes to bed.
            Logger.LogInformation("Goodnight: the PC isn't connected ({Kind}); only the Pi powers off", ex.Kind);
        }

        if (!PcSettings.PowerOffPiOnGoodnight)
        {
            return;
        }

        // Not tied to the request: the kiosk gets its answer, shows "Goodnight", and then
        // the Pi goes.
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(0, PcSettings.GoodnightDelaySeconds)));
            await HubPower.PowerOffAsync();
        });
    }

    /// <inheritdoc />
    public Task SetDisplayModeAsync(string mode, CancellationToken cancellationToken)
    {
        if (mode is not (DisplayModes.Both or DisplayModes.MainOnly))
        {
            throw new PcCommandException(PcFailureKind.BadRequest, "mode must be both or mainOnly.");
        }

        return ExecuteAsync(new AgentCommand(string.Empty, AgentCommandNames.DisplaySetMode, Mode: mode), cancellationToken);
    }

    private async Task<ResponseMessage> ExecuteAsync(AgentCommand command, CancellationToken cancellationToken)
    {
        if (!Options.Enabled)
        {
            throw new PcCommandException(PcFailureKind.Disabled, "The PC link is not enabled.");
        }

        ResponseMessage response;
        try
        {
            response = await Agent.SendAsync(command, cancellationToken);
        }
        catch (DiscordAgentException ex)
        {
            // The link's own failures, worded for the PC rather than Discord.
            throw ex.Kind switch
            {
                DiscordFailureKind.AgentOffline => new PcCommandException(
                    PcFailureKind.AgentOffline, "The PC agent isn't running."),
                DiscordFailureKind.Timeout => new PcCommandException(
                    PcFailureKind.Timeout, "The PC did not answer in time."),
                _ => new PcCommandException(
                    PcFailureKind.AgentUnreachable, "The PC is unreachable — it may be asleep or off.")
            };
        }

        if (!response.Ok)
        {
            throw MapError(response.Error);
        }

        return response;
    }

    /// <summary>
    /// Endpoint IDs look like <c>{0.0.0.00000000}.{guid}</c> and app IDs like <c>chrome</c>;
    /// anything long or with control characters is not one.
    /// </summary>
    private static void RequireId(string? id, string name)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 200 || id.Any(char.IsControl))
        {
            throw new PcCommandException(PcFailureKind.BadRequest, $"{name} is required.");
        }
    }
}
