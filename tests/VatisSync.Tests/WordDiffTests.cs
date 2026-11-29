using VatisSync.Core;

namespace VatisSync.Tests;

public class WordDiffTests
{
    /// <summary>The words marked on one side of the review window, as one string.</summary>
    private static string Marked(string? oldText, string? newText, DiffSide side) =>
        string.Join(" ", WordDiff.Diff(oldText, newText).On(side).Where(s => s.Kind != DiffKind.Same).Select(s => s.Text));

    [Fact]
    public void Marks_only_the_words_that_differ()
    {
        const string before = "ILS RWY 28R IN USE. TWY B CLSD.", after = "ILS RWY 10L IN USE. TWY B CLSD.";
        Assert.Equal("28R", Marked(before, after, DiffSide.Before));
        Assert.Equal("10L", Marked(before, after, DiffSide.After));
    }

    [Fact]
    public void Handles_additions_and_removals()
    {
        Assert.Equal("B", Marked("A B C", "A C D E", DiffSide.Before));
        Assert.Equal("D E", Marked("A B C", "A C D E", DiffSide.After));
    }

    [Fact]
    public void Identical_and_empty_texts_have_no_changes()
    {
        Assert.Empty(Marked("SAME TEXT", "SAME   TEXT", DiffSide.Before));
        Assert.Empty(Marked("SAME TEXT", "SAME   TEXT", DiffSide.After));
        Assert.Empty(WordDiff.Diff(null, "NEW").On(DiffSide.Before));
        Assert.Equal("NEW", Marked(null, "NEW", DiffSide.After));
    }

    [Theory]
    [MemberData(nameof(Captures.Files), MemberType = typeof(Captures))]
    public void Each_side_reads_back_as_its_own_text(string capture)
    {
        // Every pair of real texts, as the review window would compare them: what vATIS has and the next refresh.
        var texts = Captures.Load(capture).Select(e => e.Datis).ToList();
        foreach (var (before, after) in texts.Zip(texts.Skip(1)))
        {
            var diff = WordDiff.Diff(before, after);
            Assert.Equal(Words(before), diff.TextOf(DiffSide.Before));
            Assert.Equal(Words(after), diff.TextOf(DiffSide.After));
        }

        static string Words(string text) => string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
