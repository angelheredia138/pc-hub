using System.Collections.Concurrent;
using System.Globalization;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PcHub.Core.Configuration;
using PcHub.Core.Exceptions;
using PcHub.Core.Interfaces;
using PcHub.Core.Models;

namespace PcHub.Infrastructure.Discord;

/// <summary>
/// Sends commands to the agent and awaits their responses.
/// </summary>
public interface IAgentCommandSender
{
    /// <summary>
    /// Sends a command over the current agent connection.
    /// </summary>
    /// <param name="command">The command. Its <c>Id</c> is assigned here.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The agent's response, successful or not.</returns>
    /// <exception cref="DiscordAgentException">The agent is not connected, or did not answer in time.</exception>
    Task<ResponseMessage> SendAsync(AgentCommand command, CancellationToken cancellationToken);
}

/// <summary>
/// The Pi's end of the agent link. The agent dials in; this accepts it, correlates
/// command responses by ID, feeds events into the <see cref="AgentStateStore"/>, and
/// pings to detect an agent that has silently gone away.
/// <para>
/// Silence is the one failure the socket itself will not report: a PC that goes to
/// sleep leaves its TCP connection half-open indefinitely. The heartbeat timeout is what
/// turns that into an honest "unreachable" instead of a link that looks fine forever.
/// </para>
/// </summary>
public sealed class DiscordAgentLink : IDiscordAgentLink, IAgentCommandSender
{
    private readonly AgentStateStore Store;
    private readonly DiscordAgentOptions Options;
    private readonly TimeProvider Clock;
    private readonly ILogger<DiscordAgentLink> Logger;
    private readonly object Gate = new();
    private AgentConnection? Current;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordAgentLink"/> class.
    /// </summary>
    /// <param name="store">The state store.</param>
    /// <param name="options">The Discord agent options.</param>
    /// <param name="logger">The logger instance.</param>
    /// <param name="timeProvider">The time provider; defaults to the system clock.</param>
    public DiscordAgentLink(
        AgentStateStore store,
        IOptions<DiscordAgentOptions> options,
        ILogger<DiscordAgentLink> logger,
        TimeProvider? timeProvider = null)
    {
        Store = store;
        Options = options.Value;
        Logger = logger;
        Clock = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Checks an <c>Authorization</c> header against the configured agent token in
    /// constant time. Both sides are hashed first so the comparison does not leak the
    /// token's length either.
    /// </summary>
    /// <param name="authorizationHeader">The header value, for example <c>Bearer abc…</c>.</param>
    /// <param name="expectedToken">The configured token.</param>
    /// <returns>True if the header carries the token.</returns>
    public static bool IsAuthorized(string? authorizationHeader, string expectedToken)
    {
        const string Scheme = "Bearer ";
        if (string.IsNullOrEmpty(expectedToken)
            || authorizationHeader == null
            || !authorizationHeader.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var provided = SHA256.HashData(Encoding.UTF8.GetBytes(authorizationHeader[Scheme.Length..].Trim()));
        var expected = SHA256.HashData(Encoding.UTF8.GetBytes(expectedToken));
        return CryptographicOperations.FixedTimeEquals(provided, expected);
    }

    /// <inheritdoc />
    public async Task RunAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var connection = new AgentConnection(socket, this);

        AgentConnection? previous;
        lock (Gate)
        {
            previous = Current;
            Current = connection;
        }

        if (previous != null)
        {
            // Typically the agent restarted before the old connection timed out.
            Logger.LogInformation("A new Discord agent connection replaced the existing one");
            previous.Abort();
        }

        Logger.LogInformation("Discord agent connected");
        Store.SetLink(DiscordAgentLinkState.Connected);

        var outcome = DiscordAgentLinkState.Lost;
        try
        {
            outcome = await connection.RunAsync(cancellationToken);
        }
        finally
        {
            connection.FailPending();

            bool wasCurrent;
            lock (Gate)
            {
                wasCurrent = ReferenceEquals(Current, connection);
                if (wasCurrent)
                {
                    Current = null;
                }
            }

            if (wasCurrent)
            {
                Store.SetLink(outcome);
                if (outcome == DiscordAgentLinkState.Offline)
                {
                    Logger.LogInformation("Discord agent disconnected");
                }
                else
                {
                    Logger.LogWarning("Discord agent link lost");
                }
            }
        }
    }

    /// <inheritdoc />
    public Task<ResponseMessage> SendAsync(AgentCommand command, CancellationToken cancellationToken)
    {
        AgentConnection? connection;
        lock (Gate)
        {
            connection = Current;
        }

        if (connection == null)
        {
            throw Store.LinkState == DiscordAgentLinkState.Lost
                ? new DiscordAgentException(
                    DiscordFailureKind.AgentUnreachable,
                    "The PC is unreachable — it may be asleep or off, or the network dropped.")
                : new DiscordAgentException(
                    DiscordFailureKind.AgentOffline,
                    "The Discord agent on the PC is not running.");
        }

        return connection.SendCommandAsync(command, cancellationToken);
    }

    /// <summary>
    /// One accepted connection from the agent.
    /// </summary>
    private sealed class AgentConnection
    {
        private const int MaxMessageBytes = 1024 * 1024;

        private readonly WebSocket Socket;
        private readonly DiscordAgentLink Owner;
        private readonly SemaphoreSlim SendLock = new(1, 1);
        private readonly ConcurrentDictionary<string, TaskCompletionSource<ResponseMessage>> Pending = new();
        private readonly CancellationTokenSource Lifetime = new();
        private long CommandCounter;
        private long LastReceivedTicks;
        private int ResyncInFlight;

        public AgentConnection(WebSocket socket, DiscordAgentLink owner)
        {
            Socket = socket;
            Owner = owner;
        }

        private ILogger Logger => Owner.Logger;

        private DiscordAgentOptions Options => Owner.Options;

        private TimeProvider Clock => Owner.Clock;

        /// <summary>
        /// Reads until the link ends.
        /// </summary>
        /// <returns><see cref="DiscordAgentLinkState.Offline"/> for a clean close, otherwise <see cref="DiscordAgentLinkState.Lost"/>.</returns>
        public async Task<DiscordAgentLinkState> RunAsync(CancellationToken cancellationToken)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Lifetime.Token);
            MarkReceived();
            var heartbeat = HeartbeatAsync(linked.Token);

            try
            {
                while (true)
                {
                    var text = await ReceiveTextAsync(linked.Token);
                    if (text == null)
                    {
                        await TryCloseAsync();
                        return DiscordAgentLinkState.Offline;
                    }

                    MarkReceived();
                    Owner.Store.Touch();
                    Dispatch(text);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The Pi is shutting down. Say so, so the agent reconnects promptly rather
                // than waiting out its receive timeout.
                await TryCloseAsync();
                return DiscordAgentLinkState.Offline;
            }
            catch (Exception ex)
            {
                Logger.LogWarning("Discord agent link failed: {Message}", ex.Message);
                return DiscordAgentLinkState.Lost;
            }
            finally
            {
                Lifetime.Cancel();
                try
                {
                    await heartbeat;
                }
                catch (OperationCanceledException)
                {
                }
            }
        }

        public async Task<ResponseMessage> SendCommandAsync(AgentCommand command, CancellationToken cancellationToken)
        {
            var id = "c" + Interlocked.Increment(ref CommandCounter).ToString(CultureInfo.InvariantCulture);
            var completion = new TaskCompletionSource<ResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            Pending[id] = completion;

            try
            {
                var bytes = JsonSerializer.SerializeToUtf8Bytes(command with { Id = id }, AgentProtocol.JsonOptions);

                await SendLock.WaitAsync(cancellationToken);
                try
                {
                    await Socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
                }
                finally
                {
                    SendLock.Release();
                }

                return await completion.Task.WaitAsync(TimeSpan.FromSeconds(Options.CommandTimeoutSeconds), Clock, cancellationToken);
            }
            catch (TimeoutException)
            {
                throw new DiscordAgentException(DiscordFailureKind.Timeout, "The Discord agent did not answer in time.");
            }
            catch (Exception ex) when (ex is WebSocketException or ObjectDisposedException or InvalidOperationException)
            {
                throw new DiscordAgentException(DiscordFailureKind.AgentUnreachable, "The connection to the Discord agent dropped.");
            }
            finally
            {
                Pending.TryRemove(id, out _);
            }
        }

        public void Abort()
        {
            Lifetime.Cancel();
            Socket.Abort();
        }

        public void FailPending()
        {
            var failure = new DiscordAgentException(
                DiscordFailureKind.AgentUnreachable,
                "The connection to the Discord agent closed.");

            foreach (var pending in Pending.Values)
            {
                pending.TrySetException(failure);
            }
        }

        private void MarkReceived()
        {
            Interlocked.Exchange(ref LastReceivedTicks, Clock.GetUtcNow().UtcTicks);
        }

        private async Task HeartbeatAsync(CancellationToken cancellationToken)
        {
            var interval = TimeSpan.FromSeconds(Options.HeartbeatIntervalSeconds);
            var timeout = TimeSpan.FromSeconds(Options.HeartbeatTimeoutSeconds);
            using var timer = new PeriodicTimer(interval, Clock);

            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                var silentFor = Clock.GetUtcNow() - new DateTimeOffset(Interlocked.Read(ref LastReceivedTicks), TimeSpan.Zero);
                if (silentFor >= timeout)
                {
                    Logger.LogWarning(
                        "Nothing from the Discord agent for {Seconds:0} s — declaring it lost",
                        silentFor.TotalSeconds);
                    Abort();
                    return;
                }

                _ = PingAsync(cancellationToken);
            }
        }

