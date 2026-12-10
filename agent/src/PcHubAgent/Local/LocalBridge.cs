using System.IO.Pipes;
using System.Text;

namespace PcHubAgent.Local;

/// <summary>
/// A named pipe for other programs on this PC. Its client is GamingAutomation, on two
/// kinds of connection, told apart by the first line:
/// <list type="bullet">
/// <item>A <b>clip session</b> (the first line is JSON): GamingAutomation's clips for the
/// hub, and the hub's commands back; see <see cref="ClipLink"/> and
/// <see cref="LocalProtocol"/>. It stays open while both run.</item>
/// <item>A short <b>mute</b> connection while a clip's name is spoken: one command per line,
/// one answer line each. <c>mute</c> answers one of <see cref="MuteHoldOutcomes"/>;
/// <c>unmute</c> answers <c>ok</c> or <c>failed &lt;reason&gt;</c>; <c>ping</c> answers
/// <c>pong</c>. The hold also ends when the client disconnects (a crash included) or after
/// <see cref="MaxHold"/>, so a lost client can never leave the user muted.</item>
/// </list>
/// <para>
/// The pipe is <see cref="PipeOptions.CurrentUserOnly"/>: only this Windows user can open
/// it. GamingAutomation runs elevated as the same user, which still counts.
/// </para>
/// </summary>
public sealed class LocalBridge : BackgroundService
{
    /// <summary>The pipe's name: <c>\\.\pipe\PcHubAgent.Local</c>.</summary>
    public const string PipeName = "PcHubAgent.Local";

    /// <summary>The longest one connection may keep the user muted.</summary>
    public static readonly TimeSpan MaxHold = TimeSpan.FromSeconds(20);

    /// <summary>How many connections may be open at once: a clip session, a mute, and spares for restarts.</summary>
    public const int MaxConnections = 4;

    private readonly SelfMuteHold Hold;
    private readonly ClipLink Clips;
    private readonly ILogger<LocalBridge> Logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="LocalBridge"/> class.
    /// </summary>
    /// <param name="hold">The Discord mute hold.</param>
    /// <param name="clips">GamingAutomation's clip session.</param>
    /// <param name="logger">The logger instance.</param>
    public LocalBridge(SelfMuteHold hold, ClipLink clips, ILogger<LocalBridge> logger)
    {
        Hold = hold;
        Clips = clips;
        Logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var server = new NamedPipeServerStream(
                    PipeName,
                    PipeDirection.InOut,
                    MaxConnections,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                try
                {
                    await server.WaitForConnectionAsync(stoppingToken);
                }
                catch
                {
                    await server.DisposeAsync();
                    throw;
                }

                // Serve it on its own, and open the next instance straight away.
                _ = ServeConnectionAsync(server, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Local pipe failed; reopening");
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
        }
    }

    /// <inheritdoc />
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await Hold.EndAsync(CancellationToken.None);
    }

    private async Task ServeConnectionAsync(NamedPipeServerStream pipe, CancellationToken stoppingToken)
    {
        await using (pipe)
        {
            try
            {
                using var reader = new StreamReader(pipe, Encoding.UTF8, false, 4096, leaveOpen: true);
                await using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true };

                // A mute connection says something at once; a clip session says hello at once.
                using var firstLineWait = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                firstLineWait.CancelAfter(MaxHold);
                var first = await reader.ReadLineAsync(firstLineWait.Token);
                if (first == null)
                {
                    return;
                }

                if (LocalProtocol.IsJson(first))
                {
                    await Clips.ServeAsync(first, reader, writer, stoppingToken);
                }
                else
                {
                    await ServeMuteAsync(first, reader, writer, stoppingToken);
                }
            }
            catch (OperationCanceledException)
            {
                // Shutting down, or a client that never said anything.
            }
            catch (IOException)
            {
                // The client went away.
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Local pipe connection failed");
            }
        }
    }

    private async Task ServeMuteAsync(string firstLine, StreamReader reader, StreamWriter writer, CancellationToken stoppingToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        deadline.CancelAfter(MaxHold);

        // Only the connection that muted puts it back when it ends: connections can overlap now.
        var holding = false;
        try
        {
            string? line = firstLine;
            while (line != null)
            {
                switch (line.Trim().ToLowerInvariant())
                {
                    case "mute":
                        var outcome = await Hold.BeginAsync(deadline.Token);
                        holding |= outcome == MuteHoldOutcomes.Muted;
                        Logger.LogInformation("Clip naming: Discord mute {Outcome}", outcome);
                        await writer.WriteLineAsync(outcome);
                        break;

                    case "unmute":
                        var error = await Hold.EndAsync(CancellationToken.None);
                        holding = false;
                        if (error != null)
                        {
                            Logger.LogWarning("Clip naming: unmute failed: {Error}", error);
                        }

                        await writer.WriteLineAsync(error == null ? "ok" : MuteHoldOutcomes.Failed + " " + error);
                        break;

                    case "ping":
                        await writer.WriteLineAsync("pong");
                        break;

                    default:
                        await writer.WriteLineAsync("unknown");
                        break;
                }

                line = await reader.ReadLineAsync(deadline.Token);
            }
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            if (holding)
            {
                Logger.LogInformation("Clip naming: hold reached {Seconds} s; unmuting", MaxHold.TotalSeconds);
            }
        }
        catch (IOException)
        {
            // The client went away mid-write; the finally below puts the mute back.
        }
        finally
        {
            if (holding)
            {
                await Hold.EndAsync(CancellationToken.None);
            }
        }
    }
}
