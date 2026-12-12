using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PcHub.Core.Configuration;
using PcHub.Infrastructure.Session;

namespace PcHub.Infrastructure.Voice;

/// <summary>One thing said to Bobo, as kept in the voice history.</summary>
/// <param name="At">When.</param>
/// <param name="Heard">The command as heard, without his name; null for a wake that came to nothing.</param>
/// <param name="Intent">What it was understood as.</param>
/// <param name="Reply">His answer.</param>
/// <param name="Ok">Whether it worked.</param>
public sealed record VoiceHistoryEntry(DateTimeOffset At, string? Heard, string Intent, string Reply, bool Ok);

/// <summary>
/// Everything said to Bobo, kept on the Pi only (<c>voice-history.jsonl</c> in the data
/// folder, one JSON object a line), so the phrasings he misses can be added to the parser.
/// Only the newest <see cref="Keep"/> are kept. Never sent anywhere.
/// </summary>
public sealed class VoiceHistory
{
    /// <summary>The file's name in the data folder.</summary>
    public const string FileName = "voice-history.jsonl";

    /// <summary>How many entries are kept.</summary>
    public const int Keep = 500;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly string FilePath;
    private readonly ILogger<VoiceHistory> Logger;
    private readonly object Gate = new();
    private int? Lines;

    /// <summary>
    /// Initializes a new instance of the <see cref="VoiceHistory"/> class.
    /// </summary>
    /// <param name="sessionOptions">For the data folder.</param>
    /// <param name="logger">The logger instance.</param>
    public VoiceHistory(IOptions<SessionSettings> sessionOptions, ILogger<VoiceHistory> logger)
        : this(Path.Combine(SessionPaths.ResolveDataDirectory(sessionOptions.Value), FileName), logger)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="VoiceHistory"/> class at a given file.
    /// </summary>
    /// <param name="filePath">The history file.</param>
    /// <param name="logger">The logger instance.</param>
    internal VoiceHistory(string filePath, ILogger<VoiceHistory> logger)
    {
        FilePath = filePath;
        Logger = logger;
    }

    /// <summary>
    /// Adds an entry. Never throws: the history is a help, not part of answering.
    /// </summary>
    /// <param name="entry">The entry.</param>
    public void Add(VoiceHistoryEntry entry)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                Lines ??= File.Exists(FilePath) ? File.ReadLines(FilePath).Count() : 0;
                File.AppendAllText(FilePath, JsonSerializer.Serialize(entry, Json) + "\n");
                Lines++;

                // Trimmed in batches, so the file isn't rewritten on every command.
                if (Lines > Keep + (Keep / 5))
                {
                    var kept = File.ReadLines(FilePath).TakeLast(Keep).ToList();
                    var temp = FilePath + ".tmp";
                    File.WriteAllLines(temp, kept);
                    File.Move(temp, FilePath, overwrite: true);
                    Lines = kept.Count;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.LogWarning("Couldn't write the voice history: {Message}", ex.Message);
        }
    }

    /// <summary>
    /// The entries, oldest first.
    /// </summary>
    /// <returns>What's kept.</returns>
    public IReadOnlyList<VoiceHistoryEntry> Read()
    {
        lock (Gate)
        {
            if (!File.Exists(FilePath))
            {
                return Array.Empty<VoiceHistoryEntry>();
            }

            return File.ReadLines(FilePath)
                .Select(line =>
                {
                    try
                    {
                        return JsonSerializer.Deserialize<VoiceHistoryEntry>(line, Json);
                    }
                    catch (JsonException)
                    {
                        return null;
                    }
                })
                .OfType<VoiceHistoryEntry>()
                .ToList();
        }
    }
}