        private async Task PingAsync(CancellationToken cancellationToken)
        {
            try
            {
                await SendCommandAsync(new AgentCommand(string.Empty, AgentCommandNames.Ping), cancellationToken);
            }
            catch (Exception ex) when (ex is DiscordAgentException or OperationCanceledException)
            {
                // A missed ping is detected by the silence check, not here.
            }
        }

        private void Dispatch(string text)
        {
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(text);
            }
            catch (JsonException ex)
            {
                Logger.LogWarning("Ignoring malformed message from the Discord agent: {Message}", ex.Message);
                return;
            }

            using (document)
            {
                var root = document.RootElement;
                var type = root.ValueKind == JsonValueKind.Object
                           && root.TryGetProperty("type", out var typeElement)
                           && typeElement.ValueKind == JsonValueKind.String
                    ? typeElement.GetString()
                    : null;

                try
                {
                    if (type == AgentProtocol.ResponseType)
                    {
                        var response = root.Deserialize<ResponseMessage>(AgentProtocol.JsonOptions);
                        if (response != null && Pending.TryRemove(response.Id, out var pending))
                        {
                            pending.TrySetResult(response);
                        }

                        return;
                    }

                    // Music levels go straight to the screen: not state, no sequence.
                    if (type == AgentProtocol.AudioLevelsType)
                    {
                        Owner.Store.PublishLevels(root.Deserialize<AudioLevelsEvent>(AgentProtocol.JsonOptions)?.Levels);
                        return;
                    }

                    // Talking to Bobo: acted on by the voice runner, not stored.
                    if (type == AgentProtocol.BoboVoiceType)
                    {
                        Owner.Store.ReceiveBoboVoice(root.Deserialize<BoboVoiceEvent>(AgentProtocol.JsonOptions));
                        return;
                    }

                    AgentMessage? message = type switch
                    {
                        AgentProtocol.SnapshotType => root.Deserialize<SnapshotMessage>(AgentProtocol.JsonOptions),
                        AgentProtocol.AgentStatusType => root.Deserialize<AgentStatusEvent>(AgentProtocol.JsonOptions),
                        AgentProtocol.VoiceSettingsType => root.Deserialize<VoiceSettingsEvent>(AgentProtocol.JsonOptions),
                        AgentProtocol.ConnectionStateType => root.Deserialize<ConnectionStateEvent>(AgentProtocol.JsonOptions),
                        AgentProtocol.CallStateType => root.Deserialize<CallStateEvent>(AgentProtocol.JsonOptions),
                        AgentProtocol.SpeakingType => root.Deserialize<SpeakingEvent>(AgentProtocol.JsonOptions),
                        AgentProtocol.IncomingCallType => root.Deserialize<IncomingCallEvent>(AgentProtocol.JsonOptions),
                        AgentProtocol.IncomingCallEndedType => root.Deserialize<IncomingCallEndedEvent>(AgentProtocol.JsonOptions),
                        AgentProtocol.OngoingCallsType => root.Deserialize<OngoingCallsEvent>(AgentProtocol.JsonOptions),
                        AgentProtocol.NotificationType => root.Deserialize<NotificationEvent>(AgentProtocol.JsonOptions),
                        AgentProtocol.AudioStateType => root.Deserialize<AudioStateEvent>(AgentProtocol.JsonOptions),
                        AgentProtocol.MediaStateType => root.Deserialize<MediaStateEvent>(AgentProtocol.JsonOptions),
                        AgentProtocol.DisplayStateType => root.Deserialize<DisplayStateEvent>(AgentProtocol.JsonOptions),
                        AgentProtocol.ClipsStateType => root.Deserialize<ClipsStateEvent>(AgentProtocol.JsonOptions),
                        AgentProtocol.BoboStateType => root.Deserialize<BoboStateEvent>(AgentProtocol.JsonOptions),
                        _ => null
                    };

                    if (message == null)
                    {
                        Logger.LogDebug("Ignoring Discord agent message of type {Type}", type);
                        return;
                    }

                    if (message is IncomingCallEvent incoming)
                    {
                        Logger.LogInformation("Incoming Discord call from {Caller}", incoming.Call.From.Username);
                    }

                    if (Owner.Store.Apply(message) == ApplyResult.ResyncRequired)
                    {
                        _ = ResyncAsync();
                    }
                }
                catch (JsonException ex)
                {
                    Logger.LogWarning("Ignoring Discord agent message of type {Type}: {Message}", type, ex.Message);
                }
            }
        }

        /// <summary>
        /// Requests a fresh snapshot after a sequence gap. One at a time.
        /// </summary>
        private async Task ResyncAsync()
        {
            if (Interlocked.Exchange(ref ResyncInFlight, 1) == 1)
            {
                return;
            }

            try
            {
                Logger.LogInformation("Discord agent state out of sequence; resynchronizing");
                var response = await SendCommandAsync(new AgentCommand(string.Empty, AgentCommandNames.GetState), Lifetime.Token);
                if (response.Ok && response.Snapshot != null)
                {
                    Owner.Store.Apply(response.Snapshot);
                }
            }
            catch (Exception ex) when (ex is DiscordAgentException or OperationCanceledException)
            {
                Logger.LogDebug("Resynchronization did not complete: {Message}", ex.Message);
            }
            finally
            {
                Interlocked.Exchange(ref ResyncInFlight, 0);
            }
        }

        private async Task<string?> ReceiveTextAsync(CancellationToken cancellationToken)
        {
            var buffer = new byte[16 * 1024];
            using var message = new MemoryStream();

            while (true)
            {
                var result = await Socket.ReceiveAsync(buffer, cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return null;
                }

                message.Write(buffer, 0, result.Count);
                if (message.Length > MaxMessageBytes)
                {
                    throw new InvalidDataException("Message from the Discord agent exceeded the size limit.");
                }

                if (result.EndOfMessage)
                {
                    return Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
                }
            }
        }

        private async Task TryCloseAsync()
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await Socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "closing", timeout.Token);
            }
            catch (Exception ex)
            {
                Logger.LogDebug(ex, "Could not close the Discord agent link cleanly");
            }
        }
    }
}
