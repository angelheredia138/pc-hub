using System.Collections.Concurrent;

namespace PcHubAgent.Local;

/// <summary>
/// Carries the hub's clip commands to GamingAutomation.
/// </summary>
public interface IClipCommands
{
    /// <summary>
    /// Sends a command and waits for GamingAutomation's answer.
    /// </summary>
    /// <param name="cmd"><c>star</c>, <c>undoName</c> or <c>retryName</c>.</param>
    /// <param name="clipId">The clip.</param>
    /// <param name="value">For <c>star</c>: star or unstar.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Null when done, otherwise why not, in words for the hub.</returns>
    Task<string?> SendAsync(string cmd, string clipId, bool? value, CancellationToken cancellationToken);
}

/// <summary>
/// GamingAutomation's clip session on the local pipe: reads its clip messages into the
/// <see cref="ClipBoard"/>, and sends it the hub's commands. One session at a time; a new
/// connection replaces the old one (GamingAutomation restarted).
/// </summary>
public sealed class ClipLink : IClipCommands
{
    /// <summary>How long a command may take. GamingAutomation retries a locked file for up to 10 s.</summary>
    public static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(10);

    private readonly ClipBoard Board;
    private readonly ILogger<ClipLink> Logger;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<string?>> Waiting = new();
    private readonly SemaphoreSlim WriteGate = new(1, 1);
    private readonly object Gate = new();
    private object? Current;
    private TextWriter? Writer;
    private long NextReq;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClipLink"/> class.
    /// </summary>
    /// <param name="board">Where clips go.</param>
    /// <param name="logger">The logger instance.</param>
    public ClipLink(ClipBoard board, ILogger<ClipLink> logger)
    {
        Board = board;
        Logger = logger;
    }

    /// <summary>
    /// Serves one session until GamingAutomation disconnects.
    /// </summary>
    /// <param name="firstLine">The line that started it, already read.</param>
    /// <param name="reader">The rest of what GamingAutomation sends.</param>
    /// <param name="writer">Where commands go.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the session ends.</returns>
    public async Task ServeAsync(string firstLine, TextReader reader, TextWriter writer, CancellationToken cancellationToken)
    {
        var session = new object();
        lock (Gate)
        {
            Current = session;
            Writer = writer;
        }

        Logger.LogInformation("GamingAutomation connected: clips on the hub");
        try
        {
            string? line = firstLine;
            while (line != null)
            {
                Handle(line, session);
                line = await reader.ReadLineAsync(cancellationToken);
            }
        }
        finally
        {
            bool wasCurrent;
            lock (Gate)
            {
                wasCurrent = Current == session;
                if (wasCurrent)
                {
                    Current = null;
                    Writer = null;
                }
            }

            if (wasCurrent)
            {
                Logger.LogInformation("GamingAutomation disconnected");
                Board.Disconnect();
                foreach (var waiting in Waiting.Values)
                {
                    waiting.TrySetResult("GamingAutomation closed.");
                }
            }
        }
    }

    /// <summary>
    /// Applies one line from GamingAutomation. A replaced session's clip messages are
    /// ignored; its command results still count.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="session">The session it came from.</param>
    private void Handle(string line, object session)
    {
        var message = LocalProtocol.Parse(line);
        if (message == null)
        {
            return;
        }

        if (message.Type == LocalMessageTypes.Result)
        {
            if (message.Req != null && Waiting.TryRemove(message.Req, out var waiting))
            {
                waiting.TrySetResult(message.Ok == true ? null : message.Error ?? "GamingAutomation refused.");
            }

            return;
        }

        lock (Gate)
        {
            if (Current != session)
            {
                return;
            }
        }

        switch (message.Type)
        {
            case LocalMessageTypes.Hello:
                Board.Connect(message.Clips ?? Array.Empty<LocalClip>());
                break;
            case LocalMessageTypes.Clip when message.Clip != null:
                Board.Upsert(message.Clip);
                break;
            case LocalMessageTypes.Removed when message.Id != null:
                Board.Remove(message.Id);
                break;
        }
    }

    /// <inheritdoc />
    public async Task<string?> SendAsync(string cmd, string clipId, bool? value, CancellationToken cancellationToken)
    {
        TextWriter? writer;
        lock (Gate)
        {
            writer = Writer;
        }

        if (writer == null)
        {
            return "GamingAutomation isn't running on the PC.";
        }

        var req = "r" + Interlocked.Increment(ref NextReq);
        var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Waiting[req] = answer;
        try
        {
            await WriteGate.WaitAsync(cancellationToken);
            try
            {
                await writer.WriteLineAsync(LocalProtocol.Command(req, cmd, clipId, value));
                await writer.FlushAsync();
            }
            finally
            {
                WriteGate.Release();
            }

            return await answer.Task.WaitAsync(CommandTimeout, cancellationToken);
        }
        catch (TimeoutException)
        {
            return "GamingAutomation is still working on it.";
        }
        catch (IOException)
        {
            return "GamingAutomation closed.";
        }
        finally
        {
            Waiting.TryRemove(req, out _);
        }
    }
}
