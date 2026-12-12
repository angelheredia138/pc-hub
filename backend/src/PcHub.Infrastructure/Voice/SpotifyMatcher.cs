namespace PcHub.Infrastructure.Voice;

/// <summary>
/// How well a spoken name matches a real one ("frank ocean" vs "Frank Ocean", "late nite"
/// vs "Late Night", "kendrick" vs "Kendrick Lamar"), forgiving Whisper's spelling. Pure.
/// </summary>
public static class SpotifyMatcher
{
    private static readonly HashSet<string> Filler = new(StringComparer.Ordinal) { "the", "a", "an", "my", "and", "of" };

    /// <summary>
    /// Scores a spoken name against a real one, from 0 (nothing alike) to 1 (the same).
    /// </summary>
    /// <param name="spoken">As said ("kendrick").</param>
    /// <param name="name">The real name ("Kendrick Lamar").</param>
    /// <returns>The score.</returns>
    public static double Score(string spoken, string name)
    {
        var a = Words(spoken);
        var b = Words(name);
        if (a.Count == 0 || b.Count == 0)
        {
            return 0;
        }

        var squashedA = string.Concat(a);
        var squashedB = string.Concat(b);
        if (squashedA == squashedB)
        {
            return 1;
        }

        // One whole name inside the other: "kendrick" in "kendrick lamar".
        var shorter = Math.Min(squashedA.Length, squashedB.Length);
        var longer = Math.Max(squashedA.Length, squashedB.Length);
        var contains = squashedA.Contains(squashedB, StringComparison.Ordinal) || squashedB.Contains(squashedA, StringComparison.Ordinal)
            ? 0.75 + (0.2 * shorter / longer)
            : 0;

        // Words in common, each forgiving a letter or two.
        var shared = a.Count(w => b.Any(v => Close(w, v)));
        var words = (double)shared / Math.Max(a.Count, b.Count);

        // The whole thing, letter by letter.
        var letters = 1 - ((double)Distance(squashedA, squashedB) / longer);

        return Math.Max(contains, Math.Max(words * 0.95, letters * 0.9));
    }

    /// <summary>
    /// The best of <paramref name="items"/> for a spoken name, with its score.
    /// </summary>
    /// <typeparam name="T">The item.</typeparam>
    /// <param name="spoken">As said.</param>
    /// <param name="items">The candidates, best first when scores tie.</param>
    /// <param name="name">An item's name.</param>
    /// <returns>The best and its score; default and 0 for none.</returns>
    public static (T? Item, double Score) Best<T>(string spoken, IEnumerable<T> items, Func<T, string> name)
    {
        T? best = default;
        var top = 0d;
        foreach (var item in items)
        {
            var score = Score(spoken, name(item));
            if (score > top)
            {
                best = item;
                top = score;
            }
        }

        return (best, top);
    }

    private static List<string> Words(string text) =>
        new string(text.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => !Filler.Contains(w))
            .Select(SoundAlike)
            .ToList();

    /// <summary>Spellings that sound the same, made the same: "nite" and "night", "fone" and "phone".</summary>
    private static string SoundAlike(string word) =>
        word.Replace("ight", "ite", StringComparison.Ordinal)
            .Replace("ph", "f", StringComparison.Ordinal)
            .Replace("ck", "k", StringComparison.Ordinal)
            .Replace("z", "s", StringComparison.Ordinal);

    private static bool Close(string a, string b) =>
        a == b || (Math.Min(a.Length, b.Length) >= 4 && Distance(a, b) <= (Math.Max(a.Length, b.Length) >= 7 ? 2 : 1));

    /// <summary>Levenshtein distance.</summary>
    private static int Distance(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }
}
