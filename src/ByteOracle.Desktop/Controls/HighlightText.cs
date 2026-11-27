using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace ByteOracle.Desktop.Controls;

/// <summary>
/// Renders a search snippet whose matched terms are delimited by U+0002 / U+0003,
/// highlighting the matches in signal color.
/// </summary>
public sealed class HighlightText : TextBlock
{
    public static readonly StyledProperty<string?> SnippetProperty =
        AvaloniaProperty.Register<HighlightText, string?>(nameof(Snippet));

    public static readonly StyledProperty<IBrush?> HighlightBrushProperty =
        AvaloniaProperty.Register<HighlightText, IBrush?>(nameof(HighlightBrush));

    static HighlightText()
    {
        SnippetProperty.Changed.AddClassHandler<HighlightText>((t, _) => t.Rebuild());
    }

    public string? Snippet
    {
        get => GetValue(SnippetProperty);
        set => SetValue(SnippetProperty, value);
    }

    public IBrush? HighlightBrush
    {
        get => GetValue(HighlightBrushProperty);
        set => SetValue(HighlightBrushProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    private void Rebuild()
    {
        var inlines = new InlineCollection();
        var text = (Snippet ?? string.Empty).Replace('\n', ' ');
        var highlighted = false;
        foreach (var part in text.Split('\u0002', '\u0003'))
        {
            if (part.Length > 0)
            {
                var run = new Run(part);
                if (highlighted)
                {
                    run.Foreground = HighlightBrush;
                    run.FontWeight = FontWeight.SemiBold;
                }

                inlines.Add(run);
            }

            highlighted = !highlighted;
        }

        Inlines = inlines;
    }
}
