using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PcHub.Core.Exceptions;
using PcHub.Core.Interfaces;
using PcHub.Core.Models;
using PcHub.Infrastructure.Discord;

namespace PcHub.Infrastructure.Phone;

/// <summary>
/// Plays the phone's sounds on the PC, through the agent: a ding when a text arrives, a
/// ringtone while a call rings. Watches the same phone events the screens do, so it
/// needs nothing from the phone bridge. A PC that is off or asleep just misses the sound.
/// </summary>
public sealed class PhoneSoundForwarder : BackgroundService
{
    /// <summary>How long the agent gets to answer; a sound that late is no use anyway.</summary>
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(3);

    private readonly IPhoneNotificationHub Hub;
    private readonly IAgentCommandSender Agent;
    private readonly IHubSettingsStore Settings;
    private readonly ILogger<PhoneSoundForwarder> Logger;
    private readonly PhoneSoundDecider Decider = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="PhoneSoundForwarder"/> class.
    /// </summary>
    /// <param name="hub">The phone's notifications.</param>
    /// <param name="agent">The PC agent.</param>
    /// <param name="settings">The hub's settings, for the PC sounds switch.</param>
    /// <param name="logger">The logger instance.</param>
    public PhoneSoundForwarder(
        IPhoneNotificationHub hub,
        IAgentCommandSender agent,
        IHubSettingsStore settings,
        ILogger<PhoneSoundForwarder> logger)
    {
        Hub = hub;
        Agent = agent;
        Settings = settings;
        Logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var subscription = Hub.Subscribe();
        try
        {
            await foreach (var phoneEvent in subscription.Events.ReadAllAsync(stoppingToken))
            {
                var sound = Decider.SoundFor(phoneEvent);
                if (sound is null)
                {
                    continue;
                }

                // A stop always goes through, so turning sounds off mid-ring can't leave it ringing.
                if (sound != PhoneSoundDecider.Stop && !Settings.Get().PcSounds)
                {
                    continue;
                }

                await SendAsync(sound, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    private async Task SendAsync(string sound, CancellationToken stoppingToken)
    {
        var command = sound == PhoneSoundDecider.Stop
            ? new AgentCommand(string.Empty, AgentCommandNames.SoundStop)
            : new AgentCommand(string.Empty, AgentCommandNames.SoundPlay, Mode: sound);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        timeout.CancelAfter(SendTimeout);
        try
        {
            var response = await Agent.SendAsync(command, timeout.Token);
            if (!response.Ok)
            {
                Logger.LogInformation("The PC didn't play the {Sound} sound: {Code}", sound, response.Error?.Code);
            }
        }
        catch (DiscordAgentException ex)
        {
            // The PC is off, asleep or its agent isn't running: nothing to hear it on.
            Logger.LogDebug("No PC for the {Sound} sound: {Kind}", sound, ex.Kind);
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            Logger.LogDebug("The PC didn't answer the {Sound} sound in time", sound);
        }
    }
}

/// <summary>
/// Which sound, if any, a phone event makes. Kept apart from the forwarder so it can be
/// tested without a link.
/// </summary>
internal sealed class PhoneSoundDecider
{
    /// <summary>Not a sound: stop the ring.</summary>
    internal const string Stop = "stop";

    /// <summary>Notifications remembered for spotting a repeat; more than a day of texts.</summary>
    private const int MaxRemembered = 200;

    private readonly Dictionary<uint, string> LastBodies = new();
    private uint? RingingId;

    /// <summary>
    /// The sound for an event: a <see cref="SoundNames"/> value, <see cref="Stop"/>, or null for silence.
    /// </summary>
    /// <param name="phoneEvent">The event.</param>
    /// <returns>The sound, or null.</returns>
    public string? SoundFor(PhoneEvent phoneEvent)
    {
        switch (phoneEvent.Type)
        {
            case "show" when phoneEvent.Notification is { Kind: PhoneNotificationKinds.Text } text:
                // iOS re-sends a conversation's notification as texts arrive: a new body is a
                // new text, the same body again is not.
                if (LastBodies.TryGetValue(text.Id, out var last) && last == text.Body)
                {
                    return null;
                }

                if (LastBodies.Count >= MaxRemembered)
                {
                    LastBodies.Clear();
                }

                LastBodies[text.Id] = text.Body;
                return SoundNames.Text;

            case "call" when phoneEvent.Call is { } call:
                if (RingingId == call.Id)
                {
                    return null;
                }

                RingingId = call.Id;
                return SoundNames.Ring;

            case "call":
                if (RingingId is null)
                {
                    return null;
                }

                RingingId = null;
                return Stop;

            default:
                return null;
        }
    }
}
