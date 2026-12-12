using PcHubAgent.Models;

namespace PcHubAgent.Local;

/// <summary>
/// Executes the Pi's <c>clips.*</c> commands by passing them to GamingAutomation.
/// </summary>
public sealed class ClipCommandHandler
{
    private readonly IClipCommands Clips;
    private readonly ILogger<ClipCommandHandler> Logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClipCommandHandler"/> class.
    /// </summary>
    /// <param name="clips">The link to GamingAutomation.</param>
    /// <param name="logger">The logger instance.</param>
    public ClipCommandHandler(IClipCommands clips, ILogger<ClipCommandHandler> logger)
    {
        Clips = clips;
        Logger = logger;
    }

    /// <summary>
    /// Whether a command is one of this handler's.
    /// </summary>
    /// <param name="cmd">The command name.</param>
    /// <returns>True for <c>clips.*</c>.</returns>
    public static bool Handles(string cmd) => cmd.StartsWith("clips.", StringComparison.Ordinal);

    /// <summary>
    /// Executes a command.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The response.</returns>
    public async Task<ResponseMessage> HandleAsync(AgentCommand command, CancellationToken cancellationToken)
    {
        if (command.Cmd == AgentCommandNames.ClipsSave)
        {
            // "Bobo, clip that": OBS saves the replay; GamingAutomation's usual flow follows.
            var saveError = await Clips.SendAsync("save", string.Empty, null, cancellationToken);
            if (saveError != null)
            {
                Logger.LogInformation("clips.save refused: {Error}", saveError);
                return Fail(command, AgentErrorCodes.ClipsUnavailable, saveError);
            }

            return new ResponseMessage(command.Id, true);
        }

        if (string.IsNullOrWhiteSpace(command.ClipId))
        {
            return Fail(command, AgentErrorCodes.BadRequest, $"{command.Cmd} requires a clipId.");
        }

        var (cmd, value) = command.Cmd switch
        {
            AgentCommandNames.ClipsStar when command.Value != null => ("star", command.Value),
            AgentCommandNames.ClipsStar => (null, null),
            AgentCommandNames.ClipsUndoName => ("undoName", (bool?)null),
            AgentCommandNames.ClipsRetryName => ("retryName", (bool?)null),
            _ => ((string?)null, (bool?)null)
        };

        if (cmd == null)
        {
            return Fail(command, AgentErrorCodes.BadRequest, command.Cmd == AgentCommandNames.ClipsStar
                ? "clips.star requires a value."
                : $"Unknown command '{command.Cmd}'.");
        }

        var error = await Clips.SendAsync(cmd, command.ClipId, value, cancellationToken);
        if (error != null)
        {
            Logger.LogInformation("{Command} {Clip} refused: {Error}", command.Cmd, command.ClipId, error);
            return Fail(command, AgentErrorCodes.ClipsUnavailable, error);
        }

        return new ResponseMessage(command.Id, true);
    }

    private static ResponseMessage Fail(AgentCommand command, string code, string message) =>
        new(command.Id, false, new AgentError(code, message));
}
