namespace VatisSync.Core;

public enum DiffKind
{
    /// <summary>In both texts.</summary>
    Same,

    /// <summary>Only in the old text: taken out (or replaced).</summary>
    Removed,

    /// <summary>Only in the new text: put in, such as a frequency you chose.</summary>
    Added,
}

/// <summary>A run of words that all have the same <see cref="DiffKind"/>.</summary>
public sealed record DiffSegment(string Text, DiffKind Kind);

/// <summary>Which text a comparison is read as.</summary>
public enum DiffSide
{
    /// <summary>Both texts in one: removed words and added words side by side (the Summary).</summary>
    Both,

    /// <summary>The old text alone, its removed words marked ("Now in vATIS").</summary>
    Before,

    /// <summary>The new text alone, its added words marked ("New").</summary>
    After,
}

/// <summary>Word-level comparison of two texts, used to show what a change would do.</summary>
public static class WordDiff
{
    /// <summary>
    /// The two texts compared word by word: words in both are <see cref="DiffKind.Same"/>, words only in the old text are
    /// <see cref="DiffKind.Removed"/>, words only in the new text are <see cref="DiffKind.Added"/>. Neighbouring words of the
    /// same kind are joined into one segment, separated by single spaces.
    /// </summary>
    public static IReadOnlyList<DiffSegment> Diff(string? oldText, string? newText)
    {
        var a = Split(oldText);
        var b = Split(newText);

        // Longest common subsequence table (texts are a few hundred words at most).
        var lcs = new int[a.Length + 1, b.Length + 1];
        for (var i = a.Length - 1; i >= 0; i--)
            for (var j = b.Length - 1; j >= 0; j--)
                lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);

        var segments = new List<DiffSegment>();
        void Add(string word, DiffKind kind)
        {
            if (segments.Count > 0 && segments[^1].Kind == kind)
                segments[^1] = segments[^1] with { Text = segments[^1].Text + " " + word };
            else
                segments.Add(new DiffSegment(word, kind));
        }

        int x = 0, y = 0;
        while (x < a.Length && y < b.Length)
        {
            if (a[x] == b[y]) { Add(a[x], DiffKind.Same); x++; y++; }
            else if (lcs[x + 1, y] >= lcs[x, y + 1]) Add(a[x++], DiffKind.Removed);
            else Add(b[y++], DiffKind.Added);
        }
        while (x < a.Length) Add(a[x++], DiffKind.Removed);
        while (y < b.Length) Add(b[y++], DiffKind.Added);
        return segments;
    }

    /// <summary>The segments that belong to <paramref name="side"/>: the old text leaves out what was added, the new text what was removed.</summary>
    public static IEnumerable<DiffSegment> On(this IEnumerable<DiffSegment> segments, DiffSide side) => side switch
    {
        DiffSide.Before => segments.Where(s => s.Kind != DiffKind.Added),
        DiffSide.After => segments.Where(s => s.Kind != DiffKind.Removed),
        _ => segments,
    };

    /// <summary>The plain text of one side, words separated by single spaces.</summary>
    public static string TextOf(this IEnumerable<DiffSegment> segments, DiffSide side) =>
        string.Join(" ", segments.On(side).Select(s => s.Text));

    private static string[] Split(string? text) =>
        (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
}
