using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using VatisSync.Core;

namespace VatisSync.Controls;

/// <summary>
/// Shows a word comparison (<see cref="DiffSegment"/>s), wherever the app shows one.
/// <list type="bullet">
/// <item><see cref="DiffSide.Both"/> (the Summary): with <see cref="ShowChanges"/> off it reads as the text for vATIS; with it
/// on, removed words stay in, struck through in red, and words that were put in are highlighted green.</item>
/// <item><see cref="DiffSide.Before"/> and <see cref="DiffSide.After"/> (the review window's two panes): one text each, with
/// its removed (red) or added (green) words always marked.</item>
/// </list>
/// A highlight covers a whole phrase and ends at its last word. Colors come from the palette.
/// </summary>
public class DiffTextBlock : TextBlock
{
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(IReadOnlyList<DiffSegment>), typeof(DiffTextBlock),
        new PropertyMetadata(null, (d, _) => ((DiffTextBlock)d).Rebuild()));

    public static readonly DependencyProperty ShowChangesProperty = DependencyProperty.Register(
        nameof(ShowChanges), typeof(bool), typeof(DiffTextBlock),
        new PropertyMetadata(false, (d, _) => ((DiffTextBlock)d).Rebuild()));

    public static readonly DependencyProperty SideProperty = DependencyProperty.Register(
        nameof(Side), typeof(DiffSide), typeof(DiffTextBlock),
        new PropertyMetadata(DiffSide.Both, (d, _) => ((DiffTextBlock)d).Rebuild()));

    public IReadOnlyList<DiffSegment>? Segments
    {
        get => (IReadOnlyList<DiffSegment>?)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    /// <summary>For <see cref="DiffSide.Both"/>: show what changed, or only the text for vATIS.</summary>
    public bool ShowChanges
    {
        get => (bool)GetValue(ShowChangesProperty);
        set => SetValue(ShowChangesProperty, value);
    }

    public DiffSide Side
    {
        get => (DiffSide)GetValue(SideProperty);
        set => SetValue(SideProperty, value);
    }

    private void Rebuild()
    {
        Inlines.Clear();
        // The Summary without changes shown is simply the new text, unmarked.
        var (side, marked) = Side == DiffSide.Both && !ShowChanges ? (DiffSide.After, false) : (Side, true);
        var shown = (Segments ?? []).On(side).ToList();
        if (shown.Count == 0)
        {
            var empty = new Run(Messages.Get(Msg.SummaryNothing));
            empty.SetResourceReference(TextElement.ForegroundProperty, "TextSecondary");
            Inlines.Add(empty);
            return;
        }

        for (var i = 0; i < shown.Count; i++)
        {
            if (i > 0) Inlines.Add(new Run(" "));
            var run = new Run(shown[i].Text);
            if (marked && shown[i].Kind == DiffKind.Removed)
            {
                run.SetResourceReference(TextElement.ForegroundProperty, "ErrorText");
                run.SetResourceReference(TextElement.BackgroundProperty, "ErrorWash");
                // Struck through where it sits among the new words; in the old text alone it is bold, like an addition.
                if (side == DiffSide.Both) run.TextDecorations = System.Windows.TextDecorations.Strikethrough;
                else run.FontWeight = FontWeights.SemiBold;
            }
            else if (marked && shown[i].Kind == DiffKind.Added)
            {
                run.SetResourceReference(TextElement.ForegroundProperty, "SuccessText");
                run.SetResourceReference(TextElement.BackgroundProperty, "SuccessWash");
                run.FontWeight = FontWeights.SemiBold;
            }
            Inlines.Add(run);
        }
    }
}
