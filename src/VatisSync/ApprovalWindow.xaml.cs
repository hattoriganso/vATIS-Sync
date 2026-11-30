using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using VatisSync.Controls;
using VatisSync.Core;
using VatisSync.Services;

namespace VatisSync;

/// <summary>Shows what a refresh would change on a connected ATIS and lets the controller decide.</summary>
public partial class ApprovalWindow : Window
{
    private bool _answered;
    private long _shownAt;

    /// <summary>
    /// Clicks on Apply in the first moments are ignored. The window opens where the controller just clicked Review, so a
    /// double-click, or a click that was already on its way, must not land on Apply.
    /// </summary>
    private const long IgnoreApplyForMs = 600;

    public ApprovalDecision Decision { get; private set; } = ApprovalDecision.Disregard;

    public ApprovalWindow(ApprovalRequest request)
    {
        InitializeComponent();
        ThemeService.Instance.Attach(this);
        MinHeight = Math.Min(MinHeight, SystemParameters.WorkArea.Height - 24);
        MaxHeight = Math.Min(MaxHeight, SystemParameters.WorkArea.Height - 24);
        Title = Messages.Get(Msg.ApprovalTitle, new { airport = request.Airport });

        // A question is only ever asked for a runway change. What changed goes above each station's own pair of texts.
        Headline.Text = Messages.Get(Msg.ApprovalHeadline, new { airport = request.Airport });
        MuteButton.Content = Messages.Get(Msg.ApprovalDisregardSession, new { airport = request.Airport });
        Hint.Text = Messages.Get(Msg.ApprovalHint, new { airport = request.Airport });

        foreach (var change in request.Changes) Sections.Children.Add(BuildSection(change));

        // The texts scroll together in the window's own scroller, a Tab stop with the app's focus ring whose arrow keys
        // scroll. It has focus when the window opens, so Enter and Space do nothing here. Esc is Disregard.
        Scroller.IsTabStop = true;
        Scroller.SetResourceReference(FocusVisualStyleProperty, "FocusRing");
        AutomationProperties.SetName(Scroller, Messages.Get(Msg.ApprovalChanges));
        Loaded += (_, _) =>
        {
            _shownAt = Environment.TickCount64;
            Scroller.Focus();
        };
    }

    /// <summary>One station's pair of texts: what vATIS has now, and what the real-world ATIS would put there.</summary>
    private static UIElement BuildSection(StationChange change)
    {
        var section = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        var label = new TextBlock { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        label.Inlines.Add(new Run(change.Station + ": "));
        label.Inlines.Add(new Run(change.Summary) { FontWeight = FontWeights.Normal });
        section.Children.Add(label);

        var diff = WordDiff.Diff(change.CurrentConditions, change.NewConditions);
        var panes = new Grid();
        panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var left = Pane(Messages.Get(Msg.ApprovalNow), diff, DiffSide.Before);
        var right = Pane(Messages.Get(Msg.ApprovalNew), diff, DiffSide.After);
        Grid.SetColumn(right, 2);
        panes.Children.Add(left);
        panes.Children.Add(right);
        section.Children.Add(panes);
        return section;
    }

    /// <summary>A titled box of text. The box does not scroll by itself: the window's scroller holds every station.</summary>
    private static UIElement Pane(string title, IReadOnlyList<DiffSegment> diff, DiffSide side)
    {
        var text = new DiffTextBlock
        {
            TextWrapping = TextWrapping.Wrap, Padding = new Thickness(10, 8, 10, 8),
            FontFamily = new FontFamily("Consolas"), FontSize = 12, LineHeight = 19,
            Side = side, Segments = diff,
        };
        text.SetResourceReference(TextElement.ForegroundProperty, "TextStrong");

        var box = new Border
        {
            CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), ClipToBounds = true, Child = text,
        };
        box.SetResourceReference(Border.BorderBrushProperty, "CodeBorder");
        box.SetResourceReference(Border.BackgroundProperty, "CodeBackground");

        var heading = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
        var pane = new DockPanel();
        DockPanel.SetDock(heading, Dock.Top);
        pane.Children.Add(heading);
        pane.Children.Add(box);
        return pane;
    }

    private void Answer(ApprovalDecision decision)
    {
        _answered = true;
        Decision = decision;
        Close(); // shown non-modally (it must not block the app), so no DialogResult
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (Environment.TickCount64 - _shownAt < IgnoreApplyForMs) return;
        Answer(ApprovalDecision.Apply);
    }
    private void Mute_Click(object sender, RoutedEventArgs e) => Answer(ApprovalDecision.DisregardForSession);
    private void Disregard_Click(object sender, RoutedEventArgs e) => Answer(ApprovalDecision.Disregard);

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // Closing the window with the X is the safe answer: leave the ATIS as it is.
        if (!_answered) Decision = ApprovalDecision.Disregard;
        base.OnClosing(e);
    }
}
