using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PcHub.Core.Exceptions;

namespace PcHub.Infrastructure.Discord;

/// <summary>
/// Tells the PC when the hub's screen is watching its music levels (for Bobo's bop and
/// the equalizer behind him): at once when a screen starts watching, then every 30 s
/// while one does. The agent listens to Spotify only while told, and stops two minutes
/// after the last time, so a screen that goes away leaves the PC quiet.
/// </summary>
public sealed class PcLevelsWatcher : BackgroundService
{
    /// <summary>How often the PC is told again while a screen watches.</summary>
    internal static readonly TimeSpan Repeat = TimeSpan.FromSeconds(30);

    /// <summary>How long the agent gets to answer.</summary>
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(5);

    private readonly AgentStateStore Store;
    private readonly IAgentCommandSender Agent;
    private readonly ILogger<PcLevelsWatcher> Logger;
    private readonly Channel<bool> Started = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
    });

    /// <summary>
    /// Initializes a new instance of the <see cref="PcLevelsWatcher"/> class.
    /// </summary>
    /// <param name="store">Who's watching the levels.</param>
    /// <param name="agent">The PC agent.</param>
    /// <param name="logger">The logger instance.</param>
    public PcLevelsWatcher(AgentStateStore store, IAgentCommandSender agent, ILogger<PcLevelsWatcher> logger)
    {
        Store = store;
        Agent = agent;
        Logger = logger;
        Store.LevelsWatchStarted += () => Started.Writer.TryWrite(true);
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                // A start already seen here is told now, not again straight after.
                while (Started.Reader.TryRead(out _))
                {
                }

                if (Store.IsLevelsWatched)
                {
                    await TellAsync(stoppingToken);
                }

                // Until a screen starts watching, or it's time to tell the PC again.
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                wait.CancelAfter(Repeat);
                try
                {
                    await Started.Reader.ReadAsync(wait.Token);
                }
                catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                {
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    private async Task TellAsync(CancellationToken stoppingToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        timeout.CancelAfter(SendTimeout);
        try
        {
            var response = await Agent.SendAsync(new AgentCommand(string.Empty, AgentCommandNames.LevelsWatch), timeout.Token);
            if (!response.Ok)
            {
                Logger.LogDebug("The PC won't send its music levels: {Code}", response.Error?.Code);
            }
        }
        catch (DiscordAgentException ex)
        {
            // The PC is off, asleep or its agent isn't running: no music there to hear.
            Logger.LogDebug("No PC for the music levels: {Kind}", ex.Kind);
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            Logger.LogDebug("The PC didn't answer in time about the music levels");
        }
    }
}
