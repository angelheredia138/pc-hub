using System.Text.RegularExpressions;

namespace PcHubAgent.Voice;

/// <summary>
/// Finds "Bobo" in what Whisper wrote down and cuts out the command around it. The name
/// may come first ("Bobo, pause") or last ("clip that, Bobo"). The transcript also holds
/// the few seconds before the wake word, so an earlier sentence is used only when
/// nothing but the name is said after it ("Can you open YouTube? Bobo.").
/// </summary>
public static partial class BoboPhrase
{
    /// <summary>
    /// The command around the last "Bobo" in a transcript.
    /// </summary>
    /// <param name="transcript">What Whisper heard.</param>
    /// <returns>
    /// The command, lower case, without the name or punctuation; empty when only the name
    /// was said; null when there's no "Bobo" at all (a false wake).
    /// </returns>
    public static string? Extract(string? transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript))
        {
            return null;
        }

        var text = Clean().Replace(transcript.ToLowerInvariant(), " ");
        var sentences = SentenceEnd().Split(text);
        for (var i = sentences.Length - 1; i >= 0; i--)
        {
            var match = Name().Matches(sentences[i]).LastOrDefault();
            if (match == null)
            {
                continue;
            }

            var after = Words(sentences[i][(match.Index + match.Length)..]);
            if (after.Length == 0 && i + 1 < sentences.Length)
            {
                // "Bobo. Pause the music.": the command is the next sentence.
                after = Words(sentences[i + 1]);
            }

            if (after.Length > 0)
            {
                return after;
            }

            var before = Words(sentences[i][..match.Index]);
            if (before.Length == 0 && i > 0 && !Name().IsMatch(sentences[i - 1]))
            {
                // "Can you open YouTube? Bobo.": with nothing after his name, Whisper's
                // question mark split the command off into the sentence before. Not when
                // that sentence was a command to him already ("Bobo, pause. Bobo.").
                before = Words(sentences[i - 1]);
            }

            return before;
        }

        return null;
    }

    /// <summary>
    /// A transcript as a command, for when the wake word heard the name but Whisper left it
    /// out ("Play."): lower case, without punctuation, Whisper's notes or small talk.
    /// </summary>
    /// <param name="transcript">What Whisper heard.</param>
    /// <returns>The command; empty for nothing.</returns>
    public static string Command(string? transcript) =>
        string.IsNullOrWhiteSpace(transcript) ? string.Empty : Words(Clean().Replace(transcript.ToLowerInvariant(), " "));

    /// <summary>
    /// Whether a transcript contains Bobo's name at all.
    /// </summary>
    /// <param name="transcript">What Whisper heard.</param>
    /// <returns>True if it does.</returns>
    public static bool HasName(string? transcript) => Extract(transcript) != null;

    private static string Words(string part)
    {
        var words = Punctuation().Replace(part, " ").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();

        // Small talk around the name: "hey Bobo", "okay Bobo, um, pause".
        while (words.Count > 0 && Filler.Contains(words[0]))
        {
            words.RemoveAt(0);
        }

        while (words.Count > 0 && Filler.Contains(words[^1]))
        {
            words.RemoveAt(words.Count - 1);
        }

        return string.Join(' ', words);
    }

    private static readonly HashSet<string> Filler = new(StringComparer.Ordinal)
    {
        "hey", "hi", "ok", "okay", "um", "uh", "so", "yo", "and", "oh", "please", "thanks", "thank", "you"
    };

    // "Bobo" as Whisper tends to write it.
    [GeneratedRegex(@"\b(?:bobo's|bobos|bobbo|boboh|bo[\s-]bo|bobo)\b")]
    private static partial Regex Name();

    [GeneratedRegex(@"[.!?]+")]
    private static partial Regex SentenceEnd();

    // Whisper's bracketed notes: [BLANK_AUDIO], (music).
    [GeneratedRegex(@"\[[^\]]*\]|\([^)]*\)")]
    private static partial Regex Clean();

    [GeneratedRegex(@"[^a-z0-9%' ]")]
    private static partial Regex Punctuation();
}
