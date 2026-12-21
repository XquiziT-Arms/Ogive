using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Ogive.Core;

namespace Ogive.Controls;

/// <summary>A text drawn from <see cref="TextPiece"/>s, the marked ones (the words the help search found) on
/// the <c>Ogive.SearchMark</c> colour, semibold and underlined, so a mark is never told by colour alone. The hit list and
/// the page use the same control, so a word is marked the same way in both. Styled as a TextBlock; <see cref="TextBlock.Text"/>
/// is left alone (a screen reader reads the automation name the view gives it).
/// r92: selectable, so the help's words can be copied (Ctrl+C, Cmd+C on a Mac, or right-click ▸ Copy); the hit list's
/// excerpts are not hit-test visible, so a click there still opens the page.</summary>
public class MarkedText : SelectableTextBlock
{
    public MarkedText()
    {
        Bind(SelectionBrushProperty, this.GetResourceObservable("Ogive.AccentLine"));
        var copy = new MenuItem { Header = Loc.T("KeysR79.Copy") };
        copy.Click += (_, _) => Copy();
        ContextFlyout = new MenuFlyout { Items = { copy } };
    }

    public const string MarkBrush = "Ogive.SearchMark";

    public static readonly StyledProperty<IReadOnlyList<TextPiece>?> PiecesProperty =
        AvaloniaProperty.Register<MarkedText, IReadOnlyList<TextPiece>?>(nameof(Pieces));

    public IReadOnlyList<TextPiece>? Pieces
    {
        get => GetValue(PiecesProperty);
        set => SetValue(PiecesProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    /// <summary>How many marked runs the text draws now (the tests).</summary>
    public int MarkCount => Inlines?.OfType<Run>().Count(r => r.Classes.Contains("mark")) ?? 0;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PiecesProperty) Build();
    }

    void Build()
    {
        var inlines = new InlineCollection();
        foreach (var piece in Pieces ?? [])
        {
            var run = new Run(piece.Text);
            if (piece.Marked)
            {
                run.Classes.Add("mark");
                run.FontWeight = FontWeight.SemiBold;
                run.TextDecorations = Avalonia.Media.TextDecorations.Underline;
                run.Bind(TextElement.BackgroundProperty, this.GetResourceObservable(MarkBrush));
            }
            inlines.Add(run);
        }
        Inlines = inlines;
    }
}
