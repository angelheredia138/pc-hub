using System.Text.Json;

namespace PcHubAgent.Local;

// GamingAutomation's side of the local pipe: JSON, one message per line. The pipe's older
// plain-text commands (mute, unmute, ping) still work on their own connections; a
// connection whose first line starts with "{" is a clip session instead.
//
// GamingAutomation → agent:
//   {"type":"hello","clips":[clip...]}        first, on every connect: its newest clips
//   {"type":"clip","clip":{...}}              one clip changed
//   {"type":"removed","id":"..."}             a clip's file was deleted
//   {"type":"result","req":"r1","ok":true,"error":null}
// agent → GamingAutomation:
//   {"type":"command","req":"r1","cmd":"star"|"undoName"|"retryName","id":"...","value":true}

/// <summary>
/// One message from GamingAutomation. Flat, like <see cref="Models.AgentCommand"/>: only
/// the fields its <see cref="Type"/> uses are set.
/// </summary>
/// <param name="Type">One of <see cref="LocalMessageTypes"/>.</param>
/// <param name="Clips">For <c>hello</c>.</param>
/// <param name="Clip">For <c>clip</c>.</param>
/// <param name="Id">For <c>removed</c>.</param>
/// <param name="Req">For <c>result</c>: the command's request id.</param>
/// <param name="Ok">For <c>result</c>.</param>
/// <param name="Error">For <c>result</c>, when not ok: why, in words for the hub.</param>
public sealed record LocalMessage(
    string? Type,
    IReadOnlyList<LocalClip>? Clips = null,
    LocalClip? Clip = null,
    string? Id = null,
    string? Req = null,
    bool? Ok = null,
    string? Error = null);

/// <summary>
/// One clip as GamingAutomation describes it.
/// </summary>
/// <param name="Id">The original file name without the extension.</param>
/// <param name="Path">Where the file is now.</param>
/// <param name="File">The file's name now.</param>
/// <param name="Name">The spoken name, or null.</param>
/// <param name="Game">The game, or null.</param>
/// <param name="SavedAt">When OBS saved it.</param>
/// <param name="Bytes">Its size once saved; 0 while saving.</param>
/// <param name="Starred">Whether it's in the Starred folder.</param>
/// <param name="Save"><c>saving</c>, <c>saved</c> or <c>failed</c>.</param>
/// <param name="Naming"><c>listening</c>, <c>talking</c>, <c>transcribing</c>, or null.</param>
/// <param name="ListenMs">How long it listens for a name to start.</param>
public sealed record LocalClip(
    string? Id,
    string? Path,
    string? File,
    string? Name,
    string? Game,
    DateTimeOffset? SavedAt,
    long? Bytes,
    bool Starred,
    string? Save,
    string? Naming,
    int? ListenMs);

/// <summary>
/// The values of <see cref="LocalMessage.Type"/>.
/// </summary>
public static class LocalMessageTypes
{
    /// <summary>The first message of a session, with the newest clips.</summary>
    public const string Hello = "hello";

    /// <summary>One clip changed.</summary>
    public const string Clip = "clip";

    /// <summary>A clip's file was deleted.</summary>
    public const string Removed = "removed";

    /// <summary>The answer to a command.</summary>
    public const string Result = "result";
}

/// <summary>
/// Reads and writes the clip session's lines.
/// </summary>
public static class LocalProtocol
{
    /// <summary>
    /// camelCase JSON; GamingAutomation's own serializer writes plain property names.
    /// </summary>
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Whether a connection's first line starts a clip session rather than a plain command.
    /// </summary>
    /// <param name="line">The first line.</param>
    /// <returns>True for a JSON line.</returns>
    public static bool IsJson(string line) => line.TrimStart().StartsWith('{');

    /// <summary>
    /// Parses one line from GamingAutomation.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <returns>The message, or null if it isn't one.</returns>
    public static LocalMessage? Parse(string line)
    {
        try
        {
            return JsonSerializer.Deserialize<LocalMessage>(line, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Writes a command for GamingAutomation.
    /// </summary>
    /// <param name="req">The request id the result will carry.</param>
    /// <param name="cmd"><c>star</c>, <c>undoName</c> or <c>retryName</c>.</param>
    /// <param name="clipId">The clip.</param>
    /// <param name="value">For <c>star</c>: star or unstar.</param>
    /// <returns>The line.</returns>
    public static string Command(string req, string cmd, string clipId, bool? value) =>
        JsonSerializer.Serialize(new { type = "command", req, cmd, id = clipId, value }, JsonOptions);
}
