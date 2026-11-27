using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace ByteOracle.Editor.View;

/// <summary>
/// Feeds one block to Avalonia's text formatter: text runs with their mark styling, and atomic
/// inlines (mentions) as drawable chips that occupy exactly one position, matching the model's
/// offset space so caret, selection and hit testing need no translation.
/// </summary>
internal sealed class BlockTextSource(IReadOnlyList<(int Start, TextRun Run)> runs, int length) : ITextSource
{
    public TextRun? GetTextRun(int textSourceIndex)
    {
        if (textSourceIndex >= length)
        {
            return new TextEndOfParagraph();
        }

        foreach (var (start, run) in runs)
        {
            if (textSourceIndex < start || textSourceIndex >= start + run.Length)
            {
                continue;
            }

            if (run is TextCharacters characters && textSourceIndex > start)
            {
                // The formatter may ask from the middle of a run (e.g. after a line break).
                var offset = textSourceIndex - start;
                return new TextCharacters(characters.Text[offset..], characters.Properties!);
            }

            return run;
        }

        return new TextEndOfParagraph();
    }
}

/// <summary>A record mention drawn as a chip: "@Label" on a tinted background.</summary>
internal sealed class MentionRun : DrawableTextRun
{
    private const double PadX = 5;
    private const double PadY = 1;

    private readonly FormattedText _text;
    private readonly IBrush _background;

    private readonly TextRunProperties _properties;

    public MentionRun(string label, Typeface typeface, double fontSize, IBrush foreground, IBrush background)
    {
        // The formatter reads these to align the chip on the line's baseline.
        _properties = new GenericTextRunProperties(typeface, fontSize, null, foreground, null, BaselineAlignment.Baseline, CultureInfo.CurrentCulture);
        _text = new FormattedText("@" + label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, fontSize * 0.95, foreground);
        _background = background;
    }

    public override int Length => 1;

    public override TextRunProperties? Properties => _properties;

    public override Size Size => new(_text.Width + PadX * 2 + 2, _text.Height + PadY * 2);

    public override double Baseline => _text.Baseline + PadY;

    public override void Draw(DrawingContext drawingContext, Point origin)
    {
        // origin is the run's top-left corner on the line.
        var top = origin.Y;
        var box = new Rect(origin.X + 1, top, _text.Width + PadX * 2, _text.Height + PadY * 2);
        drawingContext.DrawRectangle(_background, null, box, 2, 2);
        drawingContext.DrawText(_text, new Point(box.X + PadX, top + PadY));
    }
}
